using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>
/// Drives native powers that cards leave on their owner's native creature
/// ("hosted" powers: not mirrored from duel state). The duel has no native turn
/// loop, so their turn and card-play hooks fire here at the matching duel
/// moments, with only hosted powers listening. Their effects are captured by a
/// duel hook transaction exactly like a native card play: offense is queued,
/// own state returns through the planning snapshot.
/// </summary>
internal static class NativePowerHost
{
    // Power-level overrides each stage invokes (Hook dispatchers call these).
    internal static readonly string[] TurnStartHooks =
    [
        "BeforeSideTurnStart", "AfterBlockCleared", "AfterSideTurnStart", "AfterSideTurnStartLate", "AfterEnergyReset",
        "AfterEnergyResetLate", "BeforeHandDraw", "BeforeHandDrawLate", "AfterPlayerTurnStartEarly",
        "AfterPlayerTurnStart", "AfterPlayerTurnStartLate"
    ];
    internal static readonly string[] TurnEndHooks =
        ["BeforeSideTurnEndVeryEarly", "BeforeSideTurnEndEarly", "BeforeSideTurnEnd", "AfterSideTurnEnd", "AfterSideTurnEndLate"];
    internal static readonly string[] BeforePlayHooks = ["BeforeCardPlayed"];
    internal static readonly string[] AfterPlayHooks = ["AfterCardPlayed", "AfterCardPlayedLate"];
    // Modifiers native card plays consult (damage dealt, Block gained, cost,
    // play count, result pile, keywords). While a hosted power overrides one,
    // effect-path cards that can play natively do (DuelCombatInput.Commit).
    internal static readonly string[] PlayModifierHooks =
    [
        "ModifyDamageAdditive", "ModifyDamageMultiplicative", "ModifyBlockAdditive", "ModifyBlockMultiplicative",
        "AfterModifyingBlockAmount", "TryModifyEnergyCostInCombat", "TryModifyEnergyCostInCombatLate",
        "TryModifyStarCost", "ModifyCardPlayCount", "AfterModifyingCardPlayCount", "ModifyCardPlayResultLocation",
        "AfterModifyingCardPlayResultLocation", "TryModifyKeywordsInCombat"
    ];

    // Events the duel causes outside native plays (draws, shuffles, exhausts,
    // generated cards, Block, energy and stars, debuffs applied to the rival,
    // orb evokes, own HP loss), replayed from Duel.TakeEvents.
    internal static readonly string[] EventHooks =
    [
        "AfterCardDrawn", "AfterShuffle", "AfterCardExhausted", "AfterCardGeneratedForCombat", "AfterBlockGained",
        "AfterEnergySpent", "AfterStarsSpent", "AfterStarsGained", "AfterPowerAmountChanged", "AfterOrbEvoked",
        "AfterDamageReceived", "AfterCardDrawnEarly", "AfterArrowShot", "AfterAttack", "AfterDeath",
        "AfterArrowImpaled", "AfterArrowDislodged", "AfterCurrentHpChanged", "AfterCardDiscarded", "AfterOrbChanneled",
        "AfterCardEnteredCombat"
    ];
    // Damage resolved at the clash, heard right after it (AfterClash).
    internal static readonly string[] ClashHooks = ["AfterDamageGiven", "AfterDamageReceived"];
    // Read by the planning snapshot into the duel's round-start draw and energy.
    internal static readonly string[] RoundModifierHooks = ["ModifyHandDraw", "ModifyMaxEnergy"];

    // Hooks the owner's admitted cards hear while in a combat pile (Bolas
    // returning before the draw, Stomp's cost, Rocket Punch ...). Native plays
    // fire them natively; the stages here fire them for the duel's own moments.
    internal static readonly string[] CardHooks =
    [
        "BeforeHandDraw", "BeforeCardPlayed", "AfterCardPlayed", "AfterCardPlayedLate", "AfterCardDrawnEarly",
        "AfterCardDrawn", "AfterCardGeneratedForCombat", "AfterCardExhausted", "AfterCardEnteredCombat",
        "AfterArrowShot", "AfterAttack", "AfterDeath"
    ];

    internal static bool IsListeningCard(CardModel card, DuelCombatRoom room) =>
        card.Owner == room.LocalPlayer && card.Pile?.IsCombatPile == true &&
        Overrides(card.GetType(), CardHooks) && NativeCardAdmission.IsAdmitted(card);

    // Enchantment hooks the duel drives for the owner's pile cards: a draw (Slither rerolls the
    // cost) and the hand flush (Slumbering Essence). The rest of an enchantment runs in its
    // card's native play (the game's OnPlayWrapper), where every listener hears it natively.
    internal static readonly string[] EnchantmentHooks = ["AfterCardDrawnEarly", "AfterCardDrawn", "BeforeFlush", "BeforeFlushLate"];

    internal static bool IsListeningEnchantment(EnchantmentModel enchantment, DuelCombatRoom room) =>
        enchantment.HasCard && enchantment.Card.Owner == room.LocalPlayer && enchantment.Card.Pile?.IsCombatPile == true &&
        Overrides(enchantment.GetType(), EnchantmentHooks);

    // What a hosted stage fires: hosted powers, the player's admitted relics, listening cards and
    // enchantments.
    internal static IReadOnlyList<AbstractModel> Listeners(DuelCombatRoom room)
    {
        var cards = room.LocalPlayer.PlayerCombatState!.AllPiles.SelectMany(pile => pile.Cards).ToArray();
        return [.. Hosted(room), .. ListeningRelics(room), .. cards.Where(card => IsListeningCard(card, room)),
            .. cards.Select(card => card.Enchantment).OfType<EnchantmentModel>()
                .Where(enchantment => IsListeningEnchantment(enchantment, room))];
    }

    internal static IReadOnlyList<RelicModel> ListeningRelics(DuelCombatRoom room) =>
        room.LocalPlayer.Relics.Where(relic => !relic.IsMelted && NativeRelicAdmission.Listens(relic)).ToArray();

    /// <summary>A model a hosted stage reaches (NativeDuelExecution filters the rest out).</summary>
    internal static bool IsListener(AbstractModel model, DuelCombatRoom room) => model switch
    {
        PowerModel power => IsHosted(power, room),
        RelicModel relic => relic.Owner == room.LocalPlayer && NativeRelicAdmission.Listens(relic),
        CardModel card => IsListeningCard(card, room),
        EnchantmentModel enchantment => IsListeningEnchantment(enchantment, room),
        // A native death inside a hook transaction: the Fairy answers before Lizard Tail, as natively.
        MegaCrit.Sts2.Core.Models.Potions.FairyInABottle fairy => fairy.Owner == room.LocalPlayer,
        _ => false
    };

    internal static bool ObservesEvents(DuelCombatRoom room) =>
        Listeners(room).Any(model => Overrides(model.GetType(), EventHooks));

    internal static bool ModifiesPlays(DuelCombatRoom room) =>
        Hosted(room).Any(power => Overrides(power.GetType(), PlayModifierHooks)) ||
        ListeningRelics(room).Any(NativeRelicAdmission.ModifiesNativePlays);

    // Hook runs that threw since the last clear (the card sweep fails on any).
    internal static readonly List<string> Failures = [];

    internal static bool IsHosted(PowerModel power, DuelCombatRoom room) =>
        power.Owner == room.LocalPlayer.Creature && !NativeCardAdmission.IsModeledPower(power) &&
        !NativeCardAdmission.IsDuelResolved(power);

    internal static IReadOnlyList<PowerModel> Hosted(DuelCombatRoom room) =>
        room.LocalPlayer.Creature.Powers.Where(power => IsHosted(power, room)).ToArray();

    internal static bool ReactsToCardPlays(DuelCombatRoom room) =>
        Listeners(room).Any(model => Overrides(model.GetType(), BeforePlayHooks) || Overrides(model.GetType(), AfterPlayHooks));

    // True when the power or card type (or a base below PowerModel/CardModel) overrides one of the hooks.
    internal static bool Overrides(Type type, IReadOnlyCollection<string> hooks) =>
        type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Any(method => hooks.Contains(method.Name) && method.IsVirtual &&
                method.DeclaringType != typeof(PowerModel) && method.DeclaringType != typeof(CardModel) &&
                method.DeclaringType != method.GetBaseDefinition().DeclaringType);

    /// <summary>
    /// The duel's start for this side, before its first turn start, as a native combat starts:
    /// AfterRoomEntered (Vajra, Divine Right) then BeforeCombatStart (Anchor, Bound Phylactery).
    /// </summary>
    internal static Task<PlayResult?> CombatStart(Duel duel, PlayerSide side, DuelCombatRoom room, CardLibrary library) =>
        Fire(duel, side, room, library, NativeRelicAdmission.CombatStartHooks, async _ =>
        {
            await Hook.AfterRoomEntered(room.Run, room.Model);
            await Hook.BeforeCombatStart(room.Run, room.State);
        }, "combat start");

    internal static Task<PlayResult?> TurnStart(Duel duel, PlayerSide side, DuelCombatRoom room, CardLibrary library)
    {
        var state = room.State;
        var player = room.LocalPlayer;
        // The duel already reset energy and drew the hand at round start; its
        // draws (and anything since the last delivery) are heard after BeforeHandDraw.
        var events = Take(duel, side, room, library);
        return Settle(events, Fire(duel, side, room, library,
            events.Count > 0 ? [.. TurnStartHooks, .. EventHooks] : TurnStartHooks, async context =>
            {
                var creatures = state.GetCreaturesOnSide(CombatSide.Player);
                await Hook.BeforeSideTurnStart(state, CombatSide.Player, creatures);
                // Natively every turn start, whether or not Block was cleared (Toric Toughness).
                await Hook.AfterBlockCleared(state, player.Creature);
                await Hook.AfterSideTurnStart(state, CombatSide.Player, creatures);
                await Hook.AfterEnergyReset(state, player);
                await Hook.BeforeHandDraw(state, player, context);
                await Deliver(room, events, context);
                await Hook.AfterPlayerTurnStart(state, context, player);
            }));
    }

    // Before the duel flushes the hand (Duel.FlushTurn).
    internal static Task<PlayResult?> TurnEndBefore(Duel duel, PlayerSide side, DuelCombatRoom room, CardLibrary library)
    {
        var state = room.State;
        return Fire(duel, side, room, library, TurnEndHooks.Take(3).ToArray(), async _ =>
            await Hook.BeforeSideTurnEnd(state, CombatSide.Player, state.GetCreaturesOnSide(CombatSide.Player)));
    }

    // Right before the duel flushes the hand, after the turn-end-in-hand cards (as natively).
    internal static readonly string[] FlushHooks = ["BeforeFlush", "BeforeFlushLate"];
    internal static readonly string[] AfterFlushHooks = ["AfterFlush"];

    internal static Task<PlayResult?> BeforeFlush(Duel duel, PlayerSide side, DuelCombatRoom room, CardLibrary library) =>
        Fire(duel, side, room, library, FlushHooks, async _ =>
            await Hook.BeforeFlush(room.State, room.LocalPlayer));

    // After the flush (its ethereal exhausts are heard first), before the side locks.
    internal static Task<PlayResult?> TurnEndAfter(Duel duel, PlayerSide side, DuelCombatRoom room, CardLibrary library)
    {
        var state = room.State;
        var events = Take(duel, side, room, library);
        string[] stage = [.. AfterFlushHooks, .. TurnEndHooks.Skip(3), .. events.Count > 0 ? EventHooks : []];
        return Settle(events, Fire(duel, side, room, library, stage, async context =>
        {
            await Deliver(room, events, context);
            // What the duel left in the hand was retained (Bookmark). No listener reads the flushed cards.
            await Hook.AfterFlush(state, room.LocalPlayer, context, [], room.LocalPlayer.PlayerCombatState!.Hand.Cards.ToArray());
            await Hook.AfterSideTurnEnd(state, CombatSide.Player, state.GetCreaturesOnSide(CombatSide.Player));
        }));
    }

    /// <summary>
    /// Right after a clash, hosted powers hear the damage it resolved for this
    /// side: hits and Thorns it dealt (AfterDamageGiven) and hits, Thorns and
    /// Poison it took (AfterDamageReceived). What they cause is announced for
    /// the next clash (a post-clash hook transaction).
    /// </summary>
    internal static Task<PlayResult?> AfterClash(Duel duel, PlayerSide side, DuelCombatRoom room, CardLibrary library,
        IReadOnlyList<CombatEvent> clash)
    {
        var state = room.State;
        var own = room.LocalPlayer;
        var rival = room.RivalPlayer;
        var damage = clash.Where(item => item.Amount > 0 && item.Kind is CombatEventKind.Hit or CombatEventKind.Retaliation
            or CombatEventKind.Poison && (item.Side == side || item.Kind != CombatEventKind.Poison)).ToArray();
        if (damage.Length == 0)
            return Task.FromResult<PlayResult?>(null);
        return Fire(duel, side, room, library, [.. ClashHooks, "AfterDeath", "AfterCurrentHpChanged"], async context =>
        {
            foreach (var item in damage)
            {
                // A death prevented right after the hit (Fairy, Lizard Tail) was no kill.
                var killed = item.HealthAfter == 0 && !clash.SkipWhile(other => !ReferenceEquals(other, item)).Skip(1)
                    .TakeWhile(other => other.Side != item.Side || other.Kind == CombatEventKind.Revive)
                    .Any(other => other.Side == item.Side);
                var attack = item.Kind == CombatEventKind.Hit && item.Source == DamageSource.Physical;
                var props = attack ? ValueProp.Move : item.Kind == CombatEventKind.Poison
                    ? ValueProp.Unblockable | ValueProp.Unpowered : ValueProp.Unpowered;
                var received = item.Side == side;
                var target = received ? own.Creature : rival.Creature;
                // Osty deals its owner's tagged hits; Poison has no dealer.
                var dealerPlayer = received ? rival : own;
                var dealer = item.Kind == CombatEventKind.Poison ? null :
                    item.Pet ? dealerPlayer.Osty ?? dealerPlayer.Creature : dealerPlayer.Creature;
                var result = new DamageResult(target, props)
                {
                    BlockedDamage = item.Blocked, // Buffer absorbs what Osty left (its hits' amounts still name the full damage).
                    UnblockedDamage = item.BufferConsumed ? item.Shielded : item.Amount - item.Blocked,
                    WasFullyBlocked = item.Blocked > 0 && item.Blocked == item.Amount,
                    WasTargetKilled = killed
                };
                NativeDuelExecution.DeliveringDamage = true;
                Task heard;
                try
                {
                    heard = received
                        ? Hook.AfterDamageReceived(context, room.Run, state, target, result, props, dealer, null)
                        : Hook.AfterDamageGiven(context, state, dealer, result, props, target, null);
                }
                finally { NativeDuelExecution.DeliveringDamage = false; }
                await heard;
                // Hits its own Osty absorbed are its HP loss (Necro Mastery).
                if (received && item.Shielded > 0 && own.Osty is { } shielding)
                    await Hook.AfterCurrentHpChanged(room.Run, state, shielding, -item.Shielded);
                // An Osty used up at the clash died (Melancholy hears deaths).
                if (item.PetKilled && (received ? own : rival).Osty is { } pet)
                {
                    // The room keeps both Ostys on the player's side (no extra target): the rival's
                    // dies as an enemy (Gremlin Horn).
                    var kept = pet.Side;
                    SideField(pet) = target.Side;
                    try
                    {
                        await Hook.AfterDeath(room.Run, state, pet, null, false, 0f);
                    }
                    finally { SideField(pet) = kept; }
                }
            }
        }, "after the clash", postClash: true);
    }

    /// <summary>
    /// Cards with a turn-end-in-hand effect (Beckon, Toxic), after the
    /// BeforeSideTurnEnd hooks and before the duel flushes the hand: each goes
    /// to the play pile, resolves, then to the discard pile (exhaust if
    /// ethereal), as natively.
    /// </summary>
    internal static Task<PlayResult?> TurnEndInHand(Duel duel, PlayerSide side, DuelCombatRoom room, CardLibrary library)
    {
        var cards = room.LocalPlayer.PlayerCombatState!.Hand.Cards
            .Where(card => card.HasTurnEndInHandEffect && NativeCardAdmission.IsAdmitted(card)).ToArray();
        if (cards.Length == 0)
            return Task.FromResult<PlayResult?>(null);
        return Transact(duel, side, room, library, string.Join(", ", cards.Select(Title).Distinct()), async context =>
        {
            foreach (var card in cards)
            {
                await CardPileCmd.Add(card, PileType.Play);
                await card.OnTurnEndInHandWrapper(context);
                if (card.Keywords.Contains(CardKeyword.Ethereal))
                    await CardCmd.Exhaust(context, card, causedByEthereal: true, skipVisuals: true);
                else
                    await CardPileCmd.Add(card, PileType.Discard.GetPile(card.Owner), CardPilePosition.Bottom, null,
                        skipVisuals: true);
            }
        }, "turn end in hand");
    }

    // Duel events since the last delivery (an effect-path card's draws, Block, ...).
    internal static Task<PlayResult?> Events(Duel duel, PlayerSide side, DuelCombatRoom room, CardLibrary library)
    {
        var events = Take(duel, side, room, library);
        return events.Count == 0 ? Task.FromResult<PlayResult?>(null)
            : Settle(events, Fire(duel, side, room, library, EventHooks, context => Deliver(room, events, context), "duel events"));
    }

    private static readonly PropertyInfo AttackerProperty =
        HarmonyLib.AccessTools.Property(typeof(AttackCommand), nameof(AttackCommand.Attacker));

    private static readonly HarmonyLib.AccessTools.FieldRef<Creature, CombatSide> SideField =
        HarmonyLib.AccessTools.FieldRefAccess<Creature, CombatSide>("<Side>k__BackingField");

    private sealed record NativeEvent(DuelEventKind Kind, CardModel? Card, int Amount, string? Name);

    // A side's taken duel events. Each enters native combat history (which
    // native cards and powers count: "cards drawn this turn") just before its
    // hook, as natively; Settle enters any no hook was delivered for.
    private sealed class EventBatch(DuelCombatRoom room, IReadOnlyList<NativeEvent> events)
    {
        public readonly DuelCombatRoom Room = room;
        public readonly IReadOnlyList<NativeEvent> Events = events;
        public int Recorded;
        public int Count => Events.Count;
    }

    private static EventBatch Take(Duel duel, PlayerSide side, DuelCombatRoom room, CardLibrary library)
    {
        var instances = NativeDuelPiles.For(duel);
        return new EventBatch(room, duel.TakeEvents(side).Select(entry => new NativeEvent(entry.Kind,
            entry.Card is null ? null : instances.Model(entry.Card, library, room.State, room.LocalPlayer),
            entry.Amount, entry.Name)).ToArray());
    }

    private static async Task<PlayResult?> Settle(EventBatch batch, Task<PlayResult?> fired)
    {
        try
        {
            return await fired;
        }
        finally
        {
            while (batch.Recorded < batch.Count)
                Record(batch.Room, batch.Events[batch.Recorded++]);
        }
    }

    private static void Record(DuelCombatRoom room, NativeEvent entry)
    {
        var state = room.State;
        var player = room.LocalPlayer;
        var history = CombatManager.Instance.History;
        {
            switch (entry.Kind)
            {
                case DuelEventKind.Drawn or DuelEventKind.HandDrawn:
                    history.CardDrawn(state, entry.Card!, entry.Kind == DuelEventKind.HandDrawn);
                    break;
                case DuelEventKind.Exhausted or DuelEventKind.EtherealExhausted:
                    history.CardExhausted(state, entry.Card!);
                    break;
                case DuelEventKind.Discarded:
                    history.CardDiscarded(state, entry.Card!);
                    break;
                case DuelEventKind.OrbChanneled when Orb(entry, player) is { } channeled:
                    history.OrbChanneled(state, channeled);
                    break;
                case DuelEventKind.Generated:
                    history.CardGenerated(state, entry.Card!, player);
                    break;
                case DuelEventKind.BlockGained:
                    history.BlockGained(state, player.Creature, entry.Amount, ValueProp.Move, null!);
                    break;
                case DuelEventKind.EnergySpent:
                    history.EnergySpent(state, entry.Amount, player);
                    break;
                case DuelEventKind.StarsSpent:
                    history.StarsModified(state, -entry.Amount, player);
                    break;
                case DuelEventKind.StarsGained:
                    history.StarsModified(state, entry.Amount, player);
                    break;
            }
        }
    }

    // A stand-in for an orb the duel channeled or evoked.
    private static OrbModel? Orb(NativeEvent entry, MegaCrit.Sts2.Core.Entities.Players.Player owner)
    {
        if (ModelDb.Orbs.FirstOrDefault(orb => orb.GetType().Name == entry.Name + "Orb") is not { } template)
            return null;
        var orb = (OrbModel)template.MutableClone();
        orb.Owner = owner;
        return orb;
    }

    private static async Task Deliver(DuelCombatRoom room, EventBatch batch, PlayerChoiceContext context)
    {
        var state = room.State;
        var player = room.LocalPlayer;
        while (batch.Recorded < batch.Count)
        {
            var entry = batch.Events[batch.Recorded++];
            Record(room, entry);
            switch (entry.Kind)
            {
                case DuelEventKind.Drawn or DuelEventKind.HandDrawn:
                    await Hook.AfterCardDrawn(state, context, entry.Card!, entry.Kind == DuelEventKind.HandDrawn);
                    break;
                case DuelEventKind.Shuffled:
                    await Hook.AfterShuffle(state, context, player);
                    break;
                case DuelEventKind.Exhausted or DuelEventKind.EtherealExhausted:
                    await Hook.AfterCardExhausted(state, context, entry.Card!, entry.Kind == DuelEventKind.EtherealExhausted);
                    break;
                case DuelEventKind.Generated:
                    await Hook.AfterCardEnteredCombat(state, entry.Card!);
                    await Hook.AfterCardGeneratedForCombat(state, entry.Card!, player);
                    break;
                case DuelEventKind.BlockGained:
                    await Hook.AfterBlockGained(state, player.Creature, entry.Amount, ValueProp.Move, null!);
                    break;
                case DuelEventKind.EnergySpent:
                    await Hook.AfterEnergySpent(state, entry.Card!, entry.Amount);
                    break;
                case DuelEventKind.StarsSpent:
                    await Hook.AfterStarsSpent(state, entry.Amount, player);
                    break;
                case DuelEventKind.StarsGained:
                    await Hook.AfterStarsGained(state, entry.Amount, player);
                    break;
                case DuelEventKind.DebuffApplied when entry.Name is { } name &&
                    ModelDb.AllPowers.FirstOrDefault(power => power.GetType().Name == name) is { } canonical:
                    // A stand-in instance on the rival, as natively right after the debuff landed.
                    var debuff = (PowerModel)canonical.MutableClone();
                    NativeDuelExecution.SetPowerOwner(debuff, room.RivalPlayer.Creature);
                    await Hook.AfterPowerAmountChanged(state, context, debuff, entry.Amount, player.Creature, null);
                    break;
                case DuelEventKind.Discarded:
                    await Hook.AfterCardDiscarded(state, context, entry.Card!);
                    break;
                case DuelEventKind.OrbChanneled when Orb(entry, player) is { } channeled:
                    await Hook.AfterOrbChanneled(state, context, player, channeled);
                    break;
                case DuelEventKind.OrbEvoked when Orb(entry, player) is { } evoked:
                    await Hook.AfterOrbEvoked(context, state, evoked, [room.RivalPlayer.Creature]);
                    break;
                case DuelEventKind.ArrowShot:
                    await Hook.AfterArrowShot(state, player, player.PlayerCombatState!.Arrows.FirstOrDefault(), context,
                        entry.Card);
                    break;
                case DuelEventKind.PetAttacked when player.Osty is { } attacker:
                    // A stand-in command: Flatten only asks who attacked.
                    var command = new AttackCommand(0m);
                    AttackerProperty.SetValue(command, attacker);
                    await Hook.AfterAttack(state, context, command);
                    break;
                case DuelEventKind.PetDied when player.Osty is { } dead:
                    if (entry.Amount > 0)
                        await Hook.AfterCurrentHpChanged(room.Run, state, dead, -entry.Amount);
                    await Hook.AfterDeath(room.Run, state, dead, entry.Card, false, 0f);
                    break;
                case DuelEventKind.ArrowImpaled or DuelEventKind.ArrowDislodged
                    when player.PlayerCombatState!.Arrows.FirstOrDefault() is { } slot:
                    // A stand-in lodged arrow in the rival, as natively when it impales or comes back.
                    var impaled = (ImpaledPower)ModelDb.Power<ImpaledPower>().ToMutable();
                    NativeDuelExecution.SetPowerOwner(impaled, room.RivalPlayer.Creature);
                    impaled.Applier = player.Creature;
                    impaled.AddArrow(slot);
                    if (entry.Kind == DuelEventKind.ArrowImpaled)
                        await Hook.AfterArrowImpaled(state, impaled, slot, context, entry.Card);
                    else
                        await Hook.AfterArrowDislodged(state, impaled, slot, context, entry.Card);
                    break;
                case DuelEventKind.HealthLost:
                    var props = ValueProp.Unblockable | ValueProp.Unpowered;
                    var loss = new DamageResult(player.Creature, props) { UnblockedDamage = entry.Amount };
                    NativeDuelExecution.DeliveringDamage = true;
                    Task heard;
                    try
                    {
                        heard = Hook.AfterDamageReceived(context, room.Run, state, player.Creature, loss, props,
                            player.Creature, entry.Card);
                    }
                    finally { NativeDuelExecution.DeliveringDamage = false; }
                    await heard;
                    break;
            }
        }
    }

    // Effect-path plays resolve in the duel; their native card-play hooks fire here.
    internal static Task<PlayResult?> CardPlayed(Duel duel, PlayerSide side, DuelCombatRoom room, CardLibrary library,
        CardPlay play, bool before) =>
        Fire(duel, side, room, library, before ? BeforePlayHooks : AfterPlayHooks, async context =>
        {
            if (before)
                await Hook.BeforeCardPlayed(room.State, play);
            else
                await Hook.AfterCardPlayed(room.State, context, play);
        });

    private static async Task<PlayResult?> Fire(Duel duel, PlayerSide side, DuelCombatRoom room, CardLibrary library,
        IReadOnlyCollection<string> stage, Func<PlayerChoiceContext, Task> hooks, string? moment = null, bool postClash = false)
    {
        moment ??= stage.First();
        var powers = Listeners(room).Where(model => Overrides(model.GetType(), stage)).ToArray();
        if (powers.Length == 0)
            return null;
        return await Transact(duel, side, room, library, string.Join(", ", powers.Select(Title).Distinct()), hooks,
            moment, postClash);
    }

    // One hook transaction with only hosted listeners; offense queued, own state
    // committed through the planning snapshot.
    private static async Task<PlayResult?> Transact(Duel duel, PlayerSide side, DuelCombatRoom room, CardLibrary library,
        string label, Func<PlayerChoiceContext, Task> hooks, string moment, bool postClash = false)
    {
        try
        {
            var before = duel.View(side);
            NativePlanningSnapshot.PrepareVitals(duel, side, room);
            using var transaction = duel.BeginNativeHook(side, label, postClash);
            await NativeDuelExecution.Run(duel, room, transaction.Queue, transaction.ApplyOwn,
                () => hooks(new BlockingPlayerChoiceContext()), hostedOnly: true);
            var result = transaction.Commit(NativePlanningSnapshot.Read(duel, side, room, library));
            var after = duel.View(side);
            GD.Print($"[PvP Test] Hosted powers ({label}) {moment}: {result.Events.Count} events; " +
                $"block {before.Block}->{after.Block}, energy {before.Energy}->{after.Energy}, " +
                $"hand {before.Hand.Count}->{after.Hand.Count}, planned {before.PlannedDamage}->{after.PlannedDamage}, " +
                $"strength {before.Strength}->{after.Strength}, vigor {before.Vigor}->{after.Vigor}, orbs {before.Orbs.Count}->{after.Orbs.Count}");
            return result;
        }
        catch (Exception error)
        {
            GD.PushError($"[PvP Test] Hosted powers ({label}) failed at {moment}: {error}");
            Failures.Add($"{label} at {moment}: {error.GetBaseException().Message}");
            return new PlayResult(false, $"{label}: {error.GetBaseException().Message}", []);
        }
    }

    private static string Title(AbstractModel model)
    {
        try { return model is PowerModel power ? power.Title.GetFormattedText() : model.Id.Entry; }
        catch (Exception) { return model.Id.Entry; }
    }
}
