using Godot;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;

namespace StsPvp;

internal sealed class NativePileSelection
{
    private readonly NOverlayStack stack;
    private NSimpleCardSelectScreen? selection;

    internal NativePileSelection(NOverlayStack stack) => this.stack = stack;

    internal bool Cancel()
    {
        if (selection is null || !selection.IsInsideTree())
            return false;
        stack.Remove(selection);
        return true;
    }

    internal async Task<IReadOnlyList<int>> Choose(IReadOnlyList<CardModel> cards, int count)
    {
        if (selection is not null)
            return [];
        var prefs = new CardSelectorPrefs(CardSelectorPrefs.TransformSelectionPrompt, count)
        {
            RequireManualConfirmation = true,
            Cancelable = true
        };
        selection = NSimpleCardSelectScreen.Create(cards, prefs)
            ?? throw new InvalidOperationException("The game could not create the draw-pile selection screen.");
        selection.Name = "NativeDrawPileChoice";
        try
        {
            stack.Push(selection);
            var chosen = await selection.CardsSelected();
            return chosen.Select(card => cards.ToList().FindIndex(candidate => ReferenceEquals(card, candidate))).ToArray();
        }
        catch (OperationCanceledException)
        {
            return [];
        }
        finally
        {
            selection = null;
        }
    }
}
