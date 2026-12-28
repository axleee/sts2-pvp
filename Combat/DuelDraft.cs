using System;
using System.Collections.Generic;
using System.Linq;

namespace StsPvp.Combat;

public enum DraftRarity
{
    Common,
    Uncommon,
    Rare
}

/// <summary>
/// The draft before a duel (decided 2026-11-29): each player gets seven card rewards from their
/// character's approved cards, four common, two uncommon and one rare. Each reward offers three
/// cards of its rarity; the player takes one or skips it. Offers follow from the duel seed and the
/// side, so both PCs of an online duel roll the same offers for each player.
/// </summary>
public static class DuelDraft
{
    public const int OptionsPerReward = 3;

    public static IReadOnlyList<DraftRarity> Rewards { get; } = Array.AsReadOnly(new[]
    {
        DraftRarity.Common, DraftRarity.Common, DraftRarity.Common, DraftRarity.Common,
        DraftRarity.Uncommon, DraftRarity.Uncommon, DraftRarity.Rare
    });

    /// <summary>
    /// One offer per reward. A card is offered once per player while its rarity has unoffered
    /// cards left; the pool order does not matter (ids are sorted first).
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> Offers(IReadOnlyDictionary<DraftRarity, IReadOnlyList<string>> pool,
        int seed, PlayerSide side)
    {
        var random = new Random(Seed(seed, side));
        var offered = new HashSet<string>(StringComparer.Ordinal);
        var offers = new List<IReadOnlyList<string>>();
        foreach (var rarity in Rewards)
        {
            var cards = pool.TryGetValue(rarity, out var ids)
                ? ids.Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray()
                : [];
            var fresh = cards.Where(id => !offered.Contains(id)).ToList();
            var seen = cards.Where(offered.Contains).ToList();
            var offer = new List<string>();
            while (offer.Count < OptionsPerReward && fresh.Count + seen.Count > 0)
            {
                var from = fresh.Count > 0 ? fresh : seen;
                var index = random.Next(from.Count);
                offer.Add(from[index]);
                from.RemoveAt(index);
            }
            offered.UnionWith(offer);
            offers.Add(offer.AsReadOnly());
        }
        return offers.AsReadOnly();
    }

    /// <summary>
    /// The cards a draft adds to the deck, in reward order. <paramref name="picks"/> has one entry
    /// per reward: a card of its offer, or null when skipped. Null when the picks do not fit.
    /// </summary>
    public static IReadOnlyList<string>? Deck(IReadOnlyList<IReadOnlyList<string>> offers, IReadOnlyList<string?> picks)
    {
        if (picks.Count != offers.Count)
            return null;
        var deck = new List<string>();
        for (var index = 0; index < picks.Count; index++)
        {
            if (picks[index] is not { } pick)
                continue;
            if (!offers[index].Contains(pick, StringComparer.Ordinal))
                return null;
            deck.Add(pick);
        }
        return deck.AsReadOnly();
    }

    // Explicit arithmetic: string and HashCode hashes differ between processes.
    private static int Seed(int seed, PlayerSide side) =>
        unchecked(seed * 1_000_003 + ((int)side + 1) * 0x2545F491 + 0x0D2A_F7);
}
