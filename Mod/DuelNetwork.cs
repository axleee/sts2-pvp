using Godot;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Transport;
using StsPvp.Combat;

namespace StsPvp;

// Network messages of an online duel. The game registers INetMessage types found in mods
// (MessageTypes.Initialize), so these travel over the native Steam / ENet connection.

/// <summary>One recorded player input (<see cref="DuelInput"/>).</summary>
public struct DuelInputMessage : INetMessage
{
    public int kind, side, round, target;
    public long instance;
    public string? card;
    public int[]? picks;

    public bool ShouldBroadcast => false;
    public NetTransferMode Mode => NetTransferMode.Reliable;
    public LogLevel LogLevel => LogLevel.Debug;
    public bool ShouldBuffer => true;

    internal static DuelInputMessage From(DuelInput input) => new()
    {
        kind = (int)input.Kind, side = (int)input.Side, round = input.Round, target = (int)input.Target,
        instance = input.Instance, card = input.Card, picks = input.Picks
    };

    internal readonly DuelInput ToInput() => new((DuelInputKind)kind, (PlayerSide)side, round, instance,
        (DuelTarget)target, card, picks);

    public void Serialize(PacketWriter writer)
    {
        writer.WriteInt(kind);
        writer.WriteInt(side);
        writer.WriteInt(round);
        writer.WriteInt(target);
        writer.WriteLong(instance);
        writer.WriteBool(card is not null);
        if (card is not null)
            writer.WriteString(card);
        writer.WriteInt(picks?.Length ?? -1);
        foreach (var pick in picks ?? [])
            writer.WriteInt(pick);
    }

    public void Deserialize(PacketReader reader)
    {
        kind = reader.ReadInt();
        side = reader.ReadInt();
        round = reader.ReadInt();
        target = reader.ReadInt();
        instance = reader.ReadLong();
        card = reader.ReadBool() ? reader.ReadString() : null;
        var count = reader.ReadInt();
        picks = count < 0 ? null : Enumerable.Range(0, count).Select(_ => reader.ReadInt()).ToArray();
    }
}

/// <summary>The engine state checksum after a clash; both PCs must agree.</summary>
public struct DuelCheckpointMessage : INetMessage
{
    public int round;
    public string checksum;

    public bool ShouldBroadcast => false;
    public NetTransferMode Mode => NetTransferMode.Reliable;
    public LogLevel LogLevel => LogLevel.Debug;
    public bool ShouldBuffer => true;

    public void Serialize(PacketWriter writer)
    {
        writer.WriteInt(round);
        writer.WriteString(checksum ?? "");
    }

    public void Deserialize(PacketReader reader)
    {
        round = reader.ReadInt();
        checksum = reader.ReadString();
    }
}

/// <summary>End-of-turn readiness (<see cref="DuelReady"/>): ready, undo, or the host's commit.</summary>
public struct DuelReadyMessage : INetMessage
{
    public int kind, round, side;

    public bool ShouldBroadcast => false;
    public NetTransferMode Mode => NetTransferMode.Reliable;
    public LogLevel LogLevel => LogLevel.Debug;
    public bool ShouldBuffer => true;

    internal static DuelReadyMessage From(ReadySignal signal) =>
        new() { kind = (int)signal.Kind, round = signal.Round, side = (int)signal.Side };

    internal readonly ReadySignal ToSignal() => new((ReadyKind)kind, round, (PlayerSide)side);

    public void Serialize(PacketWriter writer)
    {
        writer.WriteInt(kind);
        writer.WriteInt(round);
        writer.WriteInt(side);
    }

    public void Deserialize(PacketReader reader)
    {
        kind = reader.ReadInt();
        round = reader.ReadInt();
        side = reader.ReadInt();
    }
}

/// <summary>A player's draft picks, one per reward ("" = skipped); see <see cref="DuelDraft"/>.</summary>
public struct DuelDraftMessage : INetMessage
{
    public string[] picks;

    public bool ShouldBroadcast => false;
    public NetTransferMode Mode => NetTransferMode.Reliable;
    public LogLevel LogLevel => LogLevel.Debug;
    public bool ShouldBuffer => true;

    public void Serialize(PacketWriter writer)
    {
        writer.WriteInt(picks?.Length ?? 0);
        foreach (var pick in picks ?? [])
            writer.WriteString(pick ?? "");
    }

    public void Deserialize(PacketReader reader)
    {
        var count = reader.ReadInt();
        picks = Enumerable.Range(0, count).Select(_ => reader.ReadString()).ToArray();
    }
}

/// <summary>
/// Blitz PvP match traffic outside the duels (<see cref="BlitzMatch"/>): run started, arrived at
/// an act's duel, loadouts, results. <see cref="text"/> carries the kind's payload.
/// </summary>
public struct BlitzMessage : INetMessage
{
    public int kind, act, value;
    public string text;

    public bool ShouldBroadcast => false;
    public NetTransferMode Mode => NetTransferMode.Reliable;
    public LogLevel LogLevel => LogLevel.Debug;
    public bool ShouldBuffer => true;

    public void Serialize(PacketWriter writer)
    {
        writer.WriteInt(kind);
        writer.WriteInt(act);
        writer.WriteInt(value);
        writer.WriteString(text ?? "");
    }

    public void Deserialize(PacketReader reader)
    {
        kind = reader.ReadInt();
        act = reader.ReadInt();
        value = reader.ReadInt();
        text = reader.ReadString();
    }
}

/// <summary>
/// The other PC of a duel. The arena plays the local side; the peer supplies the remote side's
/// turn, carries the local inputs and checksums across, and reports a broken link.
/// </summary>
internal interface IDuelPeer : IDisposable
{
    string? Failure { get; }
    /// <summary>The failure is the opponent's connection closing (not a desync or a broken replay).</summary>
    bool Disconnected { get; }
    string RemoteName { get; }
    /// <summary>Clashes whose checksums both PCs have compared and agreed on.</summary>
    int AgreedRounds { get; }
    /// <summary>End-of-turn readiness of both PCs; the turn ends on both once it commits.</summary>
    DuelReady Ready { get; }
    /// <summary>Plays the remote side's turn in its mounted room; returns once that turn ended.</summary>
    Task PlayRemoteTurn(ArenaScreen arena, PlayerSide remote);
    /// <summary>Called every frame while the duel runs (pumps the connection).</summary>
    void Update();
}

// ShowErrors: the arena reports a failed link in a dialog; Blitz PvP reports it on its own overlay.
internal sealed record OnlineDuel(PlayerSide Local, IDuelPeer Peer, bool ShowErrors = true)
{
    internal PlayerSide Remote => Local == PlayerSide.One ? PlayerSide.Two : PlayerSide.One;
}

/// <summary>
/// Test stand-in for the other PC: its turn comes from a bot or a recorded log, and it is ready
/// from the start of every round, so this PC's End Turn commits at once.
/// </summary>
internal sealed class LoopbackPeer : IDuelPeer
{
    private readonly Func<ArenaScreen, PlayerSide, Task> playRemoteTurn;

    internal LoopbackPeer(PlayerSide local, Func<ArenaScreen, PlayerSide, Task> playRemoteTurn)
    {
        this.playRemoteTurn = playRemoteTurn;
        Ready = new DuelReady(true, local, _ => { });
        Ready.RoundStarted += round => Ready.Receive(new ReadySignal(ReadyKind.Ready, round, Ready.Remote));
        Ready.Receive(new ReadySignal(ReadyKind.Ready, Ready.Round, Ready.Remote));
    }

    public string? Failure => null;
    public bool Disconnected => false;
    public string RemoteName => "Opponent";
    public int AgreedRounds => int.MaxValue;
    public DuelReady Ready { get; }
    public Task PlayRemoteTurn(ArenaScreen arena, PlayerSide remote) => playRemoteTurn(arena, remote);
    public void Update() { }
    public void Dispose() { }
}

/// <summary>
/// The other PC over the game's own connection (Steam P2P or ENet). Local inputs and clash
/// checksums are sent as they are recorded; remote inputs queue up for replay in the remote room.
/// </summary>
internal sealed class NetDuelPeer : IDuelPeer
{
    private readonly INetGameService net;
    private readonly PlayerSide local;
    private readonly Dictionary<int, string> localSums = [];
    private readonly Dictionary<int, string> remoteSums = [];
    private bool disposed;

    // A Blitz PvP match keeps the connection for its next acts; Quick PvP closes it with the duel.
    private readonly bool keepConnection;

    internal NetDuelPeer(INetGameService service, PlayerSide localSide, string remoteName, bool keepConnection = false)
    {
        net = service;
        this.keepConnection = keepConnection;
        local = localSide;
        RemoteName = remoteName;
        net.RegisterMessageHandler<DuelInputMessage>(OnInput);
        net.RegisterMessageHandler<DuelCheckpointMessage>(OnCheckpoint);
        net.RegisterMessageHandler<DuelReadyMessage>(OnReady);
        net.RegisterMessageHandler<DuelDraftMessage>(OnDraft);
        net.Disconnected += OnDisconnected;
        // The host (Player 1) decides when both are ready.
        Ready = new DuelReady(localSide == PlayerSide.One, localSide, signal =>
        {
            if (!disposed && net.IsConnected)
                net.SendMessage(DuelReadyMessage.From(signal));
        });
        DuelInputs.Recorded += Send;
        DuelInputs.Checkpointed += OnLocalCheckpoint;
    }

    public string? Failure { get; private set; }
    public bool Disconnected { get; private set; }
    public string RemoteName { get; }
    public int AgreedRounds { get; private set; }
    public DuelReady Ready { get; }

    /// <summary>The opponent's draft picks (null = skipped), once they pressed Begin Fight.</summary>
    internal IReadOnlyList<string?>? RemoteDraft { get; private set; }

    internal void SendDraft(IReadOnlyList<string?> picks)
    {
        if (!disposed && net.IsConnected)
            net.SendMessage(new DuelDraftMessage { picks = picks.Select(pick => pick ?? "").ToArray() });
    }

    private void OnDraft(DuelDraftMessage message, ulong sender)
    {
        RemoteDraft = message.picks.Select(pick => pick.Length == 0 ? null : pick).ToArray();
        GD.Print($"[PvP Test] Draft from the opponent: {RemoteDraft.Count(pick => pick is not null)} cards");
    }

    public Task PlayRemoteTurn(ArenaScreen arena, PlayerSide remote) => arena.PlayReplayTurn(remote, waitForInputs: true);

    public void Update()
    {
        if (!disposed && net.IsConnected)
            net.Update();
    }

    private void Send(DuelInput input)
    {
        if (input.Side == local && net.IsConnected)
            net.SendMessage(DuelInputMessage.From(input));
    }

    private void OnInput(DuelInputMessage message, ulong sender)
    {
        var input = message.ToInput();
        if (input.Side != local)
            DuelInputs.Enqueue(input);
    }

    private void OnReady(DuelReadyMessage message, ulong sender)
    {
        var signal = message.ToSignal();
        GD.Print($"[PvP Test] Ready from the opponent: {signal}");
        Ready.Receive(signal);
    }

    private void OnLocalCheckpoint(int round, string checksum)
    {
        localSums[round] = checksum;
        if (net.IsConnected)
            net.SendMessage(new DuelCheckpointMessage { round = round, checksum = checksum });
        Compare(round);
    }

    private void OnCheckpoint(DuelCheckpointMessage message, ulong sender)
    {
        remoteSums[message.round] = message.checksum;
        Compare(message.round);
    }

    private void Compare(int round)
    {
        if (localSums.TryGetValue(round, out var mine) && remoteSums.TryGetValue(round, out var theirs) && mine == theirs)
        {
            AgreedRounds++;
            GD.Print($"[PvP Test] ONLINE clash {round} agrees ({mine})");
        }
        else if (localSums.TryGetValue(round, out mine) && remoteSums.TryGetValue(round, out theirs))
        {
            Failure ??= $"The duel went out of sync after round {round}.";
            GD.PushError($"[PvP Test] Desync after round {round}: local {mine}, remote {theirs}");
            // The local state at that clash, for a diff against the other PC's (same file name there).
            if (DuelInputs.Checkpoints.LastOrDefault(point => point.Round == round) is { Dump: { Length: > 0 } dump })
                try
                {
                    var path = System.IO.Path.Combine(Godot.OS.GetUserDataDir(), $"desync-r{round}-{mine}.txt");
                    System.IO.File.WriteAllText(path, dump);
                    GD.Print($"[PvP Test] Desync state written to {path}");
                }
                catch (Exception error) { GD.PushWarning($"[PvP Test] Desync dump failed: {error.Message}"); }
        }
    }

    private void OnDisconnected(NetErrorInfo info)
    {
        if (Failure is null)
            Disconnected = true;
        Failure ??= $"{RemoteName} left the duel.";
        GD.Print($"[PvP Test] Duel connection closed: {info}");
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        DuelInputs.Recorded -= Send;
        DuelInputs.Checkpointed -= OnLocalCheckpoint;
        net.UnregisterMessageHandler<DuelInputMessage>(OnInput);
        net.UnregisterMessageHandler<DuelCheckpointMessage>(OnCheckpoint);
        net.UnregisterMessageHandler<DuelReadyMessage>(OnReady);
        net.UnregisterMessageHandler<DuelDraftMessage>(OnDraft);
        net.Disconnected -= OnDisconnected;
        if (!keepConnection && net.IsConnected)
            net.Disconnect(NetError.Quit);
    }
}
