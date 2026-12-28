using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using StsPvp.Combat;

namespace StsPvp;

internal static class NativePlanningSnapshot
{
    internal static NativePlayerSnapshot Read(Duel duel, PlayerSide side, DuelCombatRoom stage, CardLibrary library)
    {
        var player = stage.LocalPlayer;
        var actor = player.Creature;
        var piles = player.PlayerCombatState!;
        var instances = NativeDuelPiles.For(duel);
        var previous = duel.View(side);
        var orbs = piles.OrbQueue.Orbs.Reverse().Select(DuelOrbs.Read).ToArray();
        var blade = piles.AllPiles.SelectMany(pile => pile.Cards).OfType<SovereignBlade>().FirstOrDefault();
        var forge = blade is null ? previous.Forge :
            (int)(blade.DynamicVars.Damage.BaseValue - ModelDb.Card<SovereignBlade>().DynamicVars.Damage.BaseValue);
        // Melodies held: this turn's native plays on top of the duel's, unless a native play lost
        // them all (Steady Cadence); then only the plays finished after that loss.
        var thisTurn = CombatManager.Instance.History.Entries.Where(entry => entry.HappenedThisTurn(stage.State)).ToList();
        var lost = stage.MelodiesLost;
        stage.MelodiesLost = false;
        var since = lost ? thisTurn.FindLastIndex(entry => entry is MelodiesLostEntry && entry.Actor == actor) + 1 : 0;
        var melodies = thisTurn.Skip(since).OfType<CardPlayFinishedEntry>()
            .Where(entry => entry.Actor == actor)
            .SelectMany(entry => entry.CardPlay.Card.Tags)
            .Where(tag => tag is CardTag.Wah or CardTag.Cho or CardTag.Ki).Select(tag => tag.ToString());
        var state = previous with
        {
            Health = actor.CurrentHp, MaxHealth = actor.MaxHp, Block = actor.Block,
            Shield = piles.Pets.FirstOrDefault(pet => pet.Monster is Osty)?.CurrentHp ?? 0,
            Energy = piles.Energy, Stars = piles.Stars,
            Strength = actor.GetPowerAmount<StrengthPower>(), Dexterity = actor.GetPowerAmount<DexterityPower>(),
            Weak = actor.GetPowerAmount<WeakPower>(), Vulnerable = actor.GetPowerAmount<VulnerablePower>(),
            Poison = actor.GetPowerAmount<PoisonPower>(), Doom = actor.GetPowerAmount<DoomPower>(),
            Buffer = actor.GetPowerAmount<BufferPower>(), Intangible = actor.GetPowerAmount<IntangiblePower>(),
            Thorns = actor.GetPowerAmount<ThornsPower>(), Focus = actor.GetPowerAmount<FocusPower>(),
            Aim = actor.GetPowerAmount<AimPower>(), Arrows = piles.AvailableArrowCount,
            ImpaledHitsRemaining = stage.RivalPlayer.Creature.Powers.OfType<ImpaledPower>()
                .FirstOrDefault(power => power.Applier == actor)?.HitCounter ?? 0,
            Forge = forge, MasterPlanner = actor.GetPowerAmount<MasterPlannerPower>() > 0,
            Orbs = orbs.Select(orb => orb.Kind).ToArray(), OrbStates = orbs, OrbSlots = piles.OrbQueue.Capacity,
            Melodies = (lost ? melodies.Distinct() : previous.Melodies.Union(melodies)).ToArray(),
            UsedRelics = previous.UsedRelics.Union(player.Relics.Where(relic => relic is LizardTail { WasUsed: true } ||
                relic is RuinedHelmet helmet && HelmetUsed(helmet)).Select(relic => relic.Id.Entry)).ToArray(),
            // Beating Remnant hears every loss the duel or a native play causes this round.
            HealthLostThisRound = player.Relics.OfType<BeatingRemnant>().FirstOrDefault() is { } remnant
                ? decimal.ToInt32(RemnantLoss(remnant)) : previous.HealthLostThisRound,
            Potions = player.Potions.Select(potion => potion.Id.Entry).ToArray(),
            HostedPowers = actor.Powers.Where(power => !NativeCardAdmission.IsModeledPower(power))
                .Select(power => new DuelPowerView(power.Id.Entry, power.Amount)).ToArray(),
            Hand = instances.Export(piles.Hand, library, duel, side)
        };
        var hosted = NativePowerHost.Hosted(stage);
        return new NativePlayerSnapshot(state, instances.Export(piles.DrawPile, library, duel, side, reverse: true),
            instances.Export(piles.DiscardPile, library, duel, side), instances.Export(piles.ExhaustPile, library, duel, side))
        {
            // Each hosted power's own change to a base hand draw / max energy.
            HandDrawBonus = (int)hosted.Sum(power => power.ModifyHandDraw(player, BaseAmount) - BaseAmount),
            MaxEnergyBonus = (int)hosted.Sum(power => power.ModifyMaxEnergy(player, BaseAmount) - BaseAmount)
        };
    }

    private const decimal BaseAmount = 5m;

    private static readonly HarmonyLib.AccessTools.FieldRef<RuinedHelmet, bool> HelmetUsed =
        HarmonyLib.AccessTools.FieldRefAccess<RuinedHelmet, bool>("_usedThisCombat");
    private static readonly HarmonyLib.AccessTools.FieldRef<BeatingRemnant, decimal> RemnantLoss =
        HarmonyLib.AccessTools.FieldRefAccess<BeatingRemnant, decimal>("_damageReceivedThisTurn");

    /// <summary>
    /// One-time effects the duel used itself (a death prevented at the clash, the first Strength):
    /// their native copies must not act again, and a Fairy in a Bottle leaves the belt.
    /// </summary>
    internal static void SyncUsed(PlayerView view, DuelCombatRoom stage)
    {
        var player = stage.LocalPlayer;
        foreach (var relic in player.Relics.Where(relic => view.UsedRelics.Contains(relic.Id.Entry)))
        {
            if (relic is LizardTail { WasUsed: false } tail)
                tail.WasUsed = true;
            else if (relic is RuinedHelmet helmet)
                HelmetUsed(helmet) = true;
        }
        var fairies = player.Potions.Where(potion => potion.Id.Entry == DuelRelics.FairyInABottle).ToArray();
        foreach (var fairy in fairies.Skip(view.Potions.Count(id => id == DuelRelics.FairyInABottle)))
            player.RemoveUsedPotionInternal(fairy);
    }

    /// <summary>
    /// Before a native transaction: the native creature carries the duel's HP and max HP, which
    /// the transaction's snapshot copies back. Normally the room's display already matches (Render);
    /// this keeps a change made since (a clash reward, a test) from being overwritten.
    /// </summary>
    internal static void PrepareVitals(Duel duel, PlayerSide side, DuelCombatRoom stage)
    {
        var view = duel.View(side);
        var creature = stage.LocalPlayer.Creature;
        if (view.MaxHealth > 0 && creature.MaxHp != view.MaxHealth)
            creature.SetMaxHpInternal(view.MaxHealth);
        if (creature.CurrentHp != view.Health)
            creature.SetCurrentHpInternal(Math.Max(0, view.Health));
        SyncUsed(view, stage);
    }
}
