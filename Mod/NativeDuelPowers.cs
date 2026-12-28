using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using StsPvp.Combat;

namespace StsPvp;

internal static partial class NativeDuelExecution
{
    private sealed class PowerPayloads
    {
        internal int NextId;
        internal readonly Dictionary<int, PowerModel> Pending = [];
    }

    private static readonly ConditionalWeakTable<Duel, PowerPayloads> payloads = new();
    internal static readonly Action<PowerModel, Creature?> SetPowerOwner =
        AccessTools.MethodDelegate<Action<PowerModel, Creature?>>(AccessTools.PropertySetter(typeof(PowerModel), nameof(PowerModel.Owner)));
    [ThreadStatic] private static bool addingPower;
    // Rival powers recorded as deferred payloads although the duel models them
    // (see RecordPower). The card sweep fails a card that adds any.
    internal static readonly List<string> LostRivalPowers = [];

    private static bool ApplyPower(PowerModel __instance, Creature __0, decimal __1, out bool __state)
    {
        __state = addingPower;
        // A power the card gives its own player becomes duel state; the native
        // power is skipped because its turn hooks never run in a duel.
        if (active.Value is { } scope && __0 == scope.Room.LocalPlayer.Creature)
        {
            if (OwnEffect(__instance) is { } own)
            {
                scope.Own(own, Sign(__instance) * decimal.ToInt32(__1));
                return false;
            }
            // The duel enforces these for effect-path cards; the native power
            // stays hosted for native plays and removes itself at turn end.
            if (DualEffect(__instance) is { } dual)
                scope.Own(dual, decimal.ToInt32(__1));
        }
        if (!IsTarget(__0.CombatState, __0)) return true;
        addingPower = true;
        RecordPower(__instance, decimal.ToInt32(__1));
        // The duel's TemporaryStrengthDown, Sic 'Em mark, turn marks and its
        // Debilitate/Hang/Shrink carry the whole effect, so the native power is not
        // applied to the rival during planning.
        return __instance is not (TemporaryStrengthPower or SicEmPower or DislikeYouPower or ConquerorPower or
            OblivionPower or StranglePower or DebilitatePower or HangPower or ShrinkPower);
    }

    // Temporary stat powers apply their plain stat power from BeforeApplied,
    // which PowerCmd.Apply runs before ApplyInternal. During planning that stat
    // would be recorded a second time: as permanent own Strength/Dexterity/
    // Focus/Thorns in the native snapshot, or as a second rival payload. The
    // duel already carries the effect (OwnEffect or the recorded payload, whose
    // landing runs the native hook outside planning), so skip it here.
    private static bool SkipTemporaryStat(ref Task __result)
    {
        if (active.Value is null) return true;
        __result = Task.CompletedTask;
        return false;
    }

    // Shrink is the duel's (ApplyPower keeps it off the rival): nobody to scale down.
    private static bool SkipUnapplied(PowerModel __instance, ref Task __result)
    {
        if (active.Value is null || __instance.Owner is not null) return true;
        __result = Task.CompletedTask;
        return false;
    }

    // Native powers the duel models as its own temporary stats and next-turn
    // resources. Keep in sync with NativeCardAdmission and tools/CardCensus.
    internal static EffectKind? OwnEffect(PowerModel power) => power switch
    {
        TemporaryStrengthPower => EffectKind.TemporaryStrength,
        TemporaryDexterityPower => EffectKind.TemporaryDexterity,
        TemporaryFocusPower => EffectKind.TemporaryFocus,
        TemporaryThornsPower => EffectKind.TemporaryThorns,
        EnergyNextTurnPower => EffectKind.NextTurnEnergy,
        DrawCardsNextTurnPower => EffectKind.NextTurnDraw,
        StarNextTurnPower => EffectKind.NextTurnStars,
        BlockNextTurnPower => EffectKind.NextTurnBlock,
        SummonNextTurnPower => EffectKind.NextTurnSummon,
        VigorPower => EffectKind.Vigor,
        _ => null
    };

    // Native powers that stay hosted on the owner and are also mirrored as a
    // duel flag, because effect-path cards never consult native modifiers.
    // Keep in sync with NativeCardAdmission and tools/CardCensus.
    internal static EffectKind? DualEffect(PowerModel power) => power switch
    {
        RetainHandPower => EffectKind.RetainHand,
        BarricadePower => EffectKind.PersistentBlock,
        NoDrawPower => EffectKind.NoDraw,
        NoBlockPower => EffectKind.NoBlock,
        WellLaidPlansPower => EffectKind.RetainHandAlways,
        _ => null
    };

    internal static readonly Type[] DualPowerTypes =
        [typeof(RetainHandPower), typeof(BarricadePower), typeof(NoDrawPower), typeof(NoBlockPower),
            typeof(WellLaidPlansPower)];

    // Power types (and their subclasses) that OwnEffect handles. Admission
    // treats these as modeled.
    internal static readonly Type[] OwnPowerTypes =
    [
        typeof(TemporaryStrengthPower), typeof(TemporaryDexterityPower), typeof(TemporaryFocusPower),
        typeof(TemporaryThornsPower), typeof(EnergyNextTurnPower), typeof(DrawCardsNextTurnPower),
        typeof(StarNextTurnPower), typeof(BlockNextTurnPower), typeof(SummonNextTurnPower), typeof(VigorPower)
    ];

    // Temporary stat powers carry their direction in a protected IsPositive.
    private static int Sign(PowerModel power) =>
        AccessTools.Property(power.GetType(), "IsPositive")?.GetValue(power) is false ? -1 : 1;

    private static void EndApplyPower(bool __state) => addingPower = __state;

    private static bool ChangePower(PowerModel __instance, int __0)
    {
        if (addingPower || active.Value is not { } scope)
            return true;
        // Stacking onto the owner's displayed copy of a duel-resolved power
        // (Vigor) changes the duel instead; the display follows the duel view.
        if (__instance.Owner == scope.Room.LocalPlayer.Creature && OwnEffect(__instance) is { } own)
        {
            scope.Own(own, __0 - __instance.Amount);
            return false;
        }
        if (scope.Room.RivalPlayer.Creature.Powers.Contains(__instance))
            RecordPower(__instance, __0 - __instance.Amount);
        return true;
    }

    private static void RecordPower(PowerModel power, int amount)
    {
        if (amount == 0) return;
        var scope = active.Value!;
        // Marks a card puts on the rival for the rest of its owner's turn: the
        // owner's later plays read them (DuelEffects.QueueDamage, AfterCardPlayedMarks).
        var mark = power switch
        {
            DislikeYouPower => EffectKind.DislikeYou,
            ConquerorPower => EffectKind.Conqueror,
            OblivionPower => EffectKind.Oblivion,
            StranglePower => EffectKind.Strangle,
            _ => (EffectKind?)null
        };
        if (mark is { } turnMark)
        {
            if (amount > 0)
                scope.Own(turnMark, amount);
            return;
        }
        var kind = power switch
        {
            WeakPower when amount > 0 => EffectKind.Weak,
            VulnerablePower when amount > 0 => EffectKind.Vulnerable,
            PoisonPower when amount > 0 => EffectKind.Poison,
            DoomPower when amount > 0 => EffectKind.Doom,
            StrengthPower when amount < 0 => EffectKind.StrengthDown,
            StrengthPower => EffectKind.OpponentStrength,
            TemporaryStrengthPower when Sign(power) < 0 => EffectKind.TemporaryStrengthDown,
            SicEmPower when amount > 0 => EffectKind.SicEm,
            DebilitatePower when amount > 0 => EffectKind.Debilitate,
            HangPower when amount > 0 => EffectKind.Hang,
            ShrinkPower when amount > 0 => EffectKind.Shrink,
            _ => EffectKind.NativePower
        };
        if (kind != EffectKind.NativePower)
        {
            scope.Queue(new(kind, Math.Abs(amount)));
            return;
        }
        // A deferred payload lands only on the native creature. For a power the
        // duel tracks itself, the duel state (and the display mirrored from it)
        // never receives the change, so the effect would be lost. Any other
        // power would become hosted on the defender, which is not verified yet.
        // Fool arrows travel as an Impaled payload by design: the snapshot
        // reads the lodged arrow back (NativePlanningSnapshot.ImpaledHitsRemaining).
        if (power is not ImpaledPower)
            LostRivalPowers.Add($"{power.Id.Entry} {amount:+0;-0}" +
                (NativeCardAdmission.IsModeledPower(power) ? " (modeled: lost)" : " (unmodeled payload)"));
        var bank = payloads.GetOrCreateValue(scope.Match);
        var id = ++bank.NextId;
        bank.Pending.Add(id, power);
        scope.Queue(new(kind, amount, PowerId: power.Id.Entry, PayloadId: id));
    }

    internal static async Task ApplyLanded(Duel match, CombatEvent item, Player player, Player opposingMirror)
    {
        if (item.PayloadId == 0 || !payloads.TryGetValue(match, out var bank) ||
            !bank.Pending.TryGetValue(item.PayloadId, out var template)) return;
        // Native scripts can initialize an instanced power after awaiting Apply.
        // Clone its state at landing and rebind it to this defender's retained room.
        var power = (PowerModel)template.MutableClone();
        SetPowerOwner(power, null);
        power.Applier = opposingMirror.Creature;
        await PowerCmd.Apply(new BlockingPlayerChoiceContext(), power, player.Creature, item.Amount,
            opposingMirror.Creature, null, false);
        bank.Pending.Remove(item.PayloadId);
    }
}
