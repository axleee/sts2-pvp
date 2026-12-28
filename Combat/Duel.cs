using System;
using System.Collections.Generic;
using System.Linq;

namespace StsPvp.Combat;

public sealed partial class Duel
{
    public const int HandLimit = 10;
    private readonly Player[] players;

    // Extra cards and energy a side's round starts with, from what the duel does not model itself
    // (native relics: Bag of Preparation, energy relics). Asked once per side as each round begins.
    private readonly Func<PlayerSide, int, RoundBonus>? roundBonus;

    public Duel(DuelSetup playerOne, DuelSetup playerTwo, int seed = 1, Func<PlayerSide, int, RoundBonus>? roundBonus = null)
    {
        this.roundBonus = roundBonus;
        players = new[]
        {
            new Player(PlayerSide.One, playerOne, seed),
            new Player(PlayerSide.Two, playerTwo, unchecked(seed + 104729)),
        };
        BeginRound();
    }

    public int Round { get; private set; } = 1;
    public DuelOutcome Outcome { get; private set; }

    public PlayerView View(PlayerSide side)
    {
        var player = Side(side);
        var attacker = Opponent(player);
        var incoming = Forecast(attacker.Announced, player, attacker.PublicWeak + player.WeakToApply,
            attacker.PublicStrengthDown + player.StrengthDownToApply - player.StrengthUpToApply +
                player.TempStrengthDownToApply,
            player.Colossus && (attacker.PublicVulnerable > 0 || player.PlannedVulnerable), attacker.Debilitate > 0,
            attacker.PublicShrink + player.ShrinkToApply > 0);
        return new PlayerView(player.Setup.Name, player.Health, player.MaxHealth, player.Block,
            player.Shield, player.Energy, player.Stars, player.Weak, player.Vulnerable,
            player.Strength + player.TempStrength - player.StrengthDown, player.EffectiveDexterity, player.Poison,
            player.Doom, player.Buffer, player.Intangible, player.Thorns + player.VisibleTemporaryThorns,
            player.Aim, player.Arrows, player.ImpaledHits, player.EffectiveFocus, player.Forge,
            player.Orbs.AsEnumerable().Reverse().Select(orb => orb.Kind.ToString()).ToArray(), player.OrbSlots,
            player.Hand.ToArray(), player.DrawPile.Count, player.DiscardPile.Count, player.ExhaustPile.Count,
            incoming.Hits.Sum(), incoming.Hits,
            PoisonDamage(player, attacker.PublicAccelerant) + incoming.ForcedPoison, incoming.Debuff,
            player.ProjectedHealth, player.ProjectedShield, player.ProjectedVulnerable, player.PlannedDamage,
            player.Locked, player.PendingDiscard, attacker.VisibleThorns, attacker.VisibleReflect)
        {
            ProjectedOpponentBlock = player.ProjectedBlock,
            ProjectedOpponentPoison = player.ProjectedPoison,
            ProjectedOpponentDoom = player.ProjectedDoom,
            WeakAppliedThisRound = player.WeakToApply,
            ChoosingSlySkill = player.ChoosingSlySkill,
            MasterPlanner = player.MasterPlanner,
            ProjectedOpponentBuffer = player.ProjectedBuffer,
            ProjectedOpponentIntangible = player.ProjectedIntangible,
            ProjectedRetaliationHealthLoss = player.Health - ForecastRetaliations(player).Health,
            IncomingHitSources = incoming.Sources,
            OrbStates = player.Orbs.AsEnumerable().Reverse().Select(orb => new DuelOrbView(orb.Kind.ToString(),
                orb.Kind is OrbKind.Dark or OrbKind.Glass ? orb.Charge : 0)).ToArray(),
            Melodies = player.Melodies.ToArray(),
            HostedPowers = player.HostedPowers.ToArray(),
            Vigor = player.Vigor,
            Gold = player.Gold,
            CardRewards = player.CardRewards,
            Debilitate = player.Debilitate,
            Hang = player.Hang,
            Potions = player.Potions.ToArray(),
            Shrink = player.Shrink,
            UsedRelics = player.UsedRelics.ToArray(),
            HealthLostThisRound = player.HealthLostThisRound
        };
    }

    public PlayerView PublicView(PlayerSide side)
    {
        var player = Side(side);
        var view = Outcome == DuelOutcome.InProgress ? player.OpeningView! : Public(View(side));
        return view with { Locked = player.Locked, Forge = player.RevealedForge };
    }

    // What the rival may see: nothing planned, and nothing worked out from the rival's own side.
    // The latter changes with the rival's hooks, which each PC runs in a different order, and
    // the stored opening view is part of the checksum both PCs compare.
    private static PlayerView Public(PlayerView view) => view with
    {
        Hand = Array.Empty<DuelCard>(),
        ProjectedOpponentHealth = 0,
        ProjectedOpponentShield = 0,
        ProjectedOpponentVulnerable = 0,
        ProjectedOpponentBlock = 0,
        ProjectedOpponentPoison = 0,
        ProjectedOpponentDoom = 0,
        WeakAppliedThisRound = 0,
        ProjectedOpponentBuffer = 0,
        ProjectedOpponentIntangible = 0,
        ProjectedRetaliationHealthLoss = 0,
        PlannedDamage = 0,
        PendingDiscard = 0,
        ChoosingSlySkill = false,
        IncomingDamage = 0,
        IncomingHits = Array.Empty<int>(),
        IncomingHitSources = Array.Empty<DamageSource>(),
        IncomingPoison = 0,
        IncomingDebuff = false,
        OpposingThorns = 0,
        OpposingReflect = false,
    };

    /// <summary>Test-only: top up a planning player's energy and stars.</summary>
    public void SetResourcesForTesting(PlayerSide side, int energy, int stars)
    {
        var player = Side(side);
        player.Energy = Math.Max(player.Energy, energy);
        player.Stars = Math.Max(player.Stars, stars);
    }

    /// <summary>Test-only: set a player's health (kill-reward sweeps).</summary>
    public void SetHealthForTesting(PlayerSide side, int health)
    {
        var player = Side(side);
        player.Health = Math.Clamp(health, 1, player.MaxHealth);
        UpdateSkull(player);
    }

    /// <summary>Test-only: raise a player's max HP and HP as a Feed kill would.</summary>
    public void AddMaxHealthForTesting(PlayerSide side, int amount)
    {
        var player = Side(side);
        player.MaxHealth += amount;
        player.Health += amount;
    }

    /// <summary>Test-only: earn a bonus card reward as The Hunt's kill would.</summary>
    public void AddCardRewardForTesting(PlayerSide side) => Side(side).CardRewards++;

    public bool AddToHand(PlayerSide side, DuelCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        var player = Side(side);
        if (!CanAct(player) || player.TransformCount > 0 || player.ChoosingSlySkill || player.Hand.Count >= HandLimit)
            return false;
        player.Hand.Add(player.Instance(card));
        return true;
    }

    /// <summary>A new combat copy owned by <paramref name="side"/> (native cards generated in its room).</summary>
    public DuelCard NewInstance(PlayerSide side, DuelCard card) => Side(side).Instance(card);

    public PlayResult Discard(PlayerSide side, int handIndex)
    {
        var player = Side(side);
        if (!CanAct(player) || player.PendingDiscard == 0)
            return PlayFailure("There is no discard to choose.");
        if ((uint)handIndex >= (uint)player.Hand.Count)
            return PlayFailure("Choose a card in your hand.");

        var card = player.Hand[handIndex];
        player.Hand.RemoveAt(handIndex);
        player.PendingDiscard = Math.Min(player.PendingDiscard - 1, player.Hand.Count);
        player.Events.Add(new DuelEvent(DuelEventKind.Discarded, card));
        if (card.Sly && CanPlayCard(player, card, free: true) is null)
        {
            var played = ResolveCard(player, card, 1) with { Autoplayed = true };
            RefillEmptyHand(player);
            return played;
        }
        player.DiscardPile.Add(card);
        RefillEmptyHand(player);
        return new PlayResult(true, "Card discarded.", Array.Empty<CombatEvent>());
    }

    public string? UnplayableReason(PlayerSide side, int handIndex, bool free = false)
    {
        var player = Side(side);
        if (!CanAct(player))
            return "This player cannot play cards right now.";
        if (player.PendingDiscard > 0)
            return "Choose a card to discard first.";
        if (player.TransformCount > 0)
            return "Choose the cards to transform first.";
        if (player.ChoosingSlySkill)
            return "Choose a skill to receive Sly first.";
        if ((uint)handIndex >= (uint)player.Hand.Count)
            return "Choose a card in your hand.";
        return CanPlayCard(player, player.Hand[handIndex], free);
    }

    /// <summary>
    /// Plays a hand card. A free play is a native auto-play: it spends no
    /// energy or stars, and an X cost uses the current amount without spending it.
    /// </summary>
    public PlayResult Play(PlayerSide side, int handIndex, bool free = false)
    {
        var reason = UnplayableReason(side, handIndex, free);
        if (reason is not null)
            return PlayFailure(reason);
        var player = Side(side);
        var card = player.Hand[handIndex];

        var energy = card.XCost ? player.Energy : card.Cost;
        var stars = card.XStarCost ? player.Stars : card.StarCost;
        if (!free)
        {
            player.Energy -= energy;
            player.Stars -= stars;
            if (energy > 0)
                player.Events.Add(new DuelEvent(DuelEventKind.EnergySpent, card, energy));
            if (stars > 0)
                player.Events.Add(new DuelEvent(DuelEventKind.StarsSpent, card, stars));
        }
        player.Hand.RemoveAt(handIndex);
        var repeat = card.XCost ? energy : card.XStarCost ? stars : 1;
        var result = ResolveCard(player, card, repeat);
        RefillEmptyHand(player);
        return result;
    }

    /// <summary>The last Attack this side played in the round before this one (History Course), or null.</summary>
    public DuelCard? LastRoundAttack(PlayerSide side) => Side(side).AttackLastRound;

    /// <summary>
    /// Plays a duplicate of <paramref name="card"/> for free: it resolves like the card but is in no
    /// pile before or after (a native dupe).
    /// </summary>
    public PlayResult PlayDupe(PlayerSide side, DuelCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        var player = Side(side);
        if (!CanAct(player) || player.PendingDiscard > 0 || player.TransformCount > 0 || player.ChoosingSlySkill)
            return PlayFailure("This player cannot play cards right now.");
        if (CanPlayCard(player, card, free: true) is { } reason)
            return PlayFailure(reason);
        return ResolveCard(player, card, card.XCost ? player.Energy : card.XStarCost ? player.Stars : 1, dupe: true);
    }

    // Unceasing Top: a play (or discard) that leaves the hand empty draws a card.
    private static void RefillEmptyHand(Player player)
    {
        if (player.Has(DuelRelics.UnceasingTop) && player.Hand.Count == 0 && player.PendingDiscard == 0 &&
            player.TransformCount == 0 && !player.TurnFlushed && player.Health > 0 && player.CanDraw)
            Draw(player, 1);
    }

    /// <summary>
    /// Takes the top draw-pile card for an auto-play (Mayhem), shuffling the
    /// discard pile in first when the draw pile is empty. The card joins the
    /// hand (past the hand limit if needed) so it is played through the normal
    /// play path. Returns its hand index, or -1 when there is no card.
    /// </summary>
    public int TakeForAutoPlay(PlayerSide side)
    {
        var player = Side(side);
        if (!CanAct(player))
            return -1;
        if (player.DrawPile.Count == 0)
        {
            if (player.DiscardPile.Count == 0)
                return -1;
            player.DrawPile.AddRange(player.DiscardPile);
            player.DiscardPile.Clear();
            Shuffle(player.DrawPile, player.Random);
            RaiseAfterShuffle(player.DrawPile);
            player.Events.Add(new DuelEvent(DuelEventKind.Shuffled));
        }
        player.Hand.Add(player.DrawPile[^1]);
        player.DrawPile.RemoveAt(player.DrawPile.Count - 1);
        return player.Hand.Count - 1;
    }

    /// <summary>
    /// Takes a card that auto-plays itself (Bombardment from the exhaust pile,
    /// I Am Invincible from the draw pile) into the hand for the normal play
    /// path. Returns its hand index, or -1.
    /// </summary>
    public int TakeForAutoPlay(PlayerSide side, long instanceId)
    {
        var player = Side(side);
        if (!CanAct(player))
            return -1;
        foreach (var pile in new[] { player.ExhaustPile, player.DrawPile, player.DiscardPile })
        {
            var index = pile.FindIndex(card => card.InstanceId == instanceId);
            if (index < 0)
                continue;
            player.Hand.Add(pile[index]);
            pile.RemoveAt(index);
            return player.Hand.Count - 1;
        }
        return -1;
    }

    /// <summary>An auto-played card that cannot be played goes to the discard pile unplayed.</summary>
    public bool MoveUnplayed(PlayerSide side, int handIndex)
    {
        var player = Side(side);
        if (!CanAct(player) || (uint)handIndex >= (uint)player.Hand.Count)
            return false;
        player.DiscardPile.Add(player.Hand[handIndex]);
        player.Hand.RemoveAt(handIndex);
        return true;
    }

    private PlayResult ResolveCard(Player player, DuelCard card, int repeat, bool dupe = false)
    {
        player.ProjectedDamageDealt = 0;
        var events = new List<CombatEvent>();
        var firstOffense = player.Planned.Count;
        var (oblivion, strangle) = (player.Oblivion, player.Strangle);
        if (card.Effects.Any(effect => effect.Kind == EffectKind.BladeAttack))
            player.PendingRevealedForge = player.Forge;
        foreach (var melody in card.Melodies)
            if (!player.Melodies.Contains(melody))
                player.Melodies.Add(melody);
        foreach (var effect in card.Effects)
            for (var index = 0; index < effect.Repeat * repeat; index++)
                ApplyEffect(player, card, effect, events);
        AfterCardPlayedMarks(player, oblivion, strangle, events);
        SpendDislikeYou(player);
        for (var index = firstOffense; index < player.Planned.Count; index++)
            player.Planned[index] = player.Planned[index] with { CardPlayStart = firstOffense, CardId = card.Id };

        if (dupe)
            return new PlayResult(true, $"Played {card.Name}.", events.AsReadOnly());
        if (card.IsAttack)
            player.LastAttack = card;
        if (player.MasterPlanner && card.IsSkill)
            card = card.WithSly(temporary: false);
        if (card.Exhaust)
        {
            player.ExhaustPile.Add(card);
            player.Events.Add(new DuelEvent(DuelEventKind.Exhausted, card));
        }
        else
            player.DiscardPile.Add(card);
        return new PlayResult(true, $"Played {card.Name}.", events.AsReadOnly());
    }

    /// <summary>Why this side cannot end its turn now, or null when it can.</summary>
    public string? EndTurnBlocker(PlayerSide side)
    {
        var player = Side(side);
        if (nativePlay is not null)
            return "Wait for the current card to finish.";
        if (Outcome != DuelOutcome.InProgress)
            return "This duel has ended.";
        if (player.Locked)
            return "This perspective is already locked.";
        if (player.PendingDiscard > 0 && player.Health > 0)
            return "Choose a card to discard first.";
        if (player.TransformCount > 0 && player.Health > 0)
            return "Choose the cards to transform first.";
        if (player.ChoosingSlySkill && player.Health > 0)
            return "Choose a skill to receive Sly first.";
        return null;
    }

    /// <summary>
    /// Runs this side's end of turn (orb passives, ethereal exhaust, hand
    /// discard) without locking it, so native AfterSideTurnEnd hooks can run
    /// on the flushed hand before <see cref="EndTurn"/> locks the side. No card
    /// can be played in between.
    /// </summary>
    public string? FlushTurn(PlayerSide side)
    {
        var player = Side(side);
        if (player.TurnFlushed)
            return null;
        if (EndTurnBlocker(side) is { } reason)
            return reason;
        RunEndOfTurn(player);
        player.TurnFlushed = true;
        return null;
    }

    /// <summary>Removes and returns the events the duel caused for this side since the last call.</summary>
    public IReadOnlyList<DuelEvent> TakeEvents(PlayerSide side)
    {
        var player = Side(side);
        var taken = player.Events.ToArray();
        player.Events.Clear();
        return taken;
    }

    public TurnResult EndTurn(PlayerSide side)
    {
        var player = Side(side);
        if (!player.TurnFlushed && EndTurnBlocker(side) is { } reason)
            return LockedResult(false, reason);
        if (player.TurnFlushed && (nativePlay is not null || Outcome != DuelOutcome.InProgress || player.Locked))
            return LockedResult(false, "This perspective cannot end its turn now.");

        if (!player.TurnFlushed)
            RunEndOfTurn(player);
        player.TurnFlushed = false;
        player.Locked = true;
        if (!Opponent(player).Locked)
            return LockedResult(true, "Waiting for the other perspective.");

        var resolvedRound = Round;
        var (events, playback) = ResolveClash();
        if (Outcome == DuelOutcome.InProgress)
        {
            Round++;
            foreach (var duelist in players)
            {
                duelist.Announced = duelist.Planned.ToArray();
                duelist.Planned.Clear();
            }
            BeginRound();
        }
        return new TurnResult(true, true, Outcome == DuelOutcome.InProgress
            ? $"Clash {resolvedRound} resolved." : "Duel complete.", resolvedRound, Outcome, events)
        {
            Playback = playback
        };
    }

    private static PlayResult PlayFailure(string message) => new(false, message, Array.Empty<CombatEvent>());

    private TurnResult LockedResult(bool success, string message) =>
        new(success, false, message, 0, Outcome, Array.Empty<CombatEvent>());

    private Player Side(PlayerSide side) => side switch
    {
        PlayerSide.One => players[0],
        PlayerSide.Two => players[1],
        _ => throw new ArgumentOutOfRangeException(nameof(side)),
    };

    private Player Opponent(Player player) => players[1 - (int)player.Side];

    private bool CanAct(Player player) => CanHook(player) && !player.TurnFlushed;

    // Native power hooks may still run between FlushTurn and EndTurn.
    private bool CanHook(Player player) => nativePlay is null && Outcome == DuelOutcome.InProgress && !player.Locked && player.Health > 0;

    private static string? CanPlayCard(Player player, DuelCard card, bool free = false)
    {
        if (!card.IsSupported)
            return card.UnsupportedReason ?? "This card's effect is not modeled in the test.";
        if (card.Unplayable)
            return "This card is unplayable.";
        if (!free && (player.Energy < card.Cost || player.Stars < card.StarCost))
            return "Not enough energy or stars.";
        if (card.Effects.Any(effect => effect.Kind == EffectKind.Shoot) && player.Arrows == 0)
            return "No arrow available.";
        return null;
    }

    private void BeginRound()
    {
        foreach (var player in players)
        {
            if (!player.PersistentBlock && !player.KeepBlock)
                player.Block = player.Has(DuelRelics.SturdyClamp) ? Math.Min(player.Block, DuelRelics.ClampBlock) : 0;
            // Next-turn resources from native powers (Block, Stars, Osty Summon).
            player.Block += player.NextBlock;
            if (player.NextBlock > 0)
                player.Events.Add(new DuelEvent(DuelEventKind.BlockGained, Amount: player.NextBlock));
            player.NextBlock = 0;
            player.Stars += player.NextStars;
            if (player.NextStars > 0)
                player.Events.Add(new DuelEvent(DuelEventKind.StarsGained, Amount: player.NextStars));
            player.NextStars = 0;
            player.Shield += player.NextShield;
            player.NextShield = 0;
            player.KeepBlock = false;
            if (Round == 1 && player.Has(DuelRelics.DiamondDiadem))
            {
                player.Block += DuelRelics.DiademBlock;
                player.KeepBlock = true;
                player.Events.Add(new DuelEvent(DuelEventKind.BlockGained, Amount: DuelRelics.DiademBlock));
            }
            var kept = Round > 1 && player.Has(DuelRelics.IceCream) ? player.Energy : 0;
            var bonus = roundBonus?.Invoke(player.Side, Round) ?? default;
            player.Energy = Math.Max(0, kept + player.Setup.EnergyPerTurn + player.MaxEnergyBonus + bonus.Energy + player.NextEnergy
                + player.Orbs.Select((orb, index) => orb.Kind == OrbKind.Plasma ? PassiveTriggers(player, index) : 0).Sum());
            player.NextEnergy = 0;
            player.Shield += player.Setup.ShieldPerTurn;
            var draw = player.Setup.CardsPerTurn + player.HandDrawBonus + bonus.Draw + player.NextDraw;
            if (Round == 1)
                draw += player.Setup.OpeningDrawBonus;
            Draw(player, draw, handDraw: true);
            player.NextDraw = 0;
            player.Locked = false;
            player.PendingDiscard = 0;
            player.Melodies.Clear();
            player.RetaliationPreview.Clear();
            if (player.PendingRevealedForge is { } revealedForge)
            {
                player.RevealedForge = revealedForge;
                player.PendingRevealedForge = null;
            }
            player.VisibleTemporaryThorns = player.PendingTemporaryThorns;
            player.PendingTemporaryThorns = 0;
            player.VisibleThorns = player.Thorns + player.VisibleTemporaryThorns;
            player.VisibleReflect = player.PendingReflect;
            player.PendingReflect = false;
            player.AttackLastRound = player.LastAttack;
            player.LastAttack = null;
            player.HealthLostThisRound = player.ProjectedHealthLost = 0;
            UpdateSkull(player);
            player.PublicWeak = player.Weak;
            player.PublicShrink = player.Shrink;
            player.PublicStrengthDown = player.StrengthDown;
            player.PublicVulnerable = player.Vulnerable;
            // Public with the round's opening view; the next clash's Poison ticks use it.
            player.PublicAccelerant = HostedAmount(player, AccelerantPowerId);
        }

        foreach (var player in players)
        {
            var opponent = Opponent(player);
            player.ProjectedHealth = opponent.Health;
            player.ProjectedBlock = opponent.Block;
            player.ProjectedShield = opponent.Shield;
            player.ProjectedBuffer = opponent.Buffer;
            player.ProjectedIntangible = opponent.Intangible;
            player.ProjectedVulnerable = opponent.Vulnerable;
            player.ProjectedPoison = opponent.Poison;
            player.ProjectedDoom = opponent.Doom;
            player.ProjectedDebilitate = opponent.Debilitate;
            player.ProjectedHang = opponent.Hang;
            // This hand lands after our announced sequence and its duration tick.
            // Only the dealer can plan with the identities of those pending debuffs.
            foreach (var effect in player.Announced)
            {
                switch (effect.Kind)
                {
                    case OffensiveKind.Vulnerable: player.ProjectedVulnerable += effect.Amount; break;
                    case OffensiveKind.Poison: player.ProjectedPoison += effect.Amount; break;
                    case OffensiveKind.ForcedPoison: player.ProjectedPoison = Math.Max(0, player.ProjectedPoison - 1); break;
                    case OffensiveKind.Doom: player.ProjectedDoom += effect.Amount; break;
                    case OffensiveKind.Debilitate: player.ProjectedDebilitate += effect.Amount; break;
                    case OffensiveKind.Hang: player.ProjectedHang = HangAfter(player.ProjectedHang); break;
                }
            }
            player.ProjectedVulnerable = Math.Max(0, player.ProjectedVulnerable - 1);
            player.ProjectedDebilitate = Math.Max(0, player.ProjectedDebilitate - 1);
            player.ProjectedPoison = Math.Max(0, player.ProjectedPoison - PoisonTicks(opponent.Poison, player.PublicAccelerant));
        }

        foreach (var player in players)
            player.OpeningView = Public(View(player.Side));
    }

    // Gold-Plated Cables: the oldest orb's passive triggers once more.
    private static int PassiveTriggers(Player player, int orb) =>
        orb == 0 && player.Has(DuelRelics.GoldPlatedCables) ? 2 : 1;

    // Infused Core: Lightning is worth 1 more.
    private static int LightningBonus(Player player) => player.Has(DuelRelics.InfusedCore) ? 1 : 0;

    private void RunEndOfTurn(Player player)
    {
        foreach (var orb in player.Orbs.SelectMany((orb, index) => Enumerable.Repeat(orb, PassiveTriggers(player, index))).ToArray())
        {
            switch (orb.Kind)
            {
                case OrbKind.Lightning:
                    QueueDamage(player, "Lightning", Math.Max(0, 3 + LightningBonus(player) + player.EffectiveFocus),
                        DamageSource.Lightning);
                    break;
                case OrbKind.Frost:
                    var frost = Math.Max(0, 2 + player.EffectiveFocus);
                    player.Block += frost;
                    if (frost > 0)
                        player.Events.Add(new DuelEvent(DuelEventKind.BlockGained, Amount: frost));
                    break;
                case OrbKind.Dark:
                    orb.Charge += Math.Max(0, 6 + player.EffectiveFocus);
                    break;
                case OrbKind.Glass:
                    QueueDamage(player, "Glass", Math.Max(0, orb.Charge + player.EffectiveFocus), DamageSource.Glass);
                    orb.Charge--;
                    break;
            }
        }
        player.Orbs.RemoveAll(orb => orb.Kind == OrbKind.Glass && orb.Charge <= 0);

        var keepHand = player.KeepHandTurns > 0 || player.KeepHandAlways;
        for (var index = player.Hand.Count - 1; index >= 0; index--)
        {
            var card = player.Hand[index];
            if (card.Ethereal)
            {
                player.ExhaustPile.Add(card);
                player.Events.Add(new DuelEvent(DuelEventKind.EtherealExhausted, card));
            }
            else if (card.Retain || keepHand)
                continue;
            else
                player.DiscardPile.Add(card);
            player.Hand.RemoveAt(index);
        }
        // Turn-scoped flags count this turn's end, like the native powers'
        // AfterSideTurnEnd (RetainHand and NoBlock decrement, NoDraw is removed).
        if (player.KeepHandTurns > 0)
            player.KeepHandTurns--;
        // Marks on the rival that last the applier's turn (their native
        // AfterSideTurnEnd removes or decrements them).
        // Dislike You stays until an arrow attack uses it (since v0.115.0).
        player.Oblivion = player.Strangle = 0;
        player.ConquerorTurns = Math.Max(0, player.ConquerorTurns - 1);
        if (player.NoBlockTurns > 0)
            player.NoBlockTurns--;
        player.NoDraw = false;
        foreach (var pile in new[] { player.Hand, player.DrawPile, player.DiscardPile, player.ExhaustPile })
            for (var index = 0; index < pile.Count; index++)
                pile[index] = pile[index].WithoutTemporarySly;
    }

    private static void Draw(Player player, int amount, bool handDraw = false)
    {
        for (var index = 0; index < amount && player.Hand.Count < HandLimit; index++)
        {
            if (player.DrawPile.Count == 0)
            {
                if (player.DiscardPile.Count == 0)
                    return;
                player.DrawPile.AddRange(player.DiscardPile);
                player.DiscardPile.Clear();
                Shuffle(player.DrawPile, player.Random);
            RaiseAfterShuffle(player.DrawPile);
                player.Events.Add(new DuelEvent(DuelEventKind.Shuffled));
            }
            var drawn = player.DrawPile[^1];
            player.Hand.Add(drawn);
            player.DrawPile.RemoveAt(player.DrawPile.Count - 1);
            player.Events.Add(new DuelEvent(handDraw ? DuelEventKind.HandDrawn : DuelEventKind.Drawn, drawn));
        }
    }

    // Cards that go on top whenever the discard pile is shuffled in (Perfect Fit), in their order.
    private static void RaiseAfterShuffle(List<DuelCard> pile)
    {
        var raised = pile.Where(card => card.TopAfterShuffle).ToArray();
        if (raised.Length == 0)
            return;
        pile.RemoveAll(card => card.TopAfterShuffle);
        pile.AddRange(raised);
    }

    private static void Shuffle(List<DuelCard> pile, Random random)
    {
        for (var index = pile.Count - 1; index > 0; index--)
        {
            var other = random.Next(index + 1);
            (pile[index], pile[other]) = (pile[other], pile[index]);
        }
    }

    private enum OrbKind { Lightning, Frost, Dark, Glass, Plasma }

    private sealed class Orb
    {
        public Orb(OrbKind kind)
        {
            Kind = kind;
            Charge = kind == OrbKind.Glass ? 4 : 6;
        }

        public OrbKind Kind { get; }
        public int Charge { get; set; }
    }

    private sealed class Player
    {
        public Player(PlayerSide side, DuelSetup setup, int seed)
        {
            if (setup.MaxHealth < 1 || setup.EnergyPerTurn < 0 || setup.CardsPerTurn < 0)
                throw new ArgumentException("Invalid duel setup.", nameof(setup));
            Side = side;
            Setup = setup;
            Health = Math.Clamp(setup.StartingHealth ?? setup.MaxHealth, 1, setup.MaxHealth);
            MaxHealth = setup.MaxHealth;
            Shield = setup.StartingShield;
            Stars = setup.StartingStars;
            Arrows = setup.StartingArrows;
            Aim = setup.StartingAim;
            OrbSlots = setup.StartingOrbSlots;
            if (setup.StartsWithLightning)
            {
                Orbs.Add(new Orb(OrbKind.Lightning));
                Events.Add(new DuelEvent(DuelEventKind.OrbChanneled) { Name = nameof(OrbKind.Lightning) });
            }
            Relics.AddRange(setup.Relics);
            UsedRelics.AddRange(setup.UsedRelics);
            KeepHandAlways = Has(DuelRelics.RunicPyramid);
            Potions.AddRange(setup.StartingPotions);
            Random = new Random(seed);
            DrawPile.AddRange(setup.Deck.Where(card => !card.Innate && !card.StartsAtBottom).Select(Instance));
            Shuffle(DrawPile, Random);
            // The top is the end of the list: Innate cards on top, Imbued ones at the bottom.
            DrawPile.InsertRange(0, setup.Deck.Where(card => card.StartsAtBottom && !card.Innate).Select(Instance));
            DrawPile.AddRange(setup.Deck.Where(card => card.Innate).Select(Instance));
        }

        // Card instance ids are per side and per duel: a side's ids depend only on its own
        // history, so both PCs of an online duel assign the same ids whatever order they run
        // the two sides in. The counter is a shared object, so a native planning copy
        // (MemberwiseClone) allocates from the same sequence as the player it commits into.
        private sealed class InstanceIdSource
        {
            public long Next;
        }

        private readonly InstanceIdSource instanceIds = new();

        public DuelCard Instance(DuelCard card) =>
            card.WithInstanceId(((long)Side + 1 << 40) + ++instanceIds.Next);

        public PlayerSide Side { get; }
        public DuelSetup Setup { get; }
        public Random Random { get; }
        public List<DuelCard> DrawPile { get; } = new();
        public List<DuelCard> DiscardPile { get; } = new();
        public List<DuelCard> ExhaustPile { get; } = new();
        public List<DuelCard> Hand { get; } = new();
        public DuelCard? TransformTarget { get; set; }
        public int TransformCount { get; set; }
        public List<Orb> Orbs { get; } = new();
        public List<string> Melodies { get; } = new();
        public List<DuelPowerView> HostedPowers { get; } = new();
        public List<string> Potions { get; } = new();
        // Relics the duel resolves itself, in the order they were obtained.
        public List<string> Relics { get; } = new();
        public List<string> UsedRelics { get; private set; } = new();
        public bool Has(string relic) => Relics.Contains(relic);
        public bool HasUnused(string relic) => Relics.Contains(relic) && !UsedRelics.Contains(relic);
        // Draws outside the round's hand: none after No Draw, or ever with Fiddle.
        public bool CanDraw => !NoDraw && !Has(DuelRelics.Fiddle);
        public DuelCard? LastAttack { get; set; }
        public DuelCard? AttackLastRound { get; set; }
        public List<DuelEvent> Events { get; private set; } = new();
        public bool TurnFlushed;
        public int HandDrawBonus, MaxEnergyBonus;
        public List<int> RetaliationPreview { get; private set; } = new();
        public List<Offense> Planned { get; private set; } = new();
        public Player CopyForNativePlanning()
        {
            var copy = (Player)MemberwiseClone();
            copy.Planned = new List<Offense>(Planned);
            copy.RetaliationPreview = new List<int>(RetaliationPreview);
            copy.UsedRelics = new List<string>(UsedRelics);
            // Events of a native play already fired natively; never replay them.
            copy.Events = new List<DuelEvent>();
            return copy;
        }
        public IReadOnlyList<Offense> Announced { get; set; } = Array.Empty<Offense>();
        public PlayerView? OpeningView { get; set; }
        public int RevealedForge { get; set; }
        public int? PendingRevealedForge { get; set; }
        public int Health, MaxHealth, Block, Shield, Energy, Stars, Strength, TempStrength, StrengthDown,
            Dexterity, Vigor, Buffer, Intangible, Thorns, PendingTemporaryThorns, VisibleTemporaryThorns,
            VisibleThorns, Weak, PublicWeak, PublicStrengthDown, Vulnerable, PublicVulnerable,
            Poison, Doom, WeakToApply, StrengthDownToApply, StrengthUpToApply, TempStrengthDownToApply,
            ProjectedHealth, ProjectedBlock, ProjectedShield, ProjectedBuffer, ProjectedIntangible,
            ProjectedVulnerable, ProjectedPoison, ProjectedDoom, PlannedDamage, ProjectedDamageDealt, PendingDiscard,
            NextEnergy, NextDraw, OrbSlots, Focus, Forge, Aim, Arrows, ImpaledHits,
            TempDexterity, TempFocus, NextStars, NextBlock, NextShield, KeepHandTurns, NoBlockTurns,
            PublicAccelerant, SicEmMark, PendingSummon, Gold, CardRewards,
            Debilitate, Hang, ProjectedDebilitate, ProjectedHang, DislikeYou, DislikeYouSpent, ConquerorTurns, Oblivion, Strangle,
            Shrink, ShrinkToApply, PublicShrink, HealthLostThisRound, ProjectedHealthLost;
        public int EffectiveDexterity => Dexterity + TempDexterity;
        public int EffectiveFocus => Focus + TempFocus;
        public bool PlannedVulnerable, Colossus, PendingReflect, VisibleReflect, Locked,
            PersistentBlock, KeepBlock, NoDraw, ChoosingSlySkill, MasterPlanner, KeepHandAlways, SkullActive;
    }
}
