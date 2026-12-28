using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Orbs;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>Runs native scripts and their awaited hooks against the acting player's retained combat.</summary>
internal static partial class NativeDuelExecution
{
    // HostedOnly: only the owner's hosted powers listen to hooks (NativePowerHost).
    private sealed record Scope(Duel Match, DuelCombatRoom Room, Func<NativeOffense, CombatEvent> Queue,
        Action<EffectKind, int> Own, bool HostedOnly);
    private static readonly AsyncLocal<Scope?> active = new();
    private static readonly AsyncLocal<PlayerChoiceContext?> damageContext = new();
    [ThreadStatic] private static bool readingDamage;
    [ThreadStatic] private static bool filteringModifiers;
    // A damage hook for a planned hit on the rival: its result is only a
    // forecast, so hosted powers react to the real clash instead (AfterClash).
    [ThreadStatic] private static bool forecastDamage;
    // NativePowerHost is delivering real damage (clash results, own HP loss).
    [ThreadStatic] internal static bool DeliveringDamage;
    // A native script ended its owner's turn (Void Form); the duel ends it after the play.
    private static bool endTurnRequested;

    internal static bool TakeEndTurnRequest()
    {
        var requested = endTurnRequested;
        endTurnRequested = false;
        return requested;
    }

    internal static async Task Run(Duel match, DuelCombatRoom room, Func<NativeOffense, CombatEvent> queue,
        Action<EffectKind, int> own, Func<Task> play, bool hostedOnly = false)
    {
        var previous = active.Value;
        active.Value = new(match, room, queue, own, hostedOnly);
        try { await play(); }
        finally { active.Value = previous; }
    }

    internal static void Install(Harmony harmony)
    {
        void Patch(Type type, string method, string prefix, string? finalizer = null, Type[]? args = null) =>
            harmony.Patch(AccessTools.DeclaredMethod(type, method, args),
                prefix: new HarmonyMethod(typeof(NativeDuelExecution), prefix),
                finalizer: finalizer is null ? null : new HarmonyMethod(typeof(NativeDuelExecution), finalizer));
        Patch(typeof(CreatureCmd), nameof(CreatureCmd.GetDamageResultsPreview), nameof(BeginPreview), nameof(EndPreview));
        Patch(typeof(CreatureCmd), "GetDamageResults", nameof(PlanHit));
        Patch(typeof(CreatureCmd), "ApplyDamageResults", nameof(PreserveRival));
        Patch(typeof(CreatureCmd), nameof(CreatureCmd.Damage), nameof(BeginDamage), nameof(EndDamage),
            [typeof(PlayerChoiceContext), typeof(IEnumerable<DamageTargetData>), typeof(decimal), typeof(ValueProp),
                typeof(Creature), typeof(CardModel), typeof(CardPlay), typeof(ModifyDamageHookType)]);
        Patch(typeof(Hook), nameof(Hook.ModifyDamage), nameof(BeginModifiers), nameof(EndModifiers));
        Patch(typeof(Hook), nameof(Hook.AfterDamageGiven), nameof(BeginDamageHook), nameof(EndDamageHook));
        Patch(typeof(Hook), nameof(Hook.AfterDamageReceived), nameof(BeginDamageHook), nameof(EndDamageHook));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(RunState), nameof(RunState.IterateHookListeners)),
            postfix: new HarmonyMethod(typeof(NativeDuelExecution), nameof(SelectModifiers)));
        Patch(typeof(PowerModel), nameof(PowerModel.ApplyInternal), nameof(ApplyPower), nameof(EndApplyPower));
        Patch(typeof(PowerModel), nameof(PowerModel.SetAmount), nameof(ChangePower));
        foreach (var temporary in new[] { typeof(TemporaryStrengthPower), typeof(TemporaryDexterityPower),
                     typeof(TemporaryFocusPower), typeof(TemporaryThornsPower) })
            Patch(temporary, nameof(PowerModel.BeforeApplied), nameof(SkipTemporaryStat));
        Patch(typeof(CreatureCmd), "KillWithoutCheckingWinCondition", nameof(PlanKill));
        Patch(typeof(PlayerCmd), nameof(PlayerCmd.EndTurn), nameof(RequestEndTurn));
    }

    private static void BeginDamage(PlayerChoiceContext __0, out PlayerChoiceContext? __state)
    {
        __state = damageContext.Value;
        if (active.Value is not null) damageContext.Value = __0;
    }

    private static void EndDamage(PlayerChoiceContext? __state) => damageContext.Value = __state;

    private static void BeginPreview(out bool __state)
    {
        __state = readingDamage;
        readingDamage = true;
    }

    private static void EndPreview(bool __state) => readingDamage = __state;

    private static bool IsTarget(ICombatState? state, Creature? target) =>
        active.Value is { } scope && scope.Room.State == state && scope.Room.RivalPlayer.Creature == target;

    private static void BeginModifiers(ICombatState? __1, Creature? __2, CardPreviewMode __9, out bool __state)
    {
        __state = filteringModifiers;
        filteringModifiers = !readingDamage && __9 == CardPreviewMode.None && IsTarget(__1, __2);
    }

    private static void EndModifiers(bool __state) => filteringModifiers = __state;

    // Both hooks name the damaged creature "target"; listeners are selected
    // synchronously when the hook starts (SelectModifiers reads the flag then).
    private static void BeginDamageHook(Creature? target, out bool __state)
    {
        __state = forecastDamage;
        forecastDamage = !DeliveringDamage && active.Value is { } scope && target is not null &&
            (target == scope.Room.RivalPlayer.Creature || target.PetOwner == scope.Room.RivalPlayer);
    }

    private static void EndDamageHook(bool __state) => forecastDamage = __state;

    private static void SelectModifiers(RunState __instance, ref IEnumerable<AbstractModel> __result)
    {
        // The opponent's public hosted powers are display copies on the rival
        // creature (DuelCreatureDisplay). They never listen to this room's hooks.
        if ((active.Value?.Room ?? DuelCombatRoom.Current) is { } current && current.Run == __instance)
        {
            var rival = current.RivalPlayer.Creature;
            __result = __result.Where(model => model is not PowerModel power || power.Owner != rival ||
                power is ImpaledPower || NativeCardAdmission.IsModeledPower(power));
            // Relics the duel cannot run, and starter relics its setup already models, hear nothing.
            var owner = current.LocalPlayer;
            __result = __result.Where(model => model is not RelicModel relic || relic.Owner != owner ||
                NativeRelicAdmission.Listens(relic));
        }
        if (active.Value is not { } scope || scope.Room.Run != __instance)
            return;
        // Hosted powers never react to a forecast hit on the rival. Only the
        // damage hook's own listeners: hooks it causes (an arrow dislodged by the
        // hit) reach them again.
        if (forecastDamage)
        {
            forecastDamage = false;
            __result = __result.Where(model => model is not PowerModel power || !NativePowerHost.IsHosted(power, scope.Room))
                .ToArray();
        }
        // Powers the duel resolves itself (The Gambit) never run their native hooks.
        var local = scope.Room.LocalPlayer.Creature;
        __result = __result.Where(model => model is not PowerModel power || power.Owner != local ||
            !NativeCardAdmission.IsDuelResolved(power));
        // Powered hooks driven outside the native turn loop reach only hosted
        // powers: duel-modeled mirrors, relics and the rival must not react.
        if (scope.HostedOnly)
            __result = __result.Where(model => NativePowerHost.IsListener(model, scope.Room)).ToArray();
        else
        {
            // Vigor is shown on the owner but resolved by the duel (NativePlay.Queue).
            __result = __result.Where(model => model is not VigorPower);
            if (filteringModifiers)
                __result = __result.Where(model => model is not (WeakPower or VulnerablePower or IntangiblePower or ColossusPower or
                    HangPower));
        }
    }

    private static bool PlanHit(ICombatState? __1, Creature __2, decimal __3, ValueProp __4, Creature? __5,
        ref DamageResults __result)
    {
        if (readingDamage || !IsTarget(__1, __2)) return true;
        var scope = active.Value!;
        var source = Source(__4);
        // Osty's hits (Sic 'Em, Reaper Form) are tagged for the clash.
        var fromPet = __5 is not null && __5.PetOwner == scope.Room.LocalPlayer;
        var hit = scope.Queue(new(source == DamageSource.Physical ? EffectKind.Attack : EffectKind.NonAttackDamage,
            Math.Max(0, decimal.ToInt32(__3)), source, Pet: fromPet, Arrow: __4.HasFlag(ValueProp.FromArrow)));
        var projected = new DamageResult(__2, __4)
        {
            OriginalTarget = __2, IntendedHpLoss = hit.Amount - hit.Blocked,
            BlockedDamage = hit.Blocked, UnblockedDamage = hit.HealthLost,
            WasFullyBlocked = hit.Blocked > 0 && hit.HealthLost == 0 && hit.Shielded == 0,
            WasBlockBroken = hit.Blocked > 0 && hit.Blocked == __2.Block,
            // Only a forecast: kill riders resolve at the clash (Offense.Reward).
            WasTargetKilled = false
        };
        __result = new DamageResults { original = projected,
            beforeWuppyHpLossModifiers = [], beforeOstyHpLossModifiers = [],
            afterOstyHpLossModifiers = [], afterOstyHpLossModifiers2 = [] };
        if (hit.Shielded > 0 && scope.Room.OstyActor(false) is { } pet)
            __result.unblockedRedirect = new DamageResult(pet.Entity, __4)
                { OriginalTarget = __2, IntendedHpLoss = hit.Shielded, UnblockedDamage = hit.Shielded };
        return false;
    }

    private static DamageSource Source(ValueProp props)
    {
        if (props.IsPoweredAttack()) return DamageSource.Physical;
        foreach (var model in damageContext.Value?.ModelStack ?? [])
        {
            switch (model)
            {
                case LightningOrb: return DamageSource.Lightning;
                case DarkOrb: return DamageSource.Dark;
                case GlassOrb: return DamageSource.Glass;
                case PoisonPower: return DamageSource.Poison;
                case DoomPower: return DamageSource.Doom;
                case ThornsPower: return DamageSource.Thorns;
            }
        }
        return DamageSource.Other;
    }

    private static bool PreserveRival(ICombatState? __1, DamageResults __2, ref Task __result)
    {
        if (!IsTarget(__1, __2.original?.OriginalTarget)) return true;
        __result = Task.CompletedTask;
        return false;
    }

    private static bool RequestEndTurn()
    {
        if (active.Value is null) return true;
        endTurnRequested = true;
        return false;
    }

    private static bool PlanKill(Creature __0, ref Task __result)
    {
        if (!IsTarget(__0.CombatState, __0)) return true;
        var scope = active.Value!;
        // A native lethal preview can also enter Kill after its normal damage
        // result. Only explicit kill commands need another queued effect.
        if (damageContext.Value is null)
            scope.Queue(new(EffectKind.NonAttackDamage, __0.CurrentHp, DamageSource.Other));
        __result = Task.CompletedTask;
        return false;
    }
}
