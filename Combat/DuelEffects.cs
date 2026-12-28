using System;
using System.Collections.Generic;
using System.Linq;

namespace StsPvp.Combat;

public sealed partial class Duel
{
    private enum OffensiveKind { Hit, Vulnerable, Poison, Doom, ForcedPoison, NativePower, SicEm, Debilitate, Hang }

    private readonly record struct Offense(OffensiveKind Kind, string Label, int Amount,
        bool IsAttack = false, int Thorns = 0, bool Reflect = false)
    {
        public int? CardPlayStart { get; init; }
        public string? CardId { get; init; }
        public DamageSource Source { get; init; }
        public string? PowerId { get; init; }
        public int PayloadId { get; init; }
        // Dealt by the attacker's Osty (Sic 'Em, Reaper Form).
        public bool Pet { get; init; }
        // Cruelty at plan time: Vulnerable adds this many extra percent to the hit.
        public int VulnerableBonus { get; init; }
        // Granted to the attacker at the clash if this hit kills.
        public KillReward? Reward { get; init; }
        public int RewardAmount { get; init; }
        // Plan-time marks multiplying this attack hit (Dislike You on arrows, Conqueror on Sovereign Blade).
        public decimal Multiplier { get; init; } = 1m;
        // A Hang hit: multiplied by the target's Hang when it lands.
        public bool HangHit { get; init; }
    }

    private readonly record struct Incoming(IReadOnlyList<int> Hits, IReadOnlyList<DamageSource> Sources,
        int ForcedPoison, bool Debuff);

    private void ApplyEffect(Player owner, DuelCard card, CardEffect effect, List<CombatEvent> events)
    {
        var target = Opponent(owner);
        var amount = effect.Amount;
        var label = card.Name;
        switch (effect.Kind)
        {
            case EffectKind.Attack:
                PlanAttack(owner, label, amount, events);
                break;
            case EffectKind.AttackFromBlock:
                PlanAttack(owner, label, owner.Block * amount, events);
                break;
            case EffectKind.NonAttackDamage:
                events.Add(QueueDamage(owner, label, amount, DamageSource.Other));
                break;
            case EffectKind.Block:
                GrantBlock(owner, label, owner.NoBlockTurns > 0 ? 0 : Math.Max(0, amount + owner.EffectiveDexterity), events);
                break;
            case EffectKind.WeakIfIncomingAttack:
                if (!target.Announced.Any(hit => hit.Kind == OffensiveKind.Hit && hit.IsAttack))
                    break;
                goto case EffectKind.Weak;
            case EffectKind.Weak:
                owner.WeakToApply += amount;
                DebuffApplied(owner, "WeakPower", amount);
                events.Add(new CombatEvent(target.Side, CombatEventKind.Debuff, "Weak (current clash)", amount));
                break;
            case EffectKind.Vulnerable:
                owner.ProjectedVulnerable += amount;
                owner.PlannedVulnerable |= amount > 0;
                owner.Planned.Add(new Offense(OffensiveKind.Vulnerable, label, amount));
                DebuffApplied(owner, "VulnerablePower", amount);
                events.Add(new CombatEvent(target.Side, CombatEventKind.Debuff, "Vulnerable (preview)", amount));
                break;
            case EffectKind.Debilitate:
                owner.ProjectedDebilitate += amount;
                owner.Planned.Add(new Offense(OffensiveKind.Debilitate, label, amount));
                DebuffApplied(owner, "DebilitatePower", amount);
                events.Add(new CombatEvent(target.Side, CombatEventKind.Debuff, "Debilitate (preview)", amount));
                break;
            case EffectKind.Hang:
                // Natively the rival's Hang at least doubles (min 2); the amount
                // is fixed when it lands, from the Hang it has then.
                var hangBefore = owner.ProjectedHang;
                owner.ProjectedHang = HangAfter(hangBefore);
                owner.Planned.Add(new Offense(OffensiveKind.Hang, label, owner.ProjectedHang - hangBefore));
                DebuffApplied(owner, "HangPower", owner.ProjectedHang - hangBefore);
                events.Add(new CombatEvent(target.Side, CombatEventKind.Debuff, "Hang (preview)",
                    owner.ProjectedHang - hangBefore));
                break;
            case EffectKind.DislikeYou:
                owner.DislikeYou += amount;
                break;
            case EffectKind.Conqueror:
                owner.ConquerorTurns += amount;
                break;
            case EffectKind.Oblivion:
                owner.Oblivion += amount;
                break;
            case EffectKind.Strangle:
                owner.Strangle += amount;
                break;
            case EffectKind.RetainHandAlways:
                owner.KeepHandAlways = true;
                break;
            case EffectKind.SicEm:
                owner.Planned.Add(new Offense(OffensiveKind.SicEm, label, amount));
                events.Add(new CombatEvent(target.Side, CombatEventKind.Debuff, "Sic 'Em (preview)", amount));
                break;
            case EffectKind.Shrink:
                owner.ShrinkToApply += amount;
                DebuffApplied(owner, "ShrinkPower", amount);
                events.Add(new CombatEvent(target.Side, CombatEventKind.Debuff, "Shrink (current clash)", amount));
                break;
            case EffectKind.Strength:
                owner.Strength += amount + HelmetBonus(owner, amount);
                break;
            case EffectKind.TemporaryStrength:
                // The turn end takes back only the plain amount, so what Ruined Helmet adds stays.
                owner.TempStrength += amount;
                owner.Strength += HelmetBonus(owner, amount);
                break;
            case EffectKind.Vigor:
                owner.Vigor += amount;
                break;
            case EffectKind.StrengthDown:
                owner.StrengthDownToApply += amount;
                DebuffApplied(owner, "StrengthPower", -amount);
                break;
            case EffectKind.OpponentStrength:
                owner.StrengthUpToApply += amount;
                break;
            case EffectKind.TemporaryStrengthDown:
                owner.TempStrengthDownToApply += amount;
                // Natively the temporary power applies the plain Strength loss first.
                DebuffApplied(owner, "StrengthPower", -amount);
                break;
            case EffectKind.Dexterity:
                owner.Dexterity += amount;
                break;
            case EffectKind.Colossus:
                owner.Colossus = true;
                break;
            case EffectKind.Buffer:
                owner.Buffer += amount;
                break;
            case EffectKind.Intangible:
                owner.Intangible += amount;
                break;
            case EffectKind.Thorns:
                owner.Thorns += amount;
                break;
            case EffectKind.TemporaryThorns:
                owner.PendingTemporaryThorns += amount;
                break;
            case EffectKind.Reflect:
                owner.PendingReflect = true;
                break;
            case EffectKind.Poison:
                owner.ProjectedPoison += amount;
                owner.Planned.Add(new Offense(OffensiveKind.Poison, label, amount));
                DebuffApplied(owner, "PoisonPower", amount);
                events.Add(new CombatEvent(target.Side, CombatEventKind.Debuff, "Poison (preview)", amount));
                break;
            case EffectKind.ForcePoisonTick:
                var poison = amount > 0 ? amount : owner.ProjectedPoison;
                owner.Planned.Add(new Offense(OffensiveKind.ForcedPoison, label, poison));
                owner.ProjectedPoison = Math.Max(0, owner.ProjectedPoison - 1);
                events.Add(ProjectDamage(owner, label, poison, CombatEventKind.Poison, DamageSource.Poison));
                break;
            case EffectKind.Doom:
                owner.ProjectedDoom += amount;
                owner.Planned.Add(new Offense(OffensiveKind.Doom, label, amount));
                DebuffApplied(owner, "DoomPower", amount);
                events.Add(new CombatEvent(target.Side, CombatEventKind.Debuff, "Doom (preview)", amount));
                break;
            case EffectKind.SelfDoom:
                owner.Doom += amount;
                break;
            case EffectKind.Shield:
                owner.Shield += amount;
                events.Add(new CombatEvent(owner.Side, CombatEventKind.Shield, label, amount));
                break;
            case EffectKind.OstyAttack:
                if (owner.Shield > 0)
                {
                    PlanAttack(owner, label, amount + owner.Shield, events, pet: true);
                    owner.Events.Add(new DuelEvent(DuelEventKind.PetAttacked, card));
                }
                break;
            case EffectKind.SacrificeOsty:
                if (owner.Shield > 0)
                    owner.Events.Add(new DuelEvent(DuelEventKind.PetDied, card, owner.Shield));
                owner.Shield = 0;
                break;
            case EffectKind.ProjectedHitBlock:
                GrantBlock(owner, label, owner.NoBlockTurns > 0 ? 0 : owner.ProjectedDamageDealt * amount, events);
                break;
            case EffectKind.Draw:
                if (owner.CanDraw)
                    Draw(owner, amount);
                break;
            case EffectKind.NoDraw:
                owner.NoDraw = true;
                break;
            case EffectKind.NoBlock:
                owner.NoBlockTurns += amount;
                break;
            case EffectKind.GiveSkillSly:
                owner.ChoosingSlySkill = owner.Hand.Any(c => c.IsSkill && !c.Sly);
                break;
            case EffectKind.MasterPlanner:
                owner.MasterPlanner = true;
                break;
            case EffectKind.Discard:
                owner.PendingDiscard = Math.Min(owner.Hand.Count, owner.PendingDiscard + amount);
                break;
            case EffectKind.Energy:
                owner.Energy += amount;
                break;
            case EffectKind.NextTurnEnergy:
                owner.NextEnergy += amount;
                break;
            case EffectKind.NextTurnDraw:
                owner.NextDraw += amount;
                break;
            case EffectKind.NextTurnStars:
                owner.NextStars += amount;
                break;
            case EffectKind.NextTurnBlock:
                owner.NextBlock += amount;
                break;
            case EffectKind.NextTurnSummon:
                owner.NextShield += amount;
                break;
            case EffectKind.TemporaryDexterity:
                owner.TempDexterity += amount;
                break;
            case EffectKind.TemporaryFocus:
                owner.TempFocus += amount;
                break;
            case EffectKind.Stars:
                owner.Stars += amount;
                if (amount > 0)
                    owner.Events.Add(new DuelEvent(DuelEventKind.StarsGained, Amount: amount));
                break;
            case EffectKind.Forge:
                ForgeBlade(owner, amount);
                break;
            case EffectKind.BladeAttack:
                // Sword Sage (hosted): the Blade replays once more per stack.
                var bladePlays = 1 + HostedAmount(owner, SwordSagePowerId);
                for (var play = 0; play < bladePlays; play++)
                {
                    PlanAttack(owner, label, amount + owner.Forge, events, cardId: SovereignBladeId);
                    // Parry (a hosted native power): the Blade also gains its amount as Block.
                    var parry = HostedAmount(owner, ParryPowerId);
                    if (parry > 0)
                        ApplyEffect(owner, card, new CardEffect(EffectKind.Block, parry), events);
                }
                break;
            case EffectKind.Heal:
                owner.Health = Math.Min(owner.MaxHealth, owner.Health + amount);
                UpdateSkull(owner);
                break;
            case EffectKind.LoseHealth:
                var loss = ApplyDamage(owner, label, amount, CombatEventKind.Hit, DamageSource.Other, events, useDefenses: false);
                UpdateSkull(owner);
                if (loss.HealthLost > 0)
                    owner.Events.Add(new DuelEvent(DuelEventKind.HealthLost, card, loss.HealthLost));
                break;
            case EffectKind.ChannelLightning:
                Channel(owner, OrbKind.Lightning, amount, events);
                break;
            case EffectKind.ChannelFrost:
                Channel(owner, OrbKind.Frost, amount, events);
                break;
            case EffectKind.ChannelDark:
                Channel(owner, OrbKind.Dark, amount, events);
                break;
            case EffectKind.ChannelGlass:
                Channel(owner, OrbKind.Glass, amount, events);
                break;
            case EffectKind.ChannelPlasma:
                Channel(owner, OrbKind.Plasma, amount, events);
                break;
            case EffectKind.Evoke:
                if (owner.Orbs.Count > 0)
                {
                    var orb = owner.Orbs[0];
                    owner.Orbs.RemoveAt(0);
                    for (var index = 0; index < amount; index++)
                        Evoke(owner, orb, events);
                }
                break;
            case EffectKind.Focus:
                owner.Focus += amount;
                break;
            case EffectKind.OrbSlot:
                owner.OrbSlots += amount;
                break;
            case EffectKind.Aim:
                owner.Aim += amount;
                break;
            case EffectKind.Arrow:
                owner.Arrows += amount;
                break;
            case EffectKind.Shoot:
                if (owner.Arrows > 0)
                {
                    owner.Arrows--;
                    owner.Events.Add(new DuelEvent(DuelEventKind.ArrowShot, card));
                    PlanAttack(owner, label, amount + owner.Aim, events, arrow: true);
                    owner.Aim = 0;
                    owner.ImpaledHits = 3;
                    owner.Events.Add(new DuelEvent(DuelEventKind.ArrowImpaled, card));
                }
                break;
            case EffectKind.Dislodge:
                if (owner.ImpaledHits > 0)
                {
                    owner.ImpaledHits = 0;
                    owner.Arrows++;
                    owner.Events.Add(new DuelEvent(DuelEventKind.ArrowDislodged, card));
                }
                break;
            case EffectKind.RetainBlock:
                owner.KeepBlock = true;
                break;
            case EffectKind.RetainHand:
                owner.KeepHandTurns += Math.Max(1, amount);
                break;
            case EffectKind.AddShiv:
                AddGenerated(owner, StarterCards.Shiv, amount);
                break;
            case EffectKind.AddSoul:
                AddGenerated(owner, StarterCards.Soul, amount);
                break;
            case EffectKind.PersistentBlock:
                owner.PersistentBlock = true;
                break;
            case EffectKind.TransformDrawPile:
                BeginDrawPileTransform(owner, amount, card.TransformTarget
                    ?? throw new InvalidOperationException("The card has no transformation target."));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(effect));
        }
    }

    // Native power ids the duel resolves itself while they are hosted.
    public const string ParryPowerId = "PARRY_POWER";
    public const string CrueltyPowerId = "CRUELTY_POWER";
    public const string AccelerantPowerId = "ACCELERANT_POWER";
    public const string GambitPowerId = "THE_GAMBIT_POWER";
    public const string SwordSagePowerId = "SWORD_SAGE_POWER";
    private const string SovereignBladeId = "SOVEREIGN_BLADE";
    private const string HangCardId = "HANG";
    private const int HangCap = 999_999;
    private static readonly DuelCard OblivionMark = new("OBLIVION", "Oblivion", 0);

    // The rival's Hang after one more lands: natively at least doubled (min 2).
    private static int HangAfter(int hang) => Math.Min(HangCap, hang + Math.Max(2, hang));

    /// <summary>
    /// Oblivion and Strangle (marks on the rival for the applier's turn): each
    /// card the applier plays after them gives the rival Doom or deals damage,
    /// as their native AfterCardPlayed. The amounts are the marks when the card began.
    /// </summary>
    private void AfterCardPlayedMarks(Player owner, int oblivion, int strangle, List<CombatEvent> events)
    {
        if (oblivion > 0)
            ApplyEffect(owner, OblivionMark, new CardEffect(EffectKind.Doom, oblivion), events);
        if (strangle > 0)
            events.Add(QueueDamage(owner, "Strangle", strangle, DamageSource.Other));
    }

    // Dislike You: every hit of the arrow attack that used it was raised; then it is gone.
    private static void SpendDislikeYou(Player owner)
    {
        if (owner.DislikeYouSpent > 0)
            owner.DislikeYou = owner.DislikeYouSpent = 0;
    }

    private static int HostedAmount(Player player, string id) =>
        player.HostedPowers.Where(power => power.Id == id).Sum(power => power.Amount);

    // Natively AfterPowerAmountChanged; only the effect path records it (a
    // native play's working copy drops its events, its hook already fired).
    private static void DebuffApplied(Player owner, string power, int amount)
    {
        if (amount != 0)
            owner.Events.Add(new DuelEvent(DuelEventKind.DebuffApplied, Amount: amount) { Name = power });
    }

    private static void AddGenerated(Player owner, DuelCard card, int amount)
    {
        for (var index = 0; index < amount && owner.Hand.Count < HandLimit; index++)
        {
            var generated = owner.Instance(card);
            owner.Hand.Add(generated);
            owner.Events.Add(new DuelEvent(DuelEventKind.Generated, generated));
        }
    }

    private static void GrantBlock(Player owner, string label, int amount, List<CombatEvent> events)
    {
        owner.Block += amount;
        if (amount > 0)
            owner.Events.Add(new DuelEvent(DuelEventKind.BlockGained, Amount: amount));
        events.Add(new CombatEvent(owner.Side, CombatEventKind.Block, label, amount));
    }

    private void PlanAttack(Player owner, string label, int baseDamage, List<CombatEvent> events, bool pet = false,
        bool arrow = false, string? cardId = null)
    {
        var amount = baseDamage + owner.Strength + owner.TempStrength + owner.Vigor;
        owner.Vigor = 0;
        var hit = QueueDamage(owner, label, amount, DamageSource.Physical, pet, arrow, cardId);
        events.Add(hit);
        var target = Opponent(owner);
        var backlash = target.VisibleThorns + (target.VisibleReflect ? hit.Blocked : 0);
        if (backlash > 0)
        {
            var defenses = ForecastRetaliations(owner);
            var retaliation = defenses.Take(owner.Side, CombatEventKind.Retaliation, "Retaliation", backlash, DamageSource.Thorns);
            owner.RetaliationPreview.Add(backlash);
            events.Add(retaliation);
        }
        if (owner.ImpaledHits > 0 && --owner.ImpaledHits == 0)
        {
            owner.Arrows++;
            owner.Events.Add(new DuelEvent(DuelEventKind.ArrowDislodged));
        }
    }

    private static DamageDefenses ForecastRetaliations(Player owner)
    {
        var defenses = new DamageDefenses(owner);
        foreach (var amount in owner.RetaliationPreview)
            defenses.Take(owner.Side, CombatEventKind.Retaliation, "Retaliation", amount, DamageSource.Thorns);
        return defenses;
    }

    private CombatEvent QueueDamage(Player owner, string label, int baseDamage, DamageSource source, bool pet = false,
        bool arrow = false, string? cardId = null)
    {
        var target = Opponent(owner);
        var amount = Math.Max(0, baseDamage);
        var isAttack = source == DamageSource.Physical;
        // Cruelty (hosted) raises Vulnerable's multiplier for the owner's (and its Osty's) attacks.
        // So does Paper Phrog.
        var cruelty = !isAttack ? 0 : HostedAmount(owner, CrueltyPowerId) +
            (owner.Has(DuelRelics.PaperPhrog) ? DuelRelics.PhrogPercent : 0);
        // Marks from the owner's own turn, fixed now: Dislike You (arrow
        // attacks), Conqueror (Sovereign Blade); a Hang hit scales when it lands.
        var multiplier = 1m;
        if (isAttack && arrow && owner.DislikeYou > 0)
        {
            multiplier *= 1m + owner.DislikeYou / 100m;
            owner.DislikeYouSpent = 1;
        }
        if (isAttack && cardId == SovereignBladeId && owner.ConquerorTurns > 0)
            multiplier *= 2m;
        var hang = isAttack && cardId == HangCardId;
        owner.Planned.Add(new Offense(OffensiveKind.Hit, label, amount, isAttack,
            isAttack ? target.VisibleThorns : 0, isAttack && target.VisibleReflect)
            { Source = source, Pet = pet, VulnerableBonus = cruelty, Multiplier = multiplier, HangHit = hang });
        var preview = ScaleDamage(amount, isAttack, owner.PublicWeak > 0,
            owner.PublicStrengthDown, owner.ProjectedVulnerable > 0, false, cruelty, owner.Debilitate > 0,
            owner.ProjectedDebilitate > 0, multiplier * (hang && owner.ProjectedHang > 0 ? owner.ProjectedHang : 1),
            owner.PublicShrink > 0, target.Has(DuelRelics.PaperKrane));
        return ProjectDamage(owner, label, preview, CombatEventKind.Hit, source,
            isAttack && owner.Has(DuelRelics.TheBoot)) with { Pet = pet };
    }

    private CombatEvent ProjectDamage(Player owner, string label, int amount, CombatEventKind kind, DamageSource source,
        bool boot = false)
    {
        var defenses = new DamageDefenses(owner.ProjectedHealth, owner.ProjectedBlock, owner.ProjectedShield,
            owner.ProjectedBuffer, owner.ProjectedIntangible, Opponent(owner).Relics, owner.ProjectedHealthLost);
        var hit = defenses.Take(Opponent(owner).Side, kind, label, amount, source, boot: boot);
        owner.ProjectedHealthLost = defenses.HealthLost;
        owner.PlannedDamage += hit.Amount;
        // Fisticuffs counts damage absorbed by Block and overkill in the native card.
        owner.ProjectedDamageDealt += hit.Amount;
        owner.ProjectedHealth = defenses.Health;
        owner.ProjectedBlock = defenses.Block;
        owner.ProjectedShield = defenses.Shield;
        owner.ProjectedBuffer = defenses.Buffer;
        return hit;
    }

    private void Channel(Player owner, OrbKind kind, int count, List<CombatEvent> events)
    {
        // A character without orb slots gets one when it first channels.
        if (owner.OrbSlots == 0)
            owner.OrbSlots = 1;
        for (var index = 0; index < count; index++)
        {
            if (owner.Orbs.Count == owner.OrbSlots)
            {
                var oldest = owner.Orbs[0];
                owner.Orbs.RemoveAt(0);
                Evoke(owner, oldest, events);
            }
            owner.Orbs.Add(new Orb(kind));
            owner.Events.Add(new DuelEvent(DuelEventKind.OrbChanneled) { Name = kind.ToString() });
            events.Add(new CombatEvent(owner.Side, CombatEventKind.OrbChannel, kind.ToString(), 1));
        }
    }

    private void Evoke(Player owner, Orb orb, List<CombatEvent> events)
    {
        var label = $"{orb.Kind} evoke";
        events.Add(new CombatEvent(owner.Side, CombatEventKind.OrbEvoke, orb.Kind.ToString(), 1));
        owner.Events.Add(new DuelEvent(DuelEventKind.OrbEvoked) { Name = orb.Kind.ToString() });
        switch (orb.Kind)
        {
            case OrbKind.Lightning:
                events.Add(QueueDamage(owner, label, Math.Max(0, 8 + LightningBonus(owner) + owner.EffectiveFocus),
                    DamageSource.Lightning));
                break;
            case OrbKind.Glass:
                events.Add(QueueDamage(owner, label, 2 * Math.Max(0, orb.Charge + owner.EffectiveFocus), DamageSource.Glass));
                break;
            case OrbKind.Frost:
                GrantBlock(owner, label, Math.Max(0, 5 + owner.EffectiveFocus), events);
                break;
            case OrbKind.Dark:
                events.Add(QueueDamage(owner, label, orb.Charge, DamageSource.Dark));
                break;
            case OrbKind.Plasma:
                owner.Energy += 2;
                break;
        }
    }

    private static Incoming Forecast(IReadOnlyList<Offense> offenses, Player target,
        int weak, int strengthDown, bool colossus, bool attackerDebilitated, bool shrunk)
    {
        var vulnerable = target.PublicVulnerable;
        var debilitated = target.Debilitate;
        var hang = target.Hang;
        var hits = new List<int>();
        var sources = new List<DamageSource>();
        var forcedPoison = 0;
        var debuff = false;
        foreach (var offense in offenses)
        {
            switch (offense.Kind)
            {
                case OffensiveKind.Hit:
                    var damage = ScaleDamage(offense.Amount, offense.IsAttack, weak > 0,
                        strengthDown, vulnerable > 0, colossus, offense.VulnerableBonus, attackerDebilitated,
                        debilitated > 0, offense.Multiplier * (offense.HangHit && hang > 0 ? hang : 1), shrunk,
                        target.Has(DuelRelics.PaperKrane));
                    hits.Add(target.Intangible > 0 ? Math.Min(1, damage) : damage);
                    sources.Add(offense.Source);
                    break;
                case OffensiveKind.Vulnerable:
                    vulnerable += offense.Amount;
                    debuff = true;
                    break;
                case OffensiveKind.Debilitate:
                    debilitated += offense.Amount;
                    debuff = true;
                    break;
                case OffensiveKind.Hang:
                    hang = HangAfter(hang);
                    debuff = true;
                    break;
                case OffensiveKind.Poison:
                case OffensiveKind.Doom:
                case OffensiveKind.NativePower:
                case OffensiveKind.SicEm:
                    debuff = true;
                    break;
                case OffensiveKind.ForcedPoison:
                    forcedPoison += target.Intangible > 0 ? Math.Min(1, offense.Amount) : offense.Amount;
                    break;
            }
        }
        return new Incoming(hits.AsReadOnly(), sources.AsReadOnly(), forcedPoison, debuff);
    }

    // Debilitate doubles what Weak (attacker) and Vulnerable (target) change, as natively.
    private static int ScaleDamage(int amount, bool attack, bool weak, int strengthDown, bool vulnerable, bool colossus,
        int vulnerableBonus = 0, bool attackerDebilitated = false, bool targetDebilitated = false, decimal multiplier = 1m,
        bool shrunk = false, bool krane = false)
    {
        decimal value = attack ? Math.Max(0, amount - strengthDown) : amount;
        if (attack && weak)
        {
            var weakness = krane ? 0.6m : 0.75m;
            value *= attackerDebilitated ? 2 * weakness - 1 : weakness;
        }
        if (attack && shrunk)
            value *= 0.7m;
        if (attack && vulnerable)
        {
            var vulnerability = 1.5m + vulnerableBonus / 100m;
            value *= targetDebilitated ? 2 * vulnerability - 1 : vulnerability;
        }
        if (attack)
            value *= multiplier;
        if (colossus)
            value *= 0.5m;
        return (int)value;
    }
}
