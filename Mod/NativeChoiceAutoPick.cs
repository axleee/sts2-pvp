using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>
/// Native combat card choices inside a duel go through <see cref="DuelInputs.Choose"/>: the
/// player's own selection screen answers them live (and is recorded); the sweep's first-pick
/// rule, the lockstep bot or a replayed log answer them without a screen.
/// </summary>
internal static class NativeChoiceAutoPick
{
    // Sweep: every side answers with the first eligible cards (at least one when possible).
    internal static bool Enabled
    {
        get => DuelInputs.SourceFor(PlayerSide.One) == DuelInputs.Source.FirstPick;
        set
        {
            if (value)
            {
                DuelInputs.UseFirstPick(PlayerSide.One);
                DuelInputs.UseFirstPick(PlayerSide.Two);
            }
            else
                DuelInputs.Reset();
        }
    }

    internal static readonly List<string> Picks = [];

    internal static void Install(Harmony harmony)
    {
        void Patch(string method, string prefix, Type[] args, string postfix) => harmony.Patch(
            AccessTools.DeclaredMethod(typeof(CardSelectCmd), method, args),
            prefix: new HarmonyMethod(typeof(NativeChoiceAutoPick), prefix),
            postfix: new HarmonyMethod(typeof(NativeChoiceAutoPick), postfix));
        var filter = typeof(Func<CardModel, bool>);
        Patch(nameof(CardSelectCmd.FromChooseACardScreen), nameof(ChooseACard),
            [typeof(PlayerChoiceContext), typeof(IReadOnlyList<CardModel>), typeof(Player), typeof(bool)], nameof(LiveOne));
        Patch(nameof(CardSelectCmd.FromSimpleGrid), nameof(SimpleGrid),
            [typeof(PlayerChoiceContext), typeof(IReadOnlyList<CardModel>), typeof(Player), typeof(CardSelectorPrefs)], nameof(LiveMany));
        // Patch only the innermost method: an outer one that calls a patched one recorded a live
        // choice twice (the replaying PC then found no choice for the second record).
        // FromCombatPile without a filter calls the filtered overload.
        Patch(nameof(CardSelectCmd.FromCombatPile), nameof(FilteredCombatPile),
            [typeof(PlayerChoiceContext), typeof(CardPile), typeof(Player), typeof(CardSelectorPrefs), filter], nameof(LiveMany));
        Patch(nameof(CardSelectCmd.FromHand), nameof(Hand),
            [typeof(PlayerChoiceContext), typeof(Player), typeof(CardSelectorPrefs), filter, typeof(AbstractModel)], nameof(LiveMany));
        // FromHandForDiscard needs no patch of its own: it calls FromHand.
        Patch(nameof(CardSelectCmd.FromHandForUpgrade), nameof(HandForUpgrade),
            [typeof(PlayerChoiceContext), typeof(Player), typeof(AbstractModel)], nameof(LiveOne));
    }

    // Choices pass through only inside a duel; elsewhere the game behaves natively.
    private sealed record Pending(string Source, IReadOnlyList<CardModel> Candidates, int Min, int Max);

    private static bool InDuel => DuelInputs.Context is not null;

    private static bool Live => !DuelInputs.PicksFirst && DuelInputs.Context?.Invoke() is var (side, _) && DuelInputs.SourceFor(side) == DuelInputs.Source.Live;

    private static async Task<IEnumerable<CardModel>> Answer(Pending choice)
    {
        var picked = await DuelInputs.Choose(choice.Source, choice.Candidates, choice.Min, choice.Max, card => card.Id.Entry,
            () => throw new InvalidOperationException("A live choice reached the automatic path."));
        Picks.Add($"{choice.Source}:{string.Join("+", picked.Select(card => card.Id.Entry))}");
        return picked;
    }

    private static async Task<CardModel?> AnswerOne(Pending choice) => (await Answer(choice)).FirstOrDefault();

    private static async Task<IEnumerable<CardModel>> RecordLive(Task<IEnumerable<CardModel>> screen, Pending choice)
    {
        var chosen = (await screen).ToList();
        return await DuelInputs.Choose(choice.Source, choice.Candidates, choice.Min, choice.Max, card => card.Id.Entry,
            () => Task.FromResult<IEnumerable<CardModel>>(chosen));
    }

    private static async Task<CardModel?> RecordLiveOne(Task<CardModel?> screen, Pending choice)
    {
        var chosen = await screen;
        var recorded = await DuelInputs.Choose(choice.Source, choice.Candidates, choice.Min, choice.Max, card => card.Id.Entry,
            () => Task.FromResult<IEnumerable<CardModel>>(chosen is null ? [] : [chosen]));
        return recorded.FirstOrDefault();
    }

    private static bool Route(Pending choice, ref Task<IEnumerable<CardModel>> result, out Pending? state)
    {
        state = null;
        if (!InDuel)
            return true;
        if (Live)
        {
            state = choice;
            return true;
        }
        result = Answer(choice);
        return false;
    }

    private static bool RouteOne(Pending choice, ref Task<CardModel?> result, out Pending? state)
    {
        state = null;
        if (!InDuel)
            return true;
        if (Live)
        {
            state = choice;
            return true;
        }
        result = AnswerOne(choice);
        return false;
    }

    private static void LiveMany(ref Task<IEnumerable<CardModel>> __result, Pending? __state)
    {
        if (__state is not null)
            __result = RecordLive(__result, __state);
    }

    private static void LiveOne(ref Task<CardModel?> __result, Pending? __state)
    {
        if (__state is not null)
            __result = RecordLiveOne(__result, __state);
    }

    private static Pending FromPrefs(string source, IEnumerable<CardModel> candidates, CardSelectorPrefs prefs) =>
        new(source, candidates.ToArray(), prefs.MinSelect, prefs.MaxSelect);

    private static bool ChooseACard(IReadOnlyList<CardModel> __1, bool __3, ref Task<CardModel?> __result, out Pending? __state) =>
        RouteOne(new Pending("choose", __1.ToArray(), __3 ? 0 : 1, 1), ref __result, out __state);

    private static bool SimpleGrid(IReadOnlyList<CardModel> __1, CardSelectorPrefs __3,
        ref Task<IEnumerable<CardModel>> __result, out Pending? __state) =>
        Route(FromPrefs("grid", __1, __3), ref __result, out __state);

    private static bool FilteredCombatPile(CardPile __1, CardSelectorPrefs __3, Func<CardModel, bool>? __4,
        ref Task<IEnumerable<CardModel>> __result, out Pending? __state) =>
        Route(FromPrefs($"pile-{__1.Type}", __1.Cards.Where(card => __4?.Invoke(card) != false), __3), ref __result, out __state);

    private static bool Hand(Player __1, CardSelectorPrefs __2, Func<CardModel, bool>? __3,
        ref Task<IEnumerable<CardModel>> __result, out Pending? __state) =>
        Route(FromPrefs("hand", (__1.PlayerCombatState?.Hand.Cards ?? []).Where(card => __3?.Invoke(card) != false), __2),
            ref __result, out __state);

    private static bool HandForUpgrade(Player __1, ref Task<CardModel?> __result, out Pending? __state) =>
        RouteOne(new Pending("upgrade", (__1.PlayerCombatState?.Hand.Cards ?? []).Where(card => card.IsUpgradable).ToArray(), 1, 1),
            ref __result, out __state);
}
