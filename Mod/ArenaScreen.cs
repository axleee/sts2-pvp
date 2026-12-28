using Godot;
using MegaCrit.Sts2.Core.Models;
using StsPvp.Combat;

namespace StsPvp;

internal sealed partial class ArenaScreen
{
    private static ArenaScreen? active;
    private readonly Control screen = new() { Name = "PvpArena", MouseFilter = Control.MouseFilterEnum.Stop };
    // Native combat scenery and creatures draw below zero in this canvas layer.
    private readonly ColorRect baseColor = new() { Color = ArenaStyle.Background, ZIndex = -100, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly MarginContainer hud = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly VBoxContainer page = new();
    private readonly CardLibrary library;
    private CharacterModel? firstCharacter;
    private CharacterModel? secondCharacter;
    private Duel? duel;
    private PlayerSide side;
    private Label? status;
    private readonly Queue<string> history = new();
    private DuelCombatRoom? combatRoom;
    private DuelCombatInput? combatInput;
    private DuelCombatFeedback? feedback;
    private readonly Control roomSlot = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    // Online: the opponent's room while their turn replays, out of sight.
    private readonly Control remoteSlot = new() { Name = "RemoteRoom", Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
    private NativeBackdrop? backdrop;
    private bool busy;
    // The duel whose turn-start effects are running. A flag of its own: a transition that ends
    // meanwhile must not open the board to input before they are done.
    private Duel? startingTurn;
    private bool transitioning
    {
        get => busy || startingTurn is not null && startingTurn == duel;
        set => busy = value;
    }

    private ArenaScreen(Control parent, CardLibrary source, Action<bool>? closed)
    {
        library = source;
        screen.AddChild(baseColor);
        baseColor.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        screen.AddChild(remoteSlot);
        remoteSlot.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        screen.AddChild(roomSlot);
        roomSlot.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        screen.AddChild(hud);
        hud.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        foreach (var edge in new[] { "left", "right", "top", "bottom" })
            hud.AddThemeConstantOverride($"margin_{edge}", 18);
        page.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        page.MouseFilter = Control.MouseFilterEnum.Ignore;
        ArenaStyle.Space(page, 8);
        hud.AddChild(page);
        parent.AddChild(screen);
        screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var tree = screen.GetTree();
        tree.ProcessFrame += OnlineFrame;
        screen.TreeExiting += () =>
        {
            tree.ProcessFrame -= OnlineFrame;
            DetachOnline();
        };
        // The arena layer sits on the main menu; pause the menu (and the PvP
        // character select under it) while the duel runs.
        var mainMenu = parent.GetParent().GetParent();
        var previousMode = mainMenu.ProcessMode;
        mainMenu.ProcessMode = Node.ProcessModeEnum.Disabled;
        screen.TreeExiting += DetachStage;
        screen.TreeExited += () =>
        {
            if (active == this)
            {
                active = null;
                DuelInputs.Context = null;
            }
            if (GodotObject.IsInstanceValid(mainMenu))
                mainMenu.ProcessMode = previousMode;
            closed?.Invoke(exitToMainMenu);
        };
    }

    // Leaving through the duel menu's "Main menu" (rather than "New duel")
    // closes the PvP character select as well.
    private bool exitToMainMenu;

    // Cards each side drafted before the fight (DuelDraft), added to its starter deck.
    private IReadOnlyList<string> firstDraft = [];
    private IReadOnlyList<string> secondDraft = [];
    // Blitz PvP: each side's whole run (deck, HP); replaces the starter deck and the draft.
    private BlitzLoadout? firstLoadout;
    private BlitzLoadout? secondLoadout;

    internal static ArenaScreen? Active => active;
    /// <summary>The running duel's outcome (null between duels).</summary>
    internal DuelOutcome? Outcome => duel?.Outcome;
    /// <summary>
    /// The duel is decided and its result is on screen: the deciding clash (resolved out of sight
    /// online, then played back in this PC's room) has finished playing.
    /// </summary>
    internal bool ResultShown => duel is { } match && match.Outcome != DuelOutcome.InProgress && !transitioning && !remoteTurn;
    /// <summary>A side's state in the running duel (null between duels).</summary>
    /// <summary>A side's relics and deck as the duel left them (counters, used up, grown cards).</summary>
    internal DuelLeftovers LeftoversOf(PlayerSide player)
    {
        var native = GetPerspective(player).LocalPlayer;
        return new DuelLeftovers(native.Relics.Select(relic => (relic.Id.Entry, SavedState.Full(relic))).ToArray(),
            native.Deck.Cards.Select(card => (card.Id.Entry, SavedState.Full(card), card.Enchantment?.Amount ?? 0)).ToArray());
    }

    internal PlayerView? ViewOf(PlayerSide player) => duel?.View(player);

    internal static ArenaScreen? Open(Control parent, CharacterModel first, CharacterModel second, Action<bool>? closed = null,
        OnlineDuel? link = null, int? seed = null, IReadOnlyList<string>? firstDraft = null, IReadOnlyList<string>? secondDraft = null,
        CardLibrary? cards = null, BlitzLoadout? firstLoadout = null, BlitzLoadout? secondLoadout = null)
    {
        if (parent.HasNode("PvpArena"))
            return null;
        try
        {
            var library = cards ?? new CardLibrary();
            GD.Print($"[PvP Test] Loaded {library.Characters.Count} characters and {library.Entries.Count} native cards");
            active = new ArenaScreen(parent, library, closed);
            active.firstCharacter = library.Characters.First(model => model.Id == first.Id);
            active.secondCharacter = library.Characters.First(model => model.Id == second.Id);
            active.firstDraft = firstDraft ?? [];
            active.secondDraft = secondDraft ?? [];
            active.firstLoadout = firstLoadout;
            active.secondLoadout = secondLoadout;
            active.StartCombat(seed, link?.Local ?? PlayerSide.One, link);
            return active;
        }
        catch (Exception error)
        {
            GD.PushError($"[PvP Test] Could not open the test arena: {error}");
            ShowError(parent, error.GetBaseException().Message);
            return null;
        }
    }

    private static void ShowError(Node parent, string message)
    {
        var dialog = new AcceptDialog { Title = "PvP", DialogText = message };
        parent.AddChild(dialog);
        dialog.Confirmed += dialog.QueueFree;
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered();
    }

    // Tears down the current duel's stage so a new one can mount.
    private async Task ResetStage()
    {
        duel = null;
        if (combatInput is { } input)
            await input.FinishExhaustAnimations();
        if (!GodotObject.IsInstanceValid(screen) || screen.IsQueuedForDeletion())
            return;
        hud.Show();
        DetachStage();
        status = null;
        backdrop = null;
        Clear(page);
    }

    // Starts a new duel in the open arena (tests; the player returns to the
    // PvP character select instead).
    internal async Task Restart(CharacterModel first, CharacterModel second, int? seed = null,
        PlayerSide firstSide = PlayerSide.One, OnlineDuel? link = null,
        IReadOnlyList<string>? firstDrafted = null, IReadOnlyList<string>? secondDrafted = null,
        BlitzLoadout? firstRun = null, BlitzLoadout? secondRun = null)
    {
        await ResetStage();
        firstCharacter = library.Characters.First(model => model.Id == first.Id);
        secondCharacter = library.Characters.First(model => model.Id == second.Id);
        firstDraft = firstDrafted ?? [];
        secondDraft = secondDrafted ?? [];
        firstLoadout = firstRun;
        secondLoadout = secondRun;
        await screen.ToSignal(screen.GetTree(), SceneTree.SignalName.ProcessFrame);
        await screen.ToSignal(screen.GetTree(), SceneTree.SignalName.ProcessFrame);
        StartCombat(seed, firstSide, link);
    }

    // The duel seed determines everything random in the duel: both engine players, both
    // perspectives' native runs and the backdrop. An online duel shares it from the host.
    private int matchSeed;

    private void StartCombat(int? seed = null, PlayerSide firstSide = PlayerSide.One, OnlineDuel? link = null)
    {
        AttachOnline(link);
        RoomsBuilt = 0;
        matchSeed = seed ?? testSeed ?? Random.Shared.Next();
        DuelInputs.Context = () => (side, duel?.Round ?? 0);
        DuelCombatInput.inputState = InputGateState;
        // Before the duel: its first round asks the native rooms (built on this backdrop) for relic bonuses.
        backdrop = NativeBackdrop.Pick((ulong)(uint)matchSeed);
        duel = new Duel(firstLoadout is { } firstRun ? library.Setup(firstCharacter!, firstRun) : library.Setup(firstCharacter!, firstDraft),
            secondLoadout is { } secondRun ? library.Setup(secondCharacter!, secondRun) : library.Setup(secondCharacter!, secondDraft),
            matchSeed, RelicRoundBonus);
        if (firstLoadout is not null || secondLoadout is not null)
            GD.Print($"[PvP Test] Blitz duel: P1 {firstLoadout}; P2 {secondLoadout}");
        if (firstDraft.Count + secondDraft.Count > 0)
            GD.Print($"[PvP Test] Drafted: P1 {string.Join(",", firstDraft)}; P2 {string.Join(",", secondDraft)}");
        side = firstSide;
        history.Clear();
        turnStartHooksRound.Clear();
        pendingClash.Clear();
        autoPostPlayRound.Clear();
        turnEndHooksRound.Clear();
        try
        {
            // Online: build the opponent's room now, out of sight, under the opening fade; every
            // replay then resumes it instead of building it in the middle of a round.
            if (online is { } duelLink)
            {
                side = duelLink.Remote;
                MountPerspective(hidden: true);
                side = duelLink.Local;
            }
            MountPerspective();
            Render("");
            // Round one's turn start (takes the opening draws into native history).
            _ = RunTurnStartHooks();
        }
        catch (Exception error)
        {
            ReportRoomFailure(error);
        }
    }

    private void ReportRoomFailure(Exception error)
    {
        GD.PushError($"[PvP Test] Could not mount combat room: {error}");
        if (screen.GetParent() is { } parent)
            ShowError(parent, $"Could not start native combat. {error.GetBaseException().Message}");
        Close();
    }

    /// <summary>Blitz PvP: the match closes a decided duel and goes on with the runs.</summary>
    internal void CloseDecided() => Close();

    private async void Close(bool toMainMenu = false)
    {
        exitToMainMenu = toMainMenu;
        duel = null;
        if (combatInput is { } input)
            await input.FinishExhaustAnimations();
        if (!GodotObject.IsInstanceValid(screen) || screen.IsQueuedForDeletion())
            return;
        DetachStage();
        screen.QueueFree();
    }

    // While the opponent's turn plays (behind the cover), only the code applying their inputs
    // may play or end the turn; the local player's keys must not act on their side.
    private bool applyingRemote;

    // Online: the opponent's room is mounted (out of sight) for their replayed turn.
    private bool ReplayHidden => online is { } link && side == link.Remote;

    private bool CanUseCombatInput() => CanUseCombatInput(continuation: false);

    // continuation: the second half of an input already accepted (a hosted-hook play, a
    // discard choice), which the opponent-turn gate must not stop.
    // Online, once this PC is ready it waits: no plays until it undoes (ReadyHeld). The opponent's
    // replayed turn goes on under the pause menu.
    // Diagnostics for a refused input: each condition of the gate below.
    private string InputGateState() =>
        $"duel {duel is not null}, transitioning {transitioning}, choosingCards {choosingCards}, remoteTurn {remoteTurn}, " +
        $"applyingRemote {applyingRemote}, readyHeld {ReadyHeld}, playingNative {combatInput?.PlayingNative}, " +
        $"inspecting {NativeDuelPopups.IsInspecting}, pause {DuelPauseMenu.Find(screen) is not null}, " +
        $"overlays {combatRoom?.Host?.GlobalUi.Overlays.ScreenCount}, capstone {combatRoom?.Host?.GlobalUi.CapstoneContainer.InUse}";

    private bool CanUseCombatInput(bool continuation) => duel is not null && !transitioning && !choosingCards &&
        (continuation || !remoteTurn || applyingRemote) && (continuation || !ReadyHeld) &&
        combatInput?.PlayingNative != true && !NativeDuelPopups.IsInspecting &&
        (applyingRemote || remoteTurn || DuelPauseMenu.Find(screen) is null) &&
        screen.GetNodeOrNull<Window>("CardPicker")?.Visible != true &&
        combatRoom?.Host.GlobalUi.Overlays.ScreenCount is not > 0 &&
        combatRoom?.Host.GlobalUi.CapstoneContainer.InUse != true;

    private void Render(string message)
    {
        var match = duel!;
        feedback!.Refresh(match, side);
        combatInput!.Sync(match, side);
        if (online is not null)
        {
            SyncReadyRound();
            RefreshReady();
        }
        // The opponent's hidden room: the HUD keeps showing this PC's own side.
        if (ReplayHidden)
            return;
        var actor = match.View(side);
        // Gold is kept for play after the fight (kill rewards).
        if (combatRoom?.Host?.GlobalUi.TopBar.Gold.GetNodeOrNull<Label>("%GoldLabel") is { } gold)
            gold.Text = actor.Gold.ToString();
        Clear(page);
        hud.AddThemeConstantOverride("margin_top", 88);
        hud.AddThemeConstantOverride("margin_right", 152);
        var controls = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.End,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        ArenaStyle.Space(controls, 8);
        var round = ArenaStyle.Label($"Round {match.Round}", 22, ArenaStyle.Gold);
        round.Name = "ArenaRound";
        round.AddThemeConstantOverride("outline_size", 6);
        controls.AddChild(round);
        var pendingChoice = actor.PendingDiscard > 0 || actor.ChoosingSlySkill || match.PendingTransformCount(side) > 0;
        // Practice only: one person switching sides and spawning cards. Online each PC plays its own side.
        if (online is null)
        {
            controls.AddChild(Perspective(PlayerSide.One, match.View(PlayerSide.One), pendingChoice));
            controls.AddChild(Perspective(PlayerSide.Two, match.View(PlayerSide.Two), pendingChoice));
            var spawn = ArenaStyle.Button("Spawn Cards");
            spawn.Name = "SpawnCards";
            spawn.Disabled = actor.Locked || pendingChoice || match.Outcome != DuelOutcome.InProgress;
            spawn.Pressed += ShowCardPicker;
            controls.AddChild(spawn);
        }
        var count = match.PendingTransformCount(side);
        if (count > 0)
        {
            var choose = ArenaStyle.Button($"Choose {count} cards");
            choose.Name = "ResolveDrawChoice";
            choose.Pressed += ShowDrawPileChoice;
            controls.AddChild(choose);
        }
        // A decided duel (not Blitz, whose match moves on by itself): the way out, as in the pause menu.
        if (match.Outcome != DuelOutcome.InProgress && firstLoadout is null && secondLoadout is null)
        {
            var leave = ArenaStyle.Button(online is null ? "New Duel" : "Leave Duel", primary: true);
            leave.Name = "LeaveDecidedDuel";
            leave.Pressed += () => Close();
            controls.AddChild(leave);
        }
        page.AddChild(controls);
        status = ArenaStyle.Label(match.Outcome != DuelOutcome.InProgress ? Victory(match.Outcome, online?.Local) :
            actor.PendingDiscard > 0 ? $"Choose {actor.PendingDiscard} to discard" : message, 19, ArenaStyle.Gold);
        status.Name = "ArenaStatus";
        status.HorizontalAlignment = HorizontalAlignment.Right;
        status.MouseFilter = Control.MouseFilterEnum.Ignore;
        status.AddThemeConstantOverride("outline_size", 6);
        page.AddChild(status);
    }
    private Button Perspective(PlayerSide selected, PlayerView view, bool pendingChoice)
    {
        var name = $"Player {(int)selected + 1}" + (view.Locked ? "  ✓" : "");
        var button = ArenaStyle.Button(name, selected == side);
        button.Name = $"Perspective{(int)selected + 1}";
        button.Disabled = pendingChoice;
        button.Pressed += async () => await Handoff(selected, view.Locked ? "This side has ended its turn." : "");
        return button;
    }

    // An auto-play (Mayhem, Simpleton, Stampede) runs inside the turn flow,
    // so it skips the input gate and plays free.
    private PlayResult? Play(int index, PlayMode mode)
    {
        if (duel is null || mode == PlayMode.Manual && !CanUseCombatInput(continuation: true))
            return null;
        var match = duel!;
        var previous = match.View(side);
        var result = mode == PlayMode.Free ? match.Play(side, index, free: true) : previous.ChoosingSlySkill ? match.GiveSkillSly(side, index) :
            previous.PendingDiscard > 0 ? match.Discard(side, index) : match.Play(side, index);
        if (!result.Success)
        {
            if (status is not null && !ReplayHidden)
                status.Text = result.Message;
            return result;
        }
        Render("");
        lastNativeResult = result;
        if (!previous.ChoosingSlySkill && (previous.PendingDiscard == 0 || result.Autoplayed))
            feedback!.PlayCard(previous.Hand[index], previous, match.View(side), result.Events);
        if (match.PendingTransformCount(side) > 0)
            Callable.From(ShowDrawPileChoice).CallDeferred();
        return result;
    }

    private PlayResult? lastNativeResult;

    private void NativePlayCompleted(PlayResult result)
    {
        lastNativeResult = result;
        // The play ended its owner's turn (Void Form).
        if (NativeDuelExecution.TakeEndTurnRequest() && result.Success)
            Callable.From(EndTurnAutomatically).CallDeferred();
        if (duel is not null && GodotObject.IsInstanceValid(screen) && screen.IsInsideTree())
            Render(result.Success ? "" : result.Message);
    }
    private static string FormatEvent(CombatEvent item) =>
        $"P{(int)item.Side + 1} {item.Label} {item.Amount}"
        + (item.Blocked > 0 ? $" ({item.Blocked} blocked)" : "")
        + (item.Shielded > 0 ? $" ({item.Shielded} shielded)" : "")
        + (item.HealthLost > 0 ? $" (−{item.HealthLost} HP)" : "");

    // Online each PC names its own result: the players are never told which side is Player 1.
    private static string Victory(DuelOutcome outcome, PlayerSide? local = null) => (outcome, local) switch
    {
        (DuelOutcome.Draw, _) => "Draw.",
        (DuelOutcome.PlayerOneWins, PlayerSide.One) or (DuelOutcome.PlayerTwoWins, PlayerSide.Two) => "Victory!",
        (DuelOutcome.PlayerOneWins, PlayerSide.Two) or (DuelOutcome.PlayerTwoWins, PlayerSide.One) => "Defeat.",
        (DuelOutcome.PlayerOneWins, _) => "Player 1 wins.",
        (DuelOutcome.PlayerTwoWins, _) => "Player 2 wins.",
        _ => ""
    };

    private static PlayerSide Other(PlayerSide player) => player == PlayerSide.One ? PlayerSide.Two : PlayerSide.One;

    private static void Clear(Node root)
    {
        foreach (var child in root.GetChildren())
        {
            root.RemoveChild(child);
            child.QueueFree();
        }
    }
}
