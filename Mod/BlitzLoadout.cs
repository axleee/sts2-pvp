using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Players;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>A deck card as a Blitz run built it (upgrades and enchantment included).</summary>
internal sealed record BlitzCard(string Id, int Upgrades = 0, string? Enchantment = null, int EnchantmentAmount = 0);

/// <summary>
/// What a player brings from their Blitz run into an act's duel (decided 2026-11-29: everything):
/// the deck with upgrades and enchantments, relics, potions, and the HP to start at (full, or half
/// after dying in the run). Both PCs build the duel from the same two loadouts, so the order of
/// <see cref="Deck"/> is part of the duel's determinism.
/// </summary>
internal sealed record BlitzLoadout(string Character, int MaxHp, int Hp, IReadOnlyList<BlitzCard> Deck,
    IReadOnlyList<string> Relics, IReadOnlyList<string> Potions, int PotionSlots = 3)
{
    internal static BlitzLoadout From(Player player, bool died) => new(
        player.Character.Id.Entry,
        player.Creature.MaxHp,
        died ? Math.Max(1, player.Creature.MaxHp / 2) : player.Creature.MaxHp,
        player.Deck.Cards.Select(card => new BlitzCard(card.Id.Entry, card.CurrentUpgradeLevel,
            card.Enchantment?.Id.Entry, card.Enchantment?.Amount ?? 0)).ToArray(),
        player.Relics.Select(relic => relic.Id.Entry).ToArray(),
        player.PotionSlots.OfType<MegaCrit.Sts2.Core.Models.PotionModel>().Select(potion => potion.Id.Entry).ToArray(),
        player.MaxPotionCount);

    /// <summary>The deck cards the duel can play, in deck order; the rest are named in <paramref name="dropped"/>.</summary>
    internal IReadOnlyList<BlitzCard> DuelDeck(out IReadOnlyList<string> dropped)
    {
        dropped = Deck.Where(card => !BlitzMatch.IsDuelCard(card.Id)).Select(card => card.Id).ToArray();
        return Deck.Where(card => BlitzMatch.IsDuelCard(card.Id)).ToArray();
    }

    internal string Serialize() => JsonSerializer.Serialize(this);

    internal static BlitzLoadout? Parse(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<BlitzLoadout>(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public override string ToString() =>
        $"{Character} {Hp}/{MaxHp} HP, {Deck.Count} cards ({Deck.Count(card => card.Upgrades > 0)} upgraded, " +
        $"{Deck.Count(card => card.Enchantment is not null)} enchanted), relics {string.Join(",", Relics)}, " +
        $"potions {string.Join(",", Potions)}";
}
