using System;
using System.Collections.Generic;
using System.Linq;

namespace StsPvp.Combat;

public sealed partial class Duel
{
    private NativePlay? nativePlay;

    /// <summary>A native play or hook transaction is in progress (no other input until it commits).</summary>
    public bool NativeTransactionOpen => nativePlay is not null;

    /// <param name="dupe">The card is a duplicate: it is in no pile, and is not the turn's last Attack.</param>
    public NativePlay BeginNativePlay(PlayerSide side, DuelCard card, bool dupe = false)
    {
        var owner = Side(side);
        if (nativePlay is not null || !CanAct(owner))
            throw new InvalidOperationException("Another play is active or this player cannot act.");
        nativePlay = new NativePlay(this, side, card, hook: false, dupe: dupe);
        return nativePlay;
    }

    /// <summary>
    /// Opens a transaction for native power hooks (turn start, turn end, card
    /// played) on a planning player. It captures and commits like a card play,
    /// but no card moves and its offense carries no card identity.
    /// A post-clash transaction (powers reacting to the clash just resolved)
    /// commits its offense to the announced sequence instead: it lands at the
    /// next clash and the opponent sees it coming this round.
    /// </summary>
    /// <param name="potion">A potion's use: like a card play, one that leaves the hand empty refills it (Unceasing Top).</param>
    public NativePlay BeginNativeHook(PlayerSide side, string label, bool postClash = false, bool potion = false)
    {
        var owner = Side(side);
        if (!CanHook(owner))
            throw new InvalidOperationException("Another play is active or this player cannot act.");
        nativePlay = new NativePlay(this, side, new DuelCard("NATIVE_POWER", label, 0), hook: true, postClash, refills: potion);
        return nativePlay;
    }

    public sealed class NativePlay : IDisposable
    {
        private readonly Duel duel;
        private readonly Player owner;
        private readonly Player working;
        private readonly DuelCard card;
        private readonly int firstOffense;
        // Stat totals the native display showed when the play began. The native
        // snapshot reports totals, so Commit applies only the change in each.
        private readonly int startStrength, startDexterity, startFocus, startThorns;
        // Oblivion and Strangle marks when the card began (it does not trigger its own).
        private readonly int startOblivion, startStrangle;
        private readonly List<CombatEvent> events = new();
        private readonly bool hook, postClash, refills, dupe;
        private bool finished;

        internal NativePlay(Duel duel, PlayerSide side, DuelCard card, bool hook, bool postClash = false,
            bool refills = false, bool dupe = false)
        {
            this.duel = duel;
            owner = duel.Side(side);
            this.card = card;
            this.hook = hook;
            this.postClash = postClash;
            this.refills = refills || !hook;
            this.dupe = dupe;
            working = owner.CopyForNativePlanning();
            firstOffense = working.Planned.Count;
            startStrength = owner.Strength + owner.TempStrength - owner.StrengthDown;
            startDexterity = owner.EffectiveDexterity;
            startFocus = owner.EffectiveFocus;
            startThorns = owner.Thorns + owner.VisibleTemporaryThorns;
            (startOblivion, startStrangle) = (owner.Oblivion, owner.Strangle);
        }

        public IReadOnlyList<CombatEvent> Events => events.AsReadOnly();

        public CombatEvent Queue(NativeOffense effect)
        {
            if (finished || duel.nativePlay != this)
                throw new InvalidOperationException("The native play is closed.");
            if (effect.Amount < 0 && effect.Kind != EffectKind.NativePower)
                throw new ArgumentOutOfRangeException(nameof(effect));
            CombatEvent result;
            if (effect.Kind is EffectKind.Attack or EffectKind.NonAttackDamage)
            {
                var source = effect.Kind == EffectKind.Attack ? DamageSource.Physical :
                    effect.Source == DamageSource.Physical ? DamageSource.Other : effect.Source;
                // A native attack already includes the displayed net Strength,
                // which subtracts StrengthDown. The duel applies StrengthDown at
                // the clash, so remove it here rather than count it twice.
                var amount = effect.Kind == EffectKind.Attack ? effect.Amount + working.StrengthDown : effect.Amount;
                // Vigor is duel state (never a native modifier): a card's first
                // attack hit consumes it, as in PlanAttack. Osty's hits do not.
                if (effect.Kind == EffectKind.Attack && !hook && !effect.Pet)
                {
                    amount += working.Vigor;
                    working.Vigor = 0;
                }
                result = duel.QueueDamage(working, card.Name, amount, source, effect.Pet, effect.Arrow,
                    hook ? null : card.Id);
                events.Add(result);
                var target = duel.Opponent(owner);
                var backlash = effect.Kind == EffectKind.Attack
                    ? target.VisibleThorns + (target.VisibleReflect ? result.Blocked : 0) : 0;
                if (backlash > 0)
                {
                    var defenses = ForecastRetaliations(working);
                    events.Add(defenses.Take(owner.Side, CombatEventKind.Retaliation, "Retaliation", backlash, DamageSource.Thorns));
                    working.RetaliationPreview.Add(backlash);
                }
            }
            else if (effect.Kind == EffectKind.NativePower)
            {
                if (string.IsNullOrWhiteSpace(effect.PowerId) || effect.PayloadId <= 0)
                    throw new ArgumentException("A deferred native power needs an identity and payload.", nameof(effect));
                working.Planned.Add(new Offense(OffensiveKind.NativePower, effect.PowerId, effect.Amount)
                    { PowerId = effect.PowerId, PayloadId = effect.PayloadId });
                result = new CombatEvent(duel.Opponent(owner).Side, CombatEventKind.Debuff, effect.PowerId, effect.Amount)
                    { PowerId = effect.PowerId, PayloadId = effect.PayloadId };
                events.Add(result);
            }
            else
            {
                if (effect.Kind is not (EffectKind.Weak or EffectKind.StrengthDown or EffectKind.TemporaryStrengthDown or
                    EffectKind.OpponentStrength or EffectKind.SicEm or EffectKind.Debilitate or EffectKind.Hang or
                    EffectKind.Vulnerable or EffectKind.Poison or EffectKind.Doom or EffectKind.ForcePoisonTick or
                    EffectKind.Shrink))
                    throw new ArgumentException("This effect must resolve on the native owner.", nameof(effect));
                var before = events.Count;
                duel.ApplyEffect(working, card, new CardEffect(effect.Kind, effect.Amount), events);
                result = events.Count > before ? events[before] :
                    new CombatEvent(duel.Opponent(owner).Side, CombatEventKind.Debuff, effect.Kind.ToString(), effect.Amount);
            }
            TagOffenses();
            return result;
        }

        private void TagOffenses()
        {
            for (var index = firstOffense; index < working.Planned.Count; index++)
                working.Planned[index] = working.Planned[index] with
                    { CardPlayStart = firstOffense, CardId = hook ? null : card.Id };
        }

        /// <summary>
        /// Applies a native power the card gave its own player as the matching
        /// duel effect (temporary stats and next-turn resources). The native
        /// power itself is not applied, so its turn hooks never need to run.
        /// </summary>
        public void ApplyOwn(EffectKind kind, int amount)
        {
            if (finished || duel.nativePlay != this)
                throw new InvalidOperationException("The native play is closed.");
            if (kind is not (EffectKind.TemporaryStrength or EffectKind.TemporaryDexterity or EffectKind.TemporaryFocus
                or EffectKind.TemporaryThorns or EffectKind.NextTurnEnergy or EffectKind.NextTurnDraw
                or EffectKind.NextTurnStars or EffectKind.NextTurnBlock or EffectKind.NextTurnSummon
                or EffectKind.RetainHand or EffectKind.PersistentBlock or EffectKind.NoDraw or EffectKind.NoBlock
                or EffectKind.Vigor or EffectKind.RetainHandAlways or EffectKind.DislikeYou or EffectKind.Conqueror
                or EffectKind.Oblivion or EffectKind.Strangle))
                throw new ArgumentException("This effect cannot be applied to the native owner.", nameof(kind));
            duel.ApplyEffect(working, card, new CardEffect(kind, amount), events);
        }

        /// <summary>
        /// Marks this play's attack hits with the card's kill reward. Native
        /// planning never reports a kill; the clash grants it if a hit kills.
        /// </summary>
        public void AddKillReward(KillReward reward, int amount)
        {
            if (finished || duel.nativePlay != this)
                throw new InvalidOperationException("The native play is closed.");
            for (var index = firstOffense; index < working.Planned.Count; index++)
                if (working.Planned[index] is { Kind: OffensiveKind.Hit, IsAttack: true } hit)
                    working.Planned[index] = hit with { Reward = reward, RewardAmount = amount };
        }

        public PlayResult Commit(NativePlayerSnapshot snapshot)
        {
            if (finished || duel.nativePlay != this)
                throw new InvalidOperationException("The native play is closed.");
            var state = snapshot.State;
            // A card play ends with its AfterCardPlayed: Oblivion and Strangle marks trigger.
            if (!hook)
            {
                duel.AfterCardPlayedMarks(working, startOblivion, startStrangle, events);
                TagOffenses();
            }
            SpendDislikeYou(working);
            if (state.Health < 0 || state.Health > state.MaxHealth || state.Energy < 0 || state.Stars < 0)
                throw new ArgumentException("Invalid native owner resources.", nameof(snapshot));
            var orbs = state.OrbStates.Reverse().Select(orb =>
                new Orb(Enum.Parse<OrbKind>(orb.Kind)) { Charge = orb.Amount }).ToArray();
            duel.ReplaceNativePiles(owner.Side, state.Hand, snapshot.DrawBottomToTop, snapshot.Discard, snapshot.Exhaust);
            owner.Health = state.Health;
            owner.MaxHealth = state.MaxHealth;
            owner.Block = state.Block;
            owner.Shield = state.Shield;
            owner.Energy = state.Energy;
            owner.Stars = state.Stars;
            // Ruined Helmet's extra on a temporary gain is in the working copy; everything else is native.
            owner.Strength = working.Strength + state.Strength - startStrength;
            owner.TempStrength = working.TempStrength;
            owner.Vigor = working.Vigor;
            owner.Dexterity += state.Dexterity - startDexterity;
            owner.TempDexterity = working.TempDexterity;
            owner.Weak = state.Weak;
            owner.Vulnerable = state.Vulnerable;
            owner.Poison = state.Poison;
            owner.Doom = state.Doom;
            owner.Buffer = state.Buffer;
            owner.Intangible = state.Intangible;
            owner.Thorns += state.Thorns - startThorns;
            owner.PendingTemporaryThorns = working.PendingTemporaryThorns;
            owner.Focus += state.Focus - startFocus;
            owner.TempFocus = working.TempFocus;
            owner.NextEnergy = working.NextEnergy;
            owner.NextDraw = working.NextDraw;
            owner.NextStars = working.NextStars;
            owner.NextBlock = working.NextBlock;
            owner.NextShield = working.NextShield;
            owner.KeepHandTurns = working.KeepHandTurns;
            owner.KeepHandAlways = working.KeepHandAlways;
            owner.DislikeYou = working.DislikeYou;
            owner.ConquerorTurns = working.ConquerorTurns;
            owner.Oblivion = working.Oblivion;
            owner.Strangle = working.Strangle;
            owner.PersistentBlock = working.PersistentBlock;
            owner.NoDraw = working.NoDraw;
            owner.NoBlockTurns = working.NoBlockTurns;
            owner.HandDrawBonus = snapshot.HandDrawBonus;
            owner.MaxEnergyBonus = snapshot.MaxEnergyBonus;
            owner.Aim = state.Aim;
            owner.Arrows = state.Arrows;
            owner.ImpaledHits = state.ImpaledHitsRemaining;
            owner.Forge = state.Forge;
            owner.OrbSlots = state.OrbSlots;
            owner.Orbs.Clear();
            owner.Orbs.AddRange(orbs);
            owner.Melodies.Clear();
            owner.Melodies.AddRange(state.Melodies);
            owner.HostedPowers.Clear();
            owner.HostedPowers.AddRange(state.HostedPowers);
            owner.Potions.Clear();
            owner.Potions.AddRange(state.Potions);
            foreach (var used in working.UsedRelics.Concat(state.UsedRelics).Except(owner.UsedRelics).ToArray())
                owner.UsedRelics.Add(used);
            owner.HealthLostThisRound = state.HealthLostThisRound;
            UpdateSkull(owner);
            if (postClash)
                Announce();
            else
            {
                owner.ProjectedHealth = working.ProjectedHealth;
                owner.ProjectedBlock = working.ProjectedBlock;
                owner.ProjectedShield = working.ProjectedShield;
                owner.ProjectedBuffer = working.ProjectedBuffer;
                owner.ProjectedIntangible = working.ProjectedIntangible;
                owner.ProjectedHealthLost = working.ProjectedHealthLost;
                owner.PlannedDamage = working.PlannedDamage;
                owner.Planned.Clear();
                owner.Planned.AddRange(working.Planned);
                owner.RetaliationPreview.Clear();
                owner.RetaliationPreview.AddRange(working.RetaliationPreview);
            }
            owner.ProjectedVulnerable = working.ProjectedVulnerable;
            owner.ProjectedPoison = working.ProjectedPoison;
            owner.ProjectedDoom = working.ProjectedDoom;
            owner.ProjectedDebilitate = working.ProjectedDebilitate;
            owner.ProjectedHang = working.ProjectedHang;
            owner.PlannedVulnerable = working.PlannedVulnerable;
            owner.WeakToApply = working.WeakToApply;
            owner.StrengthDownToApply = working.StrengthDownToApply;
            owner.StrengthUpToApply = working.StrengthUpToApply;
            owner.TempStrengthDownToApply = working.TempStrengthDownToApply;
            owner.ShrinkToApply = working.ShrinkToApply;
            if (!hook && !dupe && card.IsAttack)
                owner.LastAttack = card;
            if (refills)
                RefillEmptyHand(owner);
            if (postClash)
                owner.OpeningView = Public(duel.View(owner.Side));
            Dispose();
            return new PlayResult(true, hook ? $"{card.Name} triggered." : $"Played {card.Name}.", Events);
        }

        // The hook's offense joins the sequence announced at the clash that
        // just resolved, as one action. Health and Block projections describe
        // this round's own plan and are left alone.
        private void Announce()
        {
            var added = working.Planned.Skip(firstOffense).ToArray();
            if (added.Length == 0)
                return;
            var start = owner.Announced.Count;
            owner.Announced = owner.Announced.Concat(added.Select(offense => offense with { CardPlayStart = start }))
                .ToArray();
        }

        public void Dispose()
        {
            finished = true;
            if (duel.nativePlay == this)
                duel.nativePlay = null;
        }
    }
}
