using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Runs;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>
/// Two-PC Blitz PvP check on one machine (STSPVP_ONLINE=host|client with STSPVP_ONLINE_MODE=blitz,
/// both launched with -fastmp): the host opens Quick PvP > Host Blitz, the client joins, both pick
/// and ready up, and both PCs start their native Blitz runs. The menu (and the smoke's anchor in it)
/// goes away when a run starts, so the driver waits on NGame, which lives for the whole process.
/// </summary>
internal sealed partial class ArenaScreen
{
    private static async Task RunBlitzTest(Control parent, string role)
    {
        try
        {
            var host = role == "host";
            var select = await JoinPvpLobby(parent, host, blitz: true);
            Require(select.IsBlitz, "The lobby is not a Blitz PvP lobby.");
            var mine = host ? "IRONCLAD" : "SILENT";
            select.Choose(select.Buttons.First(button => !button.IsRandom && button.Character.Id.Entry == mine), PlayerSide.One);
            await WaitFor(parent, () => select.First?.Id.Entry == "IRONCLAD" && select.Second?.Id.Entry == "SILENT" &&
                select.Ready.IsEnabled ? select : null, 3600, "both picks");
            if (System.Environment.GetEnvironmentVariable("STSPVP_ONLINE_SHOTS") is { Length: > 0 } selectShots)
            {
                await Frames(parent, 30);
                await Capture(parent, Path.Combine(selectShots, $"blitz-{role}-select.png"));
            }
            select.Ready.ForceClick();
            GD.Print($"[PvP Test] ONLINE {role}: blitz ready");

            var game = NGame.Instance ?? throw new InvalidOperationException("No game node.");
            var match = await WaitFor(game, () => BlitzMatch.Current, 3600, "the Blitz match");
            await WaitFor(game, () => match.LocalFingerprint is not null && match.RemoteFingerprint is not null ? match : null,
                3600, "both Blitz runs");
            Require(match.Failure is null, match.Failure ?? "");
            Require(match.LocalFingerprint == match.RemoteFingerprint,
                $"The runs differ: {match.LocalFingerprint} / {match.RemoteFingerprint}.");
            var run = RunManager.Instance.DebugOnlyGetState() ?? throw new InvalidOperationException("No native run.");
            Require(run.GameMode == GameMode.Blitz && run.Players.Count == 1, "The local run is not a singleplayer Blitz.");
            Require(match.Local == (host ? PlayerSide.One : PlayerSide.Two), "Wrong local side.");
            Require(run.Players[0].Character.Id.Entry == mine, $"The run plays {run.Players[0].Character.Id.Entry}.");
            CheckDuelCardRewards(run.Players[0]);
            // Ancients and events offer only relics that work in the duel.
            Require(!NativeModels.Relic("PAELS_EYE")!.IsAllowed(run) && NativeModels.Relic("PAPER_PHROG")!.IsAllowed(run),
                "The match's relic offers do not follow what the duel supports.");
            await Frames(game, 120);
            Require(match.Net.IsConnected && match.Failure is null, "The match connection closed during the run.");
            if (System.Environment.GetEnvironmentVariable("STSPVP_ONLINE_SHOTS") is { Length: > 0 } runShots)
                await Capture(game, Path.Combine(runShots, $"blitz-{role}-run.png"));
            GD.Print($"[PvP Test] ONLINE {role}: blitz runs agree ({match.LocalFingerprint})");
            await PlayBlitzMatch(game, match, role);
            GD.Print($"[PvP Test] SMOKE PASS: blitz {role}, {match.DuelsFought} duels, score {match.Score}");
            // Give the other PC time to see this one's messages before it disconnects.
            await Frames(game, 240);
        }
        catch (Exception error)
        {
            GD.PushError($"[PvP Test] SMOKE FAIL: {error}");
        }
        finally
        {
            if (System.Environment.GetEnvironmentVariable("STSPVP_SMOKE_EXIT") == "1")
                NGame.Instance?.GetTree().Quit();
        }
    }

    /// <summary>
    /// B3: each act jumps to the node before the boss and proceeds (or, for the PC named by
    /// STSPVP_BLITZ_DEATH, dies in act 1's first fight); a seeded bot plays every duel; the run
    /// comes back at the boss with its rewards (a relic for the winner) until a side has two wins.
    /// </summary>
    private static async Task PlayBlitzMatch(NGame game, BlitzMatch match, string role)
    {
        var shots = System.Environment.GetEnvironmentVariable("STSPVP_ONLINE_SHOTS");
        var deathAct = System.Environment.GetEnvironmentVariable("STSPVP_BLITZ_DEATH") == role ? 0 : -1;
        var seed = EnvInt("STSPVP_ONLINE_SEED", 77) + (role == "host" ? 0 : 5000);
        var bot = new Random(seed * 31);
        var spawnable = BlitzMatch.Library.Entries.Where(entry => entry.Card.IsSupported && !entry.Card.Unplayable &&
            DuelCardExclusions.Reason(entry.Card.Id) is null).Select(entry => entry.Card.Id).ToArray();
        for (var act = 0; ; act++)
        {
            var state = await WaitFor(game, () => match.Phase == BlitzPhase.Running && !RunManager.Instance.IsChangingRooms &&
                NRun.Instance is not null && RunManager.Instance.DebugOnlyGetState() is { } run && run.CurrentActIndex == act ? run : null,
                3600, $"the act {act + 1} run");
            await Frames(game, 30);
            var runMaxHp = state.Players[0].Creature.MaxHp;
            // What the act left: a wounded run.
            var runHp = Math.Max(1, runMaxHp * 3 / 4 - (role == "host" ? 0 : 7));
            var points = ((BlitzActMap)state.Map).GetMapPoints();
            if (act == deathAct)
            {
                var monster = points.First(point => point.PointType == MapPointType.Monster);
                await RunManager.Instance.EnterMapCoordDebug(monster.coord, RoomType.Monster, MapPointType.Monster, showTransition: false);
                await WaitFor(game, () => CombatManager.Instance.IsInProgress ? state : null, 1800, "the fatal fight");
                await Frames(game, 60);
                GD.Print($"[PvP Test] ONLINE {role}: dying in act {act + 1}");
                await CreatureCmd.Kill([state.Players[0].Creature], null, force: true);
            }
            else
            {
                if (act == 0 && role == "host")
                {
                    UpgradeDeckCards(state.Players[0], 2);
                    GiveRunItems(state.Players[0]);
                }
                var rest = points.Last(point => point.PointType == MapPointType.RestSite);
                await RunManager.Instance.EnterMapCoordDebug(rest.coord, RoomType.RestSite, MapPointType.RestSite, showTransition: false);
                await Frames(game, 30);
                state.Players[0].Creature.SetCurrentHpInternal(runHp);
                RunManager.Instance.Proceed();
            }

            var arena = await WaitFor(game, () => match.Phase == BlitzPhase.Dueling && ArenaScreen.Active is { Outcome: not null } open
                ? open : null, 7200, $"the act {act + 1} duel");
            var local = match.Local;
            DuelInputs.UseBot(seed * 7919 + act, local);
            await Frames(game, 30);
            var mine = match.LocalLoadout!;
            var view = arena.duel!.View(local);
            var cards = view.Hand.Count + view.DrawCount + view.DiscardCount + view.ExhaustCount;
            Require(cards == mine.DuelDeck(out _).Count, $"The duel deck has {cards} cards; the run's has {mine.DuelDeck(out _).Count}.");
            Require(view.MaxHealth == mine.MaxHp && view.Health == mine.Hp,
                $"The duel starts at {view.Health}/{view.MaxHealth}; the loadout says {mine.Hp}/{mine.MaxHp}.");
            // The act's leftover HP (1 after a death), scaled by act; tests may assume another max HP.
            var testHp = EnvInt("STSPVP_BLITZ_DUEL_HP", 0);
            var assumedMax = testHp > 0 ? testHp : runMaxHp;
            var assumedHp = testHp > 0 ? Math.Max(1, runHp * testHp / runMaxHp) : runHp;
            var expectedHealth = BlitzRules.DuelHealth(assumedHp, assumedMax, act, act == deathAct);
            Require((mine.Hp, mine.MaxHp) == expectedHealth,
                $"The act {act + 1} duel is at {mine.Hp}/{mine.MaxHp}; a run at {runHp}/{runMaxHp} should bring {expectedHealth}.");
            CheckUpgradedDuelCards(arena, local, mine);
            // C2: in act 1 Player 1 gains 3 max HP in the duel (as from Feed), on both PCs before any
            // input; the run gets it back.
            const int maxHpBonus = 3;
            if (act == 0)
                arena.duel!.AddMaxHealthForTesting(PlayerSide.One, maxHpBonus);
            var fought = arena.duel!;
            // And a bonus card reward (as from The Hunt), unless Player 1 is the one who died.
            if (act == 0 && System.Environment.GetEnvironmentVariable("STSPVP_BLITZ_DEATH") != "host")
                fought.AddCardRewardForTesting(PlayerSide.One);
            // C3-C5: the host's act 1 relic, enchanted card and potion are in the duel; it uses the
            // potion before its first play (the client replays the recorded use).
            if (act == 0 && role == "host" && act != deathAct)
                await UseRunItems(game, arena, local, mine);
            GD.Print($"[PvP Test] ONLINE {role}: act {act + 1} duel with {cards} cards at {view.Health}/{view.MaxHealth}");
            if (shots is { Length: > 0 })
                await Capture(game, Path.Combine(shots, $"blitz-{role}-duel{act + 1}.png"));
            // The match closes a decided duel's arena on its own, possibly in the middle of a bot turn:
            // wait for the result, not for the bot loop.
            var drive = arena.DriveLocal(60, () => arena.PlayBotTurn(bot, spawnable), replaying: false);
            await WaitFor(game, () => match.DuelsFought == act + 1 || drive.IsFaulted ? match : null, 20000, $"the act {act + 1} result");
            if (match.DuelsFought != act + 1)
                throw new InvalidOperationException($"The act {act + 1} duel's bot failed.", drive.Exception);
            GD.Print($"[PvP Test] ONLINE {role}: act {act + 1} duel {match.LastOutcome}, score {match.Score}");
            // The bots' own cards may change max HP as well (Brightest Flame, Feed).
            var expectedMaxHp = runMaxHp + fought.View(local).MaxHealth - mine.MaxHp;
            if (match.Phase == BlitzPhase.Over)
            {
                Require(match.Wins(PlayerSide.One) >= 2 || match.Wins(PlayerSide.Two) >= 2 || act == 2,
                    $"The match ended at {match.Score} after act {act + 1}.");
                if (shots is { Length: > 0 })
                    await Capture(game, Path.Combine(shots, $"blitz-{role}-over.png"));
                return;
            }

            // Back at the boss node: its rewards (none after a death), a relic for the duel's winner.
            try
            {
                await WaitFor(game, () => match.Phase == BlitzPhase.Running && RunManager.Instance.DebugOnlyGetState() is
                    { CurrentRoom: CombatRoom { IsPreFinished: true, RoomType: RoomType.Boss } } run && run.CurrentActIndex == act
                    ? run : null, 3600, "the boss node");
            }
            catch (InvalidOperationException error)
            {
                var stuck = RunManager.Instance.DebugOnlyGetState();
                throw new InvalidOperationException($"{error.Message} phase {match.Phase}, failure {match.Failure}, act {stuck?.CurrentActIndex}, " +
                    $"room {stuck?.CurrentRoom}, prefinished {(stuck?.CurrentRoom as CombatRoom)?.IsPreFinished}, changing {RunManager.Instance.IsChangingRooms}, " +
                    $"in transition {game.Transition.InTransition}, arena open {ArenaScreen.Active is not null}", error);
            }
            var backPlayer = RunManager.Instance.DebugOnlyGetState()!.Players[0];
            var back = backPlayer.Creature;
            Require(back.MaxHp == expectedMaxHp, $"Back in the run at max HP {back.MaxHp}; expected {expectedMaxHp}.");
            if (act == 0 && role == "host" && act != deathAct)
            {
                // The Pen Nib's count and the grown card come back as the duel left them.
                var left = match.Leftovers ?? throw new InvalidOperationException("No duel leftovers.");
                foreach (var (id, saved) in left.Relics)
                    Require(backPlayer.Relics.Any(relic => relic.Id.Entry == id && SavedState.Full(relic) == saved),
                        $"The run's {id} is not at {saved}.");
                var runDeck = backPlayer.Deck.Cards.Where(card => BlitzMatch.IsDuelCard(card.Id.Entry)).Select(SavedState.Full).ToArray();
                Require(runDeck.SequenceEqual(left.Deck.Select(card => card.State)), "The run's deck lost the duel's growth.");
                GD.Print($"[PvP Test] ONLINE blitz: carried back {string.Join(" ", left.Relics.Where(relic => relic.State.Contains('=')))}");
                Require(!backPlayer.Potions.Any(potion => potion.Id.Entry == TestPotion),
                    $"The potion used in the duel is still in the run's belt: {string.Join(",", backPlayer.Potions.Select(potion => potion.Id.Entry))}.");
            }
            var won = match.LastOutcome == (local == PlayerSide.One ? DuelOutcome.PlayerOneWins : DuelOutcome.PlayerTwoWins);
            // Died and lost: nothing to take (the native set completes at once); otherwise the screen.
            NRewardButton[] buttons = [];
            var duelCards = fought.View(local).CardRewards;
            if (won || act != deathAct || duelCards > 0)
                buttons = await WaitFor(game, () => RewardButtons(game) is { Length: > 0 } found ? found : null, 1800,
                    "the rewards screen");
            else
            {
                await Frames(game, 90);
                Require(RewardButtons(game).Length == 0, "A player who died and lost was offered rewards.");
            }
            var rewards = buttons.Select(button => button.Reward!.GetType().Name).ToArray();
            Require(won == rewards.Contains(nameof(RelicReward)), $"Rewards after a {(won ? "won" : "lost")} duel: {string.Join(",", rewards)}.");
            Require(rewards.Count(name => name == nameof(CardReward)) == duelCards + (act == deathAct ? 0 : 1) &&
                (act != deathAct || rewards.All(name => name is nameof(RelicReward) or nameof(CardReward))),
                $"Boss rewards after {(act == deathAct ? "a death" : "the boss")}: {string.Join(",", rewards)}.");
            GD.Print($"[PvP Test] ONLINE {role}: act {act + 1} rewards {string.Join(",", rewards)}");
            if (shots is { Length: > 0 })
            {
                // After the room's fade-in.
                await Frames(game, 90);
                await Capture(game, Path.Combine(shots, $"blitz-{role}-rewards{act + 1}.png"));
            }
            RunManager.Instance.ProceedFromTerminalRewardsScreen();
        }
    }

    private const string TestRelic = "ANCHOR", TestPotion = "FIRE_POTION", TestEnchantment = "SHARP";

    // C3-C5: the run gains a relic, a potion and an enchanted card (as rewards and events would).
    private static void GiveRunItems(MegaCrit.Sts2.Core.Entities.Players.Player player)
    {
        player.AddRelicInternal(NativeModels.Relic(TestRelic)!.ToMutable(), -1, silent: true);
        var nib = NativeModels.Relic("PEN_NIB")!.ToMutable();
        SavedState.Fill(nib, "AttacksPlayed=4");
        player.AddRelicInternal(nib, -1, silent: true);
        player.AddPotionInternal(NativeModels.Potion(TestPotion)!.ToMutable(), -1, silent: true);
        var strike = player.Deck.Cards.First(card => card.Enchantment is null && card.Type == CardType.Attack);
        Require(NativeModels.Enchant(strike, TestEnchantment, 3), "The run's card could not be enchanted.");
        GD.Print($"[PvP Test] ONLINE blitz: the run gained {TestRelic}, {TestPotion} and {TestEnchantment} on {strike.Id.Entry}");
    }

    private static async Task UseRunItems(NGame game, ArenaScreen arena, PlayerSide local, BlitzLoadout mine)
    {
        Require(mine.Relics.Contains(TestRelic) && mine.Potions.Contains(TestPotion) &&
            mine.Deck.Any(card => card.Enchantment == TestEnchantment), $"The loadout lacks the run's items: {mine}.");
        var duel = arena.duel!;
        // Anchor's Block from the duel's start.
        await WaitFor(game, () => arena.combatInput?.Idle == true && !duel.NativeTransactionOpen &&
            duel.View(local).Block > 0 ? arena : null, 1800, "Anchor's Block");
        var room = arena.combatRoom!;
        var enchanted = duel.View(local).Hand.Concat(duel.DrawOrder(local)).Count(card => card.Enchantment == TestEnchantment);
        Require(enchanted == 1, $"The duel holds {enchanted} {TestEnchantment} cards.");
        var potion = room.LocalPlayer.Potions.FirstOrDefault(model => model.Id.Entry == TestPotion)
            ?? throw new InvalidOperationException("The potion is not in the duel's belt.");
        var before = duel.View(local).PlannedDamage;
        potion.EnqueueManualUse(room.RivalPlayer.Creature);
        await WaitFor(game, () => arena.combatInput?.Idle == true && !duel.View(local).Potions.Contains(TestPotion)
            ? arena : null, 1800, "the potion's use");
        var planned = duel.View(local).PlannedDamage;
        Require(planned > before, $"The {TestPotion} queued no damage ({before} -> {planned}).");
        GD.Print($"[PvP Test] ONLINE blitz: {TestRelic} Block {duel.View(local).Block}, {TestPotion} queued {planned - before} damage, " +
            $"{enchanted} {TestEnchantment} card");
    }

    // B4: the run upgrades deck cards (as a rest site's Smith would).
    private static void UpgradeDeckCards(MegaCrit.Sts2.Core.Entities.Players.Player player, int count)
    {
        foreach (var card in player.Deck.Cards.Where(card => card.IsUpgradable).Take(count).ToArray())
        {
            card.UpgradeInternal(silent: true);
            card.FinalizeUpgradeInternal();
            GD.Print($"[PvP Test] ONLINE blitz: upgraded {card.Id.Entry} in the run");
        }
    }

    /// <summary>
    /// B4: the duel holds the loadout's upgraded cards with their upgraded values, and the native
    /// room's models of them are upgraded too.
    /// </summary>
    private static void CheckUpgradedDuelCards(ArenaScreen arena, PlayerSide local, BlitzLoadout loadout)
    {
        var expected = loadout.DuelDeck(out _).Count(card => card.Upgrades > 0);
        var duel = arena.duel!;
        var engine = duel.View(local).Hand.Concat(duel.InspectDrawPile(local)).Concat(duel.InspectDiscardPile(local))
            .Where(card => card.Upgrades > 0).ToArray();
        Require(engine.Length == expected, $"The duel has {engine.Length} upgraded cards; the loadout {expected}.");
        foreach (var card in engine)
        {
            var plain = BlitzMatch.Library.Card(card.Id, 0);
            var amount = card.Effects.Sum(effect => effect.Amount * effect.Repeat);
            var before = plain.Effects.Sum(effect => effect.Amount * effect.Repeat);
            Require(amount > before || card.Cost < plain.Cost || card.NativePlay,
                $"{card.Id}+ plays like the unupgraded card ({amount} vs {before}).");
            var model = NativeDuelPiles.For(duel).Find(card.InstanceId);
            Require(model is null || model.CurrentUpgradeLevel == card.Upgrades,
                $"The native {card.Id} is at upgrade {model?.CurrentUpgradeLevel}, the duel card at {card.Upgrades}.");
        }
        if (expected > 0)
            GD.Print($"[PvP Test] ONLINE blitz: {expected} upgraded duel cards ({string.Join(",", engine.Select(card => card.Id + "+"))})");
    }

    private static NRewardButton[] RewardButtons(Node root)
    {
        static IEnumerable<Node> All(Node node) => node.GetChildren().SelectMany(child => All(child).Prepend(child));
        return All(root).OfType<NRewardButton>().Where(button => button.IsVisibleInTree() && button.Reward is not null).ToArray();
    }

    /// <summary>
    /// B2: a match's card rewards only offer cards the duel supports, although the character's pool
    /// has others. Uses its own RNG so the run's own rewards stay as the seed made them.
    /// </summary>
    private static void CheckDuelCardRewards(MegaCrit.Sts2.Core.Entities.Players.Player player)
    {
        var pool = player.Character.CardPool.AllCards.Select(card => card.Id.Entry).ToArray();
        var outside = pool.Where(id => !BlitzMatch.IsDuelCard(id)).ToArray();
        Require(outside.Length > 0, $"{player.Character.Id.Entry}'s pool has no card outside the duel (the check proves nothing).");
        var options = MegaCrit.Sts2.Core.Runs.CardCreationOptions.ForNonCombatWithUniformOdds([player.Character.CardPool])
            .WithFlags(MegaCrit.Sts2.Core.Runs.CardCreationFlags.NoUpgradeRoll | MegaCrit.Sts2.Core.Runs.CardCreationFlags.NoModifyHooks)
            .WithRngOverride(new MegaCrit.Sts2.Core.Random.Rng(4242));
        var offered = Enumerable.Range(0, 60)
            .SelectMany(_ => MegaCrit.Sts2.Core.Factories.CardFactory.CreateForReward(player, 3, options))
            .Select(result => result.Card.Id.Entry).Distinct().ToArray();
        var bad = offered.Where(id => !BlitzMatch.IsDuelCard(id)).ToArray();
        Require(bad.Length == 0, $"Card rewards offered cards the duel cannot play: {string.Join(",", bad)}.");
        GD.Print($"[PvP Test] ONLINE blitz rewards: {offered.Length} distinct cards offered, all duel cards " +
            $"({outside.Length} of {pool.Length} pool cards are outside the duel: {string.Join(",", outside.Take(6))})");
    }

    /// <summary>
    /// Host: Quick PvP > Host (or Host Blitz) and wait for the client. Client: Quick PvP > Join
    /// (with -fastmp the join screen connects to 127.0.0.1:33771 on its own).
    /// </summary>
    private static async Task<PvpCharacterSelect> JoinPvpLobby(Control parent, bool host, bool blitz)
    {
        var menu = PvpMenu.Menu ?? throw new InvalidOperationException("No main menu.");
        var buttons = menu.GetNode<Control>("MainMenuTextButtons");
        // -fastmp opens the native multiplayer submenu at startup; this test goes through Quick PvP.
        for (var guard = 0; guard < 5 && menu.SubmenuStack.SubmenusOpen; guard++)
        {
            menu.SubmenuStack.Pop();
            await Frames(parent, 2);
        }
        buttons.GetNode<NMainMenuTextButton>("MultiplayerButton").ForceClick();
        await Frames(parent, 3);
        buttons.GetNode<NMainMenuTextButton>(PvpMenu.QuickPvpName).ForceClick();
        await Frames(parent, 3);
        if (host)
        {
            buttons.GetNode<NMainMenuTextButton>(blitz ? PvpMenu.HostBlitzName : PvpMenu.HostName).ForceClick();
            var hosted = await WaitFor(parent, () => PvpCharacterSelect.Current is { Visible: true, IsHosting: true } s ? s : null,
                600, "the hosted PvP lobby");
            GD.Print("[PvP Test] ONLINE host: lobby open, waiting for the client");
            return await WaitFor(parent, () => hosted.RemoteJoined ? hosted : null, 7200, "the client to join");
        }
        for (var attempt = 0; attempt < 30 && PvpCharacterSelect.Current is not { Visible: true, IsClient: true }; attempt++)
        {
            if (!menu.SubmenuStack.SubmenusOpen)
                buttons.GetNode<NMainMenuTextButton>(PvpMenu.JoinName).ForceClick();
            for (var frame = 0; frame < 120 && PvpCharacterSelect.Current is not { Visible: true, IsClient: true }; frame++)
                await Frames(parent, 1);
            if (PvpCharacterSelect.Current is not { Visible: true, IsClient: true } && menu.SubmenuStack.Peek() == PvpJoin.Current)
            {
                NModalContainer.Instance?.Clear();
                menu.SubmenuStack.Pop();
                await Frames(parent, 2);
            }
        }
        var joined = PvpCharacterSelect.Current is { Visible: true, IsClient: true } select ? select
            : throw new InvalidOperationException("The client did not reach the PvP lobby.");
        GD.Print("[PvP Test] ONLINE client: joined the PvP lobby");
        return joined;
    }
}
