using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Screens;

namespace StsPvp;

internal sealed partial class ArenaScreen
{
    private static async Task CheckDiscardAndPiles(ArenaScreen session)
    {
        var combat = session.combatRoom!;
        var ui = combat.Room.Ui;
        var caps = combat.Host.GlobalUi.CapstoneContainer;
        var piles = combat.LocalPlayer.PlayerCombatState!;
        var duel = session.duel!;
        var game = NGame.Instance!;
        var viewport = ui.GetViewport();
        async Task CheckKeywords(Control pileScreen)
        {
            var grid = pileScreen.FindChildren("*", "", true, false).OfType<NCardGrid>().First();
            for (var frame = 0; frame < 30 && !grid.CurrentlyDisplayedCardHolders.Any(h => h.CardModel != null); frame++)
                await Frames(ui, 1);
            var holder = grid.CurrentlyDisplayedCardHolders.First(h => h.CardModel?.HoverTips.Any() == true);
            var center = holder.Hitbox.GetGlobalRect().Intersection(viewport.GetVisibleRect()).GetCenter();
            viewport.PushInput(new InputEventMouseMotion { Position = center, GlobalPosition = center }, true);
            await Frames(ui, 3);
            var tips = game.HoverTipsContainer!.GetChildren().OfType<NHoverTipSet>().FirstOrDefault(t =>
                t.IsVisibleInTree() && ReferenceEquals(AccessTools.Field(typeof(NHoverTipSet), "_owner").GetValue(t), holder));
            Require(tips is not null && tips.GetCanvasLayerNode().Layer > ui.GetCanvasLayerNode().Layer,
                $"Missing keyword descriptions for {holder.CardModel!.Id} in {pileScreen.Name}. Hovered {viewport.GuiGetHoveredControl()?.GetPath()}.");
            if (pileScreen is NDeckViewScreen)
            {
                await Screenshot(ui, "STSPVP_SMOKE_KEYWORDS_SCREENSHOT");
                foreach (var pressed in new[] { true, false })
                    viewport.PushInput(new InputEventMouseButton
                    {
                        ButtonIndex = MouseButton.Left, Pressed = pressed, Position = center, GlobalPosition = center,
                        ButtonMask = pressed ? MouseButtonMask.Left : 0
                    }, true);
                await Frames(ui, 3);
                Require(game.InspectCardScreen is { Visible: true } detail &&
                    detail.GetCanvasLayerNode().Layer > ui.GetCanvasLayerNode().Layer,
                    "Opening a deck card did not show the native card detail over combat.");
                viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = true }, true);
                viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = false }, true);
                for (var frame = 0; frame < 60 && NativeDuelPopups.IsInspecting; frame++)
                    await Frames(ui, 1);
                Require(!NativeDuelPopups.IsInspecting && ReferenceEquals(caps.CurrentCapstoneScreen, pileScreen),
                    "Closing a card detail did not return to the deck.");
            }
        }

        async Task Inspect(NCombatCardPile button, CardPile pile, IReadOnlyList<StsPvp.Combat.DuelCard> expected)
        {
            Require(button.IsEnabled && expected.Count > 0, $"The {pile.Type} pile is unavailable.");
            button.ForceClick();
            await Frames(combat.Room, 3);
            // The native draw pile holds the true draw order so native draw
            // commands take the right card; the duel's inspection list is
            // sorted to hide that order. Compare the draw pile as a multiset.
            var shown = (caps.CurrentCapstoneScreen as NCardPileScreen)?.Pile.Cards.Select(card => card.Id.Entry) ?? [];
            var wanted = expected.Select(card => card.Id);
            if (pile.Type == PileType.Draw)
            {
                shown = shown.Order(StringComparer.Ordinal);
                wanted = wanted.Order(StringComparer.Ordinal);
            }
            Require(caps.CurrentCapstoneScreen is NCardPileScreen screen && ReferenceEquals(screen.Pile, pile)
                && shown.SequenceEqual(wanted), $"The native {pile.Type} inspection shows the wrong cards.");
            await CheckKeywords((Control)caps.CurrentCapstoneScreen!);
            caps.Close();
            await Frames(combat.Room, 3);
        }

        combat.Host.GlobalUi.RelicInventory.RelicNodes.First().ForceClick();
        await Frames(ui, 3);
        var inspector = game.InspectRelicScreen;
        Require(inspector is { Visible: true } && inspector.GetCanvasLayerNode().Layer > ui.GetCanvasLayerNode().Layer
            && NativeDuelPopups.IsInspecting && !string.IsNullOrWhiteSpace(inspector.GetNode<RichTextLabel>("%RelicDescription").Text),
            "The starter relic description did not appear over combat.");
        await Screenshot(ui, "STSPVP_SMOKE_RELIC_SCREENSHOT");
        viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = true }, true);
        viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = false }, true);
        for (var frame = 0; frame < 60 && NativeDuelPopups.IsInspecting; frame++)
            await Frames(ui, 1);
        Require(!NativeDuelPopups.IsInspecting && DuelPauseMenu.Find(session.screen) is null,
            "Closing the starter relic inspector did not return input to combat.");
        combat.Host.GlobalUi.TopBar.Deck.ForceClick();
        await Frames(ui, 4);
        Require(caps.CurrentCapstoneScreen is NDeckViewScreen, "The deck button did not open the deck.");
        await CheckKeywords((Control)caps.CurrentCapstoneScreen!);
        caps.Close();
        await Frames(ui, 4);
        Require(piles.DrawPile.Cards.Select(card => card.Id.Entry)
                .SequenceEqual(duel.DrawOrder(session.side).Reverse().Select(card => card.Id)),
            "The native draw pile is not in the duel's draw order (top card first).");
        await Inspect(ui.DrawPile, piles.DrawPile, duel.InspectDrawPile(session.side));
        var unplayable = session.library.Entries.First(entry => entry.Card.Unplayable).Card;
        Require(duel.AddToHand(session.side, unplayable) && duel.AddToHand(session.side, unplayable),
            "Could not insert duplicate unplayable cards for discard selection.");
        session.Render("");
        var duplicates = piles.Hand.Cards.Where(card => card.Id.Entry == unplayable.Id).ToArray();
        await InjectAndPlay(session.screen, "SURVIVOR");
        var before = duel.View(session.side);
        Require(before.PendingDiscard == 1 && ui.Hand.IsInCardSelection && !ui.EndTurnButton.IsEnabled,
            "Survivor did not require a native discard choice before End Turn.");
        var chosen = duplicates[^1];
        var holder = ui.Hand.GetCardHolder(chosen) ?? throw new InvalidOperationException("Missing selectable discard.");
        holder.EmitSignal(NCardHolder.SignalName.Pressed, holder);
        var confirm = ui.Hand.GetNode<NConfirmButton>("%SelectModeConfirmButton");
        Require(confirm.IsVisibleInTree() && confirm.IsEnabled, "The native discard confirmation is unavailable.");
        confirm.ForceClick();
        for (var frame = 0; frame < 110 && duel.View(session.side).PendingDiscard > 0; frame++)
            await Frames(combat.Room, 1);
        var after = duel.View(session.side);
        Require(after.PendingDiscard == 0 && !ui.Hand.IsInCardSelection && after.Energy == before.Energy
            && after.Hand.Count == before.Hand.Count - 1 && piles.DiscardPile.Cards.Contains(chosen)
            && piles.Hand.Cards.Contains(duplicates[0]),
            $"Wrong discard of {chosen.Id.Entry}. Pending {after.PendingDiscard}, mode {ui.Hand.CurrentMode}, " +
            $"hand {before.Hand.Count}->{after.Hand.Count}, energy {before.Energy}->{after.Energy}, destination {chosen.Pile?.Type}.");
        await Inspect(ui.DiscardPile, piles.DiscardPile, duel.InspectDiscardPile(session.side));
        var defender = session.library.Get("DEFEND_NECROBINDER")!.Card;
        Require(duel.AddToHand(session.side, defender), "Could not insert the skill for Hand Trick.");
        session.Render("");
        var chosenSkill = piles.Hand.Cards.Last(c => c.Id.Entry == defender.Id);
        var originalTipCount = chosenSkill.HoverTips.Count();
        await InjectAndPlay(session.screen, "HAND_TRICK");
        Require(duel.View(session.side).ChoosingSlySkill && ui.Hand.IsInCardSelection && !ui.EndTurnButton.IsEnabled,
            "Hand Trick did not require a skill selection.");
        var skillHolder = ui.Hand.GetCardHolder(chosenSkill)!;
        skillHolder.EmitSignal(NCardHolder.SignalName.Pressed, skillHolder);
        confirm.ForceClick();
        for (var frame = 0; frame < 90 && duel.View(session.side).ChoosingSlySkill; frame++)
            await Frames(ui, 1);
        Require(!duel.View(session.side).ChoosingSlySkill && piles.Hand.Cards.Contains(chosenSkill) && chosenSkill.IsSlyThisTurn
            && chosenSkill.HoverTips.Count() > originalTipCount,
            "Hand Trick did not leave the selected skill in hand with its Sly keyword and description.");
        // Spend the balance, leaving exactly one energy for Survivor and zero
        // for the three-energy Sly power selected through its discard prompt.
        while (duel.View(session.side).Energy > 1)
            await InjectAndPlay(session.screen, defender.Id);
        var abrasive = session.library.Get("ABRASIVE")!.Card;
        Require(duel.AddToHand(session.side, abrasive), "Could not insert Abrasive.");
        session.Render("");
        var power = piles.Hand.Cards.Last(c => c.Id.Entry == abrasive.Id);
        await InjectAndPlay(session.screen, "SURVIVOR");
        var pending = duel.View(session.side);
        Require(pending.Energy == 0 && pending.PendingDiscard == 1, "Sly test requires a zero-energy discard.");
        var powerHolder = ui.Hand.GetCardHolder(power)!;
        powerHolder.EmitSignal(NCardHolder.SignalName.Pressed, powerHolder);
        confirm.ForceClick();
        for (var frame = 0; frame < 90 && duel.View(session.side).PendingDiscard > 0; frame++)
            await Frames(ui, 1);
        var resolved = duel.View(session.side);
        Require(resolved.Energy == 0 && resolved.PendingDiscard == 0 && resolved.Thorns == pending.Thorns + 4
            && piles.ExhaustPile.Cards.Contains(power) && !piles.DiscardPile.Cards.Contains(power),
            "Discarding Abrasive at zero energy did not play it once and move the power to exhaust.");
        await Inspect(ui.ExhaustPile, piles.ExhaustPile, duel.InspectExhaustPile(session.side));
        GD.Print("[PvP Test] Native relic and pile inspectors, localized keyword tips, Hand Trick, discard and Sly autoplay passed.");
    }

    private static async Task AimStrike(ArenaScreen session, CardModel model)
    {
        var combat = session.combatRoom!;
        var hand = combat.Room.Ui.Hand;
        var viewport = hand.GetViewport();
        var initial = viewport.GetMousePosition();
        var point = initial;
        var nativeHand = combat.LocalPlayer.PlayerCombatState!.Hand;
        var energy = session.duel!.View(session.side).Energy;
        var headless = DisplayServer.GetName().Equals("headless", StringComparison.OrdinalIgnoreCase);

        void Move(Vector2 position, MouseButtonMask buttons = 0)
        {
            viewport.WarpMouse(position);
            viewport.PushInput(new InputEventMouseMotion
            {
                Position = position, GlobalPosition = position, Relative = position - point, ButtonMask = buttons
            }, true);
            point = position;
        }

        void Button(MouseButton button, bool pressed, MouseButtonMask held)
        {
            viewport.PushInput(new InputEventMouseButton
            {
                ButtonIndex = button, Position = point, GlobalPosition = point, Pressed = pressed, ButtonMask = held
            }, true);
        }

        async Task PressCard()
        {
            var holder = hand.GetCardHolder(model) ?? throw new InvalidOperationException("Strike has no hand holder.");
            var hit = holder.Hitbox;
            var visible = viewport.GetVisibleRect();
            // At rest the lower part of each card extends below the viewport.
            var center = hit.GetGlobalRect().Intersection(visible).GetCenter();
            Move(center);
            await Frames(hand, 2);
            Button(MouseButton.Left, true, MouseButtonMask.Left);
            await Frames(hand, 2);
            Require(hand.InCardPlay, $"Mouse press missed Strike at {center}. Hovered {viewport.GuiGetHoveredControl()?.GetPath()}.");
        }

        async Task DragIntoPlay()
        {
            await PressCard();
            Move(viewport.GetVisibleRect().GetCenter(), MouseButtonMask.Left);
            for (var frame = 0; frame < 45 && !NTargetManager.Instance.IsInSelection; frame++)
                await Frames(hand, 1);
            Require(NTargetManager.Instance.IsInSelection, $"Dragging Strike did not open native targeting. Viewport mouse {viewport.GetMousePosition()}.");
        }

        try
        {
            await Frames(hand, 25);
            // The dummy display dispatches GUI events but GetMousePosition()
            // always returns zero. The rendered smoke exercises release-to-aim.
            if (headless)
                await PressCard();
            else
                await DragIntoPlay();
            Button(MouseButton.Right, true, MouseButtonMask.Right | MouseButtonMask.Left);
            Button(MouseButton.Right, false, MouseButtonMask.Left);
            Button(MouseButton.Left, false, 0);
            await Frames(hand, 10);
            Require(!hand.InCardPlay && nativeHand.Cards.Contains(model) && session.duel.View(session.side).Energy == energy,
                "Canceling native targeting consumed Strike or energy.");

            if (headless)
            {
                Require(model.TryManualPlay(combat.RivalActor.Entity), "Native Strike dispatch rejected the rival.");
                GD.Print("[PvP Test] Headless card press, cancel and native targeted play passed. Pointer aiming requires a rendered viewport.");
                return;
            }
            await DragIntoPlay();
            Move(combat.RivalActor.Hitbox.GetGlobalRect().GetCenter(), MouseButtonMask.Left);
            await Frames(hand, 3);
            Button(MouseButton.Left, false, 0);
            await Frames(hand, 4);
            Require(!nativeHand.Cards.Contains(model) && combat.Room.LastTargetedCreature == combat.RivalActor.Entity,
                $"Strike release missed the rival. Hovered {viewport.GuiGetHoveredControl()?.GetPath()}.");
            GD.Print("[PvP Test] Mouse drag, targeting cancel, and release on the mirrored opponent passed.");
        }
        finally
        {
            Button(MouseButton.Left, false, 0);
            Move(initial);
        }
    }
}
