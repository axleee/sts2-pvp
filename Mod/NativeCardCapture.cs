using System.Reflection;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using MegaCrit.Sts2.Core.ValueProps;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>
/// Capture supported commands from native play scripts. The scripts run
/// on disposable owner and target models while terminal commands record duel effects.
/// Ordinary game calls see the unmodified command implementations.
/// </summary>
internal static class NativeCardCapture
{
    private const string PatchId = "stspvp.native-card-capture";
    private static readonly Lazy<bool> initialized = new(Install);
    private static readonly FieldInfo? attackDamage = AccessTools.DeclaredField(typeof(AttackCommand), "_damagePerHit");
    private static readonly FieldInfo? attackCount = AccessTools.DeclaredField(typeof(AttackCommand), "_hitCount");
    private static readonly FieldInfo attackAnimation = AccessTools.DeclaredField(typeof(AttackCommand), "_attackerAnimName");
    private static readonly FieldInfo attackerVfx = AccessTools.DeclaredField(typeof(AttackCommand), "_attackerVfx");
    private static readonly FieldInfo attackerSfx = AccessTools.DeclaredField(typeof(AttackCommand), "_attackerSfx");
    private static readonly FieldInfo temporaryAttackerSfx = AccessTools.DeclaredField(typeof(AttackCommand), "_tmpAttackerSfx");
    private static readonly FieldInfo centeredVfx = AccessTools.DeclaredField(typeof(AttackCommand), "_spawnVfxOnCreatureCenter");
    private static readonly Dictionary<string, CardEffect[]?> captures = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, NativeAttackPresentation> presentations = new(StringComparer.Ordinal);
    [ThreadStatic] private static Capture? current;

    internal static CardEffect[]? Read(CardModel model)
    {
        // An upgraded copy (a Blitz deck card) captures its own commands: its values differ.
        var key = model.CurrentUpgradeLevel > 0 ? $"{model.Id.Entry}+{model.CurrentUpgradeLevel}" : model.Id.Entry;
        // An enchanted copy too (keywords, cost and values can change).
        if (model.Enchantment is { } enchantment)
            key += $"/{enchantment.Id.Entry}:{enchantment.Amount}";
        if (!captures.TryGetValue(key, out var effects))
        {
            effects = ReadCommands(model);
            captures[key] = effects;
        }
        return effects;
    }

    internal static NativeAttackPresentation? Presentation(string id) => presentations.GetValueOrDefault(id);

    private static CardEffect[]? ReadCommands(CardModel model)
    {
        try
        {
            var callback = AccessTools.DeclaredMethod(model.GetType(), "OnPlay");
            if (callback is null || !NativeCardAdmission.Allows(model, callback) || !initialized.Value)
                return null;

            var character = ModelDb.AllCharacters.First(item => item.Id.Entry == "REGENT");
            var owner = Player.CreateForNewRun(character, UnlockState.all, 1);
            var target = Player.CreateForNewRun(character, UnlockState.all, 2).Creature;
            var card = model.IsMutable ? (CardModel)model.MutableClone() : model.ToMutable();
            card.Owner = owner;
            var nativePlay = new CardPlay
            {
                Card = card,
                Player = owner,
                Target = target,
                ResultPile = PileType.Discard,
                Resources = default,
                IsAutoPlay = false,
                PlayIndex = 0,
                PlayCount = 1
            };
            var context = new Capture(card, owner, target);
            current = context;
            var invocation = (Task)callback.Invoke(card, [new ThrowingPlayerChoiceContext(), nativePlay])!;
            if (!invocation.IsCompleted)
                throw new InvalidOperationException("The captured native commands did not complete synchronously.");
            invocation.GetAwaiter().GetResult();
            if (owner.Creature.CurrentHp != character.StartingHp || target.CurrentHp != character.StartingHp ||
                context.Effects.Count == 0)
                throw new InvalidOperationException("Native command capture did not preserve the disposable combatants.");
            if (context.Presentation is not null || context.Visual is not null)
                presentations[model.Id.Entry] = (context.Presentation ?? new()) with { Visual = context.Visual };
            return context.Effects.ToArray();
        }
        catch (Exception error)
        {
            GD.PushWarning($"[PvP Test] Native capture for {model.Id.Entry} fell back: {error.GetBaseException().Message}");
            return null;
        }
        finally
        {
            var visualRoom = current?.VisualRoom;
            current = null;
            visualRoom?.Free();
        }
    }

    private static bool Install()
    {
        var harmony = new Harmony(PatchId);
        try
        {
            var releasePath = Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath())!, "release_info.json");
            using var release = JsonDocument.Parse(File.ReadAllText(releasePath));
            // These command boundaries and private fields are pinned to the checked assembly.
            // v0.115.0 (5b7e59a8); earlier builds need the matching earlier release of this mod.
            if (release.RootElement.GetProperty("commit").GetString() is not "5b7e59a8" ||
                attackDamage is null || attackCount is null)
                return false;

            Prefix(harmony, typeof(AttackCommand), nameof(AttackCommand.Execute), nameof(RecordAttack));
            Prefix(harmony, typeof(AttackCommand), nameof(AttackCommand.TargetingAllOpponents), nameof(TargetRival));
            Prefix(harmony, typeof(AttackCommand), nameof(AttackCommand.TargetingRandomOpponents), nameof(TargetRandomRival));
            Prefix(harmony, typeof(ForgeCmd), nameof(ForgeCmd.Forge), nameof(RecordForge));
            Prefix(harmony, typeof(CreatureCmd), nameof(CreatureCmd.TriggerAnim), nameof(RecordAnimation));
            Prefix(harmony, typeof(CreatureCmd), nameof(CreatureCmd.GainBlock), nameof(RecordBlock),
                [typeof(Creature), typeof(BlockVar), typeof(CardPlay), typeof(bool)]);
            Prefix(harmony, typeof(CreatureCmd), nameof(CreatureCmd.GainBlock), nameof(RecordRawBlock),
                [typeof(Creature), typeof(decimal), typeof(ValueProp), typeof(CardPlay), typeof(bool)]);
            Prefix(harmony, typeof(CreatureCmd), nameof(CreatureCmd.Heal), nameof(RecordHeal));
            Prefix(harmony, typeof(Creature), $"get_{nameof(Creature.CanReceivePowers)}", nameof(AllowSandboxPower));
            Prefix(harmony, typeof(PowerCmd), nameof(PowerCmd.Apply), nameof(RecordPower),
                [typeof(PlayerChoiceContext), typeof(PowerModel), typeof(Creature), typeof(decimal), typeof(Creature), typeof(CardModel), typeof(bool)]);
            Prefix(harmony, typeof(PlayerCmd), nameof(PlayerCmd.GainEnergy), nameof(RecordEnergy));
            Prefix(harmony, typeof(PlayerCmd), nameof(PlayerCmd.GainStars), nameof(RecordStars));
            Prefix(harmony, typeof(CardPileCmd), nameof(CardPileCmd.Draw), nameof(RecordDrawOne),
                [typeof(PlayerChoiceContext), typeof(Player)]);
            Prefix(harmony, typeof(CardPileCmd), nameof(CardPileCmd.Draw), nameof(RecordDraw),
                [typeof(PlayerChoiceContext), typeof(decimal), typeof(Player), typeof(bool)]);
            Prefix(harmony, typeof(OrbCmd), nameof(OrbCmd.Channel), nameof(RecordOrb),
                [typeof(PlayerChoiceContext), typeof(OrbModel), typeof(Player)]);
            Prefix(harmony, typeof(OstyCmd), nameof(OstyCmd.Summon), nameof(RecordSummon));
            Prefix(harmony, typeof(Cmd), nameof(Cmd.Wait), nameof(SkipAnimation), [typeof(float), typeof(bool)]);
            foreach (var effect in CaptureSafeVisuals)
                harmony.Patch(effect, prefix: new HarmonyMethod(typeof(NativeCardCapture), nameof(SkipVisual)));
            Prefix(harmony, typeof(NCombatRoom), "get_Instance", nameof(ProvideVisualRoom));
            Prefix(harmony, typeof(NThinSliceVfx), nameof(NThinSliceVfx.Create), nameof(RecordSlice),
                [typeof(Creature), typeof(VfxColor)]);
            Prefix(harmony, typeof(NPoisonImpactVfx), nameof(NPoisonImpactVfx.Create), nameof(RecordPoison),
                [typeof(Creature)]);
            Prefix(harmony, typeof(PileTypeExtensions), nameof(PileTypeExtensions.GetPile), nameof(ProvideDrawPile));
            Prefix(harmony, typeof(CardSelectCmd), nameof(CardSelectCmd.FromCombatPile), nameof(RecordChoice),
                [typeof(PlayerChoiceContext), typeof(CardPile), typeof(Player), typeof(CardSelectorPrefs)]);
            return true;
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(PatchId);
            GD.PushWarning($"[PvP Test] Native capture unavailable: {error.GetBaseException().Message}");
            return false;
        }
    }

    private static void Prefix(Harmony harmony, Type type, string target, string prefix, Type[]? args = null) =>
        harmony.Patch(AccessTools.DeclaredMethod(type, target, args),
            prefix: new HarmonyMethod(typeof(NativeCardCapture), prefix));

    private static IEnumerable<MethodInfo> CaptureSafeVisuals =>
        typeof(VfxCmd).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.ReturnType == typeof(void) && method.Name.StartsWith("Play", StringComparison.Ordinal));

    internal static bool HasBoundary(MethodBase call)
    {
        var type = call.DeclaringType;
        if (type == typeof(CreatureCmd))
            return call.Name is nameof(CreatureCmd.TriggerAnim) or nameof(CreatureCmd.Heal) ||
                call.Name == nameof(CreatureCmd.GainBlock) &&
                (NativeCardAdmission.Args(call, typeof(Creature), typeof(BlockVar), typeof(CardPlay), typeof(bool)) ||
                 NativeCardAdmission.Args(call, typeof(Creature), typeof(decimal), typeof(ValueProp), typeof(CardPlay), typeof(bool)));
        if (type == typeof(PowerCmd))
            return call.Name == nameof(PowerCmd.Apply) && call is MethodInfo { IsGenericMethod: true } generic &&
                NativeCardAdmission.Args(call, typeof(PlayerChoiceContext), typeof(Creature), typeof(decimal), typeof(Creature), typeof(CardModel), typeof(bool))
                && IsKnownPower(generic.GetGenericArguments()[0].Name);
        if (type == typeof(CardPileCmd))
            return call.Name == nameof(CardPileCmd.Draw) &&
                (NativeCardAdmission.Args(call, typeof(PlayerChoiceContext), typeof(Player)) ||
                 NativeCardAdmission.Args(call, typeof(PlayerChoiceContext), typeof(decimal), typeof(Player), typeof(bool)));
        if (type == typeof(PlayerCmd))
            return call.Name is nameof(PlayerCmd.GainEnergy) or nameof(PlayerCmd.GainStars);
        if (type == typeof(ForgeCmd))
            return call.Name == nameof(ForgeCmd.Forge);
        if (type == typeof(OrbCmd))
            return call.Name == nameof(OrbCmd.Channel);
        if (type == typeof(OstyCmd))
            return call.Name == nameof(OstyCmd.Summon);
        if (type == typeof(LocalContext))
            return call.Name == nameof(LocalContext.IsMe);
        if (type == typeof(Cmd))
            return call.Name == nameof(Cmd.Wait) && NativeCardAdmission.Args(call, typeof(float), typeof(bool));
        return type == typeof(VfxCmd) && CaptureSafeVisuals.Contains(call);
    }

    private static bool RecordAttack(AttackCommand __instance, ref Task<AttackCommand> __result)
    {
        if (current is null)
            return true;
        if (__instance.ModelSource != current.Card || __instance.Attacker != current.Owner.Creature ||
            __instance.SingleTarget != current.Target)
            throw new InvalidOperationException("Unexpected native attack source or target.");
        // Body Slam's native CalculatedDamageVar multiplies the owner's Block at play time.
        // Capture the formula, since a catalog model has no knowledge of that hand's defenses.
        var repeats = (int)attackCount!.GetValue(__instance)!;
        current.Effects.Add(current.Card is BodySlam
            ? new CardEffect(EffectKind.AttackFromBlock, current.Card.DynamicVars.ExtraDamage.IntValue, repeats)
            : new CardEffect(EffectKind.Attack, AsInt((decimal)attackDamage!.GetValue(__instance)!), repeats));
        current.Presentation = new NativeAttackPresentation(__instance.HitVfx, __instance.HitSfx, __instance.TmpHitSfx,
            attackAnimation.GetValue(__instance) as string, attackerVfx.GetValue(__instance) as string,
            attackerSfx.GetValue(__instance) as string, temporaryAttackerSfx.GetValue(__instance) as string,
            !(bool)centeredVfx.GetValue(__instance)!);
        __result = Task.FromResult(__instance);
        return false;
    }

    private static bool TargetRival(AttackCommand __instance, ref AttackCommand __result)
    {
        if (current is null)
            return true;
        __result = __instance.Targeting(current.Target);
        return false;
    }

    private static bool TargetRandomRival(AttackCommand __instance, bool __1, ref AttackCommand __result)
    {
        if (current is not null && !__1)
            throw new InvalidOperationException("Distinct random targets are not supported.");
        return TargetRival(__instance, ref __result);
    }

    private static bool RecordForge(decimal __0, Player __1, ref Task<IEnumerable<SovereignBlade>> __result)
    {
        if (current is null)
            return true;
        if (__1 != current.Owner)
            throw new InvalidOperationException("Unexpected native Forge target.");
        current.Effects.Add(new CardEffect(EffectKind.Forge, decimal.ToInt32(__0)));
        __result = Task.FromResult(Enumerable.Empty<SovereignBlade>());
        return false;
    }

    private static bool RecordBlock(Creature __0, BlockVar __1, ref Task<decimal> __result)
    {
        if (current is null)
            return true;
        if (__0 != current.Owner.Creature)
            throw new InvalidOperationException("Unexpected native Block target.");
        current.Effects.Add(new CardEffect(EffectKind.Block, __1.IntValue));
        __result = Task.FromResult(__1.BaseValue);
        return false;
    }

    private static bool RecordRawBlock(Creature __0, decimal __1, ref Task<decimal> __result)
    {
        if (current is null)
            return true;
        RequireOwner(__0);
        current.Effects.Add(new CardEffect(EffectKind.Block, AsInt(__1)));
        __result = Task.FromResult(__1);
        return false;
    }

    private static bool RecordHeal(Creature __0, decimal __1, ref Task __result)
    {
        if (current is null)
            return true;
        RequireOwner(__0);
        current.Effects.Add(new CardEffect(EffectKind.Heal, AsInt(__1)));
        __result = Task.CompletedTask;
        return false;
    }

    private static bool AllowSandboxPower(Creature __instance, ref bool __result)
    {
        if (current is null || (__instance != current.Owner.Creature && __instance != current.Target))
            return true;
        __result = true;
        return false;
    }

    private static EffectKind? MapPower(string power, bool local, bool negative) => (power, local, negative) switch
    {
        ("WeakPower", false, false) => EffectKind.Weak,
        ("VulnerablePower", false, false) => EffectKind.Vulnerable,
        ("PoisonPower", false, false) => EffectKind.Poison,
        ("DoomPower", false, false) => EffectKind.Doom,
        ("DoomPower", true, false) => EffectKind.SelfDoom,
        ("StrengthPower", true, false) => EffectKind.Strength,
        ("StrengthPower", false, true) => EffectKind.StrengthDown,
        ("DexterityPower", true, false) => EffectKind.Dexterity,
        ("VigorPower", true, false) => EffectKind.Vigor,
        ("BufferPower", true, false) => EffectKind.Buffer,
        ("IntangiblePower", true, false) => EffectKind.Intangible,
        ("ThornsPower", true, false) => EffectKind.Thorns,
        ("FocusPower", true, false) => EffectKind.Focus,
        ("AimPower", true, false) => EffectKind.Aim,
        ("EnergyNextTurnPower", true, false) => EffectKind.NextTurnEnergy,
        ("BarricadePower", true, false) => EffectKind.PersistentBlock,
        _ => null
    };

    private static bool IsKnownPower(string power) =>
        MapPower(power, true, false) is not null || MapPower(power, false, false) is not null ||
        MapPower(power, false, true) is not null;

    private static bool RecordPower(PowerModel __1, Creature __2, decimal __3, Creature? __4, CardModel? __5,
        ref Task __result)
    {
        if (current is null)
            return true;
        if ((__2 != current.Owner.Creature && __2 != current.Target) ||
            (__4 is not null && __4 != current.Owner.Creature) || (__5 is not null && __5 != current.Card))
            throw new InvalidOperationException("Unexpected native power source or target.");
        var power = MapPower(__1.GetType().Name, __2 == current.Owner.Creature, __3 < 0)
            ?? throw new InvalidOperationException("Unsupported native power direction.");
        current.Effects.Add(new CardEffect(power, AsInt(Math.Abs(__3))));
        __result = Task.CompletedTask;
        return false;
    }

    private static bool RecordEnergy(decimal __0, Player __1, ref Task __result) =>
        RecordResource(EffectKind.Energy, __0, __1, ref __result);

    private static bool RecordStars(decimal __0, Player __1, ref Task __result) =>
        RecordResource(EffectKind.Stars, __0, __1, ref __result);

    private static bool RecordResource(EffectKind kind, decimal amount, Player player, ref Task result)
    {
        if (current is null)
            return true;
        RequireOwner(player.Creature);
        current.Effects.Add(new CardEffect(kind, AsInt(amount)));
        result = Task.CompletedTask;
        return false;
    }

    private static bool RecordDrawOne(Player __1, ref Task<CardModel?> __result)
    {
        if (current is null)
            return true;
        RequireOwner(__1.Creature);
        current.Effects.Add(new CardEffect(EffectKind.Draw, 1));
        __result = Task.FromResult<CardModel?>(null);
        return false;
    }

    private static bool RecordDraw(decimal __1, Player __2, ref Task<IEnumerable<CardModel>> __result)
    {
        if (current is null)
            return true;
        RequireOwner(__2.Creature);
        current.Effects.Add(new CardEffect(EffectKind.Draw, AsInt(__1)));
        __result = Task.FromResult(Enumerable.Empty<CardModel>());
        return false;
    }

    private static bool RecordOrb(OrbModel __1, Player __2, ref Task __result)
    {
        if (current is null)
            return true;
        RequireOwner(__2.Creature);
        var orbId = __1.Id.Entry;
        var kind = (orbId.EndsWith("_ORB", StringComparison.Ordinal) ? orbId[..^4] : orbId) switch
        {
            "LIGHTNING" => EffectKind.ChannelLightning,
            "FROST" => EffectKind.ChannelFrost,
            "DARK" => EffectKind.ChannelDark,
            "GLASS" => EffectKind.ChannelGlass,
            "PLASMA" => EffectKind.ChannelPlasma,
            _ => throw new InvalidOperationException("Unsupported native orb.")
        };
        current.Effects.Add(new CardEffect(kind, 1));
        __result = Task.CompletedTask;
        return false;
    }

    private static bool RecordSummon(Player __1, decimal __2, ref Task<SummonResult> __result)
    {
        if (current is null)
            return true;
        RequireOwner(__1.Creature);
        current.Effects.Add(new CardEffect(EffectKind.Shield, AsInt(__2)));
        __result = Task.FromResult<SummonResult>(null!);
        return false;
    }

    private static int AsInt(decimal amount) => amount == decimal.Truncate(amount) && amount >= 0
        ? decimal.ToInt32(amount)
        : throw new InvalidOperationException("Unsupported native command amount.");

    private static void RequireOwner(Creature target)
    {
        if (current!.Owner.Creature != target)
            throw new InvalidOperationException("Unexpected native command target.");
    }

    private static bool SkipVisual() => current is null;

    // In these pinned scripts the room, scene factories and fast-mode preference
    // are used exclusively to display the card and set its animation delay.
    // All other calls in each script still pass the ordinary admission check.
    internal static bool IsCardVisualCall(CardModel model, MethodBase call)
    {
        if (model is not (Neutralize or Slice or Suppress or FlashOfSteel or DeadlyPoison)) return false;
        var type = call.DeclaringType;
        var name = call.Name;
        return type == typeof(NCombatRoom) && name is "get_Instance" or "get_CombatVfxContainer"
            || type == typeof(GodotTreeExtensions) && name == nameof(GodotTreeExtensions.AddChildSafely)
            || type == typeof(SaveManager) && name is "get_Instance" or "get_PrefsSave"
            || type == typeof(PrefsSave) && name == "get_FastMode"
            || type == typeof(CharacterModel) && name == "get_AttackAnimDelay"
            || name == "Create" && (type == typeof(NThinSliceVfx) && NativeCardAdmission.Args(call, typeof(Creature), typeof(VfxColor))
                || type == typeof(NPoisonImpactVfx) && NativeCardAdmission.Args(call, typeof(Creature)));
    }

    private static bool ProvideVisualRoom(ref NCombatRoom __result)
    {
        if (current is null) return true;
        // Enter the script's normal in-room branch even when indexing at the main menu.
        // Its VFX container and the intercepted factory results are null. The native
        // AddChildSafely explicitly accepts these, so nothing enters the scene tree.
        __result = current.VisualRoom ??= new NCombatRoom();
        return false;
    }

    private static bool RecordSlice(Creature __0, VfxColor __1) =>
        RecordVisual(__0, target => NThinSliceVfx.Create(target, __1));

    private static bool RecordPoison(Creature __0) =>
        RecordVisual(__0, NPoisonImpactVfx.Create);

    private static bool RecordVisual(Creature target, Func<Creature, Node?> create)
    {
        if (current is null) return true;
        if (current.Target != target || current.Visual is not null)
            throw new InvalidOperationException("Unexpected native card visual sequence.");
        current.Visual = create;
        return false;
    }

    private static bool RecordAnimation(Creature __0, string __1, ref Task __result)
    {
        if (current is null) return true;
        RequireOwner(__0);
        current.Presentation ??= new NativeAttackPresentation(Animation: __1);
        __result = Task.CompletedTask;
        return false;
    }

    private static bool SkipAnimation(ref Task __result)
    {
        if (current is null)
            return true;
        __result = Task.CompletedTask;
        return false;
    }

    private static bool ProvideDrawPile(PileType __0, Player __1, ref CardPile __result)
    {
        if (current is null)
            return true;
        if (current.Card is not Charge || __0 != PileType.Draw || __1 != current.Owner)
            throw new InvalidOperationException("Unexpected native pile request.");
        __result = new CardPile(PileType.Draw);
        return false;
    }

    private static bool RecordChoice(CardPile __1, Player __2, CardSelectorPrefs __3,
        ref Task<IEnumerable<CardModel>> __result)
    {
        if (current is null)
            return true;
        if (current.Card is not Charge || __1.Type != PileType.Draw || __2 != current.Owner ||
            __3.MinSelect != __3.MaxSelect)
            throw new InvalidOperationException("Unexpected native choice.");
        current.Effects.Add(new CardEffect(EffectKind.TransformDrawPile, __3.MaxSelect));
        // The actual choice is made through the duel UI. The checked Charge implementation
        // transforms each selected instance into its native Minion Dive Bomb token.
        __result = Task.FromResult(Enumerable.Empty<CardModel>());
        return false;
    }

    private sealed record Capture(CardModel Card, Player Owner, Creature Target)
    {
        public List<CardEffect> Effects { get; } = new();
        public NativeAttackPresentation? Presentation { get; set; }
        public Func<Creature, Node?>? Visual { get; set; }
        public NCombatRoom? VisualRoom { get; set; }
    }
}

internal sealed record NativeAttackPresentation(string? HitVfx = null, string? HitSfx = null,
    string? TemporaryHitSfx = null, string? Animation = null, string? AttackerVfx = null,
    string? AttackerSfx = null, string? TemporaryAttackerSfx = null, bool AtBase = false,
    Func<Creature, Node?>? Visual = null);
