using System.Text.RegularExpressions;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using StsPvp.Combat;

namespace StsPvp;

internal sealed class CardLibrary
{
    private readonly Dictionary<string, CardEntry> cards;
    private readonly Dictionary<(string Id, int Upgrades, string? Enchantment, int Amount, string? State), DuelCard> upgraded = [];
    private readonly DuelCard? bomb;
    internal IReadOnlyList<CharacterModel> Characters { get; }
    internal IReadOnlyList<CardEntry> Entries { get; }

    internal CardLibrary()
    {
        var starterCards = StarterCards.Characters.SelectMany(character => character.Deck)
            .GroupBy(card => card.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        cards = new Dictionary<string, CardEntry>(StringComparer.OrdinalIgnoreCase);
        var nativeModels = ModelDb.AllCards.ToArray();
        var bombModel = nativeModels.FirstOrDefault(model => model.Id.Entry == "MINION_DIVE_BOMB");
        bomb = bombModel is null ? null : Convert(bombModel, ReadDescription(bombModel), null, null, out _);
        foreach (var model in nativeModels)
        {
            var id = model.Id.Entry;
            var description = ReadDescription(model);
            starterCards.TryGetValue(id, out var starter);
            var card = Convert(model, description, starter, bomb, out var captured);
            cards[id] = new CardEntry(model, card) { NativeCommandsCaptured = captured };
        }

        Characters = ModelDb.AllCharacters
            .Where(model => StarterCards.Characters.Any(setup =>
                string.Equals(setup.Id, model.Id.Entry, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(model => StarterCards.Characters.ToList().FindIndex(setup =>
                string.Equals(setup.Id, model.Id.Entry, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        Entries = cards.Values.OrderBy(entry => entry.Card.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(entry => entry.Card.Id, StringComparer.Ordinal).ToArray();
        var native = Entries.Where(entry => entry.Card is { IsSupported: true, NativePlay: true })
            .Select(entry => entry.Card.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        GD.Print($"[PvP Test] Card admission: {Entries.Count(entry => entry.Card.IsSupported)} supported of " +
            $"{Entries.Count}; native play admitted {native.Length}: {string.Join(",", native)}");
    }

    /// <summary>A character's duel setup; <paramref name="drafted"/> cards join the starter deck.</summary>
    internal DuelSetup Setup(CharacterModel model, IReadOnlyList<string>? drafted = null)
    {
        var setup = StarterCards.Characters.Single(candidate =>
            string.Equals(candidate.Id, model.Id.Entry, StringComparison.OrdinalIgnoreCase));
        var deck = model.StartingDeck.Select(card => cards.TryGetValue(card.Id.Entry, out var native)
            && native.Card.IsSupported
                ? native.Card
                : setup.Deck.FirstOrDefault(fallback =>
                    string.Equals(fallback.Id, card.Id.Entry, StringComparison.OrdinalIgnoreCase))
                    ?? Get(card.Id.Entry)!.Card).ToArray();
        var extra = (drafted ?? []).Select(id => Get(id)?.Card is { IsSupported: true } card ? card
            : throw new InvalidOperationException($"Drafted card {id} is not a duel card."));
        return setup with
        {
            Name = DisplayName(model),
            MaxHealth = model.StartingHp,
            EnergyPerTurn = model.MaxEnergy,
            Deck = deck.Concat(extra).ToArray(),
            SovereignBlade = Get("SOVEREIGN_BLADE")?.Card
        };
    }

    /// <summary>
    /// A Blitz PvP duel setup: the run's whole deck (the cards the duel can play, in deck order),
    /// its max HP and the HP the player starts at.
    /// </summary>
    internal DuelSetup Setup(CharacterModel model, BlitzLoadout loadout)
    {
        var deck = loadout.DuelDeck(out var dropped);
        if (dropped.Count > 0)
            GD.Print($"[PvP Test] {loadout.Character}: not duel cards, left out: {string.Join(",", dropped)}");
        var setup = Setup(model) with
        {
            MaxHealth = loadout.MaxHp,
            StartingHealth = loadout.Hp,
            Deck = deck.Select(card => Card(card.Id, card.Upgrades, card.Enchantment, card.EnchantmentAmount, card.State)).ToArray(),
            Relics = loadout.Relics.Where(DuelRelics.Resolved.Contains).ToArray(),
            UsedRelics = loadout.Relics.Where((id, index) => id == DuelRelics.LizardTail &&
                SavedState.Has(loadout.RelicState(index), nameof(MegaCrit.Sts2.Core.Models.Relics.LizardTail.WasUsed))).ToArray(),
            StartingPotions = loadout.Potions.Where(id => NativeModels.Potion(id) is not null).ToArray()
        };
        // The setup models the character's starter relic; a run that no longer has it (upgraded
        // by Touch of Orobas, ...) brings what it has instead, run natively.
        var starter = NativeRelicAdmission.ModeledStarters.FirstOrDefault(pair => pair.Value == model.Id.Entry).Key;
        if (starter is not null && !loadout.Relics.Contains(starter))
            setup = setup with
            {
                OpeningDrawBonus = 0, StartingStars = 0, ShieldPerTurn = 0, StartsWithLightning = false,
                StartingAim = 0
            };
        return setup;
    }

    /// <summary>
    /// A duel card upgraded <paramref name="upgrades"/> times and enchanted (a Blitz deck card):
    /// converted from an upgraded, enchanted copy of the native model, so captured commands, parsed
    /// values, keywords and cost follow both. An enchanted card plays natively, where the game's own
    /// card play runs the enchantment. Cached per id, level and enchantment.
    /// </summary>
    internal DuelCard Card(string id, int upgrades, string? enchantment = null, int enchantmentAmount = 0, string? state = null)
    {
        var entry = Get(id) ?? throw new InvalidOperationException($"Unknown card {id}.");
        if (upgrades <= 0 && enchantment is null && state is null)
            return entry.Card;
        var key = (id, upgrades, enchantment, enchantmentAmount, state);
        if (upgraded.TryGetValue(key, out var known))
            return known;
        var model = Upgraded(entry.Model, upgrades, state);
        var enchanted = enchantment is not null && NativeModels.Enchant(model, enchantment, enchantmentAmount);
        if (enchantment is not null && !enchanted)
            GD.PushWarning($"[PvP Test] {id}: unknown enchantment {enchantment}; the duel card has none.");
        // No starter fallback: its fixed values are the plain card's.
        var card = Convert(model, ReadDescription(model), null, bomb, out _)
            .WithUpgrades(model.CurrentUpgradeLevel).WithSavedState(state);
        if (!card.IsSupported && entry.Card.IsSupported)
            GD.PushWarning($"[PvP Test] {id}+{upgrades} converts as unsupported ({card.UnsupportedReason}); the duel plays it natively.");
        if (enchanted)
        {
            // A card the duel resolves itself (Sovereign Blade, a parsed description) cannot run it.
            var native = card.NativePlay || card.NativeCapable;
            card = card.WithEnchantment(enchantment!, enchantmentAmount, playNatively: native,
                startsAtBottom: model.Enchantment!.ShouldStartAtBottomOfDrawPile,
                topAfterShuffle: NativePowerHost.Overrides(model.Enchantment.GetType(), ["ModifyShuffleOrder"]));
            if (!native)
                GD.PushWarning($"[PvP Test] {id} ({enchantment}) does not play natively: its enchantment has no effect in the duel.");
        }
        upgraded[key] = card;
        return card;
    }

    /// <summary>A mutable copy of <paramref name="canonical"/> with its saved values and up to <paramref name="upgrades"/> upgrades.</summary>
    internal static CardModel Upgraded(CardModel canonical, int upgrades, string? state = null)
    {
        var model = canonical.IsMutable ? canonical : canonical.ToMutable();
        SavedState.Fill(model, state);
        for (var level = 0; level < upgrades && model.IsUpgradable; level++)
        {
            model.UpgradeInternal(silent: true);
            model.FinalizeUpgradeInternal();
        }
        return model;
    }

    internal CardEntry? Get(string id) => cards.GetValueOrDefault(id);

    /// <summary>
    /// The draft pool: the character's own cards approved for duels (<see cref="DuelCard.IsSupported"/>),
    /// by rarity.
    /// </summary>
    internal IReadOnlyDictionary<DraftRarity, IReadOnlyList<string>> DraftPool(CharacterModel model) =>
        model.CardPool.AllCards
            .Select(card => (Id: card.Id.Entry, Rarity: card.Rarity switch
            {
                CardRarity.Common => DraftRarity.Common,
                CardRarity.Uncommon => DraftRarity.Uncommon,
                CardRarity.Rare => DraftRarity.Rare,
                _ => (DraftRarity?)null
            }))
            .Where(card => card.Rarity is not null && Get(card.Id)?.Card.IsSupported == true)
            .GroupBy(card => card.Rarity!.Value)
            .ToDictionary(group => group.Key,
                group => (IReadOnlyList<string>)group.Select(card => card.Id).Distinct().OrderBy(id => id, StringComparer.Ordinal).ToArray());

    /// <summary>The seven draft offers of a player (see <see cref="DuelDraft"/>).</summary>
    internal IReadOnlyList<IReadOnlyList<string>> DraftOffers(CharacterModel model, int seed, PlayerSide side) =>
        DuelDraft.Offers(DraftPool(model), seed, side);

    internal static string DisplayName(CharacterModel model)
    {
        var name = model.Title.GetFormattedText();
        return name == model.CharacterSelectTitle ? StarterCards.Get(model.Id.Entry).Name : name;
    }

    private static string ReadDescription(CardModel model)
    {
        try
        {
            var text = model.GetDescriptionForPile(PileType.None, null);
            text = Regex.Replace(text, @"\[(?:/?(?:gold|blue|red|green|purple|orange|b|i|u|s|color)(?:=[^\]]+)?|/?url(?:=[^\]]+)?)\]", "");
            text = DescribeIcons(text, @"\[img\]res://images/packed/sprite_fonts/\w+_energy_icon\.png\[/img\]", "energy");
            text = DescribeIcons(text, @"\[img\]res://images/packed/sprite_fonts/star_icon\.png\[/img\]", "stars");
            return text.Replace("\r", "").Trim();
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static string DescribeIcons(string text, string icon, string unit) =>
        Regex.Replace(text, $@"(?:(\d+)\s*)?((?:{icon})+)", match =>
            $"{(match.Groups[1].Success ? match.Groups[1].Value : Regex.Matches(match.Groups[2].Value, icon).Count.ToString())} {unit}");

    private static DuelCard Convert(CardModel model, string description, DuelCard? starter,
        DuelCard? bomb, out bool nativeCommandsCaptured)
    {
        var id = model.Id.Entry;
        var costsX = model.EnergyCost.CostsX;
        var costsStarsX = model.HasStarCostX;
        var rawCost = model.EnergyCost.GetWithModifiers(CostModifiers.None);
        var exclusion = DuelCardExclusions.Reason(id);
        var excluded = exclusion is not null;
        var native = excluded || (id == "CHARGE" && bomb is not { IsSupported: true })
            ? null
            : NativeCardCapture.Read(model);
        nativeCommandsCaptured = native is not null;
        var modelEffects = excluded || native is not null ? null : ModelEffects(model, bomb);
        var effects = excluded ? null : native ?? modelEffects ?? starter?.Effects.ToArray()
            ?? CardEffects.Parse(id, description, costsX || costsStarsX);
        // Starter cards the capture cannot read (Foolish Shot's arrow) mirror
        // their native script, so they may also play natively under a hosted
        // modifier (Quietus). Duel-resolved cards (Sovereign Blade, Charge) and
        // description-parsed effects never do.
        var mirrorsNative = nativeCommandsCaptured || !excluded && modelEffects is null && starter is not null;
        var unplayable = model.Keywords.Contains(CardKeyword.Unplayable) || rawCost < 0 && !costsX;
        // A card without mapped effects resolves through its native play
        // script, which is admitted only when the duel handles all of it.
        var gaps = excluded || effects is not null || unplayable ? [] : NativeCardAdmission.NativePlayGaps(model);
        return new DuelCard(id, model.Title, Math.Max(0, rawCost), effects ?? [])
        {
            Description = description.Length > 0 ? description : starter?.Description ?? "",
            StarCost = Math.Max(0, model.BaseStarCost),
            XCost = costsX,
            XStarCost = costsStarsX,
            Exhaust = model.Type == CardType.Power || model.Keywords.Contains(CardKeyword.Exhaust),
            Sly = model.Keywords.Contains(CardKeyword.Sly),
            IsSkill = model.Type == CardType.Skill,
            IsAttack = model.Type == CardType.Attack,
            Melodies = model.Tags.Where(tag => tag is CardTag.Wah or CardTag.Cho or CardTag.Ki)
                .Select(tag => tag.ToString()).ToArray(),
            Retain = model.Keywords.Contains(CardKeyword.Retain),
            Ethereal = model.Keywords.Contains(CardKeyword.Ethereal),
            Innate = model.Keywords.Contains(CardKeyword.Innate),
            Unplayable = unplayable,
            TransformTarget = id == "CHARGE" ? bomb : null,
            IsSupported = !excluded && gaps.Count == 0,
            NativePlay = !excluded && effects is null && !unplayable,
            NativeCapable = mirrorsNative && !unplayable && NativeCardAdmission.NativePlayGaps(model).Count == 0,
            UnsupportedReason = exclusion ?? (gaps.Count > 0 ? "Native play needs " + string.Join("; ", gaps) + "." : null)
        };
    }

    private static CardEffect[]? ModelEffects(CardModel model, DuelCard? bomb) => model.Id.Entry switch
    {
        "CHARGE" when bomb is { IsSupported: true } =>
            [new(EffectKind.TransformDrawPile, model.DynamicVars.Cards.IntValue)],
        "SOVEREIGN_BLADE" =>
            [new(EffectKind.BladeAttack, model.DynamicVars.Damage.IntValue)],
        "MINION_DIVE_BOMB" =>
            [new(EffectKind.Attack, model.DynamicVars.Damage.IntValue)],
        "MEMENTO_MORI" =>
            [new(EffectKind.Attack, model.DynamicVars.Damage.IntValue)],
        "HAND_TRICK" =>
            [new(EffectKind.Block, model.DynamicVars.Block.IntValue), new(EffectKind.GiveSkillSly, 1)],
        "MASTER_PLANNER" => [new(EffectKind.MasterPlanner, 1)],
        "BULWARK" =>
            [new(EffectKind.Block, model.DynamicVars.Block.IntValue), new(EffectKind.Forge, model.DynamicVars.Forge.IntValue)],
        "WROUGHT_IN_WAR" =>
            [new(EffectKind.Attack, model.DynamicVars.Damage.IntValue), new(EffectKind.Forge, model.DynamicVars.Forge.IntValue)],
        "DARK_SHACKLES" when model.DynamicVars.TryGetValue("StrengthLoss", out var loss) =>
            [new(EffectKind.TemporaryStrengthDown, Math.Abs(loss.IntValue))],
        _ => null
    };
}

internal sealed record CardEntry(CardModel Model, DuelCard Card)
{
    internal bool NativeCommandsCaptured { get; init; }

    internal Texture2D? Portrait
    {
        get
        {
            try { return Model.Portrait; }
            catch (Exception) { return null; }
        }
    }
}
