using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.Nodes.Combat;
using StsPvp.Combat;

namespace StsPvp;

internal sealed class DuelIntentDisplay
{
    private readonly NCreature rival;
    private readonly Creature[] targets;
    private readonly List<NIntent> nodes = [];
    private readonly Dictionary<DamageSource, ShaderMaterial> intentColors = new();
    private readonly Label hazards = ArenaStyle.Label("", 18, ArenaStyle.Gold);

    internal DuelIntentDisplay(NCreature rival, NCreature local)
    {
        this.rival = rival;
        targets = [local.Entity];
        rival.PlayerIntentHandler?.Hide();
        rival.IntentContainer.Modulate = Colors.White;
        rival.IntentContainer.Show();
        hazards.Name = "IncomingHazards";
        hazards.HorizontalAlignment = HorizontalAlignment.Center;
        hazards.AddThemeConstantOverride("outline_size", 4);
        hazards.MouseFilter = Control.MouseFilterEnum.Ignore;
        // Keep the native intent layout free to position its icons as in a monster encounter.
        rival.AddChild(hazards);
    }

    internal void Refresh(PlayerView view, bool planning)
    {
        Render(planning ? view.IncomingHits : [], view.IncomingHitSources, planning && view.IncomingDebuff);
        var known = new List<string>();
        if (view.IncomingPoison > 0) known.Add($"{view.IncomingPoison} Poison");
        if (view.OpposingReflect) known.Add("Reflect");
        if (view.OpposingThorns > 0) known.Add($"{view.OpposingThorns} Thorns");
        Caption(planning ? string.Join("  ·  ", known) : "");
        hazards.AddThemeColorOverride("font_color", view.IncomingPoison > 0 ? SourceColor(DamageSource.Poison)!.Value : ArenaStyle.Gold);
    }

    private void Render(IReadOnlyList<int> hits, IReadOnlyList<DamageSource> sources, bool debuff)
    {
        var intents = new List<AbstractIntent>();
        for (var index = 0; index < hits.Count;)
        {
            var source = sources[index];
            var value = hits[index++];
            var count = 1;
            while (index < hits.Count && hits[index] == value && sources[index] == source)
            {
                count++;
                index++;
            }
            intents.Add(new CommittedAttackIntent(value, count, source));
        }
        if (debuff) intents.Add(new DebuffIntent());
        for (var i = 0; i < intents.Count; i++)
        {
            if (i >= nodes.Count)
            {
                var node = NIntent.Create(0.3f * i);
                rival.IntentContainer.AddChild(node);
                nodes.Add(node);
            }
            nodes[i].UpdateIntent(intents[i], targets, rival.Entity);
            ColorIntent(nodes[i], intents[i] is CommittedAttackIntent attack ? attack.Source : DamageSource.Physical);
        }
        while (nodes.Count > intents.Count)
        {
            var last = nodes[^1];
            nodes.RemoveAt(nodes.Count - 1);
            rival.IntentContainer.RemoveChild(last);
            last.QueueFree();
        }
    }

    internal static Color? SourceColor(DamageSource source) => source switch
    {
        DamageSource.Physical => null,
        DamageSource.Lightning => new Color("#ffdb42"),
        DamageSource.Glass => Colors.White,
        DamageSource.Dark => new Color("#be85ff"),
        DamageSource.Poison => new Color("#8fe66e"),
        DamageSource.Doom => new Color("#e588ec"),
        DamageSource.Thorns => new Color("#ffad65"),
        _ => new Color("#91d7df")
    };

    private static readonly Shader intentShader = new()
    {
        // Keep the alpha, shading and frames of the native animated intent icon. (The uniform must
        // not be called source_color: that is the hint keyword, and the shader would not compile.)
        Code = """
            shader_type canvas_item;
            uniform vec4 tint_color : source_color;
            void fragment() {
                vec4 icon = texture(TEXTURE, UV);
                float shade = max(max(icon.r, icon.g), icon.b);
                COLOR = vec4(tint_color.rgb * shade, COLOR.a);
            }
            """
    };

    private void ColorIntent(NIntent node, DamageSource source)
    {
        var sprite = node.GetNode<Sprite2D>("%Intent");
        var value = node.GetNode<RichTextLabel>("%Value");
        if (SourceColor(source) is not { } tint)
        {
            sprite.Material = null;
            value.RemoveThemeColorOverride("default_color");
            node.TooltipText = "";
            return;
        }
        if (!intentColors.TryGetValue(source, out var material))
        {
            material = new ShaderMaterial { Shader = intentShader };
            material.SetShaderParameter("tint_color", tint);
            intentColors.Add(source, material);
        }
        sprite.Material = material;
        value.AddThemeColorOverride("default_color", tint);
        node.TooltipText = source.ToString();
    }

    private void Caption(string text)
    {
        hazards.Text = text;
        hazards.Visible = text.Length > 0;
        hazards.Size = hazards.GetMinimumSize();
        hazards.GlobalPosition = rival.GetTopOfHitbox() - new Vector2(hazards.Size.X / 2f, 112);
    }

    internal void Perform(IEnumerable<ClashAction> remaining, string currentCard)
    {
        var events = remaining.SelectMany(action => action.Events).ToArray();
        var hits = events.Where(item => item.Kind == CombatEventKind.Hit).ToArray();
        Render(hits.Select(item => item.Amount).ToArray(), hits.Select(item => item.Source).ToArray(),
            events.Any(item => item.Kind == CombatEventKind.Debuff));
        nodes.FirstOrDefault()?.PlayPerform();
        Caption(currentCard);
        hazards.AddThemeColorOverride("font_color", hits.Length > 0 ? SourceColor(hits[0].Source) ?? ArenaStyle.Gold : ArenaStyle.Gold);
    }

    internal void Finish()
    {
        Render([], [], false);
        Caption("");
    }

    // Native AttackIntent normally queries all damage hooks. This amount already includes
    // the duel's ordered Weak/Vulnerable calculation and the current defender's mitigation.
    private sealed class CommittedAttackIntent : SingleAttackIntent
    {
        private readonly int damage;
        private readonly int count;

        internal DamageSource Source { get; }
        internal CommittedAttackIntent(int damage, int count, DamageSource source) : base(damage)
        {
            this.damage = damage;
            this.count = count;
            Source = source;
        }

        public override int Repeats => count;
        public override int GetTotalDamage(IEnumerable<Creature> targets, Creature owner) => damage * count;

        public override LocString GetIntentLabel(IEnumerable<Creature> targets, Creature owner)
        {
            var label = new LocString("intents", count == 1 ? "FORMAT_DAMAGE_SINGLE" : "FORMAT_DAMAGE_MULTI");
            label.Add("Damage", damage);
            label.Add("Repeat", count);
            return label;
        }

        protected override LocString GetIntentDescription(IEnumerable<Creature> targets, Creature owner)
        {
            var description = new LocString("intents", $"{IntentPrefix}.description");
            description.Add("IsMultiplayer", false);
            description.Add("Damage", damage);
            description.Add("Repeat", count);
            return description;
        }
    }
}
