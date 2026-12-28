using System;
using System.Collections.Generic;
using System.Linq;

namespace StsPvp.Combat;

public sealed partial class Duel
{
    private (IReadOnlyList<CombatEvent> Events, ClashPlayback Playback) ResolveClash()
    {
        var events = new List<CombatEvent>();
        var retaliation = new List<PendingRetaliation>();
        foreach (var player in players)
        {
            var rival = Opponent(player);
            player.Weak += rival.WeakToApply;
            // StrengthDown is the net Strength the opponent has changed; it goes
            // negative when the opponent granted Strength. Either way it scales
            // this player's hits in this clash and every later one.
            player.StrengthDown += rival.StrengthDownToApply - rival.StrengthUpToApply;
            if (rival.WeakToApply > 0)
                events.Add(new CombatEvent(player.Side, CombatEventKind.Debuff, "Weak", rival.WeakToApply));
        }

        // Current defenses and lethal thresholds are fixed before either sequence resolves.
        var doomAtLock = new[] { players[0].Doom, players[1].Doom };
        var poisonAtLock = new[] { players[0].Poison, players[1].Poison };
        var colossusAtLock = new[]
        {
            players[0].Colossus && (players[0].PlannedVulnerable || players[1].Vulnerable > 0),
            players[1].Colossus && (players[1].PlannedVulnerable || players[0].Vulnerable > 0),
        };

        var prelude = events.ToArray();
        var one = AtLock(players[0]);
        var two = AtLock(players[1]);
        foreach (var player in players)
            player.SicEmMark = player.PendingSummon = 0;

        foreach (var attacker in players)
        {
            var target = Opponent(attacker);
            var colossus = colossusAtLock[(int)target.Side];
            var actions = ResolveActions(attacker, target, colossus, events, retaliation);
            if (attacker.Side == PlayerSide.One)
                one = one with { Actions = actions };
            else
                two = two with { Actions = actions };
        }
        // Allocate defenses in the rules' aftermath order. Attach the resulting
        // feedback to its triggering hit so the defender sees thorns strike back.
        foreach (var item in retaliation)
        {
            var backlash = ApplyDamage(item.Target, "Retaliation", item.Amount, CombatEventKind.Retaliation,
                DamageSource.Thorns);
            events.Add(backlash);
            var trigger = item.ActionEvents.FindIndex(e => ReferenceEquals(e, item.Hit));
            item.ActionEvents.Insert(trigger + 1, backlash);
        }
        var aftermathStart = events.Count;
        foreach (var player in players)
        {
            // The Gambit (hosted): unblocked attack damage at this clash kills its owner.
            if (player.Health > 0 && HostedAmount(player, GambitPowerId) > 0 && events.Any(item =>
                    item.Side == player.Side && item.Kind == CombatEventKind.Hit &&
                    item.Source == DamageSource.Physical && item.Amount > item.Blocked))
            {
                events.Add(new CombatEvent(player.Side, CombatEventKind.DoomExecution, "The Gambit", player.Health,
                    HealthLost: player.Health) { Source = DamageSource.Other });
                player.Health = 0;
            }
        }
        foreach (var player in players)
        {
            // Accelerant (the poisoner's, public at round start) ticks Poison again,
            // each time for the remaining amount, never more often than its stacks.
            var poison = poisonAtLock[(int)player.Side];
            var ticks = PoisonTicks(poison, Opponent(player).PublicAccelerant);
            for (var tick = 0; tick < ticks && player.Health > 0; tick++)
            {
                events.Add(ApplyDamage(player, "Poison", poison - tick, CombatEventKind.Poison, DamageSource.Poison));
                player.Poison = Math.Max(0, player.Poison - 1);
            }

            var doom = doomAtLock[(int)player.Side];
            if (doom > 0 && player.Health > 0 && player.Health <= doom)
            {
                events.Add(new CombatEvent(player.Side, CombatEventKind.DoomExecution, "Doom", doom,
                    HealthLost: player.Health) { Source = DamageSource.Doom });
                player.Health = 0;
            }
            TickStatuses(player);
            if (player.Health == 0)
                events.Add(new CombatEvent(player.Side, CombatEventKind.Defeat, "Defeated", 0));
            // Sic 'Em summons for the marked Osty hits, after the clash.
            if (player.PendingSummon > 0 && player.Health > 0)
            {
                player.Shield += player.PendingSummon;
                events.Add(new CombatEvent(player.Side, CombatEventKind.Shield, "Sic 'Em", player.PendingSummon));
            }
            player.SicEmMark = player.PendingSummon = 0;
        }

        Outcome = (players[0].Health == 0, players[1].Health == 0) switch
        {
            (true, true) => DuelOutcome.Draw,
            (true, false) => DuelOutcome.PlayerTwoWins,
            (false, true) => DuelOutcome.PlayerOneWins,
            _ => DuelOutcome.InProgress,
        };
        return (events.AsReadOnly(), new ClashPlayback(one, two, Array.AsReadOnly(prelude),
            events.GetRange(aftermathStart, events.Count - aftermathStart).AsReadOnly()));
    }

    private static ClashSidePlayback AtLock(Player player) =>
        new(player.Health, player.Block, player.Shield, Array.Empty<ClashAction>())
        {
            BufferAtLock = player.Buffer, IntangibleAtLock = player.Intangible
        };

    private sealed record PendingRetaliation(Player Target, int Amount, CombatEvent Hit, List<CombatEvent> ActionEvents);

    private static IReadOnlyList<ClashAction> ResolveActions(Player attacker, Player target, bool colossus,
        List<CombatEvent> events, List<PendingRetaliation> retaliation)
    {
        var announced = attacker.Announced;
        var actions = new List<ClashAction>();
        for (var index = 0; index < announced.Count;)
        {
            var first = announced[index];
            var actionEvents = new List<CombatEvent>();
            var isAttack = false;
            do
            {
                var offense = announced[index++];
                isAttack |= offense.IsAttack;
                ResolveOffensiveEffect(attacker, target, colossus, offense, actionEvents, retaliation);
            }
            while (first.CardPlayStart.HasValue && index < announced.Count &&
                   first.CardPlayStart == announced[index].CardPlayStart);

            events.AddRange(actionEvents);
            actions.Add(new ClashAction(first.Label, first.CardId, isAttack, actionEvents.AsReadOnly()));
        }
        return actions.AsReadOnly();
    }

    private static void ResolveOffensiveEffect(Player attacker, Player target, bool colossus, Offense offense,
        List<CombatEvent> events, List<PendingRetaliation> retaliation)
    {
        switch (offense.Kind)
        {
            case OffensiveKind.NativePower:
                events.Add(new CombatEvent(target.Side, CombatEventKind.Debuff, offense.Label, offense.Amount)
                    { PowerId = offense.PowerId, PayloadId = offense.PayloadId });
                break;
            case OffensiveKind.Hit:
                var amount = ScaleDamage(offense.Amount, offense.IsAttack, attacker.Weak > 0,
                    attacker.StrengthDown + target.TempStrengthDownToApply, target.Vulnerable > 0, colossus,
                    offense.VulnerableBonus, attacker.Debilitate > 0, target.Debilitate > 0,
                    offense.Multiplier * (offense.HangHit && target.Hang > 0 ? target.Hang : 1));
                var hit = ApplyDamage(target, offense.Label, amount, CombatEventKind.Hit, offense.Source)
                    with { Pet = offense.Pet };
                events.Add(hit);
                if (offense.Pet)
                    attacker.PendingSummon += attacker.SicEmMark;
                // A kill reward resolves only if this hit is the one that kills.
                if (offense.Reward is { } reward && hit.HealthLost > 0 && target.Health == 0)
                    GrantKillReward(attacker, reward, offense.RewardAmount, offense.Label, events);
                var returnedDamage = offense.Thorns + (offense.Reflect ? hit.Blocked : 0);
                if (returnedDamage > 0)
                    retaliation.Add(new PendingRetaliation(attacker, returnedDamage, hit, events));
                break;
            case OffensiveKind.Vulnerable:
                target.Vulnerable += offense.Amount;
                events.Add(new CombatEvent(target.Side, CombatEventKind.Debuff, "Vulnerable", offense.Amount));
                break;
            case OffensiveKind.Debilitate:
                target.Debilitate += offense.Amount;
                events.Add(new CombatEvent(target.Side, CombatEventKind.Debuff, "Debilitate", offense.Amount));
                break;
            case OffensiveKind.Hang:
                var hang = HangAfter(target.Hang) - target.Hang;
                target.Hang += hang;
                events.Add(new CombatEvent(target.Side, CombatEventKind.Debuff, "Hang", hang));
                break;
            case OffensiveKind.Poison:
                target.Poison += offense.Amount;
                events.Add(new CombatEvent(target.Side, CombatEventKind.Debuff, "Poison", offense.Amount));
                break;
            case OffensiveKind.Doom:
                target.Doom += offense.Amount;
                events.Add(new CombatEvent(target.Side, CombatEventKind.Debuff, "Doom", offense.Amount));
                break;
            case OffensiveKind.SicEm:
                attacker.SicEmMark += offense.Amount;
                events.Add(new CombatEvent(target.Side, CombatEventKind.Debuff, "Sic 'Em", offense.Amount));
                break;
            case OffensiveKind.ForcedPoison:
                target.Poison = Math.Max(0, target.Poison - 1);
                events.Add(ApplyDamage(target, offense.Label, offense.Amount, CombatEventKind.Poison, DamageSource.Poison));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(offense));
        }
    }

    private static CombatEvent ApplyDamage(Player target, string label, int amount, CombatEventKind kind,
        DamageSource source, bool useDefenses = true)
    {
        var defenses = new DamageDefenses(target);
        var hit = defenses.Take(target.Side, kind, label, amount, source, useDefenses);
        target.Health = defenses.Health;
        target.Block = defenses.Block;
        target.Shield = defenses.Shield;
        target.Buffer = defenses.Buffer;
        return hit;
    }

    private sealed class DamageDefenses(int hp, int block, int shield, int buffer, int intangible)
    {
        internal int Health { get; private set; } = hp;
        internal int Block { get; private set; } = block;
        internal int Shield { get; private set; } = shield;
        internal int Buffer { get; private set; } = buffer;
        internal DamageDefenses(Player player) : this(player.Health, player.Block, player.Shield,
            player.Buffer, player.Intangible) { }

        internal CombatEvent Take(PlayerSide side, CombatEventKind kind, string label, int damage,
            DamageSource source, bool useDefenses = true)
        {
            var amount = intangible > 0 ? Math.Min(1, damage) : damage;
            var blocked = useDefenses ? Math.Min(Block, amount) : 0;
            var shielded = useDefenses ? Math.Min(Shield, amount - blocked) : 0;
            var remaining = amount - blocked - shielded;
            var consumed = remaining > 0 && Buffer > 0;
            var lost = consumed ? 0 : Math.Min(Health, remaining);
            Block -= blocked;
            Shield -= shielded;
            if (consumed) Buffer--;
            Health -= lost;
            return new CombatEvent(side, kind, label, amount, blocked, shielded, lost)
                { Source = source, BufferConsumed = consumed, HealthAfter = Health, PetKilled = shielded > 0 && Shield == 0 };
        }
    }

    private static void GrantKillReward(Player attacker, KillReward reward, int amount, string label,
        List<CombatEvent> events)
    {
        switch (reward)
        {
            case KillReward.MaxHealth:
                attacker.MaxHealth += amount;
                if (attacker.Health > 0)
                    attacker.Health += amount;
                break;
            case KillReward.Gold:
                attacker.Gold += amount;
                break;
            case KillReward.Energy:
                attacker.Energy += amount;
                break;
            case KillReward.Stars:
                attacker.Stars += amount;
                break;
            case KillReward.CardReward:
                attacker.CardRewards += amount;
                break;
        }
        events.Add(new CombatEvent(attacker.Side, CombatEventKind.Resource, $"{label}: {reward}", amount));
    }

    // Poison triggers once, plus once per Accelerant, at most once per stack.
    private static int PoisonTicks(int poison, int accelerant) => Math.Min(poison, 1 + Math.Max(0, accelerant));

    // Total damage of the next Poison triggers on a player (Intangible caps each).
    private static int PoisonDamage(Player player, int accelerant)
    {
        var total = 0;
        for (var tick = 0; tick < PoisonTicks(player.Poison, accelerant); tick++)
            total += player.Intangible > 0 ? Math.Min(1, player.Poison - tick) : player.Poison - tick;
        return total;
    }

    private static void TickStatuses(Player player)
    {
        player.Vulnerable = Math.Max(0, player.Vulnerable - 1);
        player.Debilitate = Math.Max(0, player.Debilitate - 1);
        player.Weak = Math.Max(0, player.Weak - 1);
        player.Intangible = Math.Max(0, player.Intangible - 1);
        player.TempStrength = 0;
        player.TempDexterity = 0;
        player.TempFocus = 0;
        player.TempStrengthDownToApply = 0;
        player.WeakToApply = 0;
        player.StrengthDownToApply = 0;
        player.StrengthUpToApply = 0;
        player.PlannedVulnerable = false;
        player.Colossus = false;
        player.PlannedDamage = 0;
        player.ProjectedDamageDealt = 0;
    }
}
