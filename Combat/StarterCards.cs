using System;
using System.Collections.Generic;
using System.Linq;

namespace StsPvp.Combat;

/// <summary>Starter snapshot for Slay the Spire 2 v0.113.1 public beta.</summary>
public static class StarterCards
{
    public static DuelCard Shiv { get; } = Card("SHIV", "Shiv", 0, "Deal 4 damage. Exhaust.",
        Effect(EffectKind.Attack, 4), exhaust: true);
    public static DuelCard Soul { get; } = Card("SOUL", "Soul", 0, "Draw 2 cards. Exhaust.",
        Effect(EffectKind.Draw, 2), exhaust: true);

    public static IReadOnlyList<DuelSetup> Characters { get; } = Array.AsReadOnly(new[]
    {
        Starter("ironclad", "Ironclad", 80, 5, 4,
            Card("BASH", "Bash", 2, "Deal 8 damage. Apply 2 Vulnerable.",
                Effect(EffectKind.Attack, 8), Effect(EffectKind.Vulnerable, 2))),
        Starter("silent", "Silent", 70, 5, 5,
            Card("NEUTRALIZE", "Neutralize", 0, "Deal 3 damage. Apply 1 Weak.",
                Effect(EffectKind.Attack, 3), Effect(EffectKind.Weak, 1)),
            Card("SURVIVOR", "Survivor", 1, "Gain 8 Block. Discard 1 card.",
                Effect(EffectKind.Block, 8), Effect(EffectKind.Discard, 1))) with { OpeningDrawBonus = 2 },
        Starter("regent", "Regent", 75, 4, 4,
            new DuelCard("FALLING_STAR", "Falling Star", 0, Effect(EffectKind.Attack, 8),
                Effect(EffectKind.Weak, 1), Effect(EffectKind.Vulnerable, 1))
            {
                StarCost = 2,
                Description = "Deal 8 damage. Apply 1 Weak and 1 Vulnerable.",
            },
            Card("VENERATE", "Venerate", 1, "Gain 2 Stars.", Effect(EffectKind.Stars, 2)))
            with { StartingStars = 3 },
        Starter("necrobinder", "Necrobinder", 66, 4, 4,
            Card("BODYGUARD", "Bodyguard", 1, "Summon 5.", Effect(EffectKind.Shield, 5)),
            Card("UNLEASH", "Unleash", 1, "Osty deals 6 damage plus his current HP.",
                Effect(EffectKind.OstyAttack, 6))) with { ShieldPerTurn = 1 },
        Starter("defect", "Defect", 75, 4, 4,
            Card("ZAP", "Zap", 1, "Channel 1 Lightning.", Effect(EffectKind.ChannelLightning, 1)),
            Card("DUALCAST", "Dualcast", 1, "Evoke your rightmost Orb twice.", Effect(EffectKind.Evoke, 2)))
            with { StartingOrbSlots = 3, StartsWithLightning = true },
        Starter("fool", "Fool", 77, 5, 4,
            Card("FOOLISH_SHOT", "Foolish Shot", 1, "Shoot an Arrow to deal 15 damage.",
                Effect(EffectKind.Shoot, 15))) with { StartingArrows = 1, StartingAim = 6 },
    });

    public static DuelSetup Get(string characterId) => Characters.Single(setup =>
        string.Equals(setup.Id, characterId, StringComparison.OrdinalIgnoreCase));

    public static DuelCard Strike(string characterId) => Card($"STRIKE_{characterId.ToUpperInvariant()}",
        "Strike", 1, "Deal 6 damage.", Effect(EffectKind.Attack, 6));

    public static DuelCard Defend(string characterId) => Card($"DEFEND_{characterId.ToUpperInvariant()}",
        "Defend", 1, "Gain 5 Block.", Effect(EffectKind.Block, 5));

    private static DuelSetup Starter(string id, string name, int hp, int strikes, int defends,
        params DuelCard[] specialCards)
    {
        var deck = Enumerable.Repeat(Strike(id), strikes)
            .Concat(Enumerable.Repeat(Defend(id), defends)).Concat(specialCards).ToArray();
        return new DuelSetup(name, hp, Array.AsReadOnly(deck)) { Id = id };
    }

    private static CardEffect Effect(EffectKind kind, int amount) => new(kind, amount);

    private static DuelCard Card(string id, string name, int cost, string description, params CardEffect[] effects) =>
        new(id, name, cost, effects) { Description = description };

    private static DuelCard Card(string id, string name, int cost, string description, CardEffect effect, bool exhaust) =>
        new(id, name, cost, effect) { Description = description, Exhaust = exhaust };
}
