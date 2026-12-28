using System.Globalization;
using Godot;
using StsPvp.Combat;

namespace StsPvp;

// Potion: Instance is the belt slot, Card the potion's id.
internal enum DuelInputKind { Spawn, Play, Choice, EndTurn, Potion }

// Where a played card points: nothing, the rival, the player itself, or its own pet (Osty).
internal enum DuelTarget { None, Rival, Self, Pet }

/// <summary>
/// One player action in a duel. An online duel exchanges these: each PC applies the
/// other side's inputs in that side's room, in order. Choices are indices into the
/// candidate list the choice point offered, which both PCs build identically.
/// </summary>
internal sealed record DuelInput(DuelInputKind Kind, PlayerSide Side, int Round, long Instance = 0,
    DuelTarget Target = DuelTarget.None, string? Card = null, int[]? Picks = null)
{
    public override string ToString() => Kind switch
    {
        DuelInputKind.Spawn => $"P{(int)Side + 1} r{Round} spawn {Card}",
        DuelInputKind.Play => $"P{(int)Side + 1} r{Round} play {Instance} {Card} -> {Target}",
        DuelInputKind.Choice => $"P{(int)Side + 1} r{Round} choice [{string.Join(",", Picks ?? [])}] {Card}",
        DuelInputKind.Potion => $"P{(int)Side + 1} r{Round} potion slot {Instance} {Card} -> {Target}",
        _ => $"P{(int)Side + 1} r{Round} end turn"
    };
}

/// <summary>
/// Records every input of the current duel and routes choices. A choice is answered by
/// the player's UI (live), a seeded bot (lockstep test), the sweep's first-pick rule, or the
/// next recorded input of that side (replay); every answer is recorded.
/// </summary>
internal static class DuelInputs
{
    internal enum Source { Live, FirstPick, Bot, Replay }

    // Who answers each side's choices. Live for normal play.
    private static readonly Dictionary<PlayerSide, Source> sources = [];
    private static readonly Dictionary<PlayerSide, Queue<DuelInput>> pending = [];
    internal static readonly List<DuelInput> Log = [];
    // Clash checkpoints: round -> engine state checksum (and dump for diagnosis).
    internal static readonly List<(int Round, string Checksum, string Dump)> Checkpoints = [];
    internal static Random? Bot { get; private set; }
    internal static Func<(PlayerSide Side, int Round)>? Context { get; set; }

    // Every recorded input and clash checksum (an online peer sends the local side's).
    internal static event Action<DuelInput>? Recorded;
    internal static event Action<int, string>? Checkpointed;
    // Waits one frame (set by the arena) and reports a broken link while waiting for the opponent.
    internal static Func<Task>? NextFrame { get; set; }
    internal static Func<string?>? Failure { get; set; }

    /// <summary>
    /// Choices of an auto-play that picks for its player (Whispering Earring): the first cards
    /// offered, as many as allowed. Every PC picks the same, so none is recorded.
    /// </summary>
    internal static bool PicksFirst { get; set; }

    internal static Source SourceFor(PlayerSide side) => sources.GetValueOrDefault(side, Source.Live);

    internal static void Reset()
    {
        sources.Clear();
        pending.Clear();
        endTurnTaken.Clear();
        finishedLogs.Clear();
        Log.Clear();
        Checkpoints.Clear();
        Bot = null;
        PicksFirst = false;
    }

    internal static void UseBot(int seed, params PlayerSide[] sides)
    {
        Bot = new Random(seed);
        foreach (var side in sides)
            sources[side] = Source.Bot;
    }

    internal static void UseFirstPick(PlayerSide side) => sources[side] = Source.FirstPick;

    internal static void Replay(PlayerSide side, IEnumerable<DuelInput> inputs)
    {
        sources[side] = Source.Replay;
        pending[side] = new Queue<DuelInput>(inputs.Where(input => input.Side == side));
        finishedLogs.Add(side);
    }

    // Sides replaying a finished log: nothing more arrives. The round after its last clash can still
    // open with a choice (Tools of the Trade), which the log cannot answer.
    private static readonly HashSet<PlayerSide> finishedLogs = [];

    // The opponent's inputs arrive over the network while the duel runs.
    internal static void ReplayLive(PlayerSide side)
    {
        sources[side] = Source.Replay;
        pending[side] = new Queue<DuelInput>();
    }

    internal static void Enqueue(DuelInput input)
    {
        if (!pending.TryGetValue(input.Side, out var queue))
            pending[input.Side] = queue = new Queue<DuelInput>();
        queue.Enqueue(input);
    }

    /// <summary>The side's next input, waiting for it to arrive (an online opponent may still be playing).</summary>
    internal static async Task<DuelInput> NextAsync(PlayerSide side, int timeoutFrames = int.MaxValue)
    {
        for (var frame = 0; !HasPending(side); frame++)
        {
            if (Failure?.Invoke() is { } failed)
                throw new OperationCanceledException(failed);
            if (frame >= timeoutFrames || NextFrame is null)
                throw new InvalidOperationException($"Replay of P{(int)side + 1} ran out of inputs.");
            await NextFrame();
        }
        return pending[side].Peek();
    }

    internal static bool HasPending(PlayerSide side) => pending.TryGetValue(side, out var queue) && queue.Count > 0;

    /// <summary>
    /// The side's turn of <paramref name="round"/> has arrived in full: its End Turn is queued or
    /// was already applied (an opponent who leaves after that has given everything the clash needs).
    /// </summary>
    internal static bool TurnArrived(PlayerSide side, int round) => endTurnTaken.GetValueOrDefault(side) >= round ||
        pending.TryGetValue(side, out var queue) && queue.Any(input => input.Kind == DuelInputKind.EndTurn && input.Round == round);

    private static readonly Dictionary<PlayerSide, int> endTurnTaken = [];

    internal static DuelInput? Peek(PlayerSide side) =>
        pending.TryGetValue(side, out var queue) && queue.Count > 0 ? queue.Peek() : null;

    internal static DuelInput Next(PlayerSide side, DuelInputKind expected)
    {
        if (!pending.TryGetValue(side, out var queue) || queue.Count == 0)
            throw new InvalidOperationException($"Replay of P{(int)side + 1} ran out of inputs; expected {expected}.");
        var input = queue.Dequeue();
        if (input.Kind != expected)
            throw new InvalidOperationException($"Replay of P{(int)side + 1} expected {expected}, the log has {input}.");
        if (input.Kind == DuelInputKind.EndTurn)
            endTurnTaken[side] = input.Round;
        return input;
    }

    internal static void Record(DuelInput input)
    {
        Log.Add(input);
        Recorded?.Invoke(input);
        if (Bot is not null || sources.Count > 0)
            GD.Print($"[PvP Test] INPUT {input}");
    }

    internal static void Checkpoint(Duel match, int round)
    {
        if (sources.Count == 0)
            return;
        var dump = match.StateDump();
        Checkpoints.Add((round, match.StateChecksum(), dump));
        GD.Print($"[PvP Test] CHECKPOINT r{round} {Checkpoints[^1].Checksum}");
        Checkpointed?.Invoke(round, Checkpoints[^1].Checksum);
    }

    /// <summary>
    /// Answers a choice among <paramref name="candidates"/> (between min and max picks) for the
    /// acting side, then records it. <paramref name="ui"/> is the live answer.
    /// </summary>
    internal static async Task<IReadOnlyList<T>> Choose<T>(string label, IReadOnlyList<T> candidates, int min, int max,
        Func<T, string> describe, Func<Task<IEnumerable<T>>> ui)
    {
        var (side, round) = Context?.Invoke() ?? (PlayerSide.One, 0);
        min = Math.Clamp(min, 0, candidates.Count);
        max = Math.Clamp(Math.Max(max, min), 0, candidates.Count);
        if (PicksFirst)
            return candidates.Take(max).ToArray();
        int[] picks;
        switch (SourceFor(side))
        {
            case Source.Replay when finishedLogs.Contains(side) && !HasPending(side):
            case Source.FirstPick:
                picks = Enumerable.Range(0, Math.Max(min, Math.Min(1, max))).ToArray();
                break;
            case Source.Replay:
                await NextAsync(side, 3600);
                picks = Next(side, DuelInputKind.Choice).Picks ?? [];
                if (picks.Any(index => (uint)index >= (uint)candidates.Count))
                    throw new InvalidOperationException(
                        $"Replay choice [{string.Join(",", picks)}] is outside the {candidates.Count} candidates.");
                break;
            case Source.Bot:
                var count = Bot!.Next(min, max + 1);
                picks = Enumerable.Range(0, candidates.Count).OrderBy(_ => Bot.Next()).Take(count).Order().ToArray();
                break;
            default:
                var chosen = (await ui()).ToList();
                picks = chosen.Select(item => IndexOf(candidates, item)).Where(index => index >= 0).ToArray();
                break;
        }
        var result = picks.Select(index => candidates[index]).ToArray();
        Record(new DuelInput(DuelInputKind.Choice, side, round, Picks: picks,
            Card: $"{label} {picks.Length}/{candidates.Count} {string.Join("+", result.Select(describe))}"));
        return result;
    }

    private static int IndexOf<T>(IReadOnlyList<T> items, T item)
    {
        for (var index = 0; index < items.Count; index++)
            if (ReferenceEquals(items[index], item) || Equals(items[index], item))
                return index;
        return -1;
    }

    internal static string Format(IEnumerable<DuelInput> inputs) =>
        string.Join("\n", inputs.Select(input => input.ToString()));

    internal static string Hex(long value) => value.ToString("X", CultureInfo.InvariantCulture);
}
