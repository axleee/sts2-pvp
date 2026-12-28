using Godot;
using MegaCrit.Sts2.Core.Localization;
using StsPvp.Combat;

namespace StsPvp;

internal sealed partial class ArenaScreen
{
    internal static bool HandlePause(Control button)
    {
        if (active?.combatRoom?.Host.GlobalUi.TopBar.Pause != button)
            return false;
        return HandleEscape();
    }

    internal static bool HandleEscape()
    {
        if (active is not { duel: not null } arena)
            return false;
        if (DuelPauseMenu.Close(arena.screen))
            return true;
        if (arena.transitioning)
            return true;
        if (NativeDuelPopups.CloseInspector())
            return true;
        if (arena.combatInput?.PlayingNative == true)
            return arena.combatRoom?.Room.Ui.Hand.IsInCardSelection != true &&
                arena.combatRoom?.Host.GlobalUi.Overlays.ScreenCount is not > 0;
        if (arena.combatInput?.CancelTargeting() == true)
            return true;
        if (arena.pileSelection?.Cancel() == true)
            return true;
        if (arena.combatRoom?.Host.GlobalUi.CapstoneContainer is { InUse: true } capstone)
        {
            capstone.Close();
            return true;
        }
        if (arena.screen.GetNodeOrNull<Window>("CardPicker") is { Visible: true } picker)
            picker.Hide();
        else
            arena.ShowDuelMenu();
        return true;
    }

    private NativePileSelection? pileSelection;
    private bool choosingCards;

    private async void ShowDrawPileChoice()
    {
        // Also while a turn starts: an auto-played card's choice belongs to that phase.
        if (duel is not { } match || choosingCards)
            return;
        var owner = side;
        var count = match.PendingTransformCount(owner);
        if (count == 0)
            return;

        choosingCards = true;
        try
        {
            var selector = pileSelection!;
            // The grid inspects its cards' owner to initialize the native combat piles.
            // Match the duel's public ordering while preserving individual card instances.
            var models = combatRoom!.LocalPlayer.PlayerCombatState!.DrawPile.Cards
                .OrderBy(card => card.Id.Entry, StringComparer.Ordinal).ToArray();
            var selected = await DuelInputs.Choose("draw-pile", Enumerable.Range(0, models.Length).ToArray(), count, count,
                index => models[index].Id.Entry, async () => await selector.Choose(models, count));
            if (selected.Count == count && duel == match)
            {
                var result = match.ChooseDrawPileCards(owner, selected);
                if (result.Success)
                    Render(result.Message);
            }
        }
        catch (Exception error)
        {
            GD.PushError($"[PvP Test] Native card selection failed: {error}");
            if (status is not null && GodotObject.IsInstanceValid(status))
                status.Text = "Unable to display the native card selector.";
        }
        finally
        {
            choosingCards = false;
        }
    }

    private void ShowDuelMenu()
    {
        if (transitioning || choosingCards || DuelPauseMenu.Find(screen) is not null)
            return;
        combatInput?.CancelTargeting();
        // Practice returns to the PvP character select; online it leaves the duel (and its lobby).
        DuelPauseMenu.Show(screen, combatRoom?.Host.GlobalUi.CapstoneContainer.GetNodeOrNull<Control>("CapstoneBackstop"),
        [
            (new LocString("gameplay_ui", "PAUSE_MENU.RESUME").GetFormattedText(), DuelPauseMenu.Resumed),
            (online is null ? "New Duel" : "Leave Duel", () => Close()),
            ("Main Menu", () => Close(toMainMenu: true)),
        ]);
    }

    private void ShowCardPicker()
    {
        if (online is not null)
            return;
        if (!CanUseCombatInput())
            return;

        combatInput?.CancelTargeting();
        var match = duel!;
        var recipient = side;
        var dialog = new AcceptDialog
        {
            Name = "CardPicker",
            Title = $"Spawn Cards · Add to Player {(int)recipient + 1}",
            OkButtonText = "Add to hand",
            DialogHideOnOk = false,
            Transient = true,
            Exclusive = true,
            // Sized from the viewport below; growing to the content could push it off screen.
            WrapControls = false
        };
        // The picker is its own embedded window, so Escape never reaches NGame._Input while it has focus.
        dialog.WindowInput += input =>
        {
            if (input is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
                return;
            dialog.SetInputAsHandled();
            dialog.Hide();
        };
        var visible = screen.GetViewport().GetVisibleRect().Size;
        var size = new Vector2I((int)Mathf.Min(680f, visible.X * 0.9f), (int)Mathf.Min(760f, visible.Y * 0.8f));
        dialog.MaxSize = new Vector2I((int)visible.X, (int)visible.Y);
        var content = new VBoxContainer();
        ArenaStyle.Space(content);
        var search = new LineEdit { Name = "SearchCards", PlaceholderText = "Search card name or ID", ClearButtonEnabled = true };
        content.AddChild(search);
        // The list takes the remaining height and scrolls through the whole catalog.
        var results = new ItemList { Name = "CardResults", SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        content.AddChild(results);
        var details = ArenaStyle.Label("", 16);
        details.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        details.MaxLinesVisible = 4;
        details.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        details.CustomMinimumSize = new Vector2(0, 62);
        content.AddChild(details);
        dialog.AddChild(content);
        screen.AddChild(dialog);

        var matches = new List<CardEntry>();
        CardEntry? selected = null;
        void Select(int index)
        {
            selected = matches[index];
            var card = selected.Card;
            details.Text = $"{card.Name}   ·   {card.Id}\n{card.Description.Replace('\n', ' ')}"
                + (card.UnsupportedReason is null ? "" : $"\n{card.UnsupportedReason} You can still inspect it in hand.");
            dialog.GetOkButton().Disabled = false;
        }
        void Filter(string query)
        {
            query = query.Trim();
            results.Clear();
            matches.Clear();
            selected = null;
            IEnumerable<CardEntry> entries = query.Length == 0 ? library.Entries : library.Entries
                .OrderByDescending(entry => entry.Card.Id.Equals(query, StringComparison.OrdinalIgnoreCase));
            foreach (var entry in entries)
            {
                if (!entry.Card.Name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !entry.Card.Id.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;
                matches.Add(entry);
                var card = entry.Card;
                results.AddItem(card.Name + (card.Unplayable ? "  ·  Unplayable" : card.IsSupported ? "" : "  ·  Not modeled"));
            }
            details.Text = matches.Count == 0 ? "No matching cards." : $"{matches.Count} cards";
            dialog.GetOkButton().Disabled = true;
            if (matches.Count > 0)
            {
                results.Select(0);
                Select(0);
            }
        }
        void AddSelected()
        {
            if (selected is null)
                return;
            if (!match.AddToHand(recipient, selected.Card))
            {
                details.Text = match.View(recipient).Hand.Count >= Duel.HandLimit
                    ? $"Hand is full ({Duel.HandLimit} cards)." : "Finish the pending choice before adding a card.";
                return;
            }
            DuelInputs.Record(new DuelInput(DuelInputKind.Spawn, recipient, match.Round, Card: selected.Card.Id));
            var cardName = selected.Card.Name;
            dialog.Hide();
            Render($"Added {cardName} to Player {(int)recipient + 1}'s hand.");
        }
        search.TextChanged += Filter;
        results.ItemSelected += index => Select((int)index);
        results.ItemActivated += index =>
        {
            Select((int)index);
            AddSelected();
        };
        dialog.Confirmed += AddSelected;
        dialog.Canceled += dialog.Hide;
        dialog.CloseRequested += dialog.Hide;
        dialog.VisibilityChanged += () => { if (!dialog.Visible) dialog.QueueFree(); };
        Filter("");
        dialog.PopupCentered(size);
        search.GrabFocus();
    }
}
