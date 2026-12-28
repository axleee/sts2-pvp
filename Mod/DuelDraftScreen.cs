using Godot;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Rewards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Unlocks;
using MegaCrit.Sts2.addons.mega_text;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>
/// The draft before a duel, built from the native post-combat rewards screen: its window, header,
/// scrolling list of native reward buttons (one card reward per draft slot, with the native common,
/// uncommon or rare icon) and its Proceed button, here "Begin Fight". A reward opens the native card
/// reward screen with its three cards and Skip. The native scripts' setup is skipped for these
/// instances because it drives a run's reward synchronizer, which a duel does not have.
/// </summary>
internal sealed class DuelDraftScreen
{
    internal const string NodeName = "DuelDraft";
    private static readonly HashSet<GodotObject> owned = new(ReferenceEqualityComparer.Instance);
    private static readonly string RewardsScene = SceneHelper.GetScenePath("screens/rewards_screen");
    private static readonly string CardsScene = SceneHelper.GetScenePath("screens/card_selection/card_reward_selection_screen");

    internal static DuelDraftScreen? Current { get; private set; }

    private readonly Control root;
    private readonly NRewardsScreen rewards;
    private readonly NProceedButton proceed;
    private readonly Control window;
    private readonly Control container;
    private readonly NScrollbar scrollbar;
    private readonly Control waiting;
    // The native screen's own list (its scrolling and focus code reads it).
    private readonly List<Control> buttons;
    private readonly Dictionary<int, NRewardButton> bySlot = [];
    private readonly HashSet<int> opened = [];
    private readonly CardLibrary library;
    private readonly Func<IReadOnlyList<string?>, Task<bool>>? confirm;
    private readonly TaskCompletionSource<IReadOnlyList<string?>?> done = new();
    private readonly string?[] picks;
    private bool confirming;

    internal IReadOnlyList<IReadOnlyList<string>> Offers { get; }
    internal IReadOnlyList<string?> Picks => picks;
    internal NCardRewardSelectionScreen? Choosing { get; private set; }
    internal NProceedButton BeginFight => proceed;
    internal NRewardButton? Button(int slot) => bySlot.GetValueOrDefault(slot);
    internal bool Waiting => waiting.Visible;

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.DeclaredMethod(typeof(NRewardsScreen), nameof(NRewardsScreen._Ready)),
            prefix: new HarmonyMethod(typeof(DuelDraftScreen), nameof(SkipOwned)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(NRewardButton), "GetReward"),
            prefix: new HarmonyMethod(typeof(DuelDraftScreen), nameof(ChooseDraftReward)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(NCardRewardSelectionScreen), "PowerCardFtueCheck"),
            prefix: new HarmonyMethod(typeof(DuelDraftScreen), nameof(SkipOwned)));
    }

    private static bool SkipOwned(Node __instance) => !owned.Contains(__instance);

    // NProceedButton subscribes to the run's map vote and map ping synchronizers when it enters the
    // tree and unsubscribes when it leaves; the menu's idle RunManager has none. Stand-ins that never
    // fire fill in for exactly those moments. (Patching NProceedButton itself is avoided: any patch
    // of its _Ready made the duel rooms' own Proceed buttons throw.)
    private static void WithRunStandIns(Action action)
    {
        var run = RunManager.Instance;
        var map = AccessTools.Property(typeof(RunManager), nameof(RunManager.MapSelectionSynchronizer));
        var flavor = AccessTools.Property(typeof(RunManager), nameof(RunManager.FlavorSynchronizer));
        var oldMap = map.GetValue(run);
        var oldFlavor = flavor.GetValue(run);
        if (oldMap is null)
            map.SetValue(run, RuntimeHelpers.GetUninitializedObject(typeof(MapSelectionSynchronizer)));
        if (oldFlavor is null)
            flavor.SetValue(run, RuntimeHelpers.GetUninitializedObject(typeof(FlavorSynchronizer)));
        try
        {
            action();
        }
        finally
        {
            map.SetValue(run, oldMap);
            flavor.SetValue(run, oldFlavor);
        }
    }

    private static bool ChooseDraftReward(NRewardButton __instance, ref Task __result)
    {
        if (__instance.Reward is not DraftReward reward || Current is not { } draft)
            return true;
        __result = draft.Choose(__instance, reward.Slot);
        return false;
    }

    /// <summary>
    /// Shows the draft over <paramref name="parent"/> and returns one pick per reward (null =
    /// skipped), or null if the draft was abandoned. <paramref name="confirm"/> runs on Begin Fight
    /// (online: send the picks and wait for the opponent's); false abandons the draft.
    /// </summary>
    internal static Task<IReadOnlyList<string?>?> Show(Control parent, string title, CharacterModel character,
        IReadOnlyList<IReadOnlyList<string>> offers, CardLibrary library, Func<IReadOnlyList<string?>, Task<bool>>? confirm = null)
    {
        Current?.Close(null);
        var draft = new DuelDraftScreen(parent, title, character, offers, library, confirm);
        Current = draft;
        return draft.done.Task;
    }

    private DuelDraftScreen(Control parent, string title, CharacterModel character, IReadOnlyList<IReadOnlyList<string>> offers,
        CardLibrary library, Func<IReadOnlyList<string?>, Task<bool>>? confirm)
    {
        Offers = offers;
        this.library = library;
        this.confirm = confirm;
        picks = new string?[offers.Count];
        root = new Control { Name = NodeName, ZIndex = 1100, MouseFilter = Control.MouseFilterEnum.Stop };
        // The native overlay backstop: the screen underneath stays visible, darkened.
        var backstop = new ColorRect { Name = "Backstop", Color = new Color(0f, 0f, 0f, 0.85f), MouseFilter = Control.MouseFilterEnum.Stop };
        root.AddChild(backstop);
        backstop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        rewards = GD.Load<PackedScene>(RewardsScene).Instantiate<NRewardsScreen>(PackedScene.GenEditState.Disabled);
        rewards.Name = "DraftRewards";
        owned.Add(rewards);
        proceed = rewards.GetNode<NProceedButton>("ProceedButton");
        owned.Add(proceed);
        // Hidden until its fields are set: the native _Process scrolls the list while visible.
        rewards.Visible = false;
        root.AddChild(rewards);
        WithRunStandIns(() => parent.AddChild(root));
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        rewards.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        // After the whole tree has left: the children's _ExitTree still needs to know them.
        root.TreeExited += () =>
        {
            owned.Remove(rewards);
            owned.Remove(proceed);
            if (Current == this)
                Current = null;
            done.TrySetResult(null);
        };

        window = rewards.GetNode<Control>("Rewards");
        container = rewards.GetNode<Control>("%RewardsContainer");
        scrollbar = rewards.GetNode<NScrollbar>("%Scrollbar");
        waiting = rewards.GetNode<Control>("%WaitingForOtherPlayers");
        Set("_proceedButton", proceed);
        Set("_rewardContainerMask", rewards.GetNode<Control>("%RewardContainerMask"));
        Set("_rewardsContainer", container);
        Set("_scrollbar", scrollbar);
        Set("_headerLabel", rewards.GetNode<MegaLabel>("%HeaderLabel"));
        Set("_waitingForOtherPlayersOverlay", waiting);
        Set("_rewardsWindow", window);
        Set("_targetDragPos", new Vector2(container.Position.X, 35f));
        buttons = (List<Control>)AccessTools.Field(typeof(NRewardsScreen), "_rewardButtons").GetValue(rewards)!;
        scrollbar.Connect(NScrollbar.SignalName.MousePressed, Callable.From<InputEvent>(_ => Set("_scrollbarPressed", true)));
        scrollbar.Connect(NScrollbar.SignalName.MouseReleased, Callable.From<InputEvent>(_ => Set("_scrollbarPressed", false)));

        rewards.GetNode<MegaLabel>("%HeaderLabel").SetTextAutoSize(title);
        waiting.Visible = false;
        waiting.GetNode<MegaLabel>("Label").SetTextAutoSize("Waiting for your opponent…");

        // Each reward needs an owner; a throwaway player of the drafted character.
        var player = Player.CreateForNewRun(character, UnlockState.all, 1);
        for (var slot = 0; slot < offers.Count; slot++)
        {
            if (offers[slot].Count == 0)
                continue;
            var button = NRewardButton.Create(new DraftReward(player, DuelDraft.Rewards[slot], slot), rewards);
            button.Name = $"DraftReward{slot}";
            container.AddChild(button);
            buttons.Add(button);
            bySlot[slot] = button;
        }
        RefreshList();

        proceed.GetNode<MegaLabel>("%Label").SetTextAutoSize("Begin Fight");
        proceed.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => TaskHelper.RunSafely(OnBeginFight())));
        rewards.Visible = true;
        proceed.Enable();
        proceed.SetPulseState(buttons.Count == 0);

        // The native reward window's entrance.
        window.Modulate = StsColors.transparentBlack;
        var tween = window.CreateTween().SetParallel();
        tween.TweenProperty(window, "modulate", Colors.White, 0.5);
        tween.TweenProperty(window, "position:y", window.Position.Y, 0.5).SetEase(Tween.EaseType.Out)
            .SetTrans(Tween.TransitionType.Back).From(window.Position.Y + 100f);
    }

    private void Set(string field, object value) => AccessTools.Field(typeof(NRewardsScreen), field).SetValue(rewards, value);

    // The native UpdateScreenState, without the run's reward set.
    private void RefreshList()
    {
        container.ResetSize();
        var canScroll = container.Size.Y >= 400f;
        scrollbar.Visible = canScroll;
        scrollbar.MouseFilter = canScroll ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
        if (!canScroll)
            Set("_targetDragPos", new Vector2(container.Position.X, 35f));
        for (var index = 0; index < buttons.Count; index++)
        {
            var button = buttons[index];
            button.FocusNeighborLeft = button.FocusNeighborRight = button.GetPath();
            button.FocusNeighborTop = buttons[Math.Max(index - 1, 0)].GetPath();
            button.FocusNeighborBottom = buttons[Math.Min(index + 1, buttons.Count - 1)].GetPath();
        }
    }

    // A reward was clicked: its three cards on the native card reward screen.
    private async Task Choose(NRewardButton button, int slot)
    {
        if (Choosing is not null || confirming)
            return;
        button.Disable();
        opened.Add(slot);
        var screen = GD.Load<PackedScene>(CardsScene).Instantiate<NCardRewardSelectionScreen>(PackedScene.GenEditState.Disabled);
        screen.Name = "DraftCards";
        owned.Add(screen);
        var options = Offers[slot].Select(id => new CardCreationResult(library.Get(id)!.Model.ToMutable())).ToList();
        AccessTools.Field(typeof(NCardRewardSelectionScreen), "_options").SetValue(screen, options);
        AccessTools.Field(typeof(NCardRewardSelectionScreen), "_extraOptions").SetValue(screen,
            new List<CardRewardAlternative> { new("Skip", PostAlternateCardRewardAction.EndSelectionAndDoNotCompleteReward) });
        Choosing = screen;
        // As the overlay stack does: the rewards window fades and Proceed leaves while the cards are shown.
        proceed.Disable();
        var fade = window.CreateTween();
        fade.TweenProperty(window, "modulate:a", 0f, 0.25);
        root.AddChild(screen);
        screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var selected = screen.OptionSelected();
        screen.AfterOverlayOpened();
        int? index;
        try
        {
            index = await selected;
        }
        catch (TaskCanceledException)
        {
            index = null;
        }
        Choosing = null;
        owned.Remove(screen);
        if (GodotObject.IsInstanceValid(screen))
        {
            screen.GetParent()?.RemoveChild(screen);
            screen.QueueFree();
        }
        if (!GodotObject.IsInstanceValid(root) || !root.IsInsideTree())
            return;
        var show = window.CreateTween();
        show.TweenProperty(window, "modulate:a", 1f, 0.25);
        proceed.Enable();
        if (index is { } chosen && chosen < Offers[slot].Count)
        {
            picks[slot] = Offers[slot][chosen];
            GD.Print($"[PvP Test] Draft: reward {slot + 1} took {picks[slot]}");
            // The native RemoveButton: a claimed reward leaves the list.
            var at = buttons.IndexOf(button);
            buttons.Remove(button);
            bySlot.Remove(slot);
            button.GetParent()?.RemoveChild(button);
            button.QueueFree();
            if (buttons.Count > 0)
                buttons[Math.Min(at, buttons.Count - 1)].TryGrabFocus();
            RefreshList();
        }
        else
        {
            GD.Print($"[PvP Test] Draft: reward {slot + 1} skipped");
            button.Enable();
        }
        // Begin Fight pulses once every remaining reward has been looked at, as Proceed does.
        proceed.SetPulseState(bySlot.Keys.All(opened.Contains));
    }

    private async Task OnBeginFight()
    {
        if (confirming || Choosing is not null || !proceed.IsEnabled)
            return;
        confirming = true;
        proceed.Disable();
        foreach (var button in buttons)
            ((NRewardButton)button).Disable();
        var chosen = picks.ToArray();
        GD.Print($"[PvP Test] Draft: Begin Fight with {chosen.Count(pick => pick is not null)} cards");
        if (confirm is not null)
        {
            waiting.Visible = true;
            if (!await confirm(chosen))
            {
                Close(null);
                return;
            }
        }
        Close(chosen);
    }

    /// <summary>Ends the draft with <paramref name="result"/> (null: abandoned) and removes it.</summary>
    internal void Close(IReadOnlyList<string?>? result)
    {
        done.TrySetResult(result);
        if (Current == this)
            Current = null;
        if (GodotObject.IsInstanceValid(root) && !root.IsQueuedForDeletion())
        {
            if (root.GetParent() is { } parent)
                WithRunStandIns(() => parent.RemoveChild(root));
            root.QueueFree();
        }
    }

    /// <summary>
    /// Test driver: plays the next draft through its native controls (reward button, card or Skip on
    /// the card reward screen, Begin Fight). <paramref name="choice"/> gives the option taken per
    /// reward, or null to skip it; <paramref name="capture"/> is called with "draft" and "draft-cards".
    /// Returns the picks as Begin Fight sent them.
    /// </summary>
    internal static async Task<IReadOnlyList<string?>> DriveForTest(Node node, Func<int, int?> choice, Func<string, Task>? capture = null)
    {
        var tree = node.GetTree();
        async Task Frames(int count)
        {
            for (var frame = 0; frame < count; frame++)
                await node.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
        DuelDraftScreen? draft = null;
        for (var frame = 0; frame < 900 && (draft = Current) is null; frame++)
            await Frames(1);
        if (draft is null)
            throw new InvalidOperationException("The draft did not open.");
        if (draft.bySlot.Count != DuelDraft.Rewards.Count || draft.Offers.Any(offer => offer.Count != DuelDraft.OptionsPerReward))
            throw new InvalidOperationException($"The draft shows {draft.bySlot.Count} rewards with offers " +
                $"{string.Join("/", draft.Offers.Select(offer => offer.Count))}.");
        // The window's entrance.
        await Frames(40);
        var view = draft.root.GetViewportRect();
        if (!view.Encloses(draft.window.GetGlobalRect()) || !view.Encloses(draft.proceed.GetGlobalRect()))
            throw new InvalidOperationException("The draft window or Begin Fight leaves the screen.");
        if (capture is not null)
            await capture("draft");
        for (var slot = 0; slot < draft.Offers.Count; slot++)
        {
            var button = draft.Button(slot) ?? throw new InvalidOperationException($"Reward {slot + 1} is missing.");
            button.ForceClick();
            for (var frame = 0; frame < 120 && draft.Choosing is null; frame++)
                await Frames(1);
            var screen = draft.Choosing ?? throw new InvalidOperationException($"Reward {slot + 1} did not open its cards.");
            // Native: the cards take no clicks for 0.35 s after opening.
            await Frames(45);
            var holders = screen.GetNode("UI/CardRow").GetChildren().OfType<NGridCardHolder>().ToArray();
            if (holders.Length != draft.Offers[slot].Count ||
                holders.Select(holder => holder.CardModel?.Id.Entry).SequenceEqual(draft.Offers[slot]) == false)
                throw new InvalidOperationException($"Reward {slot + 1} shows the wrong cards.");
            if (capture is not null && slot == draft.Offers.Count - 1)
                await capture("draft-cards");
            var index = choice(slot);
            if (index is { } taken)
                holders[taken].EmitSignal(NCardHolder.SignalName.Pressed, holders[taken]);
            else
                screen.GetNode("UI/RewardAlternatives").GetChildren().OfType<NCardRewardAlternativeButton>().First().ForceClick();
            for (var frame = 0; frame < 120 && draft.Choosing is not null; frame++)
                await Frames(1);
            if (draft.Choosing is not null)
                throw new InvalidOperationException($"Reward {slot + 1}'s cards did not close.");
            var expected = index is { } at ? draft.Offers[slot][at] : null;
            if (draft.picks[slot] != expected || (expected is null) != draft.bySlot.ContainsKey(slot))
                throw new InvalidOperationException($"Reward {slot + 1}: pick {draft.picks[slot] ?? "none"}, expected {expected ?? "none"}.");
            await Frames(15);
        }
        var picks = draft.picks.ToArray();
        draft.proceed.ForceClick();
        return picks;
    }

    /// <summary>A draft slot as a native card reward (icon by rarity, "Add a card to your deck").</summary>
    private sealed class DraftReward(Player player, DraftRarity rarity, int slot) : Reward(player)
    {
        internal int Slot { get; } = slot;
        protected override RewardType RewardType => RewardType.Card;
        public override int RewardsSetIndex => 5;
        public override LocString Description => new("gameplay_ui", "COMBAT_REWARD_ADD_CARD");
        public override bool IsPopulated => true;

        protected override string IconPath => ImageHelper.GetImagePath(rarity switch
        {
            DraftRarity.Rare => "ui/reward_screen/reward_icon_rare.png",
            DraftRarity.Uncommon => "ui/reward_screen/reward_icon_uncommon.png",
            _ => "ui/reward_screen/reward_icon_card.png"
        });

        public override void Populate() { }
        protected override Task<bool> OnSelect() => Task.FromResult(false);
        public override void MarkContentAsSeen() { }
    }
}
