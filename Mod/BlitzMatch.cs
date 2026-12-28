using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Save;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models.Blitz;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using StsPvp.Combat;

namespace StsPvp;

internal enum BlitzKind
{
    // text: the run's fingerprint (seed, acts, bosses); both runs must agree.
    Started = 1,
    // Reached act `act`'s duel (its boss, or died in the act: value 1); text: the loadout.
    Arrived = 2,
}

internal enum BlitzPhase
{
    Running,
    Waiting,
    Dueling,
    Returning,
    Over
}

/// <summary>
/// A Blitz PvP match (SPEC "Blitz PvP"): both PCs play the native Blitz on the lobby's seed, each in
/// its own singleplayer run, and every act's boss is a duel against the other player. The match
/// outlives scene changes (run, main menu, run again), so it is a plain object that pumps the
/// lobby's connection from the scene tree's frame signal, not a node.
/// </summary>
internal sealed class BlitzMatch
{
    internal const string SeedTag = PvpCharacterSelect.SeedTag + "-BLITZ";

    private static readonly AccessTools.FieldRef<NCharacterSelectScreen, StartRunLobby?> ScreenLobby =
        AccessTools.FieldRefAccess<NCharacterSelectScreen, StartRunLobby?>("_lobby");

    private readonly INetGameService net;
    private readonly SceneTree tree;
    private bool closed;

    private BlitzMatch(INetGameService service, PlayerSide local, string seed, IReadOnlyList<ActModel> acts,
        CharacterModel mine, CharacterModel theirs, string opponentName)
    {
        net = service;
        Local = local;
        Seed = seed;
        Acts = acts;
        Mine = mine;
        Theirs = theirs;
        OpponentName = opponentName;
        tree = (SceneTree)Engine.GetMainLoop();
    }

    internal static BlitzMatch? Current { get; private set; }

    // The duel's card catalogue, built once per process (it reads every native card).
    private static CardLibrary? library;
    internal static CardLibrary Library => library ??= new CardLibrary();
    private static HashSet<string>? duelCards;

    /// <summary>Cards a duel can play: supported and not excluded (Expose, Stun, ...).</summary>
    internal static bool IsDuelCard(string id)
    {
        duelCards ??= Library.Entries.Where(entry => entry.Card.IsSupported && DuelCardExclusions.Reason(entry.Card.Id) is null)
            .Select(entry => entry.Card.Id).ToHashSet(StringComparer.Ordinal);
        return duelCards.Contains(id);
    }

    internal static void Install(Harmony harmony)
    {
        // Every act's boss is a duel: proceeding from the node before it leaves the run instead.
        harmony.Patch(AccessTools.DeclaredMethod(typeof(RunManager), nameof(RunManager.Proceed)),
            prefix: new HarmonyMethod(typeof(BlitzMatch), nameof(ProceedPrefix)));
        // Dying in the run ends the act early: the duel follows at 1 HP (no game over).
        harmony.Patch(AccessTools.DeclaredMethod(typeof(RunManager), nameof(RunManager.OnEnded)),
            prefix: new HarmonyMethod(typeof(BlitzMatch), nameof(EndedPrefix)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(NRun), nameof(NRun.ShowGameOverScreen)),
            prefix: new HarmonyMethod(typeof(BlitzMatch), nameof(GameOverPrefix)));
        // A player who died before the boss misses its rewards (the duel's bonus relic stays).
        harmony.Patch(AccessTools.DeclaredMethod(typeof(BlitzRunModel), nameof(BlitzRunModel.TryReplaceDefaultRoomRewards)),
            prefix: new HarmonyMethod(typeof(BlitzMatch), nameof(MissedBossRewards)),
            postfix: new HarmonyMethod(typeof(BlitzMatch), nameof(DuelCardRewards)));
        // Every card the run offers (rewards incl. Neow's, the merchant, transforms) goes through
        // FilterForRun: during a match only cards the duel supports remain (decided 2026-11-29).
        harmony.Patch(AccessTools.DeclaredMethod(typeof(CardFactory), "FilterForRun"),
            postfix: new HarmonyMethod(typeof(BlitzMatch), nameof(DuelCardsOnly)));
        // Likewise relics (treasure, elites, the merchant: the grab bag) and potions: only ones
        // that act in a duel, or relics with no combat effect at all.
        foreach (var name in new[] { nameof(RelicFactory.PullNextRelicFromFront), nameof(RelicFactory.PullNextRelicFromBack) })
            harmony.Patch(AccessTools.DeclaredMethod(typeof(RelicFactory), name,
                    [typeof(Player), typeof(MegaCrit.Sts2.Core.Entities.Relics.RelicRarity), typeof(Func<RelicModel, bool>)]),
                prefix: new HarmonyMethod(typeof(BlitzMatch), nameof(DuelRelicsOnly)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(PotionFactory), nameof(PotionFactory.GetPotionOptions)),
            postfix: new HarmonyMethod(typeof(BlitzMatch), nameof(DuelPotionsOnly)));
        // Ancients and events offer relics by RelicModel.IsAllowed, not through the factory.
        harmony.Patch(AccessTools.DeclaredMethod(typeof(RelicModel), nameof(RelicModel.IsAllowed)),
            postfix: new HarmonyMethod(typeof(BlitzMatch), nameof(AllowedInDuels)));
        // Save & Quit in the run's pause menu leaves the match (the opponent is told); it must
        // not leave the match running behind the main menu, its card filters still active.
        harmony.Patch(AccessTools.DeclaredMethod(typeof(NGame), nameof(NGame.ReturnToMainMenu)),
            prefix: new HarmonyMethod(typeof(BlitzMatch), nameof(LeavingRunPrefix)));
        // A Blitz PvP run belongs to its match (which keeps it in memory between acts): the main
        // menu never offers to continue one, nor a match's leftover after a crash or a quit.
        harmony.Patch(AccessTools.DeclaredMethod(typeof(NMainMenu), nameof(NMainMenu.RefreshButtons)),
            prefix: new HarmonyMethod(typeof(BlitzMatch), nameof(ForgetBlitzRunSave)));
    }

    private static void ForgetBlitzRunSave()
    {
        try
        {
            if (!SaveManager.Instance.HasRunSave || !IsBlitzSeed(SaveManager.Instance.LoadRunSave().SaveData?.SerializableRng?.Seed))
                return;
            SaveManager.Instance.DeleteCurrentRun();
            GD.Print("[PvP Test] Blitz PvP run save removed from the main menu");
        }
        catch (Exception error)
        {
            GD.PushWarning($"[PvP Test] Could not check the run save: {error.Message}");
        }
    }

    private static void LeavingRunPrefix()
    {
        if (Current is { Phase: BlitzPhase.Running } match &&
            RunManager.Instance.DebugOnlyGetState() is { GameMode: GameMode.Blitz })
            TaskHelper.RunSafely(match.LeftRun());
    }

    // The player left the run for the main menu (Save & Quit): the match is over for both.
    private async Task LeftRun()
    {
        GD.Print("[PvP Test] Blitz: the player left the run");
        Close("You left the Blitz match.", returningToMenu: true);
        for (var frame = 0; frame < 900 && !IsHostReady(); frame++)
            await NGame.Instance!.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        ShowOverlay("Blitz PvP", $"You left the match ({Score}).", finished: true);
    }

    private static void DuelCardsOnly(ref IEnumerable<CardModel> __result)
    {
        if (Current is not null)
            __result = __result.Where(card => IsDuelCard(card.Id.Entry)).ToArray();
    }

    internal static bool IsDuelRelic(RelicModel relic) => NativeRelicAdmission.Gap(relic.GetType()) is null;

    private static void DuelRelicsOnly(ref Func<RelicModel, bool> filter)
    {
        if (Current is null)
            return;
        var native = filter;
        filter = relic => native(relic) && IsDuelRelic(relic);
    }

    private static void AllowedInDuels(RelicModel __instance, ref bool __result)
    {
        if (__result && Current is not null && !IsDuelRelic(__instance))
            __result = false;
    }

    private static void DuelPotionsOnly(ref IEnumerable<PotionModel> __result)
    {
        if (Current is not null)
            __result = __result.Where(NativePotionAdmission.Usable).ToArray();
    }
    internal static bool IsBlitzSeed(string? seed) => seed?.StartsWith(SeedTag, StringComparison.Ordinal) == true;

    internal PlayerSide Local { get; }
    internal PlayerSide Remote => Local == PlayerSide.One ? PlayerSide.Two : PlayerSide.One;
    internal string Seed { get; }
    internal IReadOnlyList<ActModel> Acts { get; }
    internal CharacterModel Mine { get; }
    internal CharacterModel Theirs { get; }
    internal string OpponentName { get; }
    internal string? Failure { get; private set; }
    internal string? LocalFingerprint { get; private set; }
    internal string? RemoteFingerprint { get; private set; }
    internal INetGameService Net => net;

    /// <summary>
    /// Both PCs: the PvP lobby began (same seed, acts and, Random resolved, characters). The lobby
    /// lets go of its connection without closing it; the match keeps it for the whole Blitz.
    /// </summary>
    internal static async Task Begin(NCharacterSelectScreen screen, StartRunLobby lobby, string seed, List<ActModel> acts,
        PlayerSide local)
    {
        Current?.Close(null);
        var net = lobby.NetService;
        var localId = net.NetId;
        var mine = lobby.Players.First(player => player.id == localId).character;
        var theirs = lobby.Players.First(player => player.id != localId);
        var match = new BlitzMatch(net, local, seed, acts.ToArray(), mine, theirs.character,
            PlatformUtil.GetPlayerName(net.Platform, theirs.id));
        Current = match;
        GD.Print($"[PvP Test] Blitz PvP: {mine.Id.Entry} (P{(int)local + 1}) vs {theirs.character.Id.Entry}, seed {seed}, " +
            $"acts {string.Join(",", acts.Select(act => act.Id.Entry))}");
        // The lobby's handlers go; the connection stays (the native screen would close it on its way out).
        lobby.CleanUp(disconnectSession: false);
        ScreenLobby(screen) = null;
        // The lobby's cursor sharing and reactions belong to co-op; each player runs alone here.
        NGame.Instance?.RemoteCursorContainer.Deinitialize();
        NGame.Instance?.ReactionContainer.InitializeNetworking(new NetSingleplayerGameService());
        match.Attach();
        try
        {
            // The duel's catalogue decides which cards the run may offer; build it before the run.
            IsDuelCard("");
            SfxCmd.Play(mine.CharacterTransitionSfx);
            await NGame.Instance!.Transition.FadeOut(0.8f, mine.CharacterSelectTransitionPath);
            // Every card, relic and event is available to both players, whatever their profiles unlocked.
            var player = Player.CreateForNewRun(mine, UnlockState.all, 1);
            var run = await NGame.Instance.StartNewSingleplayerRun(player, shouldSave: true, acts, [], seed,
                GameMode.Blitz, isCustomGame: false);
            if (match.closed)
            {
                // The opponent left while the run loaded: it has no match any more.
                await match.LeaveRun(match.Failure ?? "The match ended.");
                return;
            }
            match.LocalFingerprint = Fingerprint(run);
            GD.Print($"[PvP Test] Blitz run started: {match.LocalFingerprint}");
            match.Send(BlitzKind.Started, 0, 0, match.LocalFingerprint);
            match.CheckFingerprints();
        }
        catch (Exception error)
        {
            GD.PushError($"[PvP Test] Could not start the Blitz run: {error}");
            match.Close($"The Blitz run could not start: {error.GetBaseException().Message}");
            await NGame.Instance!.ReturnToMainMenuWithInternalError(error);
        }
    }

    // Seed, acts and each act's boss: equal on both PCs when both runs follow the same seed.
    private static string Fingerprint(RunState run) =>
        $"{run.Rng.StringSeed} {string.Join(",", run.Acts.Select(act => $"{act.Id.Entry}/{act.BossEncounter.Id.Entry}"))}";

    // A decided duel's last messages (the opponent's final checksum) can arrive after its peer is gone.
    private static void LateDuelMessage<T>(T message, ulong sender) where T : INetMessage { }

    private void Attach()
    {
        net.RegisterMessageHandler<BlitzMessage>(OnMessage);
        net.RegisterMessageHandler<DuelInputMessage>(LateDuelMessage);
        net.RegisterMessageHandler<DuelCheckpointMessage>(LateDuelMessage);
        net.RegisterMessageHandler<DuelReadyMessage>(LateDuelMessage);
        net.Disconnected += OnDisconnected;
        // Messages the lobby buffered since BeginRun (the opponent may have started first).
        net.SetBufferMessages(false);
        tree.ProcessFrame += Pump;
    }

    private void Pump()
    {
        if (!closed && net.IsConnected)
            net.Update();
        WatchDuel();
    }

    internal void Send(BlitzKind kind, int act, int value, string? text = null)
    {
        if (!closed && net.IsConnected)
            net.SendMessage(new BlitzMessage { kind = (int)kind, act = act, value = value, text = text ?? "" });
    }

    private void OnMessage(BlitzMessage message, ulong sender)
    {
        GD.Print($"[PvP Test] Blitz from the opponent: {(BlitzKind)message.kind} act {message.act} value {message.value}");
        switch ((BlitzKind)message.kind)
        {
            case BlitzKind.Started:
                RemoteFingerprint = message.text;
                CheckFingerprints();
                break;
            case BlitzKind.Arrived:
                if (BlitzLoadout.Parse(message.text) is not { } loadout)
                {
                    Close("The opponent's loadout could not be read.");
                    break;
                }
                remoteArrivals[message.act] = loadout;
                GD.Print($"[PvP Test] Blitz: {OpponentName} {(message.value == 1 ? "died in" : "finished")} act {message.act + 1}; {loadout}");
                TryStartDuel();
                break;
        }
    }

    private void CheckFingerprints()
    {
        if (LocalFingerprint is null || RemoteFingerprint is null)
            return;
        if (LocalFingerprint == RemoteFingerprint)
            GD.Print("[PvP Test] Blitz runs agree on seed, acts and bosses");
        else
            Close($"The Blitz runs differ: local {LocalFingerprint}, remote {RemoteFingerprint}.");
    }

    private void OnDisconnected(NetErrorInfo info)
    {
        GD.Print($"[PvP Test] Blitz connection closed: {info}");
        opponentLeft = true;
        // In a duel the arena decides: a decided duel (or one whose last clash only needs what
        // already arrived) still counts, as the opponent may quit as soon as the match is over for
        // them; otherwise it ends the duel. Either way ArenaClosed ends the match and says why.
        // While the run reloads after a duel, ReturnToRun finishes first, then leaves.
        if (Phase is BlitzPhase.Dueling or BlitzPhase.Returning)
            return;
        Close($"{OpponentName} left the match.");
    }

    private bool opponentLeft;

    // ---- Acts and duels -------------------------------------------------------------------

    private readonly int[] wins = new int[2];
    private readonly Dictionary<int, BlitzLoadout> remoteArrivals = [];
    private SerializableRun? snapshot;
    private MapCoord bossCoord;
    private ModelId? bossEncounter;
    private bool died;
    private bool deathPending;
    private bool suppressBossRewards;
    private int duelCardRewards;
    private NetDuelPeer? peer;
    private DuelOutcome? decided;
    // This side at the end of the duel: what it changed carries back into the run.
    private PlayerView? duelResult;
    private DuelLeftovers? leftovers;
    internal DuelLeftovers? Leftovers => leftovers;
    private ulong decidedAt;
    private bool closingArena;
    private ArenaScreen? duelArena;
    // When the decided duel's result first showed (the deciding clash played out).
    private ulong shownAt;
    private Control? overlay;
    private Label? overlayStatus;

    // Tests (STSPVP_BLITZ_DUEL_HP, same on both PCs): duels as if the run's max HP were this, so the bots finish quickly.
    private static readonly int TestDuelHp =
        int.TryParse(System.Environment.GetEnvironmentVariable("STSPVP_BLITZ_DUEL_HP"), out var hp) ? hp : 0;

    internal BlitzPhase Phase { get; private set; } = BlitzPhase.Running;
    /// <summary>The act whose duel is being prepared, fought or was fought last.</summary>
    internal int DuelAct { get; private set; } = -1;
    internal BlitzLoadout? LocalLoadout { get; private set; }
    internal BlitzLoadout? RemoteLoadout => remoteArrivals.GetValueOrDefault(DuelAct);
    internal int Wins(PlayerSide side) => wins[(int)side];
    internal int DuelsFought { get; private set; }
    internal DuelOutcome? LastOutcome { get; private set; }
    internal string Score => $"{wins[(int)Local]}-{wins[(int)Remote]}";

    private static bool ProceedPrefix(RunManager __instance)
    {
        if (Current is not { Phase: BlitzPhase.Running } match || __instance.IsChangingRooms ||
            __instance.DebugOnlyGetState() is not { GameMode: GameMode.Blitz, Map: BlitzActMap map } run)
            return true;
        var points = map.GetMapPoints();
        var next = run.CurrentMapPoint is { } at ? points.IndexOf(at) + 1 : 0;
        if (next >= points.Count || points[next].PointType != MapPointType.Boss)
            return true;
        TaskHelper.RunSafely(match.GoToDuel(run, runDied: false));
        return false;
    }

    private static bool EndedPrefix(bool isVictory, ref PostRunProgressUpdateResult __result)
    {
        if (isVictory || Current is not { Phase: BlitzPhase.Running } match ||
            RunManager.Instance.DebugOnlyGetState() is not { GameMode: GameMode.Blitz })
            return true;
        match.deathPending = true;
        __result = default;
        return false;
    }

    private static bool GameOverPrefix()
    {
        if (Current is not { deathPending: true } match || RunManager.Instance.DebugOnlyGetState() is not { } run)
            return true;
        match.deathPending = false;
        TaskHelper.RunSafely(match.GoToDuel(run, runDied: true));
        return false;
    }

    // Card rewards the duel earned (The Hunt's kill), as natively from that combat. Added when the
    // rewards are built, not to the room: the game cannot save a Blitz card reward, and the room is
    // saved on the way back into the run.
    private static void DuelCardRewards(MegaCrit.Sts2.Core.Entities.Players.Player player, AbstractRoom room, List<Reward> rewards)
    {
        if (Current is not { duelCardRewards: > 0 } match || room.RoomType != RoomType.Boss)
            return;
        for (var count = 0; count < match.duelCardRewards; count++)
            rewards.Add(new CardReward(BlitzRunModel.GetCardRewardOptions(player, room.RoomType), 3, player));
    }

    private static bool MissedBossRewards(AbstractRoom room, ref bool __result)
    {
        if (Current is not { suppressBossRewards: true } || room.RoomType != RoomType.Boss)
            return true;
        __result = true;
        return false;
    }

    /// <summary>
    /// The run reached act <see cref="DuelAct"/>'s duel: keep it (in memory), leave it for the main
    /// menu, and wait there for the opponent's loadout.
    /// </summary>
    private async Task GoToDuel(RunState run, bool runDied)
    {
        if (Phase != BlitzPhase.Running)
            return;
        Phase = BlitzPhase.Waiting;
        DuelAct = run.CurrentActIndex;
        died = runDied;
        var player = run.Players[0];
        LocalLoadout = BlitzLoadout.From(player, runDied, DuelAct, TestDuelHp);
        snapshot = RunManager.Instance.ToSave(null);
        bossCoord = run.Map.BossMapPoint.coord;
        bossEncounter = run.Act.BossEncounter.Id;
        decided = null;
        duelResult = null;
        leftovers = null;
        closingArena = false;
        GD.Print($"[PvP Test] Blitz act {DuelAct + 1}: {(runDied ? "died in the run" : "reached the boss")}; {LocalLoadout}");
        // The duel's handlers exist before the opponent can learn that this PC arrived, so none
        // of their duel inputs can be dropped.
        DuelInputs.Reset();
        DuelInputs.ReplayLive(Remote);
        peer?.Dispose();
        peer = new NetDuelPeer(net, Local, OpponentName, keepConnection: true);
        Send(BlitzKind.Arrived, DuelAct, runDied ? 1 : 0, LocalLoadout.Serialize());
        var oldRun = NRun.Instance;
        await NGame.Instance!.ReturnToMainMenu();
        // The new main menu attaches the arena host. The run's nodes are freed at the end of the
        // frame and unsubscribe from RunManager.Instance as they go: no duel room may be current
        // then (its own run manager would answer, and the real one would keep dead handlers).
        for (var frame = 0; frame < 600 && (!IsHostReady() || oldRun is not null && GodotObject.IsInstanceValid(oldRun)); frame++)
            await NGame.Instance.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        if (closed)
        {
            // The opponent left on the way to the menu: Close could not show why yet.
            ShowOverlay("Blitz PvP", $"{Failure ?? "The match ended."} ({Score})", finished: true);
            return;
        }
        ShowOverlay($"Act {DuelAct + 1} duel", DuelHealthLine);
        TryStartDuel();
    }

    // What this player starts the coming duel with, and why.
    private string DuelHealthLine
    {
        get
        {
            if (LocalLoadout is not { } mine)
                return "";
            var scale = BlitzRules.HealthScale(DuelAct);
            return (died ? "You fell in the Spire, so you start at 1 HP: " : "You enter the duel with ") +
                $"{mine.Hp}/{mine.MaxHp} HP" + (scale > 1 ? $" (act {DuelAct + 1}: {(died ? "max HP" : "HP")} x{scale})." : ".") + LeftOut(mine);
        }
    }

    // Cards an event or relic gave that the duel cannot play (few: rewards only offer duel cards).
    private static string LeftOut(BlitzLoadout mine)
    {
        mine.DuelDeck(out var dropped);
        return dropped.Count == 0 ? "" : " Not in the duel: " + string.Join(", ", dropped.Distinct()
            .Select(id => ModelDb.AllCards.FirstOrDefault(card => card.Id.Entry == id)?.Title ?? id)) + ".";
    }

    private static bool IsHostReady() => PvpMenu.ArenaHost is { } host && GodotObject.IsInstanceValid(host) && host.IsInsideTree();

    private void TryStartDuel()
    {
        if (Phase != BlitzPhase.Waiting || closed || !IsHostReady())
            return;
        if (RemoteLoadout is not { } theirs || LocalLoadout is not { } mine || peer is null)
        {
            SetOverlayStatus($"{DuelHealthLine}\nWaiting for {OpponentName} to reach the act {DuelAct + 1} boss...");
            return;
        }
        Phase = BlitzPhase.Dueling;
        HideOverlay();
        var first = Local == PlayerSide.One ? mine : theirs;
        var second = Local == PlayerSide.One ? theirs : mine;
        CharacterModel Character(BlitzLoadout loadout) => Library.Characters.First(model => model.Id.Entry == loadout.Character);
        var seed = unchecked((int)StringHelper.GetDeterministicHashCode($"{Seed}/duel{DuelAct}"));
        GD.Print($"[PvP Test] Blitz act {DuelAct + 1} duel starts (seed {seed})");
        var arena = ArenaScreen.Open(PvpMenu.ArenaHost!, Character(first), Character(second), ArenaClosed,
            new OnlineDuel(Local, peer, ShowErrors: false), seed, cards: Library, firstLoadout: first, secondLoadout: second);
        duelArena = arena;
        // The arena owns the peer now (it disposes it on close; the connection stays).
        peer = null;
        if (arena is null)
            Close("The duel could not start.");
    }

    // While a duel runs: once decided, leave its result on screen for a moment, then go on.
    private void WatchDuel()
    {
        if (Phase != BlitzPhase.Dueling || ArenaScreen.Active is not { } arena)
            return;
        if (decided is null && arena.Outcome is { } outcome && outcome != DuelOutcome.InProgress)
        {
            decided = outcome;
            duelResult = arena.ViewOf(Local);
            leftovers = arena.LeftoversOf(Local);
            decidedAt = Time.GetTicksMsec();
            shownAt = 0;
            GD.Print($"[PvP Test] Blitz act {DuelAct + 1} duel decided: {outcome}");
        }
        if (decided is null || closingArena)
            return;
        // The engine decides at the clash, before its hits play out on screen (online the clash
        // resolves in the opponent's hidden room first): the result stays up 3.5 s once shown.
        var now = Time.GetTicksMsec();
        if (shownAt == 0 && arena.ResultShown)
            shownAt = now;
        if (shownAt > 0 && now - shownAt > 3500 || now - decidedAt > 30000)
        {
            closingArena = true;
            GD.Print(shownAt > 0
                ? $"[PvP Test] Blitz act {DuelAct + 1} duel result shown {shownAt - decidedAt} ms after the decision"
                : "[PvP Test] Blitz duel result never showed; closing 30 s after the decision");
            arena.CloseDecided();
        }
    }

    private void ArenaClosed(bool toMainMenu)
    {
        if (closed)
            return;
        var failure = duelArena?.FailureMessage;
        duelArena = null;
        if (decided is not { } outcome)
        {
            // Left through the pause menu, or the link failed: the match is over.
            Close(Failure ?? (opponentLeft ? $"{OpponentName} left the match." : failure ?? "You left the match."));
            return;
        }
        LastOutcome = outcome;
        DuelsFought++;
        PlayerSide? winner = outcome switch
        {
            DuelOutcome.PlayerOneWins => PlayerSide.One,
            DuelOutcome.PlayerTwoWins => PlayerSide.Two,
            _ => null
        };
        if (winner is { } side)
            wins[(int)side]++;
        var won = winner == Local;
        GD.Print($"[PvP Test] Blitz act {DuelAct + 1} duel: {(winner is null ? "draw" : won ? "won" : "lost")}, score {Score}");
        if (wins.Any(count => count >= 2) || DuelAct >= Acts.Count - 1)
        {
            var mine = wins[(int)Local];
            var theirs = wins[(int)Remote];
            var verdict = mine > theirs ? "Victory!" : mine < theirs ? "Defeat." : "A draw.";
            GD.Print($"[PvP Test] Blitz match over: {verdict} {Score}");
            Close(null);
            ShowOverlay(verdict, $"Blitz PvP against {OpponentName}: {Score}", finished: true);
            return;
        }
        if (opponentLeft)
        {
            Close($"{OpponentName} left the match.");
            return;
        }
        TaskHelper.RunSafely(ReturnToRun(won));
    }

    /// <summary>
    /// Back into the run at the act's boss node, the boss done: its rewards (unless this player
    /// died before it), the bonus relic for the duel's winner, then the next act.
    /// </summary>
    private async Task ReturnToRun(bool won)
    {
        Phase = BlitzPhase.Returning;
        ShowOverlay($"Act {DuelAct + 1} duel {(won ? "won" : "lost")}", $"Back to the Spire...");
        try
        {
            var save = snapshot ?? throw new InvalidOperationException("No run to return to.");
            PruneDeadHandlers(RunManager.Instance);
            var run = RunState.FromSerializable(save);
            await RunManager.Instance.SetUpSavedSingleplayer(run, save);
            var player = run.Players[0];
            var carried = CarryBack(player);
            if (died)
                player.Creature.SetCurrentHpInternal(Math.Max(1, player.Creature.MaxHp / 2));
            run.AddVisitedMapCoord(bossCoord);
            var boss = new CombatRoom(ModelDb.GetById<EncounterModel>(bossEncounter!).ToMutable(), run);
            boss.MarkPreFinished();
            if (won)
                boss.AddExtraReward(player, new RelicReward(player));
            if (carried.Length > 0)
                GD.Print($"[PvP Test] Blitz: the duel carries back {carried}");
            suppressBossRewards = died;
            duelCardRewards = duelResult?.CardRewards ?? 0;
            SfxCmd.Play(player.Character.CharacterTransitionSfx);
            await NGame.Instance!.Transition.FadeOut(0.8f, player.Character.CharacterSelectTransitionPath);
            HideOverlay();
            NGame.Instance.ReactionContainer.InitializeNetworking(new NetSingleplayerGameService());
            await NGame.Instance.LoadRun(run, boss.ToSerializable());
            // Running only once the run is up: an opponent leaving during the load is handled
            // below, not by a return to the menu in the middle of it.
            Phase = BlitzPhase.Running;
            await NGame.Instance.Transition.FadeIn();
            GD.Print($"[PvP Test] Blitz back in the run: act {DuelAct + 1} boss done, " +
                $"{(won ? "bonus relic offered" : "no bonus")}{(died ? ", boss rewards missed" : "")}");
            if (opponentLeft)
                Close($"{OpponentName} left the match.");
        }
        catch (Exception error)
        {
            GD.PushError($"[PvP Test] Could not return to the Blitz run: {error}");
            Close($"The run could not be restored: {error.GetBaseException().Message}");
            ShowOverlay("Blitz PvP", "The run could not be restored.", finished: true);
        }
    }

    /// <summary>
    /// What the duel changed that outlasts it, applied to the run's player: max HP gained or lost
    /// (Feed's kill, ...), with current HP moving by the same amount as a native max-HP gain does,
    /// potions, relic counters and used-up relics, and cards that grow (Genetic Algorithm).
    /// Returns a description for the log ("" when nothing changed).
    /// </summary>
    private string CarryBack(MegaCrit.Sts2.Core.Entities.Players.Player player)
    {
        if (duelResult is not { } result || LocalLoadout is not { } start)
            return "";
        var notes = new List<string>();
        var maxHp = result.MaxHealth - start.MaxHp;
        if (maxHp != 0)
        {
            var creature = player.Creature;
            var hp = creature.CurrentHp;
            creature.SetMaxHpInternal(Math.Max(1, creature.MaxHp + maxHp));
            creature.SetCurrentHpInternal(Math.Clamp(hp + Math.Max(0, maxHp), 1, creature.MaxHp));
            notes.Add($"max HP {maxHp:+#;-#} (now {creature.CurrentHp}/{creature.MaxHp})");
        }
        if (result.CardRewards > 0)
            notes.Add($"{result.CardRewards} card reward(s)");
        // The belt as the duel left it: used potions are gone, procured ones (Alchemize) kept.
        var belt = player.Potions.Select(potion => potion.Id.Entry).ToArray();
        if (!belt.SequenceEqual(result.Potions))
        {
            foreach (var potion in player.PotionSlots.OfType<MegaCrit.Sts2.Core.Models.PotionModel>().ToArray())
                player.DiscardPotionInternal(potion, silent: true);
            foreach (var id in result.Potions)
                if (NativeModels.Potion(id) is { } canonical)
                    player.AddPotionInternal(canonical.ToMutable(), -1, silent: true);
            notes.Add($"potions [{string.Join(",", belt)}] -> [{string.Join(",", result.Potions)}]");
        }
        if (leftovers is { } left)
        {
            var before = BlitzLoadout.WorkingRelics(player).ToList();
            foreach (var (id, state) in left.Relics)
            {
                if (before.FirstOrDefault(relic => relic.Id.Entry == id) is not { } relic)
                    continue;
                before.Remove(relic);
                if (SavedState.Full(relic) is var old && old != state)
                {
                    SavedState.Fill(relic, state);
                    notes.Add($"{id} {old} -> {state}");
                }
                if (relic is MegaCrit.Sts2.Core.Models.Relics.LizardTail { WasUsed: false } tail && result.UsedRelics.Contains(id))
                {
                    tail.WasUsed = true;
                    notes.Add($"{id} used");
                }
            }
            var deck = player.Deck.Cards.Where(card => IsDuelCard(card.Id.Entry)).ToArray();
            for (var index = 0; index < Math.Min(deck.Length, left.Deck.Count); index++)
            {
                var (id, state, enchantment) = left.Deck[index];
                var card = deck[index];
                if (card.Id.Entry != id || SavedState.Full(card) == state && (card.Enchantment?.Amount ?? 0) == enchantment)
                    continue;
                notes.Add($"{id} {SavedState.Full(card)} -> {state}");
                SavedState.Fill(card, state);
                if (card.Enchantment is not null)
                    card.Enchantment.Amount = enchantment;
            }
        }
        // The duel was this act's boss combat for relics that count combats as they end.
        foreach (var relic in player.Relics.Where(relic => relic is MegaCrit.Sts2.Core.Models.Relics.PumpkinCandle or
                     MegaCrit.Sts2.Core.Models.Relics.WongosMysteryTicket).ToArray())
            _ = relic.AfterCombatEnd(null!);
        return string.Join(", ", notes);
    }

    /// <summary>
    /// Drops event handlers of freed nodes from a native singleton (a run's top bar map that
    /// unsubscribed elsewhere would throw on the next map change).
    /// </summary>
    private static void PruneDeadHandlers(object owner)
    {
        foreach (var field in owner.GetType().GetFields(System.Reflection.BindingFlags.Instance |
                     System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public))
        {
            if (!typeof(Delegate).IsAssignableFrom(field.FieldType) || field.GetValue(owner) is not Delegate handlers)
                continue;
            var alive = handlers.GetInvocationList()
                .Where(handler => handler.Target is not GodotObject node || GodotObject.IsInstanceValid(node)).ToArray();
            if (alive.Length == handlers.GetInvocationList().Length)
                continue;
            field.SetValue(owner, Delegate.Combine(alive));
            GD.PushWarning($"[PvP Test] Dropped {handlers.GetInvocationList().Length - alive.Length} handler(s) of freed nodes " +
                $"from RunManager.{field.Name}");
        }
    }

    // A full-screen panel on the main menu's arena layer between the run and the duel.
    private void ShowOverlay(string title, string status, bool finished = false)
    {
        HideOverlay();
        if (!IsHostReady())
            return;
        var panel = new ColorRect { Name = "BlitzOverlay", Color = new Color(ArenaStyle.Background, 0.96f) };
        PvpMenu.ArenaHost!.AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var column = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        panel.AddChild(column);
        column.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var heading = ArenaStyle.Label(title, 44, ArenaStyle.Gold);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(heading);
        var score = ArenaStyle.Label($"{CardLibrary.DisplayName(Mine)}  {Score}  {CardLibrary.DisplayName(Theirs)} ({OpponentName})",
            24, ArenaStyle.Text);
        score.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(score);
        overlayStatus = ArenaStyle.Label(status, 20, ArenaStyle.Muted);
        overlayStatus.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(overlayStatus);
        if (finished)
        {
            var row = new CenterContainer();
            column.AddChild(row);
            var leave = ArenaStyle.Button("Main Menu", primary: true);
            leave.Name = "BlitzLeave";
            leave.Pressed += () =>
            {
                if (GodotObject.IsInstanceValid(panel))
                    panel.QueueFree();
            };
            row.AddChild(leave);
        }
        overlay = panel;
    }

    private void SetOverlayStatus(string status)
    {
        if (overlayStatus is not null && GodotObject.IsInstanceValid(overlayStatus))
            overlayStatus.Text = status;
    }

    private void HideOverlay()
    {
        if (overlay is not null && GodotObject.IsInstanceValid(overlay))
            overlay.QueueFree();
        overlay = null;
        overlayStatus = null;
    }

    /// <summary>Ends the match; <paramref name="failure"/> is why, or null when it finished.</summary>
    internal void Close(string? failure, bool returningToMenu = false)
    {
        if (closed)
            return;
        closed = true;
        var wasRunning = Phase == BlitzPhase.Running;
        Failure ??= failure;
        if (failure is not null)
            GD.PushWarning($"[PvP Test] Blitz match closed: {failure}");
        tree.ProcessFrame -= Pump;
        peer?.Dispose();
        peer = null;
        Phase = BlitzPhase.Over;
        net.UnregisterMessageHandler<BlitzMessage>(OnMessage);
        net.UnregisterMessageHandler<DuelInputMessage>(LateDuelMessage);
        net.UnregisterMessageHandler<DuelCheckpointMessage>(LateDuelMessage);
        net.UnregisterMessageHandler<DuelReadyMessage>(LateDuelMessage);
        net.Disconnected -= OnDisconnected;
        if (net.IsConnected)
            net.Disconnect(NetError.Quit);
        if (Current == this)
            Current = null;
        var inRun = RunManager.Instance.DebugOnlyGetState() is not null && DuelCombatRoom.Current is null;
        // The Blitz run belongs to this match: the main menu must not offer to continue it (a
        // menu already on screen read the save when it was built).
        SaveManager.Instance.DeleteCurrentRun();
        if (!inRun && NGame.Instance?.MainMenu is { } menu && GodotObject.IsInstanceValid(menu))
            menu.RefreshButtons();
        if (failure is null || returningToMenu)
            return;
        // Cut short while this player is in the Spire (the opponent left): back to the menu. (A run
        // still loading, or one being left for a duel, says why once it gets there: Begin, GoToDuel.)
        if (inRun && wasRunning)
            TaskHelper.RunSafely(LeaveRun(failure));
        // On the main menu (waiting for the opponent, or after a duel): say why, with the way out
        // (a waiting overlay has no button of its own).
        else if (!inRun && !wasRunning)
            ShowOverlay("Blitz PvP", $"{failure} ({Score})", finished: true);
    }

    private async Task LeaveRun(string reason)
    {
        await NGame.Instance!.ReturnToMainMenu();
        for (var frame = 0; frame < 600 && !IsHostReady(); frame++)
            await NGame.Instance.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        ShowOverlay("Blitz PvP", $"{reason} ({Score})", finished: true);
    }
}
