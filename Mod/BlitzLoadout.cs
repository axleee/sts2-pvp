using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Players;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>A deck card as a Blitz run built it (upgrades, enchantment and saved growth included).</summary>
internal sealed record BlitzCard(string Id, int Upgrades = 0, string? Enchantment = null, int EnchantmentAmount = 0,
    string? State = null);

/// <summary>The saved values of a side's relics and deck cards at the end of a duel (<see cref="SavedState"/>).</summary>
internal sealed record DuelLeftovers(IReadOnlyList<(string Id, string State)> Relics,
    IReadOnlyList<(string Id, string State, int Enchantment)> Deck);

/// <summary>
/// What a player brings from their Blitz run into an act's duel (decided 2026-11-29: everything):
/// the deck with upgrades and enchantments, relics, potions, and the HP the act left them (1 HP
/// after dying in it), with HP and max HP scaled up by act (<see cref="BlitzRules"/>). Both PCs build the duel from the same two loadouts, so the order of
/// <see cref="Deck"/> is part of the duel's determinism.
/// </summary>
internal sealed record BlitzLoadout(string Character, int MaxHp, int Hp, IReadOnlyList<BlitzCard> Deck,
    IReadOnlyList<string> Relics, IReadOnlyList<string> Potions, int PotionSlots = 3)
{
    /// <summary>What the run saved on each of <see cref="Relics"/> (counters, used up), see <see cref="SavedState"/>.</summary>
    public IReadOnlyList<string?> RelicStates { get; init; } = [];

    internal string? RelicState(int index) => RelicStates.ElementAtOrDefault(index);

    /// <summary>The run's relics that still work (a melted wax relic does not), in order.</summary>
    internal static MegaCrit.Sts2.Core.Models.RelicModel[] WorkingRelics(Player player) =>
        player.Relics.Where(relic => !relic.IsMelted).ToArray();

    /// <param name="act">The act whose boss duel this is, from 0.</param>
    /// <param name="testMaxHp">Tests: the run's max HP to assume (its HP in proportion), 0 for the real one.</param>
    internal static BlitzLoadout From(Player player, bool died, int act, int testMaxHp = 0)
    {
        var (hp, maxHp) = (player.Creature.CurrentHp, player.Creature.MaxHp);
        if (testMaxHp > 0)
            (hp, maxHp) = (Math.Max(1, hp * testMaxHp / maxHp), testMaxHp);
        (hp, maxHp) = BlitzRules.DuelHealth(hp, maxHp, act, died);
        return new BlitzLoadout(player.Character.Id.Entry, maxHp, hp,
            player.Deck.Cards.Select(card => new BlitzCard(card.Id.Entry, card.CurrentUpgradeLevel,
                card.Enchantment?.Id.Entry, card.Enchantment?.Amount ?? 0, SavedState.Read(card))).ToArray(),
            WorkingRelics(player).Select(relic => relic.Id.Entry).ToArray(),
            player.PotionSlots.OfType<MegaCrit.Sts2.Core.Models.PotionModel>().Select(potion => potion.Id.Entry).ToArray(),
            player.MaxPotionCount) { RelicStates = WorkingRelics(player).Select(SavedState.Read).ToArray() };
    }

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
