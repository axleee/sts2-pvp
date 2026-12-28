using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>
/// Proves that a native play script can run synchronously against disposable
/// models and issue only commands the duel bridge can record in full.
/// </summary>
internal static class NativeCardAdmission
{
    private static readonly IReadOnlyDictionary<short, OpCode> opcodes =
        typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(OpCode))
            .Select(field => (OpCode)field.GetValue(null)!).ToDictionary(code => code.Value);

    internal static bool Allows(CardModel model, MethodInfo play)
    {
        // Charge was verified end-to-end. Pile choice and transformation still
        // require a native selector context before they can be admitted together.
        if (model is Charge)
            return true;
        if (model.EnergyCost.CostsX || model.HasStarCostX)
            return false;

        var hooks = model.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public |
            BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        if (hooks.Any(method => method.IsVirtual && method.Name is not ("OnPlay" or "OnUpgrade") &&
            !method.Name.StartsWith("get_", StringComparison.Ordinal)))
            return false;

        var stateMachine = play.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType;
        var body = stateMachine?.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic) ?? play;
        var il = body.GetMethodBody()?.GetILAsByteArray();
        if (il is null)
            return false;

        for (var offset = 0; offset < il.Length;)
        {
            short key = il[offset++];
            if (key == 0xfe)
                key = unchecked((short)(0xfe00 | il[offset++]));
            var code = opcodes[key];
            switch (code.OperandType)
            {
                case OperandType.InlineMethod:
                    var called = body.Module.ResolveMethod(BitConverter.ToInt32(il, offset));
                    if (called is null || !AllowsCall(called, model))
                        return false;
                    break;
                case OperandType.InlineField:
                    var field = body.Module.ResolveField(BitConverter.ToInt32(il, offset));
                    if (stateMachine is null || field?.DeclaringType != stateMachine)
                        return false;
                    break;
                case OperandType.InlineSig:
                case OperandType.InlineTok:
                    return false;
            }
            offset += code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, offset),
                _ => 4
            };
        }
        return true;
    }

    private static bool AllowsCall(MethodBase call, CardModel model)
    {
        var type = call.DeclaringType;
        var name = call.Name;
        if (type is null)
            return false;
        if (NativeCardCapture.IsCardVisualCall(model, call))
            return true;
        if (type.Assembly != typeof(CardModel).Assembly)
        {
            // Async state-machine plumbing and the scalar conversions used
            // to form native command arguments.
            return type.Namespace is "System.Runtime.CompilerServices" or "System.Threading.Tasks"
                || type == typeof(decimal)
                || type == typeof(ArgumentNullException) && name == "ThrowIfNull";
        }
        if (type == typeof(CardModel))
            return name is "get_Owner" or "get_DynamicVars" or "get_CombatState";
        if (type == typeof(CardPlay))
            return name is "get_Target" or "get_Card" or "get_Player";
        if (type == typeof(Player))
            return name is "get_Creature" or "get_Character";
        if (type == typeof(Creature))
            return name is "get_CombatState" or "get_Player";
        if (type == typeof(CharacterModel))
            return name is "get_CastAnimDelay" or "get_PowerUpAnimDelay" or "get_AttackAnimDelay";
        if (type == typeof(DynamicVarSet))
            return name.StartsWith("get_", StringComparison.Ordinal);
        if (typeof(DynamicVar).IsAssignableFrom(type))
            return name is "get_BaseValue" or "get_IntValue";
        if (type == typeof(DamageCmd))
            return name == nameof(DamageCmd.Attack) && (Args(call, typeof(decimal)) ||
                model is BodySlam && Args(call, typeof(CalculatedDamageVar)));
        if (type == typeof(AttackCommand))
            return name is "FromCard" or "Targeting" or "TargetingAllOpponents" or "TargetingRandomOpponents"
                or "WithHitFx" or "WithWaitBeforeHit" or "WithHitCount" or "WithAttackerAnim" or "Execute"
                or "OnlyPlayAnimOnce" or "WithNoAttackerAnim" or "WithHitVfxSpawnedAtBase"
                || name == "WithAttackerFx" && Args(call, typeof(string), typeof(string), typeof(string));
        return NativeCardCapture.HasBoundary(call);
    }

    internal static bool Args(MethodBase call, params Type[] types) =>
        call.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(types);

    // Powers the native planning snapshot carries back into the duel
    // (NativePlanningSnapshot.Read). Keep in sync with tools/CardCensus.
    private static readonly HashSet<string> modeledPowers = new(StringComparer.Ordinal)
    {
        "StrengthPower", "DexterityPower", "WeakPower", "VulnerablePower", "PoisonPower", "DoomPower",
        "BufferPower", "IntangiblePower", "ThornsPower", "FocusPower", "AimPower", "MasterPlannerPower", "VigorPower",
        // Rival debuffs the duel resolves at the clash; shown as mirrors (DuelCreatureDisplay).
        "DebilitatePower", "HangPower", "ShrinkPower"
    };

    internal static bool IsModeledPower(PowerModel power) => modeledPowers.Contains(power.GetType().Name);

    /// <summary>
    /// What the duel still lacks before this card's native play script resolves
    /// completely. Empty means the card is admissible through the native play
    /// path. Mirrors the census in tools/CardCensus; keep the two in sync.
    /// </summary>
    internal static IReadOnlyList<string> NativePlayGaps(CardModel model)
    {
        var type = model.GetType();
        var gaps = new List<string>();
        var hooks = type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.DeclaredOnly)
            .Where(method => method.IsVirtual && method.GetBaseDefinition().DeclaringType != type &&
                !method.Name.StartsWith("get_", StringComparison.Ordinal) && method.Name is not ("OnPlay" or "OnUpgrade"))
            .Select(method => method.Name).Distinct()
            .Where(hook => !CardHookHandled(type.Name, hook))
            .OrderBy(name => name, StringComparer.Ordinal).ToArray();
        if (hooks.Length > 0)
            gaps.Add("card hooks: " + string.Join(", ", hooks));

        // A power card is fine once its power is: hosted powers keep acting
        // through NativePowerHost after the card leaves combat.
        var members = PlayMethods(type).SelectMany(Members).ToArray();
        var powers = members.SelectMany(ReferencedTypes)
            .Where(candidate => typeof(PowerModel).IsAssignableFrom(candidate) && !candidate.IsAbstract)
            .Distinct().Where(candidate => PowerGap(candidate) is not null)
            .Select(candidate => candidate.Name).Distinct().OrderBy(name => name, StringComparer.Ordinal).ToArray();
        if (powers.Length > 0)
            gaps.Add("unmodeled powers: " + string.Join(", ", powers));
        // X cost needs no gap: CommitNative spends resources through the native
        // SpendResources, which passes X to the play script (verified by the sweep).
        var allowed = unsafeAllowances.GetValueOrDefault(type.Name) ?? [];
        var unsafeRefs = members.Select(UnsafeReference).OfType<string>().Where(reason => !allowed.Contains(reason))
            // Co-op cards that target another player have no legal target in a duel.
            .Concat(model.TargetType == TargetType.AnyAlly ? ["ally target"] : [])
            .Distinct().OrderBy(name => name, StringComparer.Ordinal).ToArray();
        if (unsafeRefs.Length > 0)
            gaps.Add("unsafe: " + string.Join(", ", unsafeRefs));
        return gaps;
    }

    // Unsafe command reasons a specific card is cleared for, and why. Keep in
    // sync with tools/CardCensus (rulings of 2026-11-27).
    private static readonly Dictionary<string, string[]> unsafeAllowances = new(StringComparer.Ordinal)
    {
        // Kill riders: planning never reports a kill (PlanHit); the reward rides
        // on the card's hits and resolves at the clash if that hit kills.
        ["Feed"] = ["kill rider"], ["Sunder"] = ["kill rider"], ["KnockoutBlow"] = ["kill rider"],
        ["HandOfGreed"] = ["kill rider", "outside the duel"],
        // The extra hits need another living enemy; a duel has only the rival.
        ["Timber"] = ["kill rider"], ["EchoingSlash"] = ["kill rider"],
        // They kill only the owner's own Osty (natively, in planning).
        ["BoneShards"] = ["direct HP or kill"], ["Sacrifice"] = ["direct HP or kill"],
        // Copies the target's debuffs to the other enemies: none in a duel.
        ["Misery"] = ["runtime power"],
        // The potion is kept in duel state for later (not usable in the duel).
        ["Alchemize"] = ["outside the duel"],
        // Enchants Shivs it generates this combat; enchanted cards play natively.
        ["BladeOfInk"] = ["outside the duel"],
        // Its card reward rides on its hit and is kept if that hit kills (KillReward.CardReward).
        ["TheHunt"] = ["kill rider"],
        // Raises the Sandpit of The Insatiable: no such enemy in a duel, only its cost rises.
        ["FranticEscape"] = ["runtime power"]
    };

    // Card hooks that need no duel timing: the card's own scaling state kept
    // on its native model (AfterDowngraded), presentation only, or where a
    // native play sends the card. Keep in sync with tools/CardCensus.
    // NativePowerHost.CardHooks are driven for pile cards at the duel's moments.
    private static readonly HashSet<string> nativeCardHooks = new(
        new[] { "AfterDowngraded", "OnEnqueuePlayVfx", "AddExtraArgsToDescription", "GetResultLocationForCardPlay" }
            .Concat(NativePowerHost.CardHooks), StringComparer.Ordinal);

    private static readonly Dictionary<Type, bool> admitted = [];

    /// <summary>The card's native play is admitted (no gaps); cached per card type.</summary>
    internal static bool IsAdmitted(CardModel card)
    {
        var type = card.GetType();
        if (!admitted.TryGetValue(type, out var known))
            admitted[type] = known = DuelCardExclusions.Reason(card.Id.Entry) is null && NativePlayGaps(card).Count == 0;
        return known;
    }

    // Card hooks cleared per card: modifiers that only change the card itself
    // (read live by its native play), and Enthralled's play restriction
    // (DuelCombatInput.CheckDuelCard enforces ShouldPlay for effect-path cards).
    private static readonly Dictionary<string, string[]> cardHookAllowances = new(StringComparer.Ordinal)
    {
        ["ChoLimbs"] = ["TryModifyEnergyCostInCombat"], ["Coda"] = ["TryModifyEnergyCostInCombat"],
        ["WahHammer"] = ["ModifyDamageMultiplicative"], ["Enthralled"] = ["ShouldPlay"],
        // Auto-play phases, driven by ArenaScreen.RunAutoPlays through the play path.
        ["Bombardment"] = ["AfterAutoPrePlayPhaseEnteredEarly"],
        ["HowlFromBeyond"] = ["AfterAutoPostPlayPhaseEntered"], ["IAmInvincible"] = ["AfterAutoPostPlayPhaseEntered"],
        // Its arrow dislodges during its own native play (source == this).
        ["EpicRetrieval"] = ["AfterArrowDislodged"],
        // Resolved before the flush (NativePowerHost.TurnEndInHand).
        ["Beckon"] = ["OnTurnEndInHand"], ["Toxic"] = ["OnTurnEndInHand"]
    };

    private static bool CardHookHandled(string card, string hook) =>
        nativeCardHooks.Contains(hook) || cardHookAllowances.GetValueOrDefault(card)?.Contains(hook) == true;

    /// <summary>The card's kill reward and its amount, or null.</summary>
    internal static (KillReward Reward, int Amount)? KillRewardOf(CardModel card) => card switch
    {
        Feed => (KillReward.MaxHealth, card.DynamicVars.MaxHp.IntValue),
        HandOfGreed => (KillReward.Gold, card.DynamicVars["Gold"].IntValue),
        Sunder => (KillReward.Energy, card.DynamicVars.Energy.IntValue),
        KnockoutBlow => (KillReward.Stars, (int)card.DynamicVars.Stars.BaseValue),
        TheHunt => (KillReward.CardReward, 1),
        _ => null
    };

    // Hook overrides NativePowerHost drives for a hosted power, plus the
    // power's own apply/remove callbacks. Keep in sync with tools/CardCensus.
    // AfterPowerAmountChanged is delivered only for debuffs the owner applies
    // to the rival (DebuffApplied), so it is allowed per power (debuffObservers).
    private static readonly HashSet<string> hostedHooks = new(
        NativePowerHost.TurnStartHooks.Concat(NativePowerHost.TurnEndHooks)
            .Concat(NativePowerHost.BeforePlayHooks).Concat(NativePowerHost.AfterPlayHooks)
            .Concat(NativePowerHost.PlayModifierHooks).Concat(NativePowerHost.EventHooks)
            .Concat(NativePowerHost.ClashHooks).Concat(NativePowerHost.RoundModifierHooks)
            .Concat(["AfterApplied", "AfterRemoved", "BeforeApplied", "InitInternalData", "GetScaledAmountForMultiplayer"])
            // Delivered to listeners, but admitted for powers only per power: a death
            // or attack event that drives a power would need its own duel timing.
            .Where(hook => hook is not (DebuffHook or "AfterArrowShot" or "AfterAttack" or "AfterDeath" or
                "AfterArrowImpaled" or "AfterArrowDislodged" or "AfterCurrentHpChanged")),
        StringComparer.Ordinal);
    // Power hooks cleared per power. Keep in sync with tools/CardCensus.
    private static readonly Dictionary<string, string[]> powerHookAllowances = new(StringComparer.Ordinal)
    {
        // Only restyles its auto-play's attack.
        ["HellraiserPower"] = ["BeforeAttack"],
        // Marks its owner's next arrow attack in a native play, removed after it.
        ["QuietusPower"] = ["BeforeAttack", "AfterAttack"],
        // Triples its owner's next attack, which plays natively while it is up.
        ["GigantificationPower"] = ["BeforeAttack", "AfterAttack"],
        // Its play limit: native plays check it; CheckDuelCard does for effect-path cards.
        ["EncorePower"] = ["ShouldPlay"],
        // Only hides this turn's free cards when applied (its card ends the turn).
        ["VoidFormPower"] = ["BeforePowerAmountChanged"],
        // Arrow events: native plays fire them; the duel's Shoot/Dislodge deliver them.
        ["ExplosiveArrowsPower"] = ["AfterArrowImpaled"], ["YahPower"] = ["AfterArrowDislodged"],
        // Own Osty HP loss: native plays, an effect-path sacrifice, and hits it absorbs at the clash.
        ["NecroMasteryPower"] = ["AfterCurrentHpChanged"]
    };
    private const string DebuffHook = "AfterPowerAmountChanged";
    // Powers whose AfterPowerAmountChanged reacts only to the owner applying a
    // debuff to an enemy. Keep in sync with tools/CardCensus.
    private static readonly HashSet<string> debuffObservers = new(StringComparer.Ordinal)
        { "ViciousPower", "ShroudPower", "SleightOfFleshPower" };
    private static readonly Dictionary<Type, string?> hostGaps = [];

    /// <summary>
    /// Null when the duel handles this power: modeled, turned into duel state
    /// (OwnEffect), dual (DualEffect), or hostable. Otherwise the reason.
    /// </summary>
    internal static string? PowerGap(Type power) =>
        modeledPowers.Contains(power.Name) || NativeDuelExecution.OwnPowerTypes.Any(own => own.IsAssignableFrom(power)) ||
        NativeDuelExecution.DualPowerTypes.Contains(power) || duelResolvedPowers.Contains(power.Name) ? null :
        blockedPowers.TryGetValue(power.Name, out var blocked) ? blocked : HostGap(power);

    // Hostable-looking powers the duel cannot honor, with the reason. Rival
    // ones were found by the card sweep's payload check (a rival payload would
    // be hosted in the defender's room, not modeled yet); the others modify
    // something only the duel resolves. Keep in sync with tools/CardCensus.
    private static readonly Dictionary<string, string> blockedPowers = new(StringComparer.Ordinal)
    {
        // Extra turns are excluded from duels (decided 2026-11-28; The Hanged Man).
        ["ExtraTurnPower"] = "extra turn (excluded from duels)"
    };

    // Powers the duel resolves itself while hosted (their native hooks never
    // run), or that change nothing in a duel. Keep in sync with tools/CardCensus.
    internal static readonly HashSet<string> duelResolvedPowers = new(StringComparer.Ordinal)
    {
        "ParryPower",         // Duel BladeAttack adds its amount as Block (DuelEffects.ParryPowerId)
        "SeekingEdgePower",   // Sovereign Blade hits all enemies: the one rival
        "FanOfKnivesPower",   // Shivs hit all enemies: the one rival
        "CrueltyPower",       // Vulnerable bonus fixed per attack at plan time (Offense.VulnerableBonus)
        "AccelerantPower",    // Extra Poison ticks from the poisoner's public Accelerant (Duel.PoisonTicks)
        "TheGambitPower",     // Unblocked attack damage at the clash kills (DuelClash)
        "SicEmPower",         // Rival mark: later Osty hits summon after the clash (OffensiveKind.SicEm)
        "RoyaltiesPower",     // Rewards after combat: no effect in a duel
        "ForbiddenGrimoirePower",
        // Auto-play phases, driven by ArenaScreen.RunAutoPlays through the play path
        "MayhemPower", "SimpletonPower", "StampedePower",
        // Its Aim bonus needs an enemy to die during its owner's turn; none can
        // before the clash. Admitted without it (decided 2026-11-28).
        "ShowOffPower",
        "SwordSagePower",     // Duel BladeAttack replays once more per stack (DuelEffects.SwordSagePowerId)
        // Turn marks from powers put on the rival (DuelEffects: DislikeYou, Conqueror, Oblivion, Strangle)
        "DislikeYouPower", "ConquerorPower", "OblivionPower", "StranglePower",
        "ImpaledPower",       // The owner's lodged arrow: duel Arrows/ImpaledHits, mirrored on the rival
        "TheHuntPower",       // Marker after a kill; the card reward is KillReward.CardReward
        "SandpitPower"        // An enemy's power (The Insatiable): never present in a duel
    };

    internal static bool IsDuelResolved(PowerModel power) => duelResolvedPowers.Contains(power.GetType().Name);

    // A hostable power overrides only driven hooks (a power with none acts
    // through other code), issues no unsafe command, and every power it
    // references is handled in turn.
    private static string? HostGap(Type power)
    {
        if (hostGaps.TryGetValue(power, out var known))
            return known;
        hostGaps[power] = null; // a power that references itself is resolved by the other checks
        var overridden = new List<string>();
        for (var level = power; level is not null && level != typeof(PowerModel); level = level.BaseType)
            overridden.AddRange(level.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.DeclaredOnly)
                .Where(method => method.IsVirtual && method.GetBaseDefinition().DeclaringType != level &&
                    !method.Name.StartsWith("get_", StringComparison.Ordinal))
                .Select(method => method.Name));
        var unsupported = overridden.Where(name => !hostedHooks.Contains(name) &&
            !(name == DebuffHook && debuffObservers.Contains(power.Name)) &&
            powerHookAllowances.GetValueOrDefault(power.Name)?.Contains(name) != true).Distinct().ToArray();
        string? gap = overridden.Count == 0 ? "no hooks" :
            unsupported.Length > 0 ? "hooks " + string.Join("/", unsupported) : null;
        if (gap is null)
        {
            var members = PowerMethods(power).SelectMany(Members).ToArray();
            gap = members.Select(member => UnsafeReference(member, inPower: true)).OfType<string>().FirstOrDefault();
            gap ??= members.SelectMany(ReferencedTypes)
                .Where(other => typeof(PowerModel).IsAssignableFrom(other) && !other.IsAbstract && other != power)
                .Distinct().Select(other => PowerGap(other) is { } inner ? $"{other.Name}: {inner}" : null)
                .OfType<string>().FirstOrDefault();
        }
        hostGaps[power] = gap;
        return gap;
    }

    // Every method of a power and its nested state machines and closures.
    private static IEnumerable<MethodBase> PowerMethods(Type power)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
            BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        for (var level = power; level is not null && level != typeof(PowerModel); level = level.BaseType)
        {
            foreach (var method in level.GetMethods(all))
                yield return method;
            foreach (var nested in level.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                foreach (var method in nested.GetMethods(all))
                    yield return method;
        }
    }

    // Kill riders read from forecast damage, direct HP/kill commands, powers
    // chosen at run time, and effects outside the duel. A power adjusting its
    // own amount (non-generic ModifyAmount) is normal inside its hooks.
    private static string? UnsafeReference(MemberInfo member) => UnsafeReference(member, inPower: false);

    internal static string? UnsafeReference(MemberInfo member, bool inPower)
    {
        var owner = member.DeclaringType?.Name;
        var name = member.Name;
        if (name.Contains("WasTargetKilled", StringComparison.Ordinal))
            return "kill rider";
        if (owner == "CreatureCmd" && name is "Kill" or "SetCurrentHp")
            return "direct HP or kill";
        if (owner == "PowerCmd" && (name is "Apply" or "FindExistingInstanceForStacking" ||
                name == "ModifyAmount" && !inPower) &&
            member is MethodInfo { IsGenericMethod: false })
            return "runtime power";
        if (owner == "PotionCmd" || owner == "PlayerCmd" && name == "GainGold" ||
            owner == "CardPileCmd" && name == "RemoveFromDeck" || owner == "CardCmd" && name == "Enchant")
            return "outside the duel";
        return null;
    }

    // OnPlay plus its async state machine and compiler-generated closures.
    private static IEnumerable<MethodBase> PlayMethods(Type type)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
            BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var method in type.GetMethods(all).Where(method => method.Name == "OnPlay"))
            yield return method;
        foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
                     .Where(nested => nested.Name.StartsWith("<OnPlay>", StringComparison.Ordinal) ||
                         nested.Name.StartsWith("<>c", StringComparison.Ordinal)))
            foreach (var method in nested.GetMethods(all))
                yield return method;
    }

    internal static IEnumerable<MemberInfo> Members(MethodBase body)
    {
        var il = body.GetMethodBody()?.GetILAsByteArray();
        if (il is null)
            yield break;
        var typeArgs = body.DeclaringType?.GetGenericArguments();
        var methodArgs = body.IsGenericMethod ? body.GetGenericArguments() : null;
        for (var offset = 0; offset < il.Length;)
        {
            short key = il[offset++];
            if (key == 0xfe)
                key = unchecked((short)(0xfe00 | il[offset++]));
            if (!opcodes.TryGetValue(key, out var code))
                yield break;
            if (code.OperandType is OperandType.InlineMethod or OperandType.InlineType or OperandType.InlineTok
                or OperandType.InlineField)
            {
                MemberInfo? member;
                try { member = body.Module.ResolveMember(BitConverter.ToInt32(il, offset), typeArgs, methodArgs); }
                catch (Exception) { member = null; }
                if (member is not null)
                    yield return member;
            }
            offset += code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, offset),
                _ => 4
            };
        }
    }

    internal static IEnumerable<Type> ReferencedTypes(MemberInfo member)
    {
        var roots = member switch
        {
            Type type => [type],
            MethodInfo method => new[] { method.DeclaringType }.Concat(method.IsGenericMethod ? method.GetGenericArguments() : []),
            _ => [member.DeclaringType]
        };
        foreach (var root in roots.OfType<Type>())
        {
            yield return root;
            if (root.IsGenericType)
                foreach (var argument in root.GetGenericArguments())
                    yield return argument;
        }
    }
}
