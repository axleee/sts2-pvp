using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Pooling;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using StsPvp.Combat;

namespace StsPvp;

// Manual: a click or a replayed input, behind the arena's input gate. Free: an auto-play that
// spends nothing. Direct: spends (or discards) like a manual one but belongs to something already
// accepted, so no gate applies: a recorded hand choice, Whispering Earring's plays.
internal enum PlayMode { Manual, Free, Direct }

// Only the final, validated play crosses into the duel rules. The game owns
// hand layout, hover, drag, targeting, card selection and pile inspection.
internal sealed class DuelCombatInput : IDisposable
{
    private static DuelCombatInput? active;
    private static readonly Action<NEndTurnButton, CombatState> BeginTurn =
        AccessTools.MethodDelegate<Action<NEndTurnButton, CombatState>>(
            AccessTools.DeclaredMethod(typeof(NEndTurnButton), "OnTurnStarted"));
    private readonly NCombatRoom room;
    private readonly Player local;
    private readonly PlayerCombatState piles;
    private readonly ICombatState state;
    private readonly CardLibrary library;
    // Resolves the hand card at an index in the duel.
    private readonly Func<int, PlayMode, PlayResult?> play;
    private readonly Action<PlayResult> nativeCompleted;
    private readonly NativeDuelPopups popups;
    private readonly List<(NCard Face, CardModel Card)> exhausting = [];
    private readonly Action endTurn;
    private readonly Func<bool> canInput;
    // Online, after this PC readied: null = the normal End Turn; otherwise whether End Turn
    // (now "undo") can be pressed. Card play stays closed while held (canInput).
    private readonly Func<bool?> endTurnHold;
    private Duel? match;
    private PlayerSide side;
    private PlayerView? view;
    private CardModel? dispatching;
    private bool choosingHandCards;
    private bool initialized;
    internal bool PlayingNative { get; private set; }

    internal DuelCombatInput(NCombatRoom room, Player local, CardLibrary library,
        Func<int, PlayMode, PlayResult?> play, Action endTurn, Func<bool> canInput, Action<PlayResult> nativeCompleted,
        Func<bool?>? endTurnHold = null)
    {
        this.endTurnHold = endTurnHold ?? (() => null);
        this.room = room;
        this.local = local;
        this.library = library;
        this.play = play;
        this.nativeCompleted = nativeCompleted;
        this.endTurn = endTurn;
        this.canInput = canInput;
        state = local.Creature.CombatState ?? throw new InvalidOperationException("Missing duel combat state.");
        piles = local.PlayerCombatState ?? throw new InvalidOperationException("Missing local player piles.");
        popups = new NativeDuelPopups(room);
        active = this;
    }

    internal static void Install(Harmony harmony)
    {
        void Prefix(System.Reflection.MethodBase original, string name) =>
            harmony.Patch(original, prefix: new HarmonyMethod(typeof(DuelCombatInput), name));
        Prefix(AccessTools.DeclaredMethod(typeof(CardModel), nameof(CardModel.TryManualPlay)), nameof(PlayDuelCard));
        Prefix(AccessTools.DeclaredMethod(typeof(CardModel), nameof(CardModel.CanPlay),
            [typeof(UnplayableReason).MakeByRefType(), typeof(AbstractModel).MakeByRefType()]), nameof(CheckDuelCard));
        Prefix(AccessTools.DeclaredMethod(typeof(NEndTurnButton), nameof(NEndTurnButton.CallReleaseLogic)), nameof(EndDuelTurn));
        Prefix(AccessTools.DeclaredMethod(typeof(NEndTurnButton), nameof(NEndTurnButton.RefreshEnabled)), nameof(RefreshDuelEndTurn));
        Prefix(AccessTools.DeclaredMethod(typeof(NEndTurnButton), "ShouldShowPlayableCardsFtue"), nameof(SkipTutorial));
        Prefix(AccessTools.DeclaredMethod(typeof(PotionModel), nameof(PotionModel.EnqueueManualUse)), nameof(UseDuelPotion));
        // A duel has no discard action: the potion stays (and goes back to the run).
        Prefix(AccessTools.DeclaredMethod(typeof(NPotionPopup), "OnDiscardButtonPressed"), nameof(KeepDuelPotion));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(NPotionPopup), "RefreshButtons"),
            postfix: new HarmonyMethod(typeof(DuelCombatInput), nameof(NoDuelDiscard)));
        foreach (var name in new[] { nameof(HandPosHelper.GetPosition), nameof(HandPosHelper.GetAngle) })
            Prefix(AccessTools.DeclaredMethod(typeof(HandPosHelper), name), nameof(FitHand));
    }

    private static readonly AccessTools.FieldRef<NPotionPopup, NPotionPopupButton> DiscardButton =
        AccessTools.FieldRefAccess<NPotionPopup, NPotionPopupButton>("_discardButton");

    private static bool InDuel => DuelCombatRoom.Current is not null;

    // An auto-played card (Imbued, Mayhem) passes through the hand, so with a full one it is the
    // eleventh card for a moment. The native layout knows ten places and throws past them.
    private static void FitHand(ref int handSize, ref int cardIndex)
    {
        handSize = Math.Min(handSize, 10);
        cardIndex = Math.Min(cardIndex, handSize - 1);
    }

    private static bool KeepDuelPotion() => !InDuel;

    private static void NoDuelDiscard(NPotionPopup __instance)
    {
        if (InDuel)
            DiscardButton(__instance).Disable();
    }

    // The potion bar's use (after the popup and any targeting) becomes a recorded duel input.
    private static bool UseDuelPotion(PotionModel __instance, Creature? __0)
    {
        if (!InDuel && !DuelCombatRoom.IsLingering(__instance.Owner.Creature.CombatState))
            return true;
        if (active is not { } input || __instance.Owner != input.local || !input.TryUsePotion(__instance, __0))
            NRun.Instance?.GlobalUi.TopBar.PotionContainer.OnPotionUseOrDiscardCanceled(__instance);
        return false;
    }

    private bool usingPotion;

    private int SlotOf(PotionModel potion)
    {
        var slots = local.PotionSlots;
        for (var index = 0; index < slots.Count; index++)
            if (ReferenceEquals(slots[index], potion))
                return index;
        return -1;
    }

    private bool TryUsePotion(PotionModel potion, Creature? target)
    {
        var slot = SlotOf(potion);
        if (match is null || !AcceptsInput || dispatching is not null || PlayingNative || usingPotion || slot < 0)
            return false;
        if (NativePotionAdmission.IsAutomatic(potion))
            return false;
        if (NativePotionAdmission.Gap(potion) is { } gap)
        {
            GD.Print($"[PvP Test] {potion.Id.Entry} cannot be used in a duel: {gap}");
            return false;
        }
        // Potions for any player are for this one: the rival is not an ally.
        if (potion.TargetType == TargetType.AnyPlayer || potion.TargetType == TargetType.Self)
            target = local.Creature;
        if (!potion.IsValidTarget(target))
            return false;
        // Recorded first, as a card play: the use can open (and answer) choices synchronously.
        DuelInputs.Record(new DuelInput(DuelInputKind.Potion, side, match.Round, slot, TargetOf(target), potion.Id.Entry));
        usingPotion = true;
        PlayingNative = true;
        room.Ui.EndTurnButton.RefreshEnabled();
        _ = ReportNative(CommitPotion(potion, target));
        return true;
    }

    /// <summary>Uses a recorded potion (the opponent's, or a replayed log) from the same belt slot.</summary>
    internal bool ReplayPotion(DuelInput input)
    {
        var slots = local.PotionSlots;
        if (input.Instance < 0 || input.Instance >= slots.Count || slots[(int)input.Instance] is not { } potion ||
            potion.Id.Entry != input.Card)
            throw new InvalidOperationException($"Replay cannot find {input} in the potion belt.");
        return TryUsePotion(potion, Resolve(input.Target));
    }

    // The potion's native use, captured like a hook transaction: its offense lands at the clash,
    // its own effects (Block, energy, cards, the potion leaving the belt) come back in the snapshot.
    private async Task<PlayResult?> CommitPotion(PotionModel potion, Creature? target)
    {
        PlayResult result;
        try
        {
            var duel = match!;
            var stage = DuelCombatRoom.Current!;
            await NativePowerHost.Events(duel, side, stage, library);
            NativePlanningSnapshot.PrepareVitals(duel, side, stage);
            using var transaction = duel.BeginNativeHook(side, potion.Title.GetFormattedText(), potion: true);
            await NativeDuelExecution.Run(duel, stage, transaction.Queue, transaction.ApplyOwn,
                () => potion.OnUseWrapper(new BlockingPlayerChoiceContext(), target));
            result = transaction.Commit(NativePlanningSnapshot.Read(duel, side, stage, library));
            GD.Print($"[PvP Test] Potion {potion.Id.Entry} used: {result.Events.Count} events");
            result = await HearEvents(duel, stage, result);
        }
        catch (Exception error)
        {
            GD.PushError($"[PvP Test] Potion {potion.Id.Entry} failed: {error}");
            result = new PlayResult(false, $"{potion.Id.Entry}: {error.GetBaseException().Message}", []);
        }
        finally
        {
            usingPotion = false;
            PlayingNative = false;
        }
        return result;
    }

    // What a committed native play or choice left to hear (a card drawn by Unceasing Top, a discard):
    // the piles show it first, then the listeners react.
    private async Task<PlayResult> HearEvents(Duel duel, DuelCombatRoom stage, PlayResult result)
    {
        if (!result.Success || active != this || match != duel || duel.Outcome != DuelOutcome.InProgress)
            return result;
        dispatching = null;
        Sync(duel, side);
        return await NativePowerHost.Events(duel, side, stage, library) is { Success: false } failed ? failed : result;
    }

    // Hooks an effect-path play fired (they may still ask for a choice). No further input is
    // accepted until they finish, so every PC applies inputs and hooks in the same order.
    private Task? events;
    private bool EventsDone => events is null || events.IsCompleted;

    private async Task AfterEvents(Task hooks)
    {
        try
        {
            await hooks;
        }
        finally
        {
            if (active == this && GodotObject.IsInstanceValid(room))
                room.Ui.EndTurnButton.RefreshEnabled();
        }
    }

    /// <summary>Diagnostics: why the arena's input gate is closed.</summary>
    internal static Func<string>? inputState;

    // A hook transaction (turn start, combat start) may still run: Blessed Antler waits 3 s natively.
    private bool AcceptsInput => canInput() && EventsDone && view is { Locked: false } && match?.Outcome == DuelOutcome.InProgress
        && match.NativeTransactionOpen != true
        && NOverlayStack.Instance?.ScreenCount is not > 0 && NCapstoneContainer.Instance?.InUse != true &&
        !NativeDuelPopups.IsInspecting;

    private int IndexOf(CardModel card)
    {
        var cards = piles.Hand.Cards;
        for (var index = 0; index < cards.Count; index++)
            if (ReferenceEquals(cards[index], card))
                return index;
        return -1;
    }

    private static bool CheckDuelCard(CardModel __instance, ref UnplayableReason __0,
        ref AbstractModel? __1, ref bool __result)
    {
        if (active is not { match: { } duel, view: { } actor } input || __instance.CombatState != input.state)
            return true;
        var index = input.IndexOf(__instance);
        if (index < 0 || index >= actor.Hand.Count || actor.Hand[index].Id != __instance.Id.Entry)
            return true;
        var card = actor.Hand[index];
        if (PlaysNatively(card))
            return true;
        // Native play restrictions (Enthralled) also bind effect-path cards.
        var allowed = Hook.ShouldPlay(input.state, __instance, out var preventer, AutoPlayType.None);
        __result = allowed && duel.UnplayableReason(input.side, index) is null;
        __1 = allowed ? null : preventer;
        __0 = __result ? UnplayableReason.None : !allowed ? UnplayableReason.BlockedByHook
            : card.Cost > actor.Energy ? UnplayableReason.EnergyCostTooHigh
            : card.StarCost > actor.Stars ? UnplayableReason.StarCostTooHigh : UnplayableReason.BlockedByCardLogic;
        return false;
    }

    private static bool PlayDuelCard(CardModel __instance, Creature? __0, ref bool __result)
    {
        // A room left on screen while the opponent's turn replays takes no input.
        if (DuelCombatRoom.IsLingering(__instance.CombatState))
        {
            __result = false;
            return false;
        }
        if (active is not { } input || __instance.CombatState != input.state)
            return true;
        var index = input.IndexOf(__instance);
        __result = false;
        if (index < 0 || index >= input.view?.Hand.Count || !input.AcceptsInput || input.dispatching is not null ||
            !__instance.CanPlayTargeting(__0) || !input.WillCommit(__instance, index))
            return false;
        // Recorded before the play starts: a native play can open (and answer) its choices
        // synchronously, and every PC must see the play ahead of those choices.
        var spec = input.view!.Hand[index];
        DuelInputs.Record(new DuelInput(DuelInputKind.Play, input.side, input.match!.Round, spec.InstanceId,
            input.TargetOf(__0), spec.Id));
        __result = input.Commit(__instance, index, __0);
        if (!__result)
            GD.PushError($"[PvP Test] A recorded play of {spec.Id} was refused after its checks passed.");
        return false;
    }

    // The checks Commit makes before it changes anything.
    private bool WillCommit(CardModel card, int index)
    {
        var spec = view!.Hand[index];
        if (PlaysNatively(spec))
            return card.CanPlay(out _, out _) && spec.IsSupported && !spec.Unplayable;
        return match!.UnplayableReason(side, index) is null;
    }

    private DuelTarget TargetOf(Creature? target) =>
        target is null ? DuelTarget.None
        : target == local.Creature ? DuelTarget.Self
        : target.IsPlayer ? DuelTarget.Rival
        : target.PetOwner == local ? DuelTarget.Pet
        : throw new InvalidOperationException($"Unrecorded play target {target}.");

    private Creature? Resolve(DuelTarget target) => target switch
    {
        DuelTarget.None => null,
        DuelTarget.Self => local.Creature,
        DuelTarget.Rival => state.Enemies.FirstOrDefault(enemy => enemy.IsPlayer),
        _ => piles.Pets.FirstOrDefault()
    };

    /// <summary>No play, hand choice or native command of this side is in progress.</summary>
    internal bool Idle => dispatching is null && !PlayingNative && !usingPotion && !choosingHandCards && EventsDone &&
        !room.Ui.Hand.IsInCardSelection;

    /// <summary>Plays a recorded input through the same manual-play path a click takes.</summary>
    internal bool Replay(DuelInput input)
    {
        if (match is null || NativeDuelPiles.For(match).Find(input.Instance) is not { } card || !piles.Hand.Cards.Contains(card))
            throw new InvalidOperationException($"Replay cannot find {input} in the hand.");
        return card.TryManualPlay(Resolve(input.Target));
    }

    /// <summary>The hand's native card for a duel instance (bot and replay).</summary>
    internal IReadOnlyList<CardModel> HandCards => piles.Hand.Cards;
    internal Creature? Target(DuelTarget target) => Resolve(target);

    // Effect-path cards play natively while a hosted power modifies card plays
    // (cost, damage, Block, play count, result pile), so the modifier applies.
    private static bool PlaysNatively(DuelCard spec) =>
        spec.NativePlay || spec.NativeCapable && DuelCombatRoom.Current is { } stage && NativePowerHost.ModifiesPlays(stage);

    private bool Commit(CardModel card, int index, Creature? target)
    {
        var spec = view!.Hand[index];
        if (PlaysNatively(spec))
        {
            if (!card.CanPlay(out _, out _) || !spec.IsSupported || spec.Unplayable)
                return false;
            PlayingNative = true;
            dispatching = card;
            room.Ui.EndTurnButton.RefreshEnabled();
            _ = ReportNative(CommitNative(card, spec, target));
            return true;
        }
        var exhaust = spec.Exhaust;
        if (DuelCombatRoom.Current is { } stage &&
            (NativePowerHost.ReactsToCardPlays(stage) || NativePowerHost.ObservesEvents(stage)))
        {
            if (match!.UnplayableReason(side, index) is not null)
                return false;
            PlayingNative = true;
            dispatching = card;
            room.Ui.EndTurnButton.RefreshEnabled();
            _ = ReportNative(CommitWithHostedHooks(card, spec, target, stage));
            return true;
        }
        return CommitEffect(card, index, target, exhaust, PlayMode.Manual) is { Success: true };
    }

    private async Task ReportNative(Task<PlayResult?> commit)
    {
        var result = await commit;
        if (active == this && result is not null)
            nativeCompleted(result);
        else if (active == this && match is not null)
            Sync(match, side);
    }

    /// <summary>
    /// Auto-plays a card in hand (Mayhem, Simpleton, Stampede) through the same
    /// path a manual play takes at this moment, free like a native auto-play
    /// (<paramref name="spend"/>: it pays its cost first, Whispering Earring).
    /// A card the duel cannot play goes to the discard pile unplayed, as natively.
    /// </summary>
    internal async Task<PlayResult?> AutoPlay(CardModel card, bool spend = false)
    {
        var index = IndexOf(card);
        if (match is not { } duel || view is null || index < 0 || index >= view.Hand.Count || dispatching is not null)
            return null;
        var spec = view.Hand[index];
        var target = card.TargetType == TargetType.AnyEnemy ? state.Enemies.FirstOrDefault(enemy => enemy.IsPlayer) : null;
        if (!spec.IsSupported || spec.Unplayable || card.Keywords.Contains(CardKeyword.Unplayable) ||
            !Hook.ShouldPlay(state, card, out _, AutoPlayType.Default) ||
            !PlaysNatively(spec) && duel.UnplayableReason(side, index, free: !spend) is not null)
        {
            if (!duel.MoveUnplayed(side, index))
                return null;
            MoveFromHand(card, piles.DiscardPile);
            Sync(duel, side);
            return new PlayResult(true, $"{spec.Name} could not be played.", []);
        }
        PlayResult? result;
        var mode = spend ? PlayMode.Direct : PlayMode.Free;
        if (PlaysNatively(spec))
        {
            PlayingNative = true;
            dispatching = card;
            result = await CommitNative(card, spec, target, autoPlay: true, spend: spend);
        }
        else if (DuelCombatRoom.Current is { } stage &&
                 (NativePowerHost.ReactsToCardPlays(stage) || NativePowerHost.ObservesEvents(stage)))
        {
            PlayingNative = true;
            dispatching = card;
            result = await CommitWithHostedHooks(card, spec, target, stage, mode);
        }
        else
            result = CommitEffect(card, index, target, spec.Exhaust, mode);
        if (active == this && match is not null)
            Sync(match, side);
        return result;
    }

    /// <summary>The first hand card its player could play now, and pay for (Whispering Earring), or null.</summary>
    internal CardModel? FirstPlayable()
    {
        var cards = piles.Hand.Cards;
        for (var index = 0; index < cards.Count && index < view?.Hand.Count; index++)
            if (cards[index].CanPlay(out _, out _) && WillCommit(cards[index], index))
                return cards[index];
        return null;
    }

    /// <summary>
    /// Auto-plays a duplicate of a card played earlier (History Course): free, and in no pile
    /// afterwards.
    /// </summary>
    internal async Task<PlayResult?> PlayDupe(DuelCard spec)
    {
        if (match is not { } duel || view is null || dispatching is not null || DuelCombatRoom.Current is not { } stage ||
            NativeDuelPiles.For(duel).Find(spec.InstanceId) is not { } played)
            return null;
        var dupe = played.CreateDupe(local);
        if (!Hook.ShouldPlay(state, dupe, out _, AutoPlayType.Default))
        {
            state.RemoveCard(dupe);
            return new PlayResult(true, $"{spec.Name} could not be played.", []);
        }
        var target = dupe.TargetType == TargetType.AnyEnemy ? state.Enemies.FirstOrDefault(enemy => enemy.IsPlayer) : null;
        PlayResult? result;
        PlayingNative = true;
        if (PlaysNatively(spec) || spec.NativeCapable)
        {
            dispatching = dupe;
            result = await CommitNative(dupe, spec, target, autoPlay: true, dupe: true);
        }
        else
        {
            // A card only the duel resolves (Sovereign Blade): its hooks fire around it.
            try
            {
                var cardPlay = new CardPlay
                {
                    Card = dupe, Player = local, Target = target, ResultPile = PileType.None,
                    Resources = new ResourceInfo { EnergySpent = 0, EnergyValue = spec.Cost, StarsSpent = 0, StarValue = spec.StarCost },
                    IsAutoPlay = true, PlayIndex = 0, PlayCount = 1
                };
                result = await NativePowerHost.CardPlayed(duel, side, stage, library, cardPlay, before: true);
                if (result is not { Success: false })
                {
                    Sync(duel, side);
                    result = duel.PlayDupe(side, spec);
                    CombatManager.Instance.History.CardPlayStarted(state, cardPlay);
                    CombatManager.Instance.History.CardPlayFinished(state, cardPlay);
                    result = await HearEvents(duel, stage, result);
                    if (result.Success)
                        result = await NativePowerHost.CardPlayed(duel, side, stage, library, cardPlay, before: false) ?? result;
                }
                state.RemoveCard(dupe);
            }
            finally
            {
                PlayingNative = false;
            }
        }
        if (active == this && match == duel)
            Sync(duel, side);
        return result;
    }

    // An effect-path card with no hosted listener: the duel resolves it and
    // the native card only animates to its pile.
    private PlayResult? CommitEffect(CardModel card, int index, Creature? target, bool exhaust, PlayMode mode)
    {
        dispatching = card;
        try
        {
            var played = play(index, mode);
            if (played?.Success != true)
                return played;
            // The normal command's animation helper uses the original holder
            // and the destination pile. Its gameplay hooks are handled by Duel.
            _ = card.OnEnqueuePlayVfx(target);
            MoveFromHand(card, exhaust ? piles.ExhaustPile : piles.DiscardPile);
            return played;
        }
        finally
        {
            dispatching = null;
            if (active == this && match is not null)
            {
                Sync(match, side);
                // No hosted power listens: this only enters the play's draws,
                // exhausts, Block ... in native combat history.
                if (DuelCombatRoom.Current is { } current)
                    events = AfterEvents(NativePowerHost.Events(match, side, current, library));
            }
        }
    }

    private async Task<PlayResult?> CommitNative(CardModel card, DuelCard spec, Creature? target, bool autoPlay = false,
        bool spend = false, bool dupe = false)
    {
        PlayResult result;
        try
        {
            var duel = match!;
            var stage = DuelCombatRoom.Current!;
            // Events still pending (a discard choice's autoplay ...) precede the
            // play; a failed hook is reported through NativePowerHost.Failures.
            await NativePowerHost.Events(duel, side, stage, library);
            NativePlanningSnapshot.PrepareVitals(duel, side, stage);
            using var transaction = duel.BeginNativePlay(side, spec, dupe);
            await NativeDuelExecution.Run(duel, stage, transaction.Queue, transaction.ApplyOwn, async () =>
            {
                ResourceInfo resources;
                if (autoPlay)
                {
                    // As CardCmd.AutoPlay: nothing is spent; X is the current amount.
                    if (spend)
                        await card.SpendResources();
                    else if (card.EnergyCost.CostsX)
                        card.EnergyCost.CapturedXValue = piles.Energy;
                    if (!spend)
                        card.LastStarsSpent = card.HasStarCostX ? piles.Stars : Math.Max(0, card.GetStarCostWithModifiers());
                    if (card.Pile is null)
                        await CardPileCmd.Add(card, PileType.Play);
                    resources = new ResourceInfo { EnergySpent = 0, EnergyValue = card.EnergyCost.GetAmountToSpend(),
                        StarsSpent = 0, StarValue = Math.Max(0, card.GetStarCostWithModifiers()) };
                }
                else
                {
                    var (energy, stars) = await card.SpendResources();
                    resources = new ResourceInfo { EnergySpent = energy, EnergyValue = energy,
                        StarsSpent = stars, StarValue = stars };
                }
                await card.OnPlayWrapper(new BlockingPlayerChoiceContext(), target, autoPlay, resources, false);
                if (NativeCardAdmission.KillRewardOf(card) is { } reward)
                    transaction.AddKillReward(reward.Reward, reward.Amount);
            });
            result = transaction.Commit(NativePlanningSnapshot.Read(duel, side, stage, library));
            result = await HearEvents(duel, stage, result);
        }
        catch (Exception error)
        {
            GD.PushError($"[PvP Test] Native play of {card.Id} failed: {error}");
            result = new PlayResult(false, $"{spec.Name}: {error.GetBaseException().Message}", []);
        }
        finally
        {
            dispatching = null;
            PlayingNative = false;
        }
        return result;
    }

    // An effect-path card resolves in the duel as usual; hosted powers hear its
    // native BeforeCardPlayed / AfterCardPlayed in their own hook transactions,
    // and the play enters the native combat history they may count.
    private async Task<PlayResult?> CommitWithHostedHooks(CardModel card, DuelCard spec, Creature? target,
        DuelCombatRoom stage, PlayMode mode = PlayMode.Manual)
    {
        var autoPlay = mode != PlayMode.Manual;
        PlayResult? result = null;
        var duel = match!;
        var cardPlay = new CardPlay
        {
            Card = card, Player = local, Target = target,
            ResultPile = spec.Exhaust ? PileType.Exhaust : PileType.Discard,
            Resources = new ResourceInfo { EnergySpent = autoPlay ? 0 : spec.Cost, EnergyValue = spec.Cost,
                StarsSpent = autoPlay ? 0 : spec.StarCost, StarValue = spec.StarCost },
            IsAutoPlay = autoPlay, PlayIndex = 0, PlayCount = 1
        };
        // Every exit reports through nativeCompleted below (a return inside
        // the try would skip it), so the stages return their result.
        async Task<PlayResult?> Resolve()
        {
            // Events still pending (a discard choice's autoplay ...) precede the play.
            await NativePowerHost.Events(duel, side, stage, library);
            if (await NativePowerHost.CardPlayed(duel, side, stage, library, cardPlay, before: true) is { Success: false } failed)
                return failed;
            dispatching = null;
            if (active != this || match != duel)
                return null;
            Sync(duel, side);
            var index = IndexOf(card);
            if (index < 0)
                return null;
            // ArenaScreen.Play refuses input while a native play is marked.
            PlayingNative = false;
            dispatching = card;
            var played = play(index, mode);
            PlayingNative = true;
            if (played?.Success != true)
                return played;
            CombatManager.Instance.History.CardPlayStarted(state, cardPlay);
            _ = card.OnEnqueuePlayVfx(target);
            MoveFromHand(card, spec.Exhaust ? piles.ExhaustPile : piles.DiscardPile);
            CombatManager.Instance.History.CardPlayFinished(state, cardPlay);
            dispatching = null;
            Sync(duel, side);
            // The card's own draws, exhausts, Block ... are heard before AfterCardPlayed.
            var events = await NativePowerHost.Events(duel, side, stage, library);
            if (events is { Success: false })
                return events;
            if (events is not null)
                Sync(duel, side);
            return await NativePowerHost.CardPlayed(duel, side, stage, library, cardPlay, before: false) ?? events ?? played;
        }
        try
        {
            result = await Resolve();
        }
        catch (Exception error)
        {
            GD.PushError($"[PvP Test] Hosted hooks for {card.Id} failed: {error}");
            result = new PlayResult(false, $"{spec.Name}: {error.GetBaseException().Message}", []);
        }
        finally
        {
            dispatching = null;
            PlayingNative = false;
        }
        return result;
    }

    private void MoveFromHand(CardModel card, CardPile destination)
    {
        var exhaustFace = destination == piles.ExhaustPile ? NCard.FindOnTable(card, PileType.Hand) : null;
        piles.Hand.RemoveInternal(card);
        destination.AddInternal(card);
        var movement = new CardPileAddResult
        {
            success = true, cardAdded = card, oldPile = piles.Hand, targetPile = destination.Type,
            modifyingModels = []
        };
        var (animation, _) = CardPileCmd.GetTweenForCardsChangingPiles([movement], false);
        if (exhaustFace is not null && animation is not null)
        {
            exhausting.RemoveAll(FinishedExhaust);
            exhausting.Add((exhaustFace, card));
        }
        animation?.Play();
    }

    // A released face goes back to the game's pool and can return at once as another card, or as the
    // same card back in the hand. It is then no longer this animation's: waiting for it stalled the
    // handoff, and releasing it took a live card's face away.
    private bool FinishedExhaust((NCard Face, CardModel Card) entry) =>
        !GodotObject.IsInstanceValid(entry.Face) || entry.Face.IsQueuedForDeletion() || !entry.Face.IsInsideTree() ||
        entry.Face.Model != entry.Card || !piles.ExhaustPile.Cards.Contains(entry.Card);

    // The native exhaust animation releases its card after its anticipation
    // particles finish. Destroying the room earlier interrupts that callback.
    internal async Task FinishExhaustAnimations()
    {
        // Bounded: a face whose animation never releases it must not stall the handoff.
        var deadline = Time.GetTicksMsec() + 3000;
        while (active == this && exhausting.Any(entry => !FinishedExhaust(entry)))
        {
            if (Time.GetTicksMsec() > deadline)
            {
                var stuck = exhausting.Where(entry => !FinishedExhaust(entry)).Select(entry => entry.Face).ToArray();
                var names = string.Join(", ", stuck.Select(face => face.Model?.Id.Entry ?? "?"));
                GD.PushWarning($"[PvP Test] Exhaust animation did not release {names}; releasing it.");
                // The tests fail on it: a three-second stall is otherwise easy to miss.
                NativePowerHost.Failures.Add($"exhaust animation stalled the handoff: {names}");
                // Return the face to its pool before the room is freed: a pooled card freed
                // with the room would later be handed out disposed (NodePool.Get).
                foreach (var face in stuck)
                {
                    face.GetParent()?.RemoveChild(face);
                    NodePool.Free(face);
                }
                exhausting.Clear();
                return;
            }
            await room.ToSignal(room.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private static bool EndDuelTurn(NEndTurnButton __instance)
    {
        if (DuelCombatRoom.IsLingering(__instance))
            return false;
        if (active is not { } input || input.room.Ui.EndTurnButton != __instance)
            return true;
        if (input.endTurnHold() is { } undo)
        {
            if (undo && !input.room.Ui.Hand.InCardPlay)
                input.endTurn();
            return false;
        }
        if (input.AcceptsInput && input.CanEndTurn && input.dispatching is null && !input.room.Ui.Hand.InCardPlay)
            input.endTurn();
        return false;
    }

    private bool CanEndTurn => !PlayingNative && EventsDone && view is { Locked: false, PendingDiscard: 0, ChoosingSlySkill: false } && match?.Outcome == DuelOutcome.InProgress
        && !match.NativeTransactionOpen
        && match.PendingTransformCount(side) == 0 && !room.Ui.Hand.IsInCardSelection
        && NOverlayStack.Instance?.ScreenCount is not > 0 && NCapstoneContainer.Instance?.InUse != true &&
        !NativeDuelPopups.IsInspecting;

    private static bool RefreshDuelEndTurn(NEndTurnButton __instance)
    {
        // The lingering room's button keeps its look (ready icons); the native refresh would read
        // the mounted run's combat.
        if (DuelCombatRoom.IsLingering(__instance))
            return false;
        if (active is not { } input || input.room.Ui.EndTurnButton != __instance)
            return true;
        // The native round is held in its play phase. End Turn is controlled
        // by the two independent PvP commitments and their pending choices.
        __instance.SetEnabled(input.endTurnHold() ?? input.CanEndTurn);
        return false;
    }

    private static bool SkipTutorial(NEndTurnButton __instance, ref bool __result)
    {
        if (active?.room.Ui.EndTurnButton != __instance)
            return true;
        __result = false;
        return false;
    }

    internal void Sync(Duel duel, PlayerSide perspective)
    {
        match = duel;
        side = perspective;
        if (dispatching is not null)
            return;
        view = duel.View(perspective);
        if (DuelCombatRoom.Current is { } stage && stage.LocalPlayer == local)
            NativePlanningSnapshot.SyncUsed(view, stage);
        piles.Energy = view.Energy;
        piles.Stars = view.Stars;
        SyncPile(piles.DrawPile, duel.DrawOrder(side).Reverse().ToArray());
        SyncPile(piles.DiscardPile, duel.InspectDiscardPile(side));
        SyncPile(piles.ExhaustPile, duel.InspectExhaustPile(side));
        SyncPile(piles.Hand, view.Hand);
        var rival = state.Enemies.FirstOrDefault(enemy => enemy.IsPlayer);
        foreach (var holder in room.Ui.Hand.ActiveHolders)
        {
            if (holder.CardModel?.TargetType is TargetType.AnyEnemy or TargetType.AllEnemies)
                holder.CardNode?.SetPreviewTarget(rival);
            holder.UpdateCard();
            var index = IndexOf(holder.CardModel!);
            if (index >= 0)
                holder.TooltipText = view.Hand[index].UnsupportedReason ?? "";
        }
        // Also between mounts: the room open at a clash hears it in the new round, where the last
        // turn's plays (its melodies) no longer count.
        while (piles.TurnNumber < duel.Round)
            piles.IncrementTurnNumber();
        if (!initialized)
        {
            BeginTurn(room.Ui.EndTurnButton, (CombatState)state);
            initialized = true;
        }
        room.Ui.EndTurnButton.RefreshEnabled();
        if ((view.PendingDiscard > 0 || view.ChoosingSlySkill) && !choosingHandCards)
        {
            choosingHandCards = true;
            Callable.From(() => { _ = ChooseHandCards(); }).CallDeferred();
        }
    }

    private void SyncPile(CardPile pile, IReadOnlyList<DuelCard> desired)
    {
        var instances = NativeDuelPiles.For(match!);
        var wanted = desired.Select(spec => instances.Model(spec, library, state, local)).ToArray();
        void Remove(CardPile from, CardModel card)
        {
            if (from == piles.Hand && room.Ui.Hand.GetCardHolder(card) is { } holder)
            {
                var face = holder.CardNode;
                room.Ui.Hand.RemoveCardHolder(holder);
                face?.QueueFree();
            }
            from.RemoveInternal(card);
        }
        foreach (var card in pile.Cards.Where(card => !wanted.Contains(card)).ToArray())
            Remove(pile, card);
        for (var index = 0; index < wanted.Length; index++)
        {
            var card = wanted[index];
            if (index < pile.Cards.Count && ReferenceEquals(card, pile.Cards[index]))
                continue;
            if (card.Pile is { } old)
                Remove(old, card);
            pile.AddInternal(card, index);
            pile.InvokeCardAddFinished();
        }
        for (var index = 0; index < pile.Cards.Count; index++)
        {
            var card = pile.Cards[index];
            var spec = desired[index];
            // The duel owns the lifetime of granted Sly. Mirroring it into
            // Keywords also gives the native inspector its localized hover tip.
            var hasSly = card.Keywords.Contains(CardKeyword.Sly);
            if (spec.Sly && !hasSly)
                card.AddKeyword(CardKeyword.Sly);
            else if (!spec.Sly && hasSly)
                card.RemoveKeyword(CardKeyword.Sly);
            if (pile == piles.Hand)
            {
                if (card is SovereignBlade blade)
                {
                    var damage = library.Get(card.Id.Entry)!.Model.DynamicVars.Damage.BaseValue + view!.Forge;
                    var delta = damage - blade.DynamicVars.Damage.BaseValue;
                    if (delta != 0)
                        blade.AddDamage(delta);
                }
                if (room.Ui.Hand.GetCardHolder(card) is null)
                {
                    var face = NCard.Create(card, ModelVisibility.Visible)
                        ?? throw new InvalidOperationException($"Could not create native hand card {card.Id}.");
                    face.Position = room.Ui.DrawPile.GlobalPosition;
                    room.Ui.Hand.Add(face, index);
                }
            }
        }
    }

    private async Task ChooseHandCards()
    {
        try
        {
            // As natively, a play's hooks (a hosted power hearing its draws) finish before its
            // discard is chosen; the input gate refuses the discard while they run.
            for (var frame = 0; frame < 1200 && active == this && (PlayingNative || !EventsDone); frame++)
                await room.ToSignal(room.GetTree(), SceneTree.SignalName.ProcessFrame);
            if (active != this || view is not { } actor || (!actor.ChoosingSlySkill && actor.PendingDiscard == 0))
                return;
            var grantSly = actor.ChoosingSlySkill;
            var prefs = grantSly
                ? new CardSelectorPrefs(new LocString("cards", "HAND_TRICK.selectionScreenPrompt"), 1)
                : new CardSelectorPrefs(CardSelectorPrefs.DiscardSelectionPrompt, actor.PendingDiscard);
            bool CanGrant(CardModel card)
            {
                var index = IndexOf(card);
                return index >= 0 && index < actor.Hand.Count && actor.Hand[index] is { IsSkill: true, Sly: false };
            }
            var candidates = grantSly ? piles.Hand.Cards.Where(CanGrant).ToArray() : piles.Hand.Cards.ToArray();
            var count = grantSly ? 1 : actor.PendingDiscard;
            var choices = await DuelInputs.Choose(grantSly ? "sly" : "discard", candidates, count, count, card => card.Id.Entry,
                () => room.Ui.Hand.SelectCards(prefs, grantSly ? CanGrant : null, null, NPlayerHand.Mode.SimpleSelect));
            if (active != this)
                return;
            var selected = choices.OrderByDescending(IndexOf).ToArray();
            foreach (var card in selected)
            {
                var index = IndexOf(card);
                dispatching = card;
                if (index < 0)
                {
                    GD.PushWarning($"[PvP Test] Hand choice: {card.Id.Entry} is no longer in the hand.");
                    continue;
                }
                var exhaust = match!.View(side).Hand[index].Exhaust;
                // Recorded already: it applies even while a turn is starting (an auto-played card's discard).
                var result = play(index, PlayMode.Direct);
                if (result?.Success != true)
                    GD.PushWarning($"[PvP Test] Hand choice of {card.Id.Entry} refused: {result?.Message ?? "input closed"} " +
                        $"({inputState?.Invoke() ?? ""})");
                if (result?.Success != true || grantSly)
                    continue;
                if (result.Autoplayed)
                    _ = card.OnEnqueuePlayVfx(card.TargetType == TargetType.AnyEnemy
                        ? state.Enemies.FirstOrDefault(enemy => enemy.IsPlayer) : null);
                MoveFromHand(card, result.Autoplayed && exhaust ? piles.ExhaustPile : piles.DiscardPile);
            }
            // Discards are heard once all are made (Tingsha, Tough Bandages).
            if (!grantSly && DuelCombatRoom.Current is { } current && match is { } duel)
            {
                dispatching = null;
                Sync(duel, side);
                PlayingNative = true;
                PlayResult? heard;
                try { heard = await NativePowerHost.Events(duel, side, current, library); }
                finally { PlayingNative = false; }
                if (active == this && match == duel && heard is not null)
                    nativeCompleted(heard);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { GD.PushError($"[PvP Test] Native hand selection failed: {error}"); }
        finally
        {
            dispatching = null;
            choosingHandCards = false;
            if (active == this && match is not null)
                Sync(match, side);
        }
    }

    internal bool CancelTargeting()
    {
        if (!room.Ui.Hand.InCardPlay)
            return false;
        room.Ui.Hand.CancelAllCardPlay();
        return true;
    }

    public void Dispose()
    {
        if (active == this)
        {
            active = null;
            if (GodotObject.IsInstanceValid(room) && room.IsInsideTree())
                CancelTargeting();
            popups.Dispose();
        }
    }
}
