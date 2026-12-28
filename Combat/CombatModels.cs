using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace StsPvp.Combat;

public enum PlayerSide { One, Two }

public enum DuelOutcome { InProgress, PlayerOneWins, PlayerTwoWins, Draw }

public enum EffectKind
{
    Attack, NonAttackDamage, Block, Weak, WeakIfIncomingAttack, Vulnerable, Strength, TemporaryStrength, Vigor,
    StrengthDown, TemporaryStrengthDown, Dexterity, Colossus, Buffer, Intangible,
    Thorns, TemporaryThorns, Reflect, Poison, ForcePoisonTick, Doom, SelfDoom,
    Shield, OstyAttack, SacrificeOsty, ProjectedHitBlock, Draw, Discard, Energy,
    NextTurnEnergy, NextTurnDraw, Stars, Forge, BladeAttack, Heal, LoseHealth,
    ChannelLightning, ChannelFrost, ChannelDark, ChannelGlass, ChannelPlasma,
    Evoke, Focus, OrbSlot, Aim, Arrow, Shoot, Dislodge, RetainBlock, RetainHand,
    AddShiv, AddSoul, PersistentBlock, TransformDrawPile, AttackFromBlock, GiveSkillSly, MasterPlanner, NativePower,
    TemporaryDexterity, TemporaryFocus, NextTurnStars, NextTurnBlock, NextTurnSummon,
    // The opponent gains Strength (e.g. Fight Me's drawback). Lands at the
    // clash like StrengthDown and also scales the opponent's hits there.
    OpponentStrength,
    // No further draws this turn (Battle Trance, Bullet Time).
    NoDraw,
    // No Block from cards for this many turn ends, counting this turn (Panic Button).
    NoBlock,
    // Sic 'Em: the rival is marked; later Osty hits in this sequence summon
    // this much after the clash that resolves them.
    SicEm,
    // Marks for the rest of the applier's turn, from powers its card put on the
    // rival: arrow attacks deal this many percent more (Dislike You); Sovereign
    // Blade deals double damage for this many turns (Conqueror); each later card
    // played gives the rival this much Doom (Oblivion) or deals it as damage (Strangle).
    DislikeYou, Conqueror, Oblivion, Strangle,
    // Rival debuffs landing at the clash: Vulnerable and Weak count double for
    // this many turns (Debilitate); Hang's hits are multiplied by the rival's Hang,
    // which doubles (at least 2) each time a Hang lands.
    Debilitate, Hang,
    // Retain the hand at every turn end (Well-Laid Plans).
    RetainHandAlways,
    // The rival's attacks deal 30% less for this many clashes, this one included (Beetle Juice).
    Shrink
}

public readonly record struct CardEffect(EffectKind Kind, int Amount, int Repeat = 1);

/// <summary>Extra hand draw and energy for one side's round (see <see cref="Duel"/>'s round bonus).</summary>
public readonly record struct RoundBonus(int Draw, int Energy);

/// <summary>
/// What a card grants when one of its hits kills the opponent (Feed, Hand of
/// Greed, Sunder, Knockout Blow). It resolves at the clash that hit lands in.
/// </summary>
public enum KillReward { MaxHealth, Gold, Energy, Stars, CardReward }

public sealed class DuelCard
{
    private static long nextInstanceId;
    public long InstanceId { get; private set; }

    /// <summary>
    /// A combat copy with a process-wide id. Duel piles use <see cref="WithInstanceId"/> through
    /// the duel's per-side allocator instead, so both PCs of an online duel agree on every id.
    /// </summary>
    public DuelCard NewInstance()
    {
        var card = (DuelCard)MemberwiseClone();
        card.InstanceId = Interlocked.Increment(ref nextInstanceId);
        return card;
    }

    public DuelCard WithInstanceId(long instanceId)
    {
        if (instanceId == 0)
            throw new ArgumentOutOfRangeException(nameof(instanceId));
        var card = (DuelCard)MemberwiseClone();
        card.InstanceId = instanceId;
        return card;
    }

    public DuelCard WithIdentityOf(DuelCard original)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (original.InstanceId == 0)
            throw new ArgumentException("A native card needs an existing duel instance.", nameof(original));
        var card = (DuelCard)MemberwiseClone();
        card.InstanceId = original.InstanceId;
        return card;
    }

    public DuelCard WithNativeTraits(int cost, int starCost, bool exhaust, bool retain,
        bool ethereal, bool sly, bool temporarySly, bool forceNative)
    {
        var card = new DuelCard(Id, Name, Math.Max(0, cost), Effects.ToArray())
        {
            InstanceId = InstanceId, StarCost = Math.Max(0, starCost), Description = Description,
            Exhaust = exhaust, Retain = retain, Ethereal = ethereal, Sly = sly,
            IsSkill = IsSkill, Melodies = Melodies, Innate = Innate, Unplayable = Unplayable,
            XCost = XCost, XStarCost = XStarCost, IsSupported = IsSupported || forceNative,
            UnsupportedReason = forceNative ? null : UnsupportedReason, NativePlay = NativePlay || forceNative,
            NativeCapable = NativeCapable, TransformTarget = TransformTarget, Upgrades = Upgrades,
            Enchantment = Enchantment, EnchantmentAmount = EnchantmentAmount,
            StartsAtBottom = StartsAtBottom, TopAfterShuffle = TopAfterShuffle, IsAttack = IsAttack,
            NativeState = NativeState
        };
        if (temporarySly) card.beforeTemporarySly = WithoutTemporarySly;
        return card;
    }

    public DuelCard(string id, string name, int cost, params CardEffect[] effects)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("A card needs an ID and name.");
        if (cost < 0)
            throw new ArgumentOutOfRangeException(nameof(cost));
        if (effects.Any(effect => effect.Repeat < 1 || effect.Amount < 0))
            throw new ArgumentException("Card effects need a non-negative value and at least one repetition.", nameof(effects));

        Id = id;
        Name = name;
        Cost = cost;
        Effects = Array.AsReadOnly((CardEffect[])effects.Clone());
    }

    public string Id { get; }
    public string Name { get; }
    public int Cost { get; }
    // Upgrades this card was built with (a Blitz run's deck card); its effects and cost already
    // carry them, and the native room's model is upgraded to match.
    private int upgrades;
    public int Upgrades { get => upgrades; init => upgrades = value; }

    // What the run saved on this deck card (a grown Genetic Algorithm), for its native model.
    private string? savedState;
    public string? SavedState => savedState;

    public DuelCard WithSavedState(string? state)
    {
        var card = (DuelCard)MemberwiseClone();
        card.savedState = state;
        return card;
    }

    public DuelCard WithUpgrades(int level)
    {
        var card = (DuelCard)MemberwiseClone();
        card.upgrades = level;
        return card;
    }

    // The enchantment this card was built with (a Blitz run's deck card), by native id, and its
    // amount. The native room's model carries it; an enchanted card plays natively so the game's
    // own card play runs the enchantment (playNatively: false when the card cannot).
    private string? enchantment;
    private int enchantmentAmount;
    public string? Enchantment { get => enchantment; init => enchantment = value; }
    public int EnchantmentAmount { get => enchantmentAmount; init => enchantmentAmount = value; }

    public DuelCard WithEnchantment(string id, int amount, bool playNatively, bool startsAtBottom = false,
        bool topAfterShuffle = false)
    {
        var card = (DuelCard)MemberwiseClone();
        card.enchantment = id;
        card.enchantmentAmount = amount;
        card.nativePlay = nativePlay || playNatively;
        card.startsAtBottom = startsAtBottom;
        card.topAfterShuffle = topAfterShuffle;
        return card;
    }

    // Starts the duel at the bottom of the draw pile (Imbued); goes to the top of the draw pile
    // whenever the discard pile is shuffled into it (Perfect Fit).
    private bool startsAtBottom, topAfterShuffle;
    public bool StartsAtBottom { get => startsAtBottom; init => startsAtBottom = value; }
    public bool TopAfterShuffle { get => topAfterShuffle; init => topAfterShuffle = value; }
    public int StarCost { get; init; }
    public string Description { get; init; } = "";
    public bool Exhaust { get; init; }
    private bool sly;
    private DuelCard? beforeTemporarySly;
    public bool Sly { get => sly; init => sly = value; }
    public bool TemporarySly => beforeTemporarySly is not null;
    public bool IsSkill { get; init; }
    public bool IsAttack { get; init; }
    // The native model's saved state a run's deck card brings (Genetic Algorithm's grown Block), opaque
    // to the duel; its effects already follow it.
    private string? nativeState;
    public string? NativeState { get => nativeState; init => nativeState = value; }

    public DuelCard WithNativeState(string? state)
    {
        var card = (DuelCard)MemberwiseClone();
        card.nativeState = state;
        return card;
    }
    internal DuelCard WithoutTemporarySly => beforeTemporarySly ?? this;

    // Card definitions are shared between copies. Change only this pile entry
    // when the player enchants one skill in hand.
    internal DuelCard WithSly(bool temporary)
    {
        if (Sly && (temporary || !TemporarySly))
            return this;
        var card = (DuelCard)MemberwiseClone();
        card.sly = true;
        card.beforeTemporarySly = temporary ? this : null;
        return card;
    }
    public IReadOnlyList<string> Melodies { get; init; } = Array.Empty<string>();
    public bool Retain { get; init; }
    public bool Ethereal { get; init; }
    public bool Innate { get; init; }
    public bool Unplayable { get; init; }
    public bool XCost { get; init; }
    public bool XStarCost { get; init; }
    public bool IsSupported { get; init; } = true;
    private bool nativePlay;
    public bool NativePlay { get => nativePlay; init => nativePlay = value; }
    // An effect-path card whose native script the duel also handles in full;
    // it plays natively while a hosted power modifies card plays.
    public bool NativeCapable { get; init; }
    public string? UnsupportedReason { get; init; }
    public DuelCard? TransformTarget { get; init; }
    public IReadOnlyList<CardEffect> Effects { get; }
}

public sealed record DuelSetup(string Name, int MaxHealth, IReadOnlyList<DuelCard> Deck,
    int StartingShield = 0, int EnergyPerTurn = 3, int CardsPerTurn = 5)
{
    public string Id { get; init; } = "";
    // Health at the start of the duel when below MaxHealth (Blitz PvP: half after dying in the run).
    public int? StartingHealth { get; init; }
    public int OpeningDrawBonus { get; init; }
    public int ShieldPerTurn { get; init; }
    public int StartingStars { get; init; }
    public int StartingArrows { get; init; }
    public int StartingAim { get; init; }
    public int StartingOrbSlots { get; init; }
    public bool StartsWithLightning { get; init; }
    public DuelCard? SovereignBlade { get; init; }
    // Potions the player brings (a Blitz run's belt, by native id, in slot order).
    public IReadOnlyList<string> StartingPotions { get; init; } = Array.Empty<string>();
    // Relics whose rule the duel resolves itself (DuelRelics.Resolved), in the order they were obtained,
    // and those of them already used up (Lizard Tail).
    public IReadOnlyList<string> Relics { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> UsedRelics { get; init; } = Array.Empty<string>();
}

public sealed record PlayerView(string Character, int Health, int MaxHealth, int Block,
    int Shield, int Energy, int Stars, int Weak, int Vulnerable, int Strength,
    int Dexterity, int Poison, int Doom, int Buffer, int Intangible, int Thorns,
    int Aim, int Arrows, int ImpaledHitsRemaining, int Focus, int Forge,
    IReadOnlyList<string> Orbs, int OrbSlots, IReadOnlyList<DuelCard> Hand, int DrawCount, int DiscardCount,
    int ExhaustCount, int IncomingDamage, IReadOnlyList<int> IncomingHits, int IncomingPoison, bool IncomingDebuff,
    int ProjectedOpponentHealth, int ProjectedOpponentShield, int ProjectedOpponentVulnerable,
    int PlannedDamage, bool Locked, int PendingDiscard, int OpposingThorns, bool OpposingReflect)
{
    public int ProjectedOpponentBlock { get; init; }
    public int ProjectedOpponentPoison { get; init; }
    public int ProjectedOpponentDoom { get; init; }
    public int WeakAppliedThisRound { get; init; }
    public bool ChoosingSlySkill { get; init; }
    public bool MasterPlanner { get; init; }
    public int ProjectedOpponentBuffer { get; init; }
    public int ProjectedOpponentIntangible { get; init; }
    public int ProjectedRetaliationHealthLoss { get; init; }
    public IReadOnlyList<DamageSource> IncomingHitSources { get; init; } = Array.Empty<DamageSource>();
    public IReadOnlyList<DuelOrbView> OrbStates { get; init; } = Array.Empty<DuelOrbView>();
    public IReadOnlyList<string> Melodies { get; init; } = Array.Empty<string>();
    // Public through the opening view, so an opponent sees them from the next round.
    public IReadOnlyList<DuelPowerView> HostedPowers { get; init; } = Array.Empty<DuelPowerView>();
    // Bonus damage on this player's next attack (consumed by its first hit).
    public int Vigor { get; init; }
    // Kept for gameplay after the fight (kill rewards, generated potions);
    // potions cannot be used in the duel.
    public int Gold { get; init; }
    // Card rewards earned in the duel (The Hunt), kept for later.
    public int CardRewards { get; init; }
    public int Debilitate { get; init; }
    public int Hang { get; init; }
    public IReadOnlyList<string> Potions { get; init; } = Array.Empty<string>();
    // Clashes for which this player's attacks deal 30% less (Beetle Juice).
    public int Shrink { get; init; }
    // Once-per-duel relics already used (Lizard Tail, Ruined Helmet).
    public IReadOnlyList<string> UsedRelics { get; init; } = Array.Empty<string>();
    // HP lost since the round began (Beating Remnant's cap).
    public int HealthLostThisRound { get; init; }
}

public sealed record DuelOrbView(string Kind, int Amount);

/// <summary>A native power hosted on the player's creature (not modeled by the duel).</summary>
public sealed record DuelPowerView(string Id, int Amount);

public enum DamageSource { Physical, Lightning, Glass, Dark, Poison, Doom, Thorns, Other }

public enum CombatEventKind
{
    Hit, Block, Shield, Debuff, Resource, Retaliation, Poison, DoomExecution, Defeat, OrbChannel, OrbEvoke,
    // A death was prevented (Label: the relic or potion); Amount is the HP it left.
    Revive
}

public sealed record CombatEvent(PlayerSide Side, CombatEventKind Kind, string Label, int Amount,
    int Blocked = 0, int Shielded = 0, int HealthLost = 0)
{
    public DamageSource Source { get; init; } = DamageSource.Physical;
    public bool BufferConsumed { get; init; }
    public int? HealthAfter { get; init; }
    public string? PowerId { get; init; }
    public int PayloadId { get; init; }
    // Dealt by the attacker's Osty (pet), not the attacker itself.
    public bool Pet { get; init; }
    // This hit used up the target's Osty (its shield fell to zero).
    public bool PetKilled { get; init; }
}

public sealed record NativeOffense(EffectKind Kind, int Amount,
    DamageSource Source = DamageSource.Physical, string? PowerId = null, int PayloadId = 0, bool Pet = false,
    bool Arrow = false);

public sealed record NativePlayerSnapshot(PlayerView State, IReadOnlyList<DuelCard> DrawBottomToTop,
    IReadOnlyList<DuelCard> Discard, IReadOnlyList<DuelCard> Exhaust)
{
    // Hosted native powers' ModifyHandDraw / ModifyMaxEnergy, applied at round start.
    public int HandDrawBonus { get; init; }
    public int MaxEnergyBonus { get; init; }
}

public enum DuelEventKind
{
    Drawn, HandDrawn, Shuffled, Exhausted, EtherealExhausted, Generated, BlockGained, EnergySpent, StarsSpent, StarsGained,
    // This player applied a debuff to the opponent (Name: the native power type, Amount signed as natively).
    DebuffApplied,
    // This player evoked an orb (Name: the orb kind).
    OrbEvoked,
    // This player lost HP from its own card (Card) during planning.
    HealthLost,
    // This player's card shot an arrow (Card), its Osty attacked (Card), or its Osty
    // died (Amount: the HP it lost).
    ArrowShot, PetAttacked, PetDied,
    // This player's shot arrow lodged in the rival, or its lodged arrow came back (Card: the cause).
    ArrowImpaled, ArrowDislodged,
    // A card was discarded from the hand during the turn (Card), not by the hand flush.
    Discarded,
    // This player channeled an orb (Name: the orb kind).
    OrbChanneled
}

/// <summary>
/// A pile or resource event the duel caused for one player (not a native
/// play). Native powers hosted on that player hear them as their native hooks.
/// </summary>
public sealed record DuelEvent(DuelEventKind Kind, DuelCard? Card = null, int Amount = 0)
{
    public string? Name { get; init; }
}

public sealed record PlayResult(bool Success, string Message, IReadOnlyList<CombatEvent> Events)
{
    public bool Autoplayed { get; init; }
}

public sealed record ClashAction(string Name, string? CardId, bool IsAttack, IReadOnlyList<CombatEvent> Events);

public sealed record ClashSidePlayback(int HealthAtLock, int BlockAtLock, int ShieldAtLock,
    IReadOnlyList<ClashAction> Actions)
{
    public int BufferAtLock { get; init; }
    public int IntangibleAtLock { get; init; }
}

/// <summary>Presentation of a resolved clash. Each side's actions are in committed order.</summary>
public sealed record ClashPlayback(ClashSidePlayback One, ClashSidePlayback Two,
    IReadOnlyList<CombatEvent> Prelude, IReadOnlyList<CombatEvent> Aftermath)
{
    public ClashSidePlayback ForSide(PlayerSide side) => side switch
    {
        PlayerSide.One => One,
        PlayerSide.Two => Two,
        _ => throw new ArgumentOutOfRangeException(nameof(side))
    };
}

public sealed record TurnResult(bool Success, bool Progressed, string Message, int ResolvedRound,
    DuelOutcome Outcome, IReadOnlyList<CombatEvent> Events)
{
    public ClashPlayback? Playback { get; init; }
}
