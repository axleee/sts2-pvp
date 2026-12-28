using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using MegaCrit.Sts2.addons.mega_text;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>
/// An online duel (or its local test). This PC plays <see cref="OnlineDuel.Local"/> in its own
/// room. Once the local side has ended its turn, the opponent's turn for that round is replayed
/// in their room, mounted behind a cover, and their End Turn resolves the clash; the clash is
/// then played back in the local room. Both PCs therefore apply the same inputs, each with its
/// own side first; the lockstep check proves the result does not depend on that order.
/// </summary>
internal sealed partial class ArenaScreen
{
    private OnlineDuel? online;
    private Control? cover;
    private bool remoteTurn;
    private bool failing;

    internal bool IsOnline => online is not null;
    internal bool RemoteTurnRunning => remoteTurn;
    internal PlayerSide? LocalSide => online?.Local;

    private void AttachOnline(OnlineDuel? duelLink)
    {
        DetachReady();
        online?.Peer.Dispose();
        online = duelLink;
        remoteTurn = false;
        failing = false;
        leftNoted = false;
        replayStarved = false;
        leftAt = 0;
        FailureMessage = null;
        HideCover();
        if (online is null)
        {
            ShowRemoteCursors();
            return;
        }
        // Quick PvP keeps the lobby (and its co-op cursor sharing) through the duel: the
        // opponent's mouse would hover over this board, showing where they point. Hidden while
        // the duel runs.
        if (NGame.Instance?.RemoteCursorContainer is { Visible: true } cursors)
        {
            cursors.Visible = false;
            cursorsHidden = true;
        }
        AttachReady();
        // The caller configures who answers each side (live/bot/replay); see DuelInputs.
        DuelInputs.NextFrame = NextFrame;
        DuelInputs.Failure = () => online?.Peer.Failure;
    }

    private async Task NextFrame() => await screen.ToSignal(screen.GetTree(), SceneTree.SignalName.ProcessFrame);

    // Pumps the connection and ends the duel when the link fails.
    private void OnlineFrame()
    {
        // No duel while the arena closes (or a test restarts it): nothing left to fail.
        if (online is not { } link || duel is null)
            return;
        SampleFrame();
        link.Peer.Update();
        if (link.Peer.Failure is { } failure && !failing && !FinishesWithoutPeer(link))
        {
            Fail(failure);
            return;
        }
        if (!failing && online is not null)
            ReadyFrame();
    }

    /// <summary>Why the online duel ended early (a broken link or replay); null while it runs or once decided.</summary>
    internal string? FailureMessage { get; private set; }

    private void Fail(string failure)
    {
        if (failing)
            return;
        failing = true;
        FailureMessage = failure;
        GD.Print($"[PvP Test] Online duel ended: {failure}");
        HideCover();
        if (online?.ShowErrors != false)
            ShowError(screen.GetParent() ?? screen, failure);
        Close();
    }

    // The opponent's connection closed, but nothing more is needed from them: the duel is decided
    // (its result stands, and stays on screen), or their whole turn arrived and its clash can still
    // resolve here. Anything else (a desync, a replay that ran out of inputs) ends the duel.
    private bool leftNoted;
    private bool replayStarved;

    private ulong leftAt;

    private bool FinishesWithoutPeer(OnlineDuel link)
    {
        if (!link.Peer.Disconnected || replayStarved || duel is not { } match)
            return false;
        if (leftAt == 0)
            leftAt = Time.GetTicksMsec();
        // A last clash that has not resolved well after the opponent left is waiting on them after all.
        var finishes = match.Outcome != DuelOutcome.InProgress ||
            DuelInputs.TurnArrived(link.Remote, match.Round) && Time.GetTicksMsec() - leftAt < 20000;
        if (finishes && !leftNoted)
        {
            leftNoted = true;
            GD.Print($"[PvP Test] {link.Peer.RemoteName} left; the duel {(match.Outcome != DuelOutcome.InProgress ? "was decided" : "finishes its last clash")}");
        }
        return finishes;
    }

    private void DetachOnline()
    {
        if (online is null)
            return;
        DetachReady();
        online.Peer.Dispose();
        online = null;
        DuelInputs.NextFrame = null;
        DuelInputs.Failure = null;
        ShowRemoteCursors();
    }

    private bool cursorsHidden;

    private void ShowRemoteCursors()
    {
        if (cursorsHidden && NGame.Instance?.RemoteCursorContainer is { } cursors && GodotObject.IsInstanceValid(cursors))
            cursors.Visible = true;
        cursorsHidden = false;
    }

    // While the opponent's turn replays in their hidden room, this PC's own room stays on screen
    // and keeps animating (DuelCombatRoom.Linger); this transparent cover only takes the pointer,
    // with a small note under the End Turn button.
    private void ShowCover()
    {
        if (cover is not null && GodotObject.IsInstanceValid(cover))
            return;
        var blocker = new Control
        {
            Name = "OpponentCover",
            ZIndex = 1001,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        screen.AddChild(blocker);
        blocker.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        if (combatRoom?.Room.Ui.EndTurnButton is { } button && GodotObject.IsInstanceValid(button))
        {
            var note = ArenaStyle.Label("Resolving…", 20, ArenaStyle.Gold);
            note.Name = "Text";
            note.HorizontalAlignment = HorizontalAlignment.Center;
            note.AddThemeConstantOverride("outline_size", 6);
            note.AddThemeColorOverride("font_outline_color", Colors.Black);
            blocker.AddChild(note);
            var rect = button.GetGlobalRect();
            note.Size = new Vector2(Mathf.Max(rect.Size.X, 160f), 28f);
            note.GlobalPosition = new Vector2(rect.GetCenter().X - note.Size.X / 2f, rect.Position.Y + rect.Size.Y + 4f);
            var pulse = note.CreateTween().SetLoops();
            pulse.TweenProperty(note, "modulate:a", 0.45f, 0.7);
            pulse.TweenProperty(note, "modulate:a", 1f, 0.7);
        }
        cover = blocker;
    }

    internal static int LiveBoardChecks;

    // Online test: while the opponent's turn replays, the own room is the one on screen and it
    // keeps moving (creatures, intents, backdrop): two frames apart, the board area differs.
    private async Task CheckLiveBoard(OnlineDuel link)
    {
        if (!undoDrill || DisplayServer.GetName() == "headless")
            return;
        var local = GetPerspective(link.Local);
        Require(!remoteSlot.Visible && GodotObject.IsInstanceValid(local.Host) && local.Host.IsVisibleInTree() &&
            local.LocalActor.CanProcess(), "The own room is not on screen and live during the opponent's turn.");
        Require(screen.GetNodeOrNull<Control>("OpponentCover") is { } blocker && blocker is not TextureRect,
            "The opponent's turn is not covered by the pointer blocker.");
        Image Board()
        {
            using var frame = screen.GetViewport().GetTexture().GetImage();
            var size = frame.GetSize();
            // Between the top bar and the hand / End Turn row.
            return frame.GetRegion(new Rect2I(0, size.Y * 15 / 100, size.X, size.Y * 55 / 100));
        }
        var first = Board();
        for (var frame = 0; frame < 12; frame++)
            await NextFrame();
        var second = Board();
        var changed = 0;
        for (var y = 0; y < first.GetHeight(); y += 3)
            for (var x = 0; x < first.GetWidth(); x += 3)
            {
                var a = first.GetPixel(x, y);
                var b = second.GetPixel(x, y);
                if (Mathf.Abs(a.R - b.R) + Mathf.Abs(a.G - b.G) + Mathf.Abs(a.B - b.B) > 0.03f)
                    changed++;
            }
        Require(changed > 20, $"The own board did not move during the opponent's turn ({changed} samples changed).");
        LiveBoardChecks++;
        GD.Print($"[PvP Test] ONLINE live board during the opponent's turn: {changed} samples changed");
    }

    private Action? restoreReplayMode;

    private void RestoreReplayMode()
    {
        var restore = restoreReplayMode;
        restoreReplayMode = null;
        restore?.Invoke();
    }

    private void HideCover()
    {
        if (cover is not null && GodotObject.IsInstanceValid(cover))
            cover.QueueFree();
        cover = null;
    }

    // After the local side locked: the opponent's turn, behind the cover.
    private async void PlayRemoteTurn()
    {
        if (online is not { } link || duel is not { } match || match.Outcome != DuelOutcome.InProgress || remoteTurn)
            return;
        remoteTurn = true;
        FramePhase("settle");
        // Let this PC's own end of turn (the hand going to the discard pile) settle first.
        for (var frame = 0; frame < 20 && duel == match; frame++)
            await NextFrame();
        if (duel != match || online != link)
        {
            remoteTurn = false;
            return;
        }
        RefreshReady();
        // The run timer has no place in a duel (the native top bar can show it again).
        combatRoom?.Host.GlobalUi.TopBar.Timer.Hide();
        combatInput?.CancelTargeting();
        ShowCover();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var prefs = SaveManager.Instance.PrefsSave;
        var speed = prefs.FastMode;
        var settings = SaveManager.Instance.SettingsSave;
        // The opponent's room plays silently and at once; nobody sees it. Speed and sound come
        // back as soon as this PC's room is mounted again for the clash (FadeTo).
        restoreReplayMode = () =>
        {
            GD.Print($"[PvP Test] Opponent's turn applied in {clock.ElapsedMilliseconds} ms");
            slowestTurnMs = Math.Max(slowestTurnMs, clock.ElapsedMilliseconds);
            prefs.FastMode = speed;
            NGame.Instance?.AudioManager.SetSfxVol(settings.VolumeSfx);
        };
        try
        {
            NGame.Instance?.AudioManager.SetSfxVol(0);
            prefs.FastMode = FastModeType.Instant;
            transitioning = true;
            try
            {
                await FadeTo(link.Remote, "");
            }
            finally
            {
                transitioning = false;
            }
            GD.Print($"[PvP Test] Opponent's room mounted in {clock.ElapsedMilliseconds} ms (round {match.Round})");
            if (duel == match && match.Outcome == DuelOutcome.InProgress && side == link.Remote)
            {
                // Mid-replay: the own board, still live, under the cover. (Test reads of the
                // screen are slow; they are left out of the frame times.)
                framePhase = null;
                await CheckLiveBoard(link);
                await Shot("resolving");
                FramePhase("replay");
                await link.Peer.PlayRemoteTurn(this, link.Remote);
            }
            GD.Print($"[PvP Test] Opponent's turn replayed in {clock.ElapsedMilliseconds} ms (round {match.Round})");
        }
        catch (OperationCanceledException)
        {
            // The link failed while the replay still needed the opponent; OnlineFrame closes the duel.
            replayStarved = true;
        }
        catch (Exception error)
        {
            GD.PushError($"[PvP Test] The opponent's turn failed: {error}");
            if (!failing && online is not null)
                Fail($"The opponent's turn could not be applied. {error.GetBaseException().Message}");
        }
        finally
        {
            RestoreReplayMode();
            remoteTurn = false;
            ReportFrames(match.Round - 1);
        }
    }

    // Frame times from the commit to the end of the clash, by phase (online smoothness check).
    private ulong lastFrameUsec;
    private string? framePhase;
    private readonly List<(double Ms, string Phase)> frameTimes = [];

    private void FramePhase(string phase) => framePhase = online is null ? null : phase;

    private void SampleFrame()
    {
        var now = Time.GetTicksUsec();
        if (framePhase is not null && lastFrameUsec > 0)
            frameTimes.Add(((now - lastFrameUsec) / 1000.0, framePhase));
        lastFrameUsec = now;
    }

    internal static double SlowestResolvingFrameMs;
    // The longest "Resolving…" wait of this session, for the tests.
    private static long slowestTurnMs;

    private void ReportFrames(int round)
    {
        framePhase = null;
        if (frameTimes.Count == 0)
            return;
        // An unfocused window runs at 30 fps (33 ms); a hitch is well above that.
        var slow = frameTimes.Where(frame => frame.Ms > 50).ToArray();
        var worst = frameTimes.MaxBy(frame => frame.Ms);
        SlowestResolvingFrameMs = Math.Max(SlowestResolvingFrameMs, worst.Ms);
        GD.Print($"[PvP Test] Frames round {round}: {frameTimes.Count}, worst {worst.Ms:0} ms ({worst.Phase}), " +
            $"over 50 ms: {(slow.Length == 0 ? "none" : string.Join(", ", slow.Select(frame => $"{frame.Ms:0} ({frame.Phase})")))}");
        frameTimes.Clear();
    }

    /// <summary>
    /// Plays one turn of <paramref name="player"/> from its recorded or received inputs, in its
    /// mounted room, until that turn has ended.
    /// </summary>
    internal async Task PlayReplayTurn(PlayerSide player, bool waitForInputs)
    {
        var match = duel!;
        var round = match.Round;
        while (duel == match && match.Outcome == DuelOutcome.InProgress && match.Round == round && side == player &&
               !match.View(player).Locked)
        {
            await WaitIdle("the opponent's last input");
            if (duel != match || match.Outcome != DuelOutcome.InProgress || match.Round != round || side != player ||
                match.View(player).Locked)
                break;
            var input = waitForInputs ? await DuelInputs.NextAsync(player) : DuelInputs.Peek(player)
                ?? throw new InvalidOperationException($"Replay: P{(int)player + 1} has no inputs left in round {round}.");
            if (framePhase is not null)
                FramePhase($"replay {input.Kind} {input.Card}");
            await ApplyInput(player, input);
        }
    }

    private T Applying<T>(Func<T> action)
    {
        applyingRemote = true;
        try
        {
            return action();
        }
        finally
        {
            applyingRemote = false;
        }
    }

    private async Task ApplyInput(PlayerSide acting, DuelInput input)
    {
        var match = duel!;
        if (input.Round != match.Round)
            throw new InvalidOperationException($"Replay: next input {input} is not for round {match.Round}.");
        switch (input.Kind)
        {
            case DuelInputKind.Spawn:
                DuelInputs.Next(acting, DuelInputKind.Spawn);
                if (!SpawnInput(input.Card!))
                    throw new InvalidOperationException($"Replay could not apply {input}.");
                await WaitIdle("spawning");
                break;
            case DuelInputKind.Play:
                DuelInputs.Next(acting, DuelInputKind.Play);
                if (!Applying(() => combatInput!.Replay(input)))
                    throw new InvalidOperationException($"Replay: {input} was refused.");
                await WaitIdle($"playing {input.Card}");
                break;
            case DuelInputKind.EndTurn:
                DuelInputs.Next(acting, DuelInputKind.EndTurn);
                await PressEndTurn();
                break;
            case DuelInputKind.Potion:
                DuelInputs.Next(acting, DuelInputKind.Potion);
                if (!Applying(() => combatInput!.ReplayPotion(input)))
                    throw new InvalidOperationException($"Replay: {input} was refused.");
                await WaitIdle($"using {input.Card}");
                break;
            default:
                // A choice opened by a deferred call (a hook after the play): give it time to open.
                for (var frame = 0; frame < 120 && ReferenceEquals(DuelInputs.Peek(acting), input); frame++)
                    await NextFrame();
                if (ReferenceEquals(DuelInputs.Peek(acting), input))
                    throw new InvalidOperationException($"Replay: {input} has no open choice to answer.");
                await WaitIdle("a choice");
                break;
        }
    }
}
