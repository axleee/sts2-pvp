using System.Reflection;
using MegaCrit.Sts2.Core.Models;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>
/// Which native relics act in a duel. A relic acts ("listens") when every hook it overrides is one
/// the duel fires for it (NativePowerHost stages, native card plays and potion uses) or one with no
/// meaning in a duel (rewards, shops, rest sites, after-combat healing), none of its code issues a
/// command the duel cannot record, and every power it applies is handled. Relics that change what only the
/// duel owns are resolved by it (<see cref="DuelRelics"/>). Other relics stay in the tray, greyed
/// out, and hear nothing (NativeDuelExecution.SelectModifiers).
/// </summary>
internal static class NativeRelicAdmission
{
    /// <summary>
    /// Starter relics the duel setup already models (StarterCards: Silent's opening draw, Regent's
    /// stars, Necrobinder's Osty, Defect's Lightning, Fool's Aim) by character: their native copies
    /// stay quiet, and a Blitz loadout without one drops the setup's version (CardLibrary.Setup).
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> ModeledStarters = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["RING_OF_THE_SNAKE"] = "SILENT", ["DIVINE_RIGHT"] = "REGENT", ["BOUND_PHYLACTERY"] = "NECROBINDER",
        ["CRACKED_CORE"] = "DEFECT", ["SONG_BOW"] = "FOOL"
    };

    // Relics the duel resolves in full (DuelRelics): their native copies stay quiet, or they would
    // act twice. The other resolved relics also listen natively, for what a native play does by
    // itself: HP it costs its owner (Tungsten Rod, Beating Remnant, Lizard Tail), Strength it gives
    // (Ruined Helmet), draws (Fiddle), Lightning it channels or evokes (Infused Core).
    private static readonly HashSet<string> quietResolved = new(StringComparer.Ordinal)
    {
        DuelRelics.IceCream, DuelRelics.RunicPyramid, DuelRelics.SturdyClamp, DuelRelics.DiamondDiadem, DuelRelics.TheBoot,
        DuelRelics.RedSkull, DuelRelics.UnceasingTop, DuelRelics.GoldPlatedCables, DuelRelics.PaperPhrog,
        DuelRelics.PaperKrane, DuelRelics.HandDrill
    };

    // Hooks cleared per relic: the duel drives them for it at a moment that fits.
    private static readonly Dictionary<string, string[]> hookAllowances = new(StringComparer.Ordinal)
    {
        // An arrow coming back: native plays, and the duel's own dislodges.
        ["TWINE"] = ["AfterArrowDislodged"],
        // Osty's attacks: native plays, and the duel's own Osty hits.
        ["BONE_FLUTE"] = ["AfterAttack"],
        // The rival's Osty dying at the clash (the rival dying ends the duel).
        ["GREMLIN_HORN"] = ["AfterDeath"],
        // The first debuffing card: it plays natively (ModifyPowerAmountGivenMultiplicative).
        ["UNSETTLING_LAMP"] = ["BeforePowerAmountChanged"],
        // Counts this turn's plays; DuelCombatInput asks ShouldPlay for effect-path cards too.
        ["VELVET_CHOKER"] = ["ShouldPlay"],
        // Auto-play phases, driven by ArenaScreen.RunAutoPlays.
        ["HISTORY_COURSE"] = ["AfterAutoPrePlayPhaseEntered"], ["WHISPERING_EARRING"] = ["AfterAutoPrePlayPhaseEnteredLate"],
        // Its one rival is there from the start (AfterRoomEntered).
        ["PHILOSOPHERS_STONE"] = ["AfterCreatureAddedToCombat"]
    };

    // Hooks of relics that do nothing inside a duel.
    private static readonly Dictionary<string, string[]> inertAllowances = new(StringComparer.Ordinal)
    {
        // Cards added to the run's deck, which a duel never does.
        ["BING_BONG"] = ["AfterCardChangedPiles"], ["DARKSTONE_PERIAPT"] = ["AfterCardChangedPiles"],
        ["BOOK_OF_FIVE_RINGS"] = ["AfterCardChangedPiles"], ["LUCKY_FYSH"] = ["AfterCardChangedPiles"],
        // Only its status light; it heals after a won combat, and the run it returns to has its own HP.
        ["MEAT_ON_THE_BONE"] = ["AfterCurrentHpChanged"],
        // Heals when Doom kills: a Doom kill here ends the duel.
        ["BOOK_REPAIR_KNIFE"] = ["AfterDiedToDoom"]
    };

    // Fired once at the start of the duel, before the first turn start (NativePowerHost.CombatStart).
    internal static readonly string[] CombatStartHooks = ["AfterRoomEntered", "BeforeCombatStart", "BeforeCombatStartLate"];

    // Modifiers only a native play consults: while a listening relic overrides one, effect-path
    // cards that can play natively do (as for NativePowerHost.PlayModifierHooks).
    internal static readonly string[] NativePlayModifierHooks =
    [
        "ModifyAttackHitCount", "ModifyXValue", "ModifyPowerAmountGivenAdditive", "ModifyPowerAmountGivenMultiplicative",
        "AfterModifyingPowerAmountGiven"
    ];

    // Hooks a native potion use fires (DuelCombatInput.UsePotion) and a native procure.
    internal static readonly string[] PotionHooks = ["BeforePotionUsed", "AfterPotionUsed", "AfterPotionProcured", "ShouldProcurePotion"];

    // Hooks with no meaning inside a duel: rewards, merchants, rest sites, the map, gold, unlocks,
    // after-combat effects (Blitz reloads the run from before the duel), model plumbing.
    private static readonly HashSet<string> inertHooks = new(StringComparer.Ordinal)
    {
        "AfterObtained", "AfterRemoved", "AfterCloned", "DeepCloneFields", "AfterCombatEnd", "AfterCombatVictory", "AfterCombatVictoryEarly",
        "TryModifyCardRewardOptions", "TryModifyCardRewardOptionsLate", "TryModifyCardRewardAlternatives",
        "ModifyCardRewardCreationOptions", "AfterModifyingCardRewardOptions", "TryModifyRewards", "TryModifyRewardsLate",
        "AfterModifyingRewards", "BeforeCombatRewardOffered", "ShouldForcePotionReward", "TryModifyCardBeingAddedToDeck",
        "TryModifyRestSiteOptions", "ModifyExtraRestSiteHealText", "AfterRestSiteHeal", "TryModifyRestSiteHealRewards",
        "ModifyRestSiteHealAmount", "ShouldDisableRemainingRestSiteOptions", "ModifyMerchantCardCreationResults",
        "ModifyMerchantPrice", "ShouldRefillMerchantEntry", "AfterItemPurchased", "ModifyUnknownMapPointRoomTypes",
        "ModifyGeneratedMap", "ModifyGeneratedMapLate", "ShouldAllowFreeTravel", "ShouldGenerateTreasure",
        "ModifyGoldGained", "AfterModifyingGoldGained", "AfterGoldGained", "IsAllowedInternal", "IsAllowedAtNeow",
        "AfterPotionDiscarded", "AfterModifyingHandDraw"
    };

    // Duel events a relic may hear. As for hosted powers, a death, attack, arrow or own-HP event
    // needs its own duel timing before a relic can rely on it.
    private static readonly string[] relicEventHooks = NativePowerHost.EventHooks
        .Where(hook => hook is not ("AfterArrowShot" or "AfterAttack" or "AfterDeath" or "AfterArrowImpaled" or
            "AfterArrowDislodged" or "AfterCurrentHpChanged" or "AfterPowerAmountChanged")).ToArray();

    private static readonly HashSet<string> drivenHooks = new(
        NativePowerHost.TurnStartHooks.Concat(NativePowerHost.TurnEndHooks).Concat(NativePowerHost.BeforePlayHooks)
            .Concat(NativePowerHost.AfterPlayHooks).Concat(NativePowerHost.PlayModifierHooks).Concat(relicEventHooks)
            .Concat(NativePowerHost.ClashHooks).Concat(NativePowerHost.RoundModifierHooks).Concat(CombatStartHooks)
            .Concat(NativePowerHost.FlushHooks).Concat(NativePowerHost.AfterFlushHooks).Concat(NativePlayModifierHooks).Concat(PotionHooks),
        StringComparer.Ordinal);

    private static readonly Dictionary<Type, string?> gaps = [];

    /// <summary>Null when the relic acts in a duel (or has nothing to do there); otherwise why not.</summary>
    internal static string? Gap(Type relic)
    {
        if (gaps.TryGetValue(relic, out var known))
            return known;
        var id = Id(relic);
        string[] allowed = [.. hookAllowances.GetValueOrDefault(id) ?? [], .. inertAllowances.GetValueOrDefault(id) ?? []];
        var overridden = Overridden(relic).ToArray();
        var unsupported = DuelRelics.Resolved.Contains(id) ? [] : overridden
            .Where(name => !drivenHooks.Contains(name) && !inertHooks.Contains(name) && !allowed.Contains(name))
            .Distinct().OrderBy(name => name, StringComparer.Ordinal).ToArray();
        string? gap = unsupported.Length > 0 ? "hooks " + string.Join("/", unsupported) : null;
        if (gap is null && !DuelRelics.Resolved.Contains(id) && ActsInCombat(relic))
        {
            var members = Methods(relic).SelectMany(NativeCardAdmission.Members).ToArray();
            gap = members.Select(Unsafe).OfType<string>().FirstOrDefault();
            gap ??= members.SelectMany(NativeCardAdmission.ReferencedTypes)
                // Unsettling Lamp only asks whether the rival has Artifact: never in a duel.
                .Where(type => typeof(PowerModel).IsAssignableFrom(type) && !type.IsAbstract && type.Name != "ArtifactPower").Distinct()
                .Select(power => NativeCardAdmission.PowerGap(power) is { } inner ? $"{power.Name}: {inner}" : null)
                .OfType<string>().FirstOrDefault();
        }
        gaps[relic] = gap;
        return gap;
    }

    private static string Id(Type relic) => ModelDb.GetEntry(relic);

    /// <summary>The relic has a duel effect: the duel resolves it, or it overrides a hook the duel drives.</summary>
    internal static bool ActsInCombat(Type relic) => DuelRelics.Resolved.Contains(Id(relic)) ||
        hookAllowances.ContainsKey(Id(relic)) || Overridden(relic).Any(drivenHooks.Contains);

    /// <summary>A relic of the room's player that hears the duel's hooks.</summary>
    internal static bool Listens(RelicModel relic) =>
        !ModeledStarters.ContainsKey(relic.Id.Entry) && !quietResolved.Contains(relic.Id.Entry) && Gap(relic.GetType()) is null;

    /// <summary>Shown greyed out: it would act in combat, but not in this duel.</summary>
    internal static bool Inactive(RelicModel relic) =>
        !ModeledStarters.ContainsKey(relic.Id.Entry) && Gap(relic.GetType()) is not null;

    internal static bool ModifiesNativePlays(RelicModel relic) =>
        NativePowerHost.Overrides(relic.GetType(), NativePowerHost.PlayModifierHooks) ||
        NativePowerHost.Overrides(relic.GetType(), NativePlayModifierHooks);

    // Gold is fine (decided 2026-11-30: Blitz has no use for it); potions are duel state (C5).
    private static string? Unsafe(MemberInfo member)
    {
        var reason = NativeCardAdmission.UnsafeReference(member, inPower: true);
        if (reason == "outside the duel" && (member.DeclaringType?.Name == "PotionCmd" ||
            member.DeclaringType?.Name == "PlayerCmd" && member.Name == "GainGold"))
            return null;
        return reason;
    }

    private static IEnumerable<string> Overridden(Type relic)
    {
        for (var level = relic; level is not null && level != typeof(RelicModel); level = level.BaseType)
            foreach (var method in level.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
                         BindingFlags.DeclaredOnly))
                if (method.IsVirtual && method.GetBaseDefinition().DeclaringType != level &&
                    !method.Name.StartsWith("get_", StringComparison.Ordinal) && !method.Name.StartsWith("set_", StringComparison.Ordinal))
                    yield return method.Name;
    }

    // Every method of a relic and its nested state machines and closures.
    private static IEnumerable<MethodBase> Methods(Type relic)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
            BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        for (var level = relic; level is not null && level != typeof(RelicModel); level = level.BaseType)
        {
            // What a relic does outside combat (when obtained, in the shop) never runs in a duel.
            foreach (var method in level.GetMethods(all).Where(method => !inertHooks.Contains(method.Name)))
                yield return method;
            foreach (var nested in level.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
                         .Where(nested => !inertHooks.Any(hook => nested.Name.StartsWith($"<{hook}>", StringComparison.Ordinal))))
                foreach (var method in nested.GetMethods(all))
                    yield return method;
        }
    }
}
