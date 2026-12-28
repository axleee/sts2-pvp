using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using StsPvp.Combat;

namespace StsPvp;

// Catalogue models describe a card type. A combat copy may have its own
// upgrades, enchantment, costs, keywords or card-specific fields.
internal sealed class NativeDuelPiles
{
    private static readonly ConditionalWeakTable<Duel, NativeDuelPiles> sessions = new();
    private readonly Dictionary<long, CardModel> models = new();
    private readonly HashSet<CardModel> claimed = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<CardModel, DuelCard> cards = new(ReferenceEqualityComparer.Instance);

    internal static NativeDuelPiles For(Duel match) => sessions.GetOrCreateValue(match);

    internal CardModel? Find(long instanceId) => models.GetValueOrDefault(instanceId);

    internal CardModel Model(DuelCard spec, CardLibrary library, ICombatState state, Player owner)
    {
        if (!models.TryGetValue(spec.InstanceId, out var card))
        {
            var entry = library.Get(spec.Id) ?? throw new InvalidOperationException($"Missing native card {spec.Id}.");
            card = state.CreateCard(entry.Model, owner);
            // A Blitz deck card brings its upgrades (the duel card already has their values).
            CardLibrary.Upgraded(card, spec.Upgrades, spec.SavedState);
            // And its enchantment: the game's own card play then runs it.
            if (spec.Enchantment is { } enchantment)
                NativeModels.Enchant(card, enchantment, spec.EnchantmentAmount);
            card.DeckVersion = DeckVersion(spec, owner);
            models.Add(spec.InstanceId, card);
        }
        else if (card.Owner != owner)
        {
            card.Pile?.RemoveInternal(card, true);
            card.CombatState?.RemoveCard(card);
            state.AddCard(card, owner);
        }
        cards[card] = spec;
        return card;
    }

    // The card in the native run's deck this combat copy comes from: growth (Genetic Algorithm,
    // Goopy) reaches it as natively, and from there the Blitz run (BlitzMatch.CarryBack). A side's
    // first instances are its deck; equal cards are interchangeable.
    private CardModel? DeckVersion(DuelCard spec, Player owner)
    {
        if ((spec.InstanceId & (1L << 40) - 1) > owner.Deck.Cards.Count)
            return null;
        var original = owner.Deck.Cards.FirstOrDefault(card => !claimed.Contains(card) && card.Id.Entry == spec.Id &&
            card.CurrentUpgradeLevel == spec.Upgrades && card.Enchantment?.Id.Entry == spec.Enchantment &&
            (card.Enchantment?.Amount ?? 0) == spec.EnchantmentAmount && SavedState.Read(card) == spec.SavedState);
        if (original is not null)
            claimed.Add(original);
        return original;
    }

    internal IReadOnlyList<DuelCard> Export(CardPile pile, CardLibrary library, Duel duel, PlayerSide side, bool reverse = false)
    {
        var result = new DuelCard[pile.Cards.Count];
        for (var index = 0; index < pile.Cards.Count; index++)
        {
            var model = pile.Cards[index];
            if (!cards.TryGetValue(model, out var spec))
            {
                var entry = library.Get(model.Id.Entry)
                    ?? throw new InvalidOperationException($"No duel definition for generated card {model.Id}.");
                spec = duel.NewInstance(side, entry.Card);
                models.Add(spec.InstanceId, model);
            }
            // Printed = the card as the deck holds it (with a Blitz deck card's upgrades).
            var printed = library.Card(model.Id.Entry, spec.Upgrades, spec.Enchantment, spec.EnchantmentAmount, spec.SavedState);
            var cost = Math.Max(0, model.EnergyCost.GetWithModifiers(CostModifiers.All));
            var stars = Math.Max(0, model.GetStarCostWithModifiers());
            var keys = model.Keywords;
            var sly = model.IsSlyThisTurn;
            var changed = model.CurrentUpgradeLevel != spec.Upgrades || model.Enchantment is not null || model.Affliction is not null ||
                cost != printed.Cost || stars != printed.StarCost || model.BaseReplayCount > 1 || model.ExtraReplayThisTurn > 0;
            spec = spec.WithNativeTraits(cost, stars,
                model.Type == CardType.Power || model.ExhaustOnNextPlay || keys.Contains(CardKeyword.Exhaust),
                model.ShouldRetainThisTurn, keys.Contains(CardKeyword.Ethereal), sly,
                sly && (!keys.Contains(CardKeyword.Sly) || spec.TemporarySly),
                changed && DuelCardExclusions.Reason(spec.Id) is null && !spec.Unplayable);
            cards[model] = spec;
            result[reverse ? result.Length - 1 - index : index] = spec;
        }
        return result;
    }
}
