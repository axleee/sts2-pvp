using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>
/// Lockstep determinism check (STSPVP_LOCKSTEP=1). Two PCs of an online duel each play their
/// own turn first and then apply the opponent's inputs, so they run the two halves of every
/// round in opposite orders. Per duel: session A lets a seeded bot play both sides (Player 1
/// first) and records every input plus a state checksum at each clash; session B replays that
/// log from the same seed with Player 2 first. The checksums must agree at every clash.
/// STSPVP_LOCKSTEP_DUELS (default 6), STSPVP_LOCKSTEP_ROUNDS (default 6), STSPVP_LOCKSTEP_SEED;
/// STSPVP_LOCKSTEP_LOADOUTS=1 gives both sides random Blitz loadouts instead of drafts.
/// </summary>
internal sealed partial class ArenaScreen
{
    private static int EnvInt(string name, int fallback) =>
        int.TryParse(System.Environment.GetEnvironmentVariable(name), out var value) ? value : fallback;

    // A seeded draft for one side: each reward takes one of its cards, or (one in four) is skipped.
    private static IReadOnlyList<string> BotDraft(CardLibrary library, CharacterModel character, int seed, PlayerSide side)
    {
        var offers = library.DraftOffers(character, seed, side);
        var pick = new Random(seed * 17 + (int)side);
        var picks = offers.Select(offer => pick.Next(4) is var option && option < offer.Count ? offer[option] : null).ToArray();
        return DuelDraft.Deck(offers, picks)!;
    }

    // A seeded Blitz run for one side, as it would arrive from the other PC: the starter deck and ten
    // cards of the character, some upgraded or enchanted; eight relics that act in duels, with
    // counters; three potions; what an act left of the HP, scaled by act.
    private static BlitzLoadout BotLoadout(CardLibrary library, CharacterModel character, int seed, PlayerSide side)
    {
        var pick = new Random(seed * 131 + (int)side);
        T Any<T>(IReadOnlyList<T> options) => options[pick.Next(options.Count)];
        var pool = library.DraftPool(character).Values.SelectMany(ids => ids).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        var enchantments = ModelDb.DebugEnchantments.Where(model => !model.GetType().Name.StartsWith("Deprecated") &&
            model.GetType().Namespace?.EndsWith("Mocks") != true).OrderBy(model => model.Id.Entry, StringComparer.Ordinal).ToArray();
        var deck = character.StartingDeck.Select(card => card.Id.Entry).Concat(Enumerable.Range(0, 10).Select(_ => Any(pool))).Select(id =>
        {
            var model = library.Get(id)!.Model;
            var upgrades = model.IsUpgradable && pick.Next(3) == 0 ? 1 : 0;
            var fitting = pick.Next(4) == 0 ? enchantments.Where(enchantment => enchantment.CanEnchant(model) &&
                // Inky needs a target; no event offers it for other cards.
                (enchantment.Id.Entry != "INKY" || model.TargetType is TargetType.AnyEnemy or TargetType.AllEnemies)).ToArray() : [];
            return fitting.Length == 0 ? new BlitzCard(id, upgrades) : new BlitzCard(id, upgrades, Any(fitting).Id.Entry, 1 + pick.Next(3));
        }).ToArray();
        var acting = ModelDb.AllRelics.Where(relic => NativeRelicAdmission.Gap(relic.GetType()) is null &&
                NativeRelicAdmission.ActsInCombat(relic.GetType()) && !NativeRelicAdmission.ModeledStarters.ContainsKey(relic.Id.Entry))
            .GroupBy(relic => relic.Id.Entry).Select(group => group.First()).OrderBy(relic => relic.Id.Entry, StringComparer.Ordinal).ToList();
        var relics = character.StartingRelics.Select(relic => (relic.Id.Entry, State: (string?)null)).ToList();
        for (var count = 0; count < 8; count++)
        {
            var relic = Any(acting);
            acting.Remove(relic);
            var state = string.Join(';', SavedState.Full(relic).Split(';').Where(item => item.EndsWith("=0") && !item.StartsWith("Is"))
                .Select(item => $"{item[..^2]}={pick.Next(2)}"));
            relics.Add((relic.Id.Entry, state.Length == 0 ? null : state));
        }
        var potions = ModelDb.AllPotions.Where(potion => NativePotionAdmission.Usable(potion))
            .Select(potion => potion.Id.Entry).Distinct().OrderBy(id => id, StringComparer.Ordinal).ToArray();
        var (hp, maxHp) = BlitzRules.DuelHealth(character.StartingHp * (4 + pick.Next(7)) / 10, character.StartingHp, seed % 3, pick.Next(5) == 0);
        var loadout = new BlitzLoadout(character.Id.Entry, maxHp, hp, deck, relics.Select(relic => relic.Item1).ToArray(),
            [Any(potions), Any(potions), Any(potions)]) { RelicStates = relics.Select(relic => relic.State).ToArray() };
        return BlitzLoadout.Parse(loadout.Serialize()) ?? throw new InvalidOperationException("The loadout did not survive its message.");
    }

    // Each player model holds a single native Osty for the whole duel (DuelActorAttachments.SetOsty);
    // extra pets made the native Osty HP depend on how often a room was mounted.
    private void RequireSingleOsty(string label)
    {
        foreach (var (side, room) in perspectives)
            foreach (var player in new[] { room.LocalPlayer, room.RivalPlayer })
            {
                var count = player.PlayerCombatState?.Pets
                    .Where(pet => pet.Monster is MegaCrit.Sts2.Core.Models.Monsters.Osty).Distinct().Count() ?? 0;
                if (count > 1)
                    throw new InvalidOperationException($"{label}: P{(int)side + 1}'s room holds {count} Osty pets for one player.");
            }
    }

    private static async Task RunLockstep(Control parent, CardLibrary library)
    {
        var duels = EnvInt("STSPVP_LOCKSTEP_DUELS", 6);
        var rounds = EnvInt("STSPVP_LOCKSTEP_ROUNDS", 6);
        var baseSeed = EnvInt("STSPVP_LOCKSTEP_SEED", 1000);
        var loadouts = EnvInt("STSPVP_LOCKSTEP_LOADOUTS", 0) == 1;
        var folder = System.Environment.GetEnvironmentVariable("STSPVP_LOCKSTEP_DIR");
        var spawnable = library.Entries.Where(entry => entry.Card.IsSupported && !entry.Card.Unplayable &&
            DuelCardExclusions.Reason(entry.Card.Id) is null).Select(entry => entry.Card.Id).ToArray();
        // Faster native animations; presentation only.
        SaveManager.Instance.PrefsSave.FastMode = FastModeType.Fast;
        ArenaScreen? session = null;
        var totalRounds = 0;
        var totalInputs = 0;
        for (var index = 0; index < duels; index++)
        {
            var seed = baseSeed + index;
            var pick = new Random(seed);
            var one = library.Characters[pick.Next(library.Characters.Count)];
            var two = library.Characters[pick.Next(library.Characters.Count)];
            var label = $"duel {index + 1}/{duels} seed {seed} {one.Id.Entry} vs {two.Id.Entry}";
            GD.Print($"[PvP Test] LOCKSTEP {label}: session A (P1 first, bot)");

            session ??= await OpenThroughMenu(parent, one, two);
            // Session A: this PC plays Player 1 (bot); the "other PC" plays Player 2 (bot) through
            // the online flow: its turn runs in its covered room after Player 1 has ended.
            DuelInputs.Reset();
            DuelInputs.UseBot(seed * 7919, PlayerSide.One, PlayerSide.Two);
            var bot = new Random(seed * 31);
            var hostLink = new OnlineDuel(PlayerSide.One, new LoopbackPeer(PlayerSide.One, (arena, _) => arena.PlayBotTurn(bot, spawnable)));
            var draftOne = loadouts ? [] : BotDraft(library, one, seed, PlayerSide.One);
            var draftTwo = loadouts ? [] : BotDraft(library, two, seed, PlayerSide.Two);
            var runOne = loadouts ? BotLoadout(library, one, seed, PlayerSide.One) : null;
            var runTwo = loadouts ? BotLoadout(library, two, seed, PlayerSide.Two) : null;
            if (loadouts)
                GD.Print($"[PvP Test] LOCKSTEP {label}: P1 {runOne}; P2 {runTwo}");
            NativePowerHost.Failures.Clear();
            await session.Restart(one, two, seed, PlayerSide.One, hostLink, draftOne, draftTwo, runOne, runTwo);
            await session.DriveLocal(rounds, () => session.PlayBotTurn(bot, spawnable), replaying: false);
            if (!GodotObject.IsInstanceValid(session.screen) || !session.screen.IsInsideTree() || session.duel is null)
                throw new InvalidOperationException($"The arena closed during {label} (room failure; see the log).");
            session.RequireSingleOsty($"{label} session A");
            var log = DuelInputs.Log.ToList();
            var expected = DuelInputs.Checkpoints.ToList();

            // Session B: the other PC's view. It plays Player 2 from the log; Player 1 replays remotely.
            GD.Print($"[PvP Test] LOCKSTEP {label}: session B (P2 first, replay of {log.Count} inputs)");
            DuelInputs.Reset();
            DuelInputs.Replay(PlayerSide.One, log);
            DuelInputs.Replay(PlayerSide.Two, log);
            var guestLink = new OnlineDuel(PlayerSide.Two, new LoopbackPeer(PlayerSide.Two, (arena, remote) => arena.PlayReplayTurn(remote, false)));
            await session.Restart(one, two, seed, PlayerSide.Two, guestLink, draftOne, draftTwo, runOne, runTwo);
            await session.DriveLocal(int.MaxValue, () => session.PlayReplayTurn(PlayerSide.Two, false), replaying: true);
            if (!GodotObject.IsInstanceValid(session.screen) || !session.screen.IsInsideTree() || session.duel is null)
                throw new InvalidOperationException($"The arena closed during {label} (room failure; see the log).");
            session.RequireSingleOsty($"{label} session B");
            if (NativePowerHost.Failures.Count > 0)
                throw new InvalidOperationException($"Hooks failed in {label}: {string.Join(" | ", NativePowerHost.Failures.Distinct().Take(5))}");
            var actual = DuelInputs.Checkpoints.ToList();

            for (var clash = 0; clash < Math.Max(expected.Count, actual.Count); clash++)
            {
                if (clash < expected.Count && clash < actual.Count && expected[clash].Checksum == actual[clash].Checksum)
                    continue;
                var detail = clash >= expected.Count || clash >= actual.Count
                    ? $"A has {expected.Count} clashes, B has {actual.Count}"
                    : FirstDifference(expected[clash].Dump, actual[clash].Dump);
                if (!string.IsNullOrWhiteSpace(folder))
                {
                    Directory.CreateDirectory(folder);
                    var stem = Path.Combine(folder, $"seed{seed}-clash{clash + 1}");
                    if (clash < expected.Count) File.WriteAllText(stem + "-A.txt", expected[clash].Dump);
                    if (clash < actual.Count) File.WriteAllText(stem + "-B.txt", actual[clash].Dump);
                    File.WriteAllText(Path.Combine(folder, $"seed{seed}-inputs.txt"), DuelInputs.Format(log));
                }
                throw new InvalidOperationException($"Lockstep diverged in {label} at clash {clash + 1}: {detail}");
            }
            GD.Print($"[PvP Test] LOCKSTEP {label}: {expected.Count} clashes agree");
            totalRounds += expected.Count;
            totalInputs += log.Count;
        }
        DuelInputs.Reset();
        GD.Print($"[PvP Test] SMOKE PASS: lockstep {duels} duels, {totalRounds} clashes, {totalInputs} inputs agree in both orders, slowest opponent turn {slowestTurnMs / 1000.0:0.0} s");
    }

    private static string FirstDifference(string a, string b)
    {
        var left = a.Split('\n');
        var right = b.Split('\n');
        var lines = new List<string>();
        for (var index = 0; index < Math.Max(left.Length, right.Length) && lines.Count < 6; index++)
        {
            var x = index < left.Length ? left[index] : "<end>";
            var y = index < right.Length ? right[index] : "<end>";
            if (x != y)
                lines.Add($"A: {x} | B: {y}");
        }
        return string.Join("; ", lines);
    }

    // Waits until no play, choice, presentation or deferred choice of the mounted side is pending.
    private async Task WaitIdle(string doing)
    {
        for (var frame = 0; frame < 2400; frame++)
        {
            await screen.ToSignal(screen.GetTree(), SceneTree.SignalName.ProcessFrame);
            if (duel is not { } match)
                return;
            var view = match.View(side);
            // A hook transaction (turn-start hooks, a 3 s Blessed Antler) must commit before the next input.
            if (!transitioning && !choosingCards && combatInput?.Idle != false && !match.NativeTransactionOpen &&
                view.PendingDiscard == 0 &&
                !view.ChoosingSlySkill && match.PendingTransformCount(side) == 0 &&
                combatRoom?.Host.GlobalUi.Overlays.ScreenCount is not > 0)
            {
                // Two quiet frames: a deferred choice may still be scheduled.
                await screen.ToSignal(screen.GetTree(), SceneTree.SignalName.ProcessFrame);
                await screen.ToSignal(screen.GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!transitioning && !choosingCards && combatInput?.Idle != false &&
                    match.View(side) is { PendingDiscard: 0, ChoosingSlySkill: false } && match.PendingTransformCount(side) == 0)
                    return;
            }
        }
        throw new InvalidOperationException($"P{(int)side + 1} r{duel?.Round} did not settle after {doing}. {Diagnose()}");
    }

    private string Diagnose()
    {
        var view = duel?.View(side);
        return $"[side P{(int)side + 1} round {duel?.Round} outcome {duel?.Outcome} transitioning {transitioning} " +
            $"choosing {choosingCards} inputIdle {combatInput?.Idle} playingNative {combatInput?.PlayingNative} " +
            $"locked {view?.Locked} discard {view?.PendingDiscard} sly {view?.ChoosingSlySkill} " +
            $"transform {duel?.PendingTransformCount(side)} overlays {combatRoom?.Host?.GlobalUi.Overlays.ScreenCount} " +
            $"fade {screen.HasNode("PerspectiveFade")} hud {hud.Visible}]";
    }

    private bool SpawnInput(string cardId)
    {
        var match = duel!;
        if (library.Get(cardId) is not { } entry || !match.AddToHand(side, entry.Card))
            return false;
        DuelInputs.Record(new DuelInput(DuelInputKind.Spawn, side, match.Round, Card: cardId));
        Render("");
        return true;
    }

    // click false: End Turn was already pressed (online: this PC is ready); wait for the turn to end.
    private async Task PressEndTurn(bool click = true)
    {
        var round = duel!.Round;
        var acting = side;
        if (click)
        {
            var button = combatRoom!.Room.Ui.EndTurnButton;
            if (!button.IsEnabled)
                throw new InvalidOperationException($"P{(int)side + 1} r{duel?.Round}: End Turn is disabled.");
            Applying(() =>
            {
                button.ForceClick();
                return true;
            });
        }
        // Online this PC first waits, ready, for the opponent (their whole turn); then 2400 frames.
        var settled = 0;
        for (var frame = 0; frame < 30000 && frame - settled < 2400; frame++)
        {
            await screen.ToSignal(screen.GetTree(), SceneTree.SignalName.ProcessFrame);
            if (duel is null || duel.Outcome != DuelOutcome.InProgress ||
                !transitioning && (side != acting || duel.Round != round))
                return;
            if (WaitingOnReady(acting, round) || commitRound == round)
            {
                settled = frame;
                continue;
            }
            // Blocked after its auto-plays (a discard to make): the caller continues the turn.
            if (!transitioning && !duel.View(acting).Locked && frame - settled > 30)
                return;
        }
        throw new InvalidOperationException($"P{(int)acting + 1} r{round}: the turn did not end. {Diagnose()}");
    }

    // Online test: each PC readies and undoes once in each of the first two rounds.
    internal static bool undoDrill;

    // Plays the local side's turns (bot or log) while the online flow runs the other side's.
    private async Task DriveLocal(int rounds, Func<Task> playTurn, bool replaying)
    {
        var local = online!.Local;
        var idle = 0;
        while (duel is { Outcome: DuelOutcome.InProgress } match && match.Round <= rounds)
        {
            if (side == local && !transitioning && !remoteTurn && !match.View(local).Locked && !WaitingOnReady(local, match.Round))
            {
                if (replaying && !DuelInputs.HasPending(local))
                    break;
                await WaitIdle("the turn start");
                if (duel != match || side != local || match.View(local).Locked || match.Outcome != DuelOutcome.InProgress)
                    continue;
                await playTurn();
                idle = 0;
                continue;
            }
            await NextFrame();
            if (++idle % 600 == 0)
                GD.Print($"[PvP Test] Waiting for the local turn: {Diagnose()} remote {remoteTurn} local P{(int)local + 1}");
            if (idle > 20000)
                throw new InvalidOperationException($"The online flow stalled. {Diagnose()}");
        }
        // The round advances at the clash; its playback and the return to the local room follow.
        for (var frame = 0; frame < 3600 && (transitioning || remoteTurn); frame++)
            await NextFrame();
    }

    /// <summary>One bot turn of the mounted side: spawn two cards, play up to six, end the turn.</summary>
    internal async Task PlayBotTurn(Random bot, string[] spawnable)
    {
        var match = duel!;
        var acting = side;
        var round = match.Round;
        for (var attempt = 0; attempt < 3 && duel == match && match.Outcome == DuelOutcome.InProgress &&
             match.Round == round && side == acting && !match.View(acting).Locked; attempt++)
        {
            await WaitIdle("the turn start");
            if (attempt == 0)
            {
                for (var spawn = 0; spawn < 2; spawn++)
                    SpawnInput(spawnable[bot.Next(spawnable.Length)]);
                await WaitIdle("spawning");
            }
            // A Blitz belt: one potion every other turn or so.
            if (LoadoutFor(acting) is not null && attempt == 0 && bot.Next(2) == 0 &&
                combatRoom!.LocalPlayer.Potions.FirstOrDefault(potion => NativePotionAdmission.Usable(potion) && !NativePotionAdmission.IsAutomatic(potion)) is { } drink)
            {
                var inputs = DuelInputs.Log.Count;
                // Recorded at once when accepted. Applying: the bot also plays the opponent's side.
                Applying(() =>
                {
                    drink.EnqueueManualUse(drink.TargetType == TargetType.AnyEnemy ? combatRoom.RivalPlayer.Creature : null);
                    return true;
                });
                if (DuelInputs.Log.Count == inputs)
                    throw new InvalidOperationException($"P{(int)acting + 1} r{round}: the potion {drink.Id.Entry} was refused. {Diagnose()}");
                await WaitIdle($"drinking {drink.Id.Entry}");
                if (duel != match || match.Outcome != DuelOutcome.InProgress)
                    break;
            }
            var refused = new HashSet<CardModel>(ReferenceEqualityComparer.Instance);
            for (var play = 0; play < 6 && duel == match && match.Outcome == DuelOutcome.InProgress; play++)
            {
                var options = combatInput!.HandCards.Where(card => !refused.Contains(card) && card.CanPlay(out _, out _)).ToArray();
                if (options.Length == 0)
                    break;
                var card = options[bot.Next(options.Length)];
                var targets = new[] { DuelTarget.Rival, DuelTarget.None, DuelTarget.Self, DuelTarget.Pet }
                    .Select(target => (target, creature: combatInput.Target(target)))
                    .Where(option => (option.target == DuelTarget.None) == (option.creature is null) && card.CanPlayTargeting(option.creature))
                    .ToArray();
                if (targets.Length == 0 || !Applying(() => card.TryManualPlay(targets[0].creature)))
                {
                    refused.Add(card);
                    continue;
                }
                await WaitIdle($"playing {card.Id.Entry}");
            }
            if (duel != match || match.Outcome != DuelOutcome.InProgress)
                break;
            await WaitIdle("the plays");
            // Online test: ready, check the icons, take it back, then end the turn for real.
            if (undoDrill && round <= 2 && attempt == 0 && await UndoDrill())
            {
                await PressEndTurn(click: false);
                continue;
            }
            if (online is { } link && link.Peer.Ready.RemoteReady && combatRoom is { } room &&
                DuelReadyDisplay.ShowsIcon(room.Room.Ui.EndTurnButton, link.Remote))
            {
                OpponentIconsSeen++;
                await Shot("opponent-ready");
            }
            await PressEndTurn();
        }
    }
}
