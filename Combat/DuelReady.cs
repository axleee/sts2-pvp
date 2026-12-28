using System;
using System.Collections.Generic;
using System.Linq;

namespace StsPvp.Combat;

public enum ReadyKind { Ready, Unready, Commit }

/// <summary>One end-of-turn readiness message between the two PCs of an online duel.</summary>
public readonly record struct ReadySignal(ReadyKind Kind, int Round, PlayerSide Side);

/// <summary>
/// End-of-turn readiness of an online duel. End Turn marks this PC ready; pressing it again takes
/// that back while the opponent is not also ready. The host decides when both are ready (the
/// commit), so both PCs agree even when an undo crosses the opponent's ready on the wire:
/// <list type="bullet">
/// <item>The host's own ready and undo are final. A client's ready is final once sent; its undo is
/// a request that holds the client (no input) until the host acknowledges it.</item>
/// <item>The host commits when it is ready and has the client's ready. A client undo that arrives
/// after the commit is ignored; the commit reaches the client and wins.</item>
/// <item>Messages for a later round wait until that round starts here.</item>
/// <item>Delivery is reliable and ordered in each direction (Steam / ENet reliable messages).</item>
/// </list>
/// </summary>
public sealed class DuelReady
{
    private readonly bool host;
    private readonly Action<ReadySignal> send;
    private readonly List<ReadySignal> early = [];
    private bool forced;

    public DuelReady(bool host, PlayerSide local, Action<ReadySignal> send, int round = 1)
    {
        this.host = host;
        this.send = send;
        Local = local;
        Round = round;
    }

    public PlayerSide Local { get; }
    public PlayerSide Remote => Local == PlayerSide.One ? PlayerSide.Two : PlayerSide.One;
    public bool IsHost => host;
    public int Round { get; private set; }
    /// <summary>This PC has ended its turn (still shown while an undo waits for the host).</summary>
    public bool LocalReady { get; private set; }
    public bool RemoteReady { get; private set; }
    /// <summary>Both sides are ready for <see cref="Round"/>; the turn ends on both PCs.</summary>
    public bool Committed { get; private set; }
    /// <summary>Client only: an undo the host has not answered yet.</summary>
    public bool UndoPending { get; private set; }
    public bool CanUndo => LocalReady && !Committed && !UndoPending && !forced;
    /// <summary>This PC may still play its turn.</summary>
    public bool CanAct => !LocalReady && !Committed;

    /// <summary>Any readiness changed (for the display).</summary>
    public event Action? Changed;
    /// <summary>Both sides are ready for the round given.</summary>
    public event Action<int>? Commit;
    /// <summary>A new round began here (tests: the stand-in opponent readies).</summary>
    public event Action<int>? RoundStarted;

    public void StartRound(int round)
    {
        if (round <= Round)
            return;
        Round = round;
        LocalReady = RemoteReady = Committed = UndoPending = forced = false;
        var queued = early.Where(signal => signal.Round <= round).ToList();
        early.RemoveAll(signal => signal.Round <= round);
        Changed?.Invoke();
        RoundStarted?.Invoke(round);
        foreach (var signal in queued)
            Receive(signal);
    }

    /// <summary>
    /// This PC ends its turn. <paramref name="final"/>: it cannot be taken back (the turn already
    /// ended by itself). False if already ready or committed.
    /// </summary>
    public bool SetReady(bool final = false)
    {
        if (Committed || LocalReady)
            return false;
        LocalReady = true;
        forced = final;
        send(new ReadySignal(ReadyKind.Ready, Round, Local));
        if (host && RemoteReady)
            DoCommit();
        else
            Changed?.Invoke();
        return true;
    }

    /// <summary>Takes back this PC's ready. On a client it holds until the host answers.</summary>
    public bool Undo()
    {
        if (!CanUndo)
            return false;
        if (host)
            LocalReady = false;
        else
            UndoPending = true;
        send(new ReadySignal(ReadyKind.Unready, Round, Local));
        Changed?.Invoke();
        return true;
    }

    public void Receive(ReadySignal signal)
    {
        if (signal.Round > Round)
        {
            early.Add(signal);
            return;
        }
        if (signal.Round < Round || Committed)
            return;
        switch (signal.Kind)
        {
            case ReadyKind.Commit when !host:
                Committed = LocalReady = RemoteReady = true;
                UndoPending = false;
                Changed?.Invoke();
                Commit?.Invoke(Round);
                break;
            case ReadyKind.Ready when signal.Side == Remote:
                RemoteReady = true;
                if (host && LocalReady)
                    DoCommit();
                else
                    Changed?.Invoke();
                break;
            case ReadyKind.Unready when signal.Side == Remote:
                RemoteReady = false;
                // The host answers the client's undo; the client may play on once it arrives.
                if (host)
                    send(new ReadySignal(ReadyKind.Unready, Round, Remote));
                Changed?.Invoke();
                break;
            case ReadyKind.Unready when signal.Side == Local && !host && UndoPending:
                UndoPending = false;
                LocalReady = false;
                Changed?.Invoke();
                break;
        }
    }

    private void DoCommit()
    {
        Committed = true;
        send(new ReadySignal(ReadyKind.Commit, Round, Local));
        Changed?.Invoke();
        Commit?.Invoke(Round);
    }
}
