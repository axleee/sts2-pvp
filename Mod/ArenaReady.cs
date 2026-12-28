using Godot;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>
/// Online End Turn, as in co-op: End Turn marks this PC ready (button darkened, its character
/// icon above it, no more plays); pressing it again takes that back unless the opponent is ready
/// too. Once both are ready (<see cref="DuelReady"/>, decided by the host) the local turn really
/// ends: the native end-of-turn runs, then the opponent's turn replays in their hidden room and
/// the clash plays here.
/// </summary>
internal sealed partial class ArenaScreen
{
    // The round whose commit still has to end the local turn here.
    private int? commitRound;
    // The round whose local End Turn ran after its commit (a blocked end, such as a discard
    // left by a turn-end auto-play, is finished with a normal End Turn press).
    private int endedAfterCommit;

    private DuelReady? Readiness => online?.Peer.Ready;

    private void AttachReady()
    {
        commitRound = null;
        endedAfterCommit = 0;
        if (Readiness is not { } ready)
            return;
        ready.Changed += RefreshReady;
        ready.Commit += OnCommit;
    }

    private void DetachReady()
    {
        if (Readiness is not { } ready)
            return;
        ready.Changed -= RefreshReady;
        ready.Commit -= OnCommit;
    }

    // The local side is mounted and this round's readiness applies to it.
    private bool ReadyApplies(out DuelReady ready)
    {
        ready = Readiness!;
        return online is { } link && duel is { } match && side == link.Local && ready.Round == match.Round;
    }

    /// <summary>This PC is ready and waiting: no plays, End Turn only undoes.</summary>
    private bool ReadyHeld => ReadyApplies(out var ready) && ready.LocalReady && endedAfterCommit != ready.Round;

    // For DuelCombatInput: null = the normal End Turn; otherwise whether "undo" can be pressed.
    private bool? EndTurnHold() => ReadyHeld ? Readiness!.CanUndo : null;

    private void OnCommit(int round)
    {
        commitRound = round;
        GD.Print($"[PvP Test] Both ready: round {round} commits");
    }

    private void SyncReadyRound()
    {
        if (Readiness is { } ready && duel is { Outcome: DuelOutcome.InProgress } match && ready.Round < match.Round)
            ready.StartRound(match.Round);
    }

    /// <summary>Online End Turn on the local side: ready, undo, or (after the commit) the real end.</summary>
    private bool PressReady()
    {
        if (!ReadyApplies(out var ready))
            return false;
        var match = duel!;
        if (ready.Committed)
        {
            // Finishing a turn end that stopped for a choice.
            EndTurnCore(manual: true, committed: true);
            return true;
        }
        if (ready.LocalReady)
        {
            if (ready.Undo())
                GD.Print($"[PvP Test] End Turn undone (round {match.Round})");
            RefreshReady();
            return true;
        }
        if (!CanUseCombatInput())
            return true;
        if (match.EndTurnBlocker(side) is { } blocked)
        {
            Render(blocked);
            return true;
        }
        combatInput?.CancelTargeting();
        ready.SetReady();
        GD.Print($"[PvP Test] Ready (round {match.Round})");
        RefreshReady();
        return true;
    }

    // The local turn ended by itself (Void Form): ready for good; the commit follows.
    private void LocalTurnLocked()
    {
        if (Readiness is not { } ready)
            return;
        SyncReadyRound();
        if (ready.Committed)
            Callable.From(PlayRemoteTurn).CallDeferred();
        else
        {
            ready.SetReady(final: true);
            RefreshReady();
        }
    }

    // Each frame: a commit ends the local turn once nothing else is running.
    private void ReadyFrame()
    {
        SyncReadyRound();
        if (commitRound is not { } round || duel is not { } match || online is not { } link)
            return;
        if (match.Round != round || match.Outcome != DuelOutcome.InProgress)
        {
            commitRound = null;
            return;
        }
        if (side != link.Local || transitioning || remoteTurn || choosingCards || combatInput?.PlayingNative == true)
            return;
        commitRound = null;
        if (match.View(side).Locked)
            PlayRemoteTurn();
        else
            EndTurnCore(manual: true, committed: true);
    }

    private void RefreshReady()
    {
        if (combatRoom is not { } room || !GodotObject.IsInstanceValid(room.Room))
            return;
        var button = room.Room.Ui.EndTurnButton;
        var shown = new List<(PlayerSide, MegaCrit.Sts2.Core.Models.CharacterModel)>();
        var dark = false;
        var undo = false;
        if (ReadyApplies(out var ready))
        {
            dark = ready.LocalReady;
            undo = dark && !ready.Committed;
            foreach (var player in new[] { PlayerSide.One, PlayerSide.Two })
                if (player == ready.Local ? ready.LocalReady : ready.RemoteReady)
                    shown.Add((player, CharacterFor(player)));
        }
        DuelReadyDisplay.Apply(button, dark, undo, shown);
        button.RefreshEnabled();
    }

    // Test driver: this PC is ready and waits for the opponent or the commit.
    private bool WaitingOnReady(PlayerSide acting, int round) =>
        online is { } link && acting == link.Local && Readiness is { LocalReady: true } ready && ready.Round == round &&
        duel is { } match && match.Round == round && !match.View(acting).Locked;

    /// <summary>
    /// Online test: press End Turn, then undo it, while the opponent is not ready. Returns true when
    /// the turn ended anyway (the opponent readied first, so the commit won).
    /// </summary>
    internal async Task<bool> UndoDrill()
    {
        if (!ReadyApplies(out var ready) || ready.RemoteReady)
        {
            GD.Print("[PvP Test] ONLINE undo drill skipped (opponent already ready)");
            return false;
        }
        var round = ready.Round;
        combatRoom!.Room.Ui.EndTurnButton.ForceClick();
        await NextFrame();
        if (!ready.LocalReady)
            throw new InvalidOperationException("End Turn did not mark this PC ready.");
        Require(DuelReadyDisplay.ShowsIcon(combatRoom.Room.Ui.EndTurnButton, ready.Local), "No ready icon over End Turn.");
        await Shot("ready");
        if (ready.Committed)
        {
            GD.Print("[PvP Test] ONLINE undo drill: committed at once (opponent was ready)");
            return true;
        }
        combatRoom.Room.Ui.EndTurnButton.ForceClick();
        for (var frame = 0; frame < 600 && ready.Round == round && ready.LocalReady && !ready.Committed; frame++)
            await NextFrame();
        if (ready.Committed)
        {
            GD.Print("[PvP Test] ONLINE undo drill: the opponent's ready won (commit)");
            return true;
        }
        Require(!ready.LocalReady && !DuelReadyDisplay.ShowsIcon(combatRoom.Room.Ui.EndTurnButton, ready.Local),
            "Undo did not clear the ready state.");
        UndosAccepted++;
        GD.Print($"[PvP Test] ONLINE undo drill: undo accepted (round {round})");
        return false;
    }

    internal static int UndosAccepted;
    internal static int OpponentIconsSeen;
    private static string? shotFolder;
    private static readonly HashSet<string> shotsTaken = [];

    // Online test captures (STSPVP_ONLINE_SHOTS): each name once per run.
    private async Task Shot(string name)
    {
        shotFolder ??= System.Environment.GetEnvironmentVariable("STSPVP_ONLINE_SHOTS") ?? "";
        if (shotFolder.Length == 0 || !shotsTaken.Add(name))
            return;
        Directory.CreateDirectory(shotFolder);
        // Let the icons finish animating in.
        for (var frame = 0; frame < 20; frame++)
            await NextFrame();
        var stem = Path.Combine(shotFolder, $"online-{(online?.Local == PlayerSide.One ? "host" : "client")}-{name}");
        // The End Turn button and the icons above it, enlarged.
        var area = combatRoom?.Room.Ui.EndTurnButton is { } button && GodotObject.IsInstanceValid(button)
            ? button.GetGlobalRect().Grow(60f) : (Rect2?)null;
        await Capture(screen, stem + ".png", area, stem + "-button.png");
    }
}
