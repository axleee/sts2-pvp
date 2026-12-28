using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Orbs;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Orbs;
using StsPvp.Combat;

namespace StsPvp;

internal sealed class DuelOrbs(NCreature actor, bool mirrored)
{
    private static readonly AccessTools.FieldRef<DarkOrb, decimal> DarkCharge =
        AccessTools.FieldRefAccess<DarkOrb, decimal>("_evokeVal");
    private static readonly AccessTools.FieldRef<GlassOrb, decimal> GlassCountdown =
        AccessTools.FieldRefAccess<GlassOrb, decimal>("_passiveVal");
    private static readonly AccessTools.FieldRef<NOrb, bool> ShowOrbDetails =
        AccessTools.FieldRefAccess<NOrb, bool>("_isLocal");
    private static readonly Action<OrbModel> PassiveSound = NativeOrbMethod("PlayPassiveSfx");
    private static readonly Action<OrbModel> EvokeSound = NativeOrbMethod("PlayEvokeSfx");
    private static readonly Action<OrbModel> ActivatePassive = NativeOrbMethod("ActivatePassive");
    private IReadOnlyList<DuelOrbView> previous = [];
    private int visibleSlots;
    private int previousFocus;

    internal static DuelOrbView Read(OrbModel orb)
    {
        var kind = orb.GetType().Name;
        if (kind.EndsWith("Orb", StringComparison.Ordinal))
            kind = kind[..^3];
        return new DuelOrbView(kind, orb switch
        {
            DarkOrb dark => (int)DarkCharge(dark),
            GlassOrb glass => (int)GlassCountdown(glass),
            _ => 0
        });
    }

    private static readonly AccessTools.FieldRef<NOrbManager, List<NOrb>> orbNodes =
        AccessTools.FieldRefAccess<NOrbManager, List<NOrb>>("_orbs");

    private static Action<OrbModel> NativeOrbMethod(string name) =>
        AccessTools.MethodDelegate<Action<OrbModel>>(AccessTools.DeclaredMethod(typeof(OrbModel), name));

    private static OrbModel Canonical(string kind) => ModelDb.Orbs.First(orb =>
        orb.Id.Entry.Equals(kind, StringComparison.OrdinalIgnoreCase) ||
        orb.Id.Entry.Equals(kind + "_ORB", StringComparison.OrdinalIgnoreCase));

    internal void Update(PlayerView view)
    {
        var states = view.OrbStates;
        var player = actor.Entity.Player!;
        var display = actor.OrbManager!;
        var queue = player.PlayerCombatState!.OrbQueue;
        Mirror(display);
        // The retained room's native display can drop orb nodes across a
        // handoff while the queue keeps its orbs (decided 2026-11-27: orbs
        // vanished between rounds). Compare against what is actually shown.
        var nodes = orbNodes(display).Where(node => GodotObject.IsInstanceValid(node) && !node.IsQueuedForDeletion()).ToArray();
        var shown = nodes.Select(node => node.Model).OfType<OrbModel>().ToArray();
        var inSync = nodes.Length == visibleSlots && shown.Length == queue.Orbs.Count && queue.Orbs.All(shown.Contains);
        if (inSync && visibleSlots == view.OrbSlots && previousFocus == view.Focus && states.SequenceEqual(previous))
            return;
        if (!inSync)
        {
            foreach (var node in orbNodes(display))
                if (GodotObject.IsInstanceValid(node))
                    node.QueueFree();
            orbNodes(display).Clear();
            foreach (var orb in queue.Orbs.ToArray())
                queue.Remove(orb);
            visibleSlots = 0;
        }
        // The game keeps the oldest orb at index zero. PlayerView shows the newest first.
        var wanted = states.Reverse().ToArray();
        int retained = 0;
        foreach (var orb in queue.Orbs.ToArray())
        {
            if (retained < wanted.Length && orb.Id == Canonical(wanted[retained].Kind).Id)
            {
                retained++;
                continue;
            }
            queue.Remove(orb);
            // A card that evokes the same orb several times (Quadcast, Shatter)
            // can leave the queue with an orb the display already animated away.
            if (orbNodes(display).Any(node => node.Model == orb))
                display.EvokeOrbAnim(orb);
        }
        if (queue.Capacity < view.OrbSlots)
            queue.AddCapacity(view.OrbSlots - queue.Capacity);
        else if (queue.Capacity > view.OrbSlots)
            queue.RemoveCapacity(queue.Capacity - view.OrbSlots);
        if (visibleSlots < view.OrbSlots)
            display.AddSlotAnim(view.OrbSlots - visibleSlots);
        else if (visibleSlots > view.OrbSlots)
            display.RemoveSlotAnim(visibleSlots - view.OrbSlots);
        for (int i = 0; i < wanted.Length; i++)
        {
            var slot = wanted[i];
            var orb = i < retained ? queue.Orbs[i] : Canonical(slot.Kind).ToMutable();
            if (orb is DarkOrb dark) DarkCharge(dark) = slot.Amount;
            if (orb is GlassOrb glass) GlassCountdown(glass) = slot.Amount;
            if (i < retained) continue;
            orb.Owner = player;
            queue.Insert(queue.Orbs.Count, orb);
            display.AddOrbAnim();
        }
        foreach (var node in display.GetNode<Control>("%Orbs").GetChildren().OfType<NOrb>())
        {
            if (node.IsQueuedForDeletion()) continue;
            // Co-op dims the other player's orbs, hides their empty slots and
            // suppresses numeric labels. The rival's slots are public in a duel,
            // and only values from its published snapshot reach these nodes.
            ShowOrbDetails(node) = true;
            node.UpdateVisuals(false);
            node.Modulate = Colors.White;
            if (node.Model is not null)
                node.GetNode<Control>("%LabelContainer").Show();
        }
        Mirror(display);
        visibleSlots = view.OrbSlots;
        previous = states;
        previousFocus = view.Focus;
    }

    // The rival faces left, so its orb arc must open toward the local player.
    // Flip the container and counter-flip each orb so icons and numbers read
    // normally. Native tweens animate orb positions, not their scale.
    private void Mirror(NOrbManager display)
    {
        if (!mirrored) return;
        display.GetNode<Control>("%Orbs").Scale = new Vector2(-1, 1);
        foreach (var node in display.GetNode<Control>("%Orbs").GetChildren().OfType<NOrb>())
            node.Scale = new Vector2(-Math.Abs(node.Scale.X), node.Scale.Y);
    }

    internal void EndTurn()
    {
        foreach (var orb in actor.Entity.Player!.PlayerCombatState!.OrbQueue.Orbs)
        {
            // Plasma triggers at turn start. A Glass orb with no passive damage is silent.
            if (orb is PlasmaOrb || orb is GlassOrb && orb.PassiveVal <= 0) continue;
            ActivatePassive(orb);
            PassiveSound(orb);
        }
    }

    internal void BeginTurn()
    {
        foreach (var orb in actor.Entity.Player!.PlayerCombatState!.OrbQueue.Orbs.OfType<PlasmaOrb>())
        {
            ActivatePassive(orb);
            PassiveSound(orb);
        }
    }

    internal static void CardSounds(IReadOnlyList<CombatEvent> events)
    {
        foreach (var item in events)
        {
            if (item.Kind == CombatEventKind.OrbChannel) Canonical(item.Label).PlayChannelSfx();
            if (item.Kind == CombatEventKind.OrbEvoke) EvokeSound(Canonical(item.Label));
        }
    }

    internal static void HitSound(CombatEvent item, string? cardId)
    {
        if (item.Kind != CombatEventKind.Hit ||
            item.Source is not (DamageSource.Lightning or DamageSource.Glass or DamageSource.Dark)) return;
        var orb = Canonical(item.Source.ToString());
        if (cardId is not null || item.Source == DamageSource.Dark)
            EvokeSound(orb);
        else
            PassiveSound(orb);
    }

    internal static IEnumerable<IHoverTip> WithGlassForecast(GlassOrb orb, IEnumerable<IHoverTip> original)
    {
        foreach (var tip in original) yield return tip;
        var remaining = GlassCountdown(orb);
        var next = Math.Max(0, orb.PassiveVal - 1);
        var text = $"Next end turn queues {orb.PassiveVal:0} damage. " + (remaining <= 1
            ? "The orb then leaves its slot." : $"Its following passive queues {next:0}.");
        yield return new HoverTip(orb.Title, text, orb.Icon);
    }
}
