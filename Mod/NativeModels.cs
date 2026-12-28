using MegaCrit.Sts2.Core.Models;

namespace StsPvp;

/// <summary>Canonical native models by id entry (what a Blitz loadout records).</summary>
internal static class NativeModels
{
    private static Dictionary<string, EnchantmentModel>? enchantments;
    private static Dictionary<string, RelicModel>? relics;
    private static Dictionary<string, PotionModel>? potions;

    private static Dictionary<string, T> Index<T>(IEnumerable<T> models) where T : AbstractModel =>
        models.GroupBy(model => model.Id.Entry, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

    internal static EnchantmentModel? Enchantment(string id) =>
        (enchantments ??= Index(ModelDb.DebugEnchantments)).GetValueOrDefault(id);

    // Every relic the game can hand out (pools and starting relics) and any other registered one.
    internal static RelicModel? Relic(string id) =>
        (relics ??= Index(ModelDb.AllRelics)).GetValueOrDefault(id) ??
        ModelDb.GetByIdOrNull<RelicModel>(new ModelId(ModelId.SlugifyCategory<RelicModel>(), id));

    internal static PotionModel? Potion(string id) =>
        (potions ??= Index(ModelDb.AllPotions)).GetValueOrDefault(id) ??
        ModelDb.GetByIdOrNull<PotionModel>(new ModelId(ModelId.SlugifyCategory<PotionModel>(), id));

    /// <summary>
    /// Enchants a mutable card as the run's card was (no CanEnchant check: the run already
    /// allowed it). False when the enchantment is unknown.
    /// </summary>
    internal static bool Enchant(CardModel card, string id, int amount)
    {
        if (Enchantment(id) is not { } canonical || card.Enchantment is not null)
            return false;
        var enchantment = canonical.ToMutable();
        card.EnchantInternal(enchantment, amount);
        enchantment.ModifyCard();
        return true;
    }
}
