using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using StsPvp.Combat;

namespace StsPvp;

internal sealed partial class ArenaScreen
{
    private readonly Dictionary<PlayerSide, DuelCombatRoom> perspectives = [];
    // Native rooms built (not resumed) in this arena; online only the two at the start.
    internal int RoomsBuilt { get; set; }

    // hidden: online, the opponent's room for their replayed turn. The local room then stays on
    // screen (DuelCombatRoom.Linger) and the opponent's mounts out of sight, without a backdrop.
    private void MountPerspective(bool hidden = false)
    {
        // Online both rooms persist (DuelCombatRoom.Linger / Resume); practice frees them.
        SuspendPerspective(linger: online is not null);
        combatRoom = GetPerspective(side);
        combatRoom.Mount(hidden ? remoteSlot : roomSlot, backdrop: !hidden);
        if (!combatRoom.LastMountResumed)
            RoomsBuilt++;
        var ui = combatRoom.Host.GlobalUi;
        // These run controls have no progression state in a stand-alone duel.
        ui.TopBar.Map.Disable();
        ui.TopBar.Map.ProcessMode = Node.ProcessModeEnum.Disabled;
        ui.TopBar.Gold.GetNode<Label>("%GoldLabel").Text = "—";
        ui.TopBar.FloorIcon.GetNode<Label>("%FloorNumLabel").Text = "—";
        ui.TopBar.BossIcon.Hide();
        ui.TopBar.Timer.Hide();

        pileSelection = new NativePileSelection(ui.Overlays);
        // A remounted room still shows last round's ready icons; Render shows this round's.
        if (online is not null)
            DuelReadyDisplay.Apply(combatRoom.Room.Ui.EndTurnButton, false, false, [], animate: false);
        combatInput = new DuelCombatInput(combatRoom.Room, combatRoom.LocalPlayer, library, Play, EndTurn, CanUseCombatInput, NativePlayCompleted,
            EndTurnHold);
        feedback = combatRoom.Feedback ??= new DuelCombatFeedback(combatRoom);
    }

    private DuelCombatRoom GetPerspective(PlayerSide player)
    {
        if (!perspectives.TryGetValue(player, out var perspective))
        {
            perspective = new DuelCombatRoom(CharacterFor(player), CharacterFor(Other(player)), backdrop!,
                $"PVP{(uint)matchSeed:X8}{(int)player + 1}", DraftModels(player), DraftModels(Other(player)),
                replaceDecks: LoadoutFor(player) is not null, localRelics: LoadoutFor(player)?.Relics,
                localPotions: LoadoutFor(player)?.Potions, potionSlots: LoadoutFor(player)?.PotionSlots ?? 3,
                relicStates: LoadoutFor(player)?.RelicStates);
            perspectives.Add(player, perspective);
        }
        return perspective;
    }

    private Task WithNativeSide(PlayerSide player, Func<DuelCombatRoom, Task> action) =>
        GetPerspective(player).WithModels(action);

    private void DetachStage()
    {
        SuspendPerspective();
        // Free every room's nodes (online, the other one lingers) before any run is cleaned up:
        // a run's clean-up updates the screen context, which must not find a stale room.
        foreach (var perspective in perspectives.Values)
            perspective.Suspend();
        foreach (var perspective in perspectives.Values)
            perspective.Dispose();
        perspectives.Clear();
    }

    private void SuspendPerspective(bool linger = false)
    {
        pileSelection?.Cancel();
        pileSelection = null;
        combatInput?.Dispose();
        combatInput = null;
        feedback = null;
        if (linger)
            // The opponent's room waits out of sight; this PC's own stays on screen.
            combatRoom?.Linger(hidden: online is { } link && !ReferenceEquals(combatRoom, perspectives.GetValueOrDefault(link.Local)));
        else
            combatRoom?.Suspend();
        combatRoom = null;
    }

    private async Task Handoff(PlayerSide destination, string message)
    {
        if (!CanUseCombatInput() || destination == side || online is not null)
            return;
        transitioning = true;
        try
        {
            await FadeTo(destination, message);
        }
        catch (Exception error)
        {
            ReportRoomFailure(error);
        }
        finally
        {
            transitioning = false;
        }
    }

    // Rounds whose native turn-start / turn-end power hooks already fired per side.
    private readonly Dictionary<PlayerSide, int> turnStartHooksRound = [];
    private readonly Dictionary<PlayerSide, int> turnEndHooksRound = [];
    // The last clash's events for a side whose post-clash hooks have not run yet.
    private readonly Dictionary<PlayerSide, IReadOnlyList<CombatEvent>> pendingClash = [];
    // Rounds whose end-of-turn auto-plays (Simpleton, Stampede) already ran per side.
    private readonly Dictionary<PlayerSide, int> autoPostPlayRound = [];
    // Auto-plays since the last clear, for the card sweep.
    internal static readonly List<string> AutoPlays = [];

    // The End Turn button (a recorded input). Online, on this PC's side, it is the ready toggle first.
    private void EndTurn()
    {
        if (!PressReady())
            EndTurnCore(manual: true);
    }

    // A play that ends its owner's turn (Void Form): follows from the inputs, not one itself.
    private void EndTurnAutomatically() => EndTurnCore(manual: false);

    // committed: online, both PCs are ready; the turn ends even with the pause menu open.
    private async void EndTurnCore(bool manual, bool committed = false)
    {
        if (committed ? duel is null || transitioning : !CanUseCombatInput())
            return;
        var match = duel!;
        if (committed)
            endedAfterCommit = match.Round;
        combatInput!.CancelTargeting();
        if (match.EndTurnBlocker(side) is { } blocked)
        {
            Render(blocked);
            return;
        }
        if (manual)
            DuelInputs.Record(new DuelInput(DuelInputKind.EndTurn, side, match.Round));

        transitioning = true;
        try
        {
            // Native AutoPostPlay phase, once per round, before the turn-end hooks.
            if (autoPostPlayRound.GetValueOrDefault(side) < match.Round)
            {
                autoPostPlayRound[side] = match.Round;
                await RunAutoPlays(turnStart: false);
                // The turn is ending already.
                NativeDuelExecution.TakeEndTurnRequest();
                if (duel != match || !screen.IsInsideTree())
                    return;
                // An auto-played card can leave a choice (a discard) to finish first.
                if (match.EndTurnBlocker(side) is { } waiting)
                {
                    Render(waiting);
                    return;
                }
            }
            // Native end-of-turn order, once per round: hosted powers'
            // BeforeSideTurnEnd, the duel's flush (orb passives, ethereal
            // exhaust, discard), the flush's events and AfterSideTurnEnd, then
            // the side locks.
            if (turnEndHooksRound.GetValueOrDefault(side) < match.Round)
            {
                turnEndHooksRound[side] = match.Round;
                var before = await NativePowerHost.TurnEndBefore(match, side, combatRoom!, library);
                if (duel != match || !screen.IsInsideTree())
                    return;
                // Turn-end-in-hand cards (Beckon, Toxic) resolve before the hand is flushed.
                if (before is not null)
                    Render(before.Success ? "" : before.Message);
                var inHand = await NativePowerHost.TurnEndInHand(match, side, combatRoom!, library);
                if (duel != match || !screen.IsInsideTree())
                    return;
                // Then BeforeFlush (Slumbering Essence lowers its retained card's cost).
                var flush = await NativePowerHost.BeforeFlush(match, side, combatRoom!, library);
                if (duel != match || !screen.IsInsideTree())
                    return;
                if (flush is { Success: false })
                    inHand = flush;
                if (match.FlushTurn(side) is { } refused)
                {
                    Render(refused);
                    return;
                }
                Render(before is { Success: false } ? before.Message : inHand is { Success: false } ? inHand.Message : "");
                var after = await NativePowerHost.TurnEndAfter(match, side, combatRoom!, library);
                if (duel != match || !screen.IsInsideTree())
                    return;
                if (after is not null)
                    Render(after.Success ? "" : after.Message);
            }
            var result = match.EndTurn(side);
            if (!result.Success)
            {
                Render(result.Message);
                return;
            }
            // Both sides have played the round in full: the state two lockstep PCs must agree on.
            if (result.Progressed)
                DuelInputs.Checkpoint(match, result.ResolvedRound);
            combatRoom!.PlayOrbTurnSounds(true);
            // Online the opponent's End Turn resolves the clash in their hidden room; it is
            // played back once this PC's own room is mounted again.
            var remoteEnded = online is not null && side == online.Remote;
            if (result.Progressed)
            {
                var events = result.Events.Count == 0 ? "No hits." : string.Join("  ·  ", result.Events.Select(FormatEvent));
                history.Enqueue($"Round {result.ResolvedRound}   {events}");
                GD.Print($"[PvP Test] Clash {result.ResolvedRound}: {events}");
                if (history.Count > 4)
                    history.Dequeue();
                if (result.Playback is { } playback && result.Events.Count > 0 && !remoteEnded)
                {
                    hud.Hide();
                    combatRoom!.Room.Ui.Hide();
                    await feedback!.PlayClash(playback, result.ResolvedRound, side);
                }
                // Hosted powers hear the clash's damage before either side can
                // view the new round: this side now (its room is mounted; sync it
                // to the new round first), the other side when it is mounted next.
                if (match.Outcome == DuelOutcome.InProgress && result.Events.Count > 0 && duel == match &&
                    screen.IsInsideTree())
                {
                    pendingClash[Other(side)] = result.Events;
                    Render("");
                    var heard = await NativePowerHost.AfterClash(match, side, combatRoom!, library, result.Events);
                    if (heard is { Success: false })
                        GD.PushError($"[PvP Test] {heard.Message}");
                }
            }
            if (duel != match || !screen.IsInsideTree())
                return;
            if (online is { } link)
            {
                if (side == link.Local)
                {
                    if (match.Outcome != DuelOutcome.InProgress)
                    {
                        hud.Show();
                        Render(result.Message);
                    }
                    else if (!result.Progressed)
                        // The local side is locked: once both are ready, the opponent's turn follows.
                        LocalTurnLocked();
                }
                else
                {
                    await FadeTo(link.Local, match.Outcome != DuelOutcome.InProgress ? result.Message : "",
                        result.Progressed && result.Playback is { } shown && result.Events.Count > 0
                            ? (shown, result.ResolvedRound) : null);
                }
            }
            else if (match.Outcome != DuelOutcome.InProgress)
            {
                hud.Show();
                Render(result.Message);
            }
            else
                await FadeTo(Other(side), "");
        }
        catch (Exception error)
        {
            ReportRoomFailure(error);
        }
        finally
        {
            transitioning = false;
        }
    }

    private async Task FadeTo(PlayerSide destination, string message, (ClashPlayback Playback, int Round)? clash = null)
    {
        // A restart during the fade starts another duel; this fade must not mount into it.
        var match = duel;
        // Online the rooms swap while this PC's own board stays on screen: no fade, no handoff sound.
        var covered = online is not null && cover is not null && GodotObject.IsInstanceValid(cover);
        var hidden = covered && destination != online!.Local;
        var curtain = new ColorRect { Name = "PerspectiveFade", Color = Colors.Black, ZIndex = 1000,
            Modulate = new Color(1, 1, 1, 0) };
        screen.AddChild(curtain);
        curtain.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        async Task Fade(float alpha, double seconds)
        {
            // Still one frame: the swap must not run inside the click that ended the turn (it
            // frees that room's End Turn button while the click is being handled).
            if (covered)
            {
                await screen.ToSignal(screen.GetTree(), SceneTree.SignalName.ProcessFrame);
                return;
            }
            var tween = curtain.CreateTween();
            tween.TweenProperty(curtain, "modulate:a", alpha, seconds);
            await screen.ToSignal(tween, Tween.SignalName.Finished);
        }
        try
        {
            await Fade(1f, 0.15);
            if (combatInput is { } input)
                await input.FinishExhaustAnimations();
            if (duel is null || duel != match || !screen.IsInsideTree())
                return;
            side = destination;
            if (covered)
                FramePhase(hidden ? "mount opponent" : "resume own");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            MountPerspective(hidden);
            if (covered)
                GD.Print($"[PvP Test] {(combatRoom!.LastMountResumed ? "Resumed" : "Mounted")} P{(int)side + 1}'s room" +
                    $"{(hidden ? " (hidden)" : "")} in {clock.ElapsedMilliseconds} ms");
            if (online is null)
                NativeCombatAudio.Handoff(CharacterFor(side));
            if (online is not null && destination == online.Local)
            {
                RestoreReplayMode();
                HideCover();
            }
            if (clash is { } shown)
            {
                FramePhase("clash");
                // The room still shows the state at lock: reveal it and replay the clash here.
                hud.Hide();
                combatRoom!.Room.Ui.Hide();
                await Fade(0f, 0.17);
                await feedback!.PlayClash(shown.Playback, shown.Round, side);
                if (duel is null || duel != match || !screen.IsInsideTree())
                    return;
                combatRoom!.Room.Ui.Show();
                hud.Show();
                Render(message);
            }
            else
            {
                hud.Show();
                Render(message);
                await Fade(0f, 0.17);
            }
        }
        finally
        {
            if (GodotObject.IsInstanceValid(curtain))
                curtain.QueueFree();
        }
        await RunTurnStartHooks();
    }

    // A side's turn starts when it is first shown in a round: the room is
    // synced, visible (for native choices and effects) and still unlocked.
    // No input is taken until they are done, so every PC applies them in the same order.
    private async Task RunTurnStartHooks()
    {
        var match = duel;
        startingTurn = match;
        try
        {
            await StartTurn();
        }
        catch (Exception error)
        {
            // Nobody awaits the first turn: without this a failure would vanish.
            NativePowerHost.Failures.Add($"turn start: {error.Message}");
            GD.PrintErr($"[PvP Test] Turn start failed: {error}");
        }
        finally
        {
            if (startingTurn == match)
                startingTurn = null;
        }
        if (!transitioning && duel is not null && screen.IsInsideTree() && combatRoom is not null)
            combatRoom.Room.Ui.EndTurnButton.RefreshEnabled();
    }

    private async Task StartTurn()
    {
        var match = duel;
        if (match is null || combatRoom is null || !screen.IsInsideTree() || match.Outcome != DuelOutcome.InProgress ||
            match.View(side).Locked || turnStartHooksRound.GetValueOrDefault(side) >= match.Round)
            return;
        turnStartHooksRound[side] = match.Round;
        if (pendingClash.Remove(side, out var clash))
        {
            var heard = await NativePowerHost.AfterClash(match, side, combatRoom, library, clash);
            if (duel != match || combatRoom is null || !screen.IsInsideTree())
                return;
            if (heard is not null)
                Render(heard.Success ? "" : heard.Message);
        }
        // The duel's start (relics: Anchor, Vajra ...) comes before the first turn start.
        if (match.Round == 1)
        {
            var started = await NativePowerHost.CombatStart(match, side, combatRoom, library);
            if (duel != match || combatRoom is null || !screen.IsInsideTree())
                return;
            if (started is not null)
                Render(started.Success ? "" : started.Message);
        }
        var result = await NativePowerHost.TurnStart(match, side, combatRoom, library);
        if (result is not null && duel == match && screen.IsInsideTree())
            Render(result.Success ? "" : result.Message);
        // Native AutoPrePlay phase (Mayhem), after the turn-start hooks.
        if (duel == match && combatRoom is not null && screen.IsInsideTree())
        {
            await RunAutoPlays(turnStart: true);
            // An auto-played card ended the turn (Void Form under Mayhem).
            if (NativeDuelExecution.TakeEndTurnRequest() && duel == match && screen.IsInsideTree())
                Callable.From(EndTurnAutomatically).CallDeferred();
        }
    }

    /// <summary>
    /// Hosted auto-play powers, driven by the duel: Mayhem plays the top card
    /// of the draw pile at turn start; Simpleton (a random cheapest card) and
    /// Stampede (a random Attack) play from the hand at turn end. Each card
    /// resolves as a manual play would at that moment, free as natively.
    /// </summary>
    private async Task RunAutoPlays(bool turnStart)
    {
        if (!turnStart)
        {
            await RunAutoPlayPowers(turnStart: false);
            return;
        }
        var match = duel;
        var room = combatRoom;
        await RunAutoPlayPowers(turnStart: true);
        // Native relic order in the auto-play phase: History Course with it, Whispering Earring last.
        async Task<bool> Ready() => match is not null && room is not null && await ChoicesMade(match, room) &&
            match.Outcome == DuelOutcome.InProgress && !match.View(side).Locked && !NativeDuelExecution.EndTurnRequested;
        void Report(string source, string card, PlayResult? result)
        {
            AutoPlays.Add($"{source}:{card}:{(result?.Success == true ? "ok" : result?.Message ?? "skipped")}");
            GD.Print($"[PvP Test] Auto-play ({source}) {card}: {result?.Message ?? "skipped"}");
            if (duel == match && screen.IsInsideTree())
                Render(result is { Success: false } ? result.Message : "");
        }
        if (!await Ready())
            return;
        var relics = NativePowerHost.ListeningRelics(room!);
        foreach (var relic in relics.OfType<HistoryCourse>())
        {
            if (!await Ready())
                return;
            if (match!.Round == 1 || match.LastRoundAttack(side) is not { } attack)
                continue;
            relic.Flash();
            Report(relic.Id.Entry, attack.Id, await combatInput!.PlayDupe(attack));
        }
        if (match!.Round != 1)
            return;
        foreach (var relic in relics.OfType<WhisperingEarring>())
        {
            relic.Flash();
            DuelInputs.PicksFirst = true;
            try
            {
                for (var played = 0; played < WhisperingEarring.maxCardsToPlay && await Ready() &&
                         combatInput!.FirstPlayable() is { } card; played++)
                    Report(relic.Id.Entry, card.Id.Entry, await combatInput!.AutoPlay(card, spend: true));
                await Ready();
            }
            finally
            {
                DuelInputs.PicksFirst = false;
            }
        }
    }

    // Waits for the choices an auto-played card asked for (a discard, cards to transform).
    // False when the duel moved on meanwhile.
    private async Task<bool> ChoicesMade(Duel match, DuelCombatRoom room)
    {
        bool Here() => duel == match && combatRoom == room && screen.IsInsideTree();
        while (Here() && match.Outcome == DuelOutcome.InProgress && !match.View(side).Locked &&
               (match.EndTurnBlocker(side) is not null || choosingCards || combatInput?.Idle != true))
            await screen.ToSignal(screen.GetTree(), SceneTree.SignalName.ProcessFrame);
        return Here();
    }

    private async Task RunAutoPlayPowers(bool turnStart)
    {
        var match = duel;
        if (match is null || combatRoom is not { } room || combatInput is not { } input)
            return;
        // Cards that auto-play themselves at these phases: Bombardment from the
        // exhaust pile before the Mayhem phase ("Early"); Howl from Beyond from the
        // exhaust pile and I Am Invincible from the top of the draw pile at turn end.
        // Imbued cards auto-play from wherever they are at the first turn (their enchantment's
        // AfterAutoPrePlayPhaseEntered, as natively).
        var imbued = turnStart && match.Round == 1
            ? match.DrawOrder(side).Where(card => card.Enchantment == "IMBUED")
            : Enumerable.Empty<DuelCard>();
        var selfPlays = turnStart
            ? match.InspectExhaustPile(side).Where(card => card.Id == "BOMBARDMENT").Concat(imbued).ToArray()
            : match.InspectExhaustPile(side).Where(card => card.Id == "HOWL_FROM_BEYOND")
                .Concat(match.DrawOrder(side).TakeLast(1).Where(card => card.Id == "I_AM_INVINCIBLE")).ToArray();
        foreach (var spec in selfPlays)
        {
            if (turnStart && !await ChoicesMade(match, room) || duel != match || combatRoom != room ||
                match.Outcome != DuelOutcome.InProgress || match.EndTurnBlocker(side) is not null)
                return;
            var index = match.TakeForAutoPlay(side, spec.InstanceId);
            if (index < 0)
                continue;
            Render("");
            if (room.LocalPlayer.PlayerCombatState!.Hand.Cards.ElementAtOrDefault(index) is not { } self)
                continue;
            var played = await input.AutoPlay(self);
            AutoPlays.Add($"{spec.Id}:{(played?.Success == true ? "ok" : played?.Message ?? "skipped")}");
            GD.Print($"[PvP Test] Auto-play ({spec.Id}): {played?.Message ?? "skipped"}");
            if (duel == match && screen.IsInsideTree())
                Render(played is { Success: false } ? played.Message : "");
        }
        var powers = room.LocalPlayer.Creature.Powers
            .Where(power => turnStart ? power is MayhemPower : power is SimpletonPower or StampedePower).ToArray();
        foreach (var power in powers)
        {
            for (var count = 0; count < power.Amount; count++)
            {
                if (turnStart && !await ChoicesMade(match, room) || duel != match || combatRoom != room ||
                    match.Outcome != DuelOutcome.InProgress || match.EndTurnBlocker(side) is not null)
                    return;
                var hand = room.LocalPlayer.PlayerCombatState!.Hand;
                CardModel? card;
                if (power is MayhemPower)
                {
                    var index = match.TakeForAutoPlay(side);
                    if (index < 0)
                        break;
                    Render("");
                    card = hand.Cards.ElementAtOrDefault(index);
                }
                else
                {
                    var rng = room.LocalPlayer.RunState.Rng.CombatCardSelection;
                    var playable = hand.Cards.Where(item => !item.Keywords.Contains(CardKeyword.Unplayable)).ToArray();
                    card = power is StampedePower
                        ? rng.NextItem(playable.Where(item => item.Type == CardType.Attack).ToList())
                        : playable.GroupBy(item => item.EnergyCost.CostsX ? int.MaxValue : item.EnergyCost.GetResolved())
                            .OrderBy(group => group.Key).FirstOrDefault() is { } cheapest ? rng.NextItem(cheapest) : null;
                }
                if (card is null)
                    break;
                var title = power.Id.Entry;
                var result = await input.AutoPlay(card);
                AutoPlays.Add($"{title}:{card.Id.Entry}:{(result?.Success == true ? "ok" : result?.Message ?? "skipped")}");
                GD.Print($"[PvP Test] Auto-play ({title}) {card.Id.Entry}: {result?.Message ?? "skipped"}");
                if (duel == match && screen.IsInsideTree())
                    Render(result is { Success: false } ? result.Message : "");
            }
        }
    }

    private IReadOnlyList<string> DraftFor(PlayerSide player) => player == PlayerSide.One ? firstDraft : secondDraft;

    // The native run decks (the top bar's deck view): the Blitz run's deck, or the drafted cards
    // on top of the starter deck.
    private IEnumerable<CardModel> DraftModels(PlayerSide player) =>
        (player == PlayerSide.One ? firstLoadout : secondLoadout) is { } run
            ? run.DuelDeck(out _).Select(card =>
            {
                var model = CardLibrary.Upgraded(library.Get(card.Id)!.Model, card.Upgrades, card.State);
                if (card.Enchantment is { } enchantment)
                    NativeModels.Enchant(model, enchantment, card.EnchantmentAmount);
                return model;
            })
            : DraftFor(player).Select(id => library.Get(id)!.Model);

    private BlitzLoadout? LoadoutFor(PlayerSide player) => player == PlayerSide.One ? firstLoadout : secondLoadout;

    private static readonly System.Reflection.FieldInfo TurnNumberField =
        HarmonyLib.AccessTools.Field(typeof(MegaCrit.Sts2.Core.Entities.Players.PlayerCombatState), "<TurnNumber>k__BackingField");

    /// <summary>
    /// The duel's round bonus: what the side's listening relics add to its hand draw and max
    /// energy (Bag of Preparation, Ring of the Drake, energy relics), read from its native room as
    /// the round begins, with the native turn number set to that round.
    /// </summary>
    private RoundBonus RelicRoundBonus(PlayerSide player, int round)
    {
        var room = GetPerspective(player);
        var relics = NativePowerHost.ListeningRelics(room)
            .Where(relic => NativePowerHost.Overrides(relic.GetType(), NativePowerHost.RoundModifierHooks)).ToArray();
        if (relics.Length == 0)
            return default;
        if (room.LocalPlayer.PlayerCombatState is null && !room.WithModels(_ => Task.CompletedTask).IsCompleted)
            throw new InvalidOperationException("The native room did not set up its models.");
        var owner = room.LocalPlayer;
        var state = owner.PlayerCombatState!;
        var turn = state.TurnNumber;
        TurnNumberField.SetValue(state, round);
        try
        {
            const decimal draw = 5m, energy = 3m;
            var bonus = new RoundBonus((int)relics.Sum(relic => relic.ModifyHandDraw(owner, draw) - draw),
                (int)relics.Sum(relic => relic.ModifyMaxEnergy(owner, energy) - energy));
            if (bonus != default)
                GD.Print($"[PvP Test] P{(int)player + 1} round {round} relics: draw {bonus.Draw:+0;-0;0}, energy {bonus.Energy:+0;-0;0}");
            return bonus;
        }
        finally
        {
            TurnNumberField.SetValue(state, turn);
        }
    }

    private CharacterModel CharacterFor(PlayerSide player) =>
        player == PlayerSide.One ? firstCharacter! : secondCharacter!;
}
