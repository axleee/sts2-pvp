using System;
using System.Collections.Generic;
using System.Linq;
using StsPvp.Combat;

const PlayerSide One = PlayerSide.One;
const PlayerSide Two = PlayerSide.Two;

var tests = new (string Name, Action Test)[]
{
    ("Native play commits once and canceled planning leaves no offense", NativeTransactions),
    ("Native card identity survives pile movement and modifier snapshots", NativeInstances),
    ("Native own powers become temporary stats and next-turn resources", NativeOwnPowers),
    ("Opponent Strength lands at the clash and native attacks count StrengthDown once", OpponentStrength),
    ("Native Vigor becomes duel Vigor (first native hit consumes it); hosted Parry adds Blade Block", NativeVigor),
    ("Native power hooks commit like plays; NoDraw, NoBlock and RetainHand last their turns", HooksAndTurnFlags),
    ("Duel events feed native hooks; a flushed turn takes hooks, not plays; hosted round bonuses", DuelEvents),
    ("Effect-path debuffs, evokes and own HP loss are duel events; native plays log none", ReactionEvents),
    ("Post-clash hooks join the announced sequence and land at the next clash", PostClashHooks),
    ("Cruelty is fixed per hit at plan time; public Accelerant ticks Poison again", CrueltyAndAccelerant),
    ("The Gambit kills on unblocked attack damage; Sic 'Em summons for later Osty hits", GambitAndSicEm),
    ("Auto-play takes the top card and plays free; unplayable cards are discarded unplayed", AutoPlay),
    ("Kill rewards resolve at the clash, only for the hit that kills", KillRewards),
    ("Osty attacks, Osty deaths and arrow shots are duel events; a used-up Osty is marked at the clash", PetAndArrowEvents),
    ("Debilitate doubles Vulnerable and Weak; Hang scales Hang hits and doubles as each lands", RivalDebuffs),
    ("Turn marks: Dislike You arrows, Conqueror Blades, Oblivion and Strangle per later card; Sword Sage replays", TurnMarks),
    ("Well-Laid Plans keeps the hand; arrows lodge and dislodge as events; The Hunt keeps a card reward", RetainArrowsAndHunt),
    ("Both planning locks, privacy, and next-round damage", LockAndDefend),
    ("Clash playback groups committed card actions and preserves event order", ClashPlaybackOrder),
    ("Bash sequence and immediate Colossus", BashAndColossus),
    ("Immediate Weak and opening status ticks", WeakAndOpeningTick),
    ("Conditional Weak uses only announced attacks", ConditionalWeak),
    ("Projected Fisticuffs Block", Fisticuffs),
    ("Body Slam snapshots Block at play and projections stay private", BlockSnapshotAndForecast),
    ("A dealer sees queued Vulnerable across hands and publicly committed hits keep their original value", QueuedVulnerable),
    ("Intangible caps each incoming source and Buffer is consumed only on a qualifying hit", PerHitDefenses),
    ("Thorns previews each eligible hit and replays next to its trigger", RetaliationFeedback),
    ("Dark and Glass counters, Focus, decay, evoke and source survive handoffs", OrbCounters),
    ("Sly plays a discarded power free once and normal cleanup does not autoplay", SlyAndPowers),
    ("Hand Trick and Master Planner grant Sly only to the chosen card instance", GrantedSly),
    ("Fool melodies follow successful plays and expire on handoff into a new round", MelodyState),
    ("Osty shield and committed Osty hit", Osty),
    ("Doom uses the lock-time threshold", Doom),
    ("Ordinary and forced Poison are blockable", Poison),
    ("Thorns is announced before eligible attacks", Thorns),
    ("Reflect follows an attack chosen with notice", Reflect),
    ("Simultaneous lethal and lock-order independence", DoubleKnockout),
    ("Six default starters and deterministic deck shuffle", Starters),
    ("Survivor discard and validation", Survivor),
    ("Private pile inspection preserves draw order and identifies exhausted cards", InspectPiles),
    ("Dev inserts and Forge respect the native hand limit", FullHand),
    ("Charge transforms chosen draw-pile instances for one player", TransformDrawPile),
    ("Forge creates a retained Blade and only its play queues damage", ForgeBlade),
    ("Unsupported dev card can be inspected but not played", UnsupportedDevCard),
    ("Lockstep: per-side instance ids and a state checksum independent of side order", LockstepOrder),
    ("Online ready: undo before the other side, host-decided commit, no play after a committed ready", ReadyProtocol),
    ("Draft: 4 common, 2 uncommon, 1 rare offers of 3 from the seed; picks validated into deck cards", DraftOffers),
    ("Blitz: a setup's starting health (half after a run death) is kept within 1..MaxHealth", StartingHealth),
    ("Round bonus: extra draw and energy asked per side as each round begins", RoundBonuses),
    ("Relics: energy, hand and Block kept between rounds (Ice Cream, Runic Pyramid, Sturdy Clamp, Diamond Diadem)", RetentionRelics),
    ("Relics: HP loss (Tungsten Rod, Beating Remnant, The Boot) at the clash and in the plan", HealthLossRelics),
    ("Relics: Fairy in a Bottle, then Lizard Tail, prevent a death once each; no kill reward from it", DeathPrevention),
    ("Relics: Paper Phrog, Paper Krane, Hand Drill; Shrink takes 30% off attacks from this clash on", AttackRelics),
    ("Relics: Red Skull follows half HP; Ruined Helmet doubles the first Strength gain", StrengthRelics),
    ("Relics: Unceasing Top, Fiddle, Gold-Plated Cables, Infused Core; discards and channels are events", CardAndOrbRelics),
    ("History Course: last round's last Attack is remembered and its dupe joins no pile", LastRoundAttack),
    ("Blitz: duel health is what the act left, x1, x2, x3 by act; 1 HP after a run death", BlitzHealth),
    ("Enchanted deck order: Imbued starts at the bottom, Perfect Fit tops every reshuffle", EnchantedDeckOrder),
};
foreach (var (name, test) in tests)
{
    test();
    Console.WriteLine($"PASS {name}");
}
Console.WriteLine($"{tests.Length}/{tests.Length} combat checks passed.");

void NativeTransactions()
{
    var duel = Empty();
    var card = Attack(6);
    duel.AddToHand(One, card);
    var instance = duel.View(One).Hand.Single();
    using (var canceled = duel.BeginNativePlay(One, instance))
    {
        Equal(74, canceled.Queue(new NativeOffense(EffectKind.Attack, 6)).HealthAfter!.Value);
        Equal(80, duel.View(One).ProjectedOpponentHealth);
        Equal(false, duel.EndTurn(One).Success);
        Equal(false, duel.AddToHand(Two, card));
    }
    Equal(0, duel.View(One).PlannedDamage);
    using (var plan = duel.BeginNativePlay(One, instance))
    {
        plan.Queue(new NativeOffense(EffectKind.Vulnerable, 2));
        Equal(71, plan.Queue(new NativeOffense(EffectKind.Attack, 6)).HealthAfter!.Value);
        plan.Queue(new NativeOffense(EffectKind.NativePower, 3, PowerId: "TEST_POWER", PayloadId: 41));
        var state = duel.View(One) with { Hand = Array.Empty<DuelCard>(), Energy = 2, Block = 7 };
        var result = plan.Commit(new NativePlayerSnapshot(state, [], [instance], []));
        Equal(true, result.Success);
        Equal(2, duel.View(One).Energy);
        Equal(7, duel.View(One).Block);
        Equal(9, duel.View(One).PlannedDamage);
        Equal(instance.InstanceId, duel.InspectDiscardPile(One).Single().InstanceId);
    }
    Close(duel);
    Equal(9, duel.View(Two).IncomingDamage);
    var clash = Close(duel);
    Equal(71, duel.View(Two).Health);
    Equal(41, clash.Events.Single(e => e.PowerId == "TEST_POWER").PayloadId);
}

void NativeInstances()
{
    var duel = Empty();
    var card = new DuelCard("COPY", "Copy", 1) { IsSkill = true };
    duel.AddToHand(One, card);
    duel.AddToHand(One, card);
    var copies = duel.View(One).Hand;
    Equal(true, copies[0].InstanceId > 0 && copies[0].InstanceId != copies[1].InstanceId);
    Equal(0L, card.InstanceId);
    var upgraded = copies[1].WithNativeTraits(0, 0, false, true, false, true, false, true);
    Equal(copies[1].InstanceId, upgraded.InstanceId);
    Equal(false, copies[0].Sly);
    duel.ReplaceNativePiles(One, [copies[0]], [], [upgraded], []);
    Equal(true, duel.InspectDiscardPile(One).Single().Sly);
    var rejected = false;
    try { duel.ReplaceNativePiles(One, [copies[0]], [copies[0]], [], []); }
    catch (ArgumentException) { rejected = true; }
    Equal(true, rejected);
    Equal(upgraded.InstanceId, duel.InspectDiscardPile(One).Single().InstanceId);
}

void NativeOwnPowers()
{
    var duel = Empty();
    duel.AddToHand(One, Card());
    duel.AddToHand(One, Card());
    var first = duel.View(One).Hand[0];
    var second = duel.View(One).Hand[1];
    // The native powers are skipped, so the snapshot still shows the starting totals.
    using (var plan = duel.BeginNativePlay(One, first))
    {
        var state = duel.View(One) with { Hand = [second] };
        plan.ApplyOwn(EffectKind.TemporaryStrength, 2);
        plan.ApplyOwn(EffectKind.TemporaryDexterity, 3);
        plan.ApplyOwn(EffectKind.TemporaryFocus, 1);
        plan.ApplyOwn(EffectKind.NextTurnStars, 2);
        plan.ApplyOwn(EffectKind.NextTurnBlock, 4);
        plan.ApplyOwn(EffectKind.NextTurnSummon, 5);
        Equal(true, plan.Commit(new NativePlayerSnapshot(state, [], [first], [])).Success);
    }
    Equal(2, duel.View(One).Strength);
    Equal(3, duel.View(One).Dexterity);
    Equal(1, duel.View(One).Focus);
    // A later play that gains 1 permanent Strength keeps the temporary 2.
    using (var plan = duel.BeginNativePlay(One, second))
    {
        var state = duel.View(One) with { Hand = [], Strength = duel.View(One).Strength + 1 };
        Equal(true, plan.Commit(new NativePlayerSnapshot(state, [], [first, second], [])).Success);
    }
    Equal(3, duel.View(One).Strength);
    var rejected = false;
    duel.AddToHand(One, Card());
    using (var plan = duel.BeginNativePlay(One, duel.View(One).Hand.Single()))
    {
        try { plan.ApplyOwn(EffectKind.Attack, 5); }
        catch (ArgumentException) { rejected = true; }
    }
    Equal(true, rejected);
    Play(duel, One, Card(new CardEffect(EffectKind.Block, 5)));
    Equal(8, duel.View(One).Block);
    Close(duel);
    Equal(1, duel.View(One).Strength);
    Equal(0, duel.View(One).Dexterity);
    Equal(0, duel.View(One).Focus);
    Equal(4, duel.View(One).Block);
    Equal(duel.View(Two).Stars + 2, duel.View(One).Stars);
    Equal(duel.View(Two).Shield + 5, duel.View(One).Shield);
    Close(duel);
    Equal(0, duel.View(One).Block);
    Equal(duel.View(Two).Stars + 2, duel.View(One).Stars);
}

void OpponentStrength()
{
    var duel = Empty();
    Play(duel, Two, Attack(6));
    Close(duel);
    // Round 2: Two's 6 is announced. Granting Two 2 Strength scales it at this clash.
    Play(duel, One, Card(new CardEffect(EffectKind.OpponentStrength, 2)));
    Equal(8, duel.View(One).IncomingDamage);
    Equal(0, duel.View(Two).Strength);
    Close(duel);
    Equal(72, duel.View(One).Health);
    Equal(2, duel.View(Two).Strength);
    // The gain is permanent and applies once to a later plain attack.
    Play(duel, Two, Attack(6));
    Close(duel);
    Equal(8, duel.View(One).IncomingDamage);
    Close(duel);
    Equal(64, duel.View(One).Health);

    // A native attack's amount already includes the displayed net Strength.
    var native = Empty();
    Play(native, Two, Card(new CardEffect(EffectKind.StrengthDown, 2)));
    Close(native);
    Equal(-2, native.View(One).Strength);
    native.AddToHand(One, Card());
    var instance = native.View(One).Hand.Single();
    using (var plan = native.BeginNativePlay(One, instance))
    {
        // Base 6 with -2 net Strength, as the native card computes it.
        Equal(76, plan.Queue(new NativeOffense(EffectKind.Attack, 4)).HealthAfter!.Value);
        var state = native.View(One) with { Hand = [] };
        Equal(true, plan.Commit(new NativePlayerSnapshot(state, [], [instance], [])).Success);
    }
    Equal(4, native.View(One).PlannedDamage);
    Close(native);
    Equal(4, native.View(Two).IncomingDamage);
    Close(native);
    Equal(76, native.View(Two).Health);
}

void NativeVigor()
{
    var duel = Empty();
    // A hook (Prep Time) grants Vigor; hook attacks never consume it.
    using (var hook = duel.BeginNativeHook(One, "Prep Time"))
    {
        hook.ApplyOwn(EffectKind.Vigor, 3);
        Equal(75, hook.Queue(new NativeOffense(EffectKind.Attack, 5)).HealthAfter!.Value);
        Equal(true, hook.Commit(new NativePlayerSnapshot(duel.View(One), [], [], [])).Success);
    }
    Equal(3, duel.View(One).Vigor);
    duel.AddToHand(One, Card());
    var card = duel.View(One).Hand.Single();
    using (var plan = duel.BeginNativePlay(One, card))
    {
        Equal(66, plan.Queue(new NativeOffense(EffectKind.Attack, 6)).HealthAfter!.Value);
        Equal(60, plan.Queue(new NativeOffense(EffectKind.Attack, 6)).HealthAfter!.Value);
        Equal(true, plan.Commit(new NativePlayerSnapshot(duel.View(One) with { Hand = [] }, [], [card], [])).Success);
    }
    Equal(0, duel.View(One).Vigor);
    Equal(20, duel.View(One).PlannedDamage);

    // Parry (hosted, hookless): the duel's Sovereign Blade attack also gains Block.
    var blade = Empty();
    using (var hook = blade.BeginNativeHook(One, "Parry"))
    {
        var state = blade.View(One) with { HostedPowers = [new DuelPowerView(Duel.ParryPowerId, 6)] };
        Equal(true, hook.Commit(new NativePlayerSnapshot(state, [], [], [])).Success);
    }
    Play(blade, One, Card(new CardEffect(EffectKind.BladeAttack, 10)));
    Equal(6, blade.View(One).Block);
    Equal(10, blade.View(One).PlannedDamage);
}

void HooksAndTurnFlags()
{
    var duel = Empty();
    // A power hook: native Strength +2 on the owner and a 5-damage hit on the rival.
    using (var hook = duel.BeginNativeHook(One, "Demon Form"))
    {
        hook.Queue(new NativeOffense(EffectKind.Attack, 5));
        var state = duel.View(One) with { Strength = 2, HostedPowers = [new DuelPowerView("DEMON_FORM_POWER", 3)] };
        Equal("Demon Form triggered.", hook.Commit(new NativePlayerSnapshot(state, [], [], [])).Message);
    }
    Equal(2, duel.View(One).Strength);
    // The opponent sees hosted powers from the next round's opening view.
    Equal(1, duel.View(One).HostedPowers.Count);
    Equal(0, duel.PublicView(One).HostedPowers.Count);
    Equal(5, duel.View(One).PlannedDamage);
    Close(duel);
    Equal("DEMON_FORM_POWER", duel.PublicView(One).HostedPowers.Single().Id);
    var clash = Close(duel);
    Equal(75, duel.View(Two).Health);
    var action = clash.Playback!.One.Actions.Single();
    Equal("Demon Form", action.Name);
    Equal<string?>(null, action.CardId);

    DuelCard[] Deck() => Enumerable.Range(0, 10).Select(index => new DuelCard($"C{index}", "Filler", 9)).ToArray();
    var draws = new Duel(new DuelSetup("One", 80, Deck()), Setup("Two", 80));
    Play(draws, One, Card(new CardEffect(EffectKind.NoDraw, 1)));
    Play(draws, One, Card(new CardEffect(EffectKind.Draw, 2)));
    Equal(5, draws.View(One).Hand.Count);
    Close(draws);
    Play(draws, One, Card(new CardEffect(EffectKind.Draw, 2)));
    Equal(7, draws.View(One).Hand.Count);

    var blocks = Empty();
    Play(blocks, One, Card(new CardEffect(EffectKind.NoBlock, 2)));
    Play(blocks, One, Card(new CardEffect(EffectKind.Block, 5)));
    Equal(0, blocks.View(One).Block);
    Close(blocks);
    Play(blocks, One, Card(new CardEffect(EffectKind.Block, 5)));
    Equal(0, blocks.View(One).Block);
    Close(blocks);
    Play(blocks, One, Card(new CardEffect(EffectKind.Block, 5)));
    Equal(5, blocks.View(One).Block);

    var hands = new Duel(new DuelSetup("One", 80, Deck()), Setup("Two", 80));
    Play(hands, One, Card(new CardEffect(EffectKind.RetainHand, 1)));
    Close(hands);
    Equal(10, hands.View(One).Hand.Count);
    Close(hands);
    Equal(5, hands.View(One).Hand.Count);
}

void DuelEvents()
{
    DuelCard[] Deck() => Enumerable.Range(0, 10).Select(index => new DuelCard($"C{index}", "Filler", 9)).ToArray();
    var duel = new Duel(new DuelSetup("One", 80, Deck()), Setup("Two", 80));
    var opening = duel.TakeEvents(One);
    Equal(5, opening.Count(e => e.Kind == DuelEventKind.HandDrawn));
    Equal(0, duel.TakeEvents(One).Count);
    var card = new DuelCard("CYCLE", "Cycle", 1, [new CardEffect(EffectKind.Draw, 1), new CardEffect(EffectKind.Block, 4)])
        { Exhaust = true };
    Play(duel, One, card);
    var kinds = duel.TakeEvents(One).Select(e => e.Kind).ToArray();
    Equal("EnergySpent Drawn BlockGained Exhausted", string.Join(" ", kinds));
    // A native play's own events already fired natively and are not logged.
    duel.AddToHand(One, Card(new CardEffect(EffectKind.Block, 3)));
    var native = duel.View(One).Hand[^1];
    using (var plan = duel.BeginNativePlay(One, native))
    {
        plan.ApplyOwn(EffectKind.NextTurnBlock, 2);
        var state = duel.View(One) with { Hand = duel.View(One).Hand.Take(duel.View(One).Hand.Count - 1).ToArray() };
        Equal(true, plan.Commit(new NativePlayerSnapshot(state, duel.DrawOrder(One).ToArray(),
            duel.InspectDiscardPile(One).Append(native).ToArray(), duel.InspectExhaustPile(One))).Success);
    }
    Equal(0, duel.TakeEvents(One).Count);

    // Flushed: the ethereal card is exhausted, plays are refused, hooks still commit.
    duel.AddToHand(One, new DuelCard("FADE", "Fade", 0) { Ethereal = true });
    Equal<string?>(null, duel.FlushTurn(One));
    Equal(true, duel.TakeEvents(One).Any(e => e.Kind == DuelEventKind.EtherealExhausted));
    Equal(0, duel.View(One).Hand.Count);
    Equal(false, duel.AddToHand(One, Card()));
    using (var hook = duel.BeginNativeHook(One, "Machine Learning"))
    {
        var state = duel.View(One);
        Equal(true, hook.Commit(new NativePlayerSnapshot(state, duel.DrawOrder(One).ToArray(),
            duel.InspectDiscardPile(One), duel.InspectExhaustPile(One)) { HandDrawBonus = 1, MaxEnergyBonus = 1 }).Success);
    }
    Close(duel);
    Equal(6, duel.View(One).Hand.Count);
    Equal(4, duel.View(One).Energy);
    Equal(2, duel.View(One).Block);
    var next = duel.TakeEvents(One);
    Equal(6, next.Count(e => e.Kind == DuelEventKind.HandDrawn));
    Equal(true, next.Any(e => e.Kind == DuelEventKind.Shuffled));
    Equal(2, next.Single(e => e.Kind == DuelEventKind.BlockGained).Amount);
}

void ReactionEvents()
{
    var duel = Empty();
    duel.TakeEvents(One);
    Play(duel, One, Card(new CardEffect(EffectKind.Vulnerable, 1), new CardEffect(EffectKind.Doom, 2),
        new CardEffect(EffectKind.StrengthDown, 1), new CardEffect(EffectKind.LoseHealth, 3),
        new CardEffect(EffectKind.ChannelLightning, 2)));
    var events = duel.TakeEvents(One);
    Equal("VulnerablePower 1, DoomPower 2, StrengthPower -1", string.Join(", ", events
        .Where(e => e.Kind == DuelEventKind.DebuffApplied).Select(e => $"{e.Name} {e.Amount}")));
    Equal(3, events.Single(e => e.Kind == DuelEventKind.HealthLost).Amount);
    Equal("TEST", events.Single(e => e.Kind == DuelEventKind.HealthLost).Card!.Id);
    // Two Lightning channels into one slot: the first is evoked.
    Equal("Lightning", events.Single(e => e.Kind == DuelEventKind.OrbEvoked).Name);
    duel.AddToHand(One, Card());
    var native = duel.View(One).Hand[^1];
    using (var plan = duel.BeginNativePlay(One, native))
    {
        plan.Queue(new NativeOffense(EffectKind.Vulnerable, 2));
        var state = duel.View(One) with { Hand = duel.View(One).Hand.Take(duel.View(One).Hand.Count - 1).ToArray() };
        Equal(true, plan.Commit(new NativePlayerSnapshot(state, duel.DrawOrder(One).ToArray(),
            duel.InspectDiscardPile(One).Append(native).ToArray(), duel.InspectExhaustPile(One))).Success);
    }
    Equal(0, duel.TakeEvents(One).Count);
}

void PostClashHooks()
{
    var duel = Empty();
    Play(duel, One, Attack(5));
    Play(duel, Two, Attack(4));
    Close(duel);
    Equal(5, duel.View(Two).IncomingDamage);
    using (var hook = duel.BeginNativeHook(One, "Inferno", postClash: true))
    {
        hook.Queue(new NativeOffense(EffectKind.NonAttackDamage, 6, DamageSource.Other));
        hook.Queue(new NativeOffense(EffectKind.Poison, 2));
        hook.Queue(new NativeOffense(EffectKind.TemporaryStrengthDown, 1));
        Equal(true, hook.Commit(new NativePlayerSnapshot(duel.View(One), duel.DrawOrder(One).ToArray(),
            duel.InspectDiscardPile(One), duel.InspectExhaustPile(One))).Success);
    }
    // Visible to the defender this round; this round's own plan is untouched.
    Equal("5,6", string.Join(",", duel.View(Two).IncomingHits));
    Equal(true, duel.View(Two).IncomingDebuff);
    Equal(3, duel.View(One).IncomingDamage);
    Equal(0, duel.View(One).PlannedDamage);
    Equal(80, duel.View(One).ProjectedOpponentHealth);
    Equal(2, duel.View(One).ProjectedOpponentPoison);
    var clash = Close(duel);
    Equal(69, duel.View(Two).Health);
    Equal(2, duel.View(Two).Poison);
    Equal(77, duel.View(One).Health);
    // The attack and the hook resolve as separate actions.
    Equal(2, clash.Playback!.One.Actions.Count);

    // Each PC runs its own side's hooks first: what a player shows must not depend on it.
    string Shown(params PlayerSide[] order)
    {
        var match = Empty();
        Close(match);
        foreach (var side in order)
            using (var hook = match.BeginNativeHook(side, "Reaper Form", postClash: true))
            {
                hook.Queue(new NativeOffense(EffectKind.NonAttackDamage, 4, DamageSource.Other));
                hook.Queue(new NativeOffense(EffectKind.Doom, 2));
                Equal(true, hook.Commit(new NativePlayerSnapshot(match.View(side), match.DrawOrder(side).ToArray(),
                    match.InspectDiscardPile(side), match.InspectExhaustPile(side))).Success);
            }
        return string.Join("|", new[] { One, Two }.Select(side => System.Text.Json.JsonSerializer.Serialize(match.PublicView(side))));
    }
    Equal(Shown(One, Two), Shown(Two, One));
}

void CrueltyAndAccelerant()
{
    int Clash(int cruelty)
    {
        var duel = Empty();
        Hosted(duel, One, Duel.CrueltyPowerId, cruelty);
        Play(duel, One, Card(new CardEffect(EffectKind.Vulnerable, 2), new CardEffect(EffectKind.Attack, 10)));
        // Played after Cruelty is gone: the hit keeps the plan-time bonus.
        Hosted(duel, One, Duel.CrueltyPowerId, 0);
        Close(duel);
        var incoming = duel.View(Two).IncomingDamage;
        Close(duel);
        Equal(80 - incoming, duel.View(Two).Health);
        return incoming;
    }
    Equal(15, Clash(0));
    Equal(20, Clash(50));

    var poisoned = Empty();
    Hosted(poisoned, One, Duel.AccelerantPowerId, 2);
    Play(poisoned, One, Card(new CardEffect(EffectKind.Poison, 5)));
    Close(poisoned);
    Close(poisoned);
    Equal(5, poisoned.View(Two).Poison);
    Equal(12, poisoned.View(Two).IncomingPoison);
    Equal(2, poisoned.View(One).ProjectedOpponentPoison);
    Close(poisoned);
    Equal(68, poisoned.View(Two).Health);
    Equal(2, poisoned.View(Two).Poison);
    Equal(3, poisoned.View(Two).IncomingPoison);
}

void GambitAndSicEm()
{
    foreach (var block in new[] { 0, 10 })
    {
        var duel = Empty();
        Play(duel, One, Attack(10));
        Hosted(duel, Two, Duel.GambitPowerId, 1);
        Close(duel);
        if (block > 0)
            Play(duel, Two, Card(new CardEffect(EffectKind.Block, block)));
        var clash = Close(duel);
        Equal(block > 0 ? DuelOutcome.InProgress : DuelOutcome.PlayerOneWins, duel.Outcome);
        Equal(block > 0, clash.Events.All(e => e.Label != "The Gambit"));
    }

    var osty = new Duel(Setup("One", 80) with { StartingShield = 5 }, Setup("Two", 80));
    Play(osty, One, Card(new CardEffect(EffectKind.OstyAttack, 1), new CardEffect(EffectKind.SicEm, 3),
        new CardEffect(EffectKind.OstyAttack, 1), new CardEffect(EffectKind.OstyAttack, 1)));
    Equal(true, osty.View(Two).Hand.Count == 0 && osty.View(One).PlannedDamage == 18);
    Close(osty);
    Equal(true, osty.View(Two).IncomingDebuff);
    var result = Close(osty);
    Equal(true, result.Events.Count(e => e.Pet) == 3);
    Equal(11, osty.View(One).Shield);
    Equal(6, result.Events.Single(e => e.Kind == CombatEventKind.Shield && e.Label == "Sic 'Em").Amount);
}

void AutoPlay()
{
    var strike = Attack(6);
    var curse = new DuelCard("CURSE", "Curse", 0) { Unplayable = true };
    var heavy = new DuelCard("HEAVY", "Heavy", 2, new CardEffect(EffectKind.Attack, 14));
    var duel = new Duel(new DuelSetup("One", 80, [curse, heavy, strike, strike, strike, strike, strike],
        CardsPerTurn: 5), Setup("Two", 80), 3);
    var top = duel.DrawOrder(One)[^1];
    var index = duel.TakeForAutoPlay(One);
    Equal(6, duel.View(One).Hand.Count);
    Equal(top.InstanceId, duel.View(One).Hand[index].InstanceId);
    var card = duel.View(One).Hand[index];
    if (card.Unplayable)
    {
        Equal(true, duel.MoveUnplayed(One, index));
        Equal(card.InstanceId, duel.InspectDiscardPile(One).Single().InstanceId);
    }
    else
    {
        Equal(true, duel.Play(One, index, free: true).Success);
        Equal(3, duel.View(One).Energy);
    }
    Equal(5, duel.View(One).Hand.Count);
    // A free play needs no energy.
    var costly = Empty();
    costly.AddToHand(One, heavy);
    costly.AddToHand(One, heavy);
    Equal(true, costly.Play(One, 0).Success);
    Equal(1, costly.View(One).Energy);
    Equal(false, costly.Play(One, 0).Success);
    Equal(true, costly.Play(One, 0, free: true).Success);
    Equal(1, costly.View(One).Energy);
    Equal(28, costly.View(One).PlannedDamage);
}

void KillRewards()
{
    void NativeHit(Duel duel, int damage, KillReward reward, int amount)
    {
        duel.AddToHand(One, Card());
        var card = duel.View(One).Hand[^1];
        using var plan = duel.BeginNativePlay(One, card);
        plan.Queue(new NativeOffense(EffectKind.Attack, damage));
        plan.AddKillReward(reward, amount);
        var state = duel.View(One) with { Hand = duel.View(One).Hand.Take(duel.View(One).Hand.Count - 1).ToArray() };
        Equal(true, plan.Commit(new NativePlayerSnapshot(state, duel.DrawOrder(One).ToArray(),
            duel.InspectDiscardPile(One).Append(card).ToArray(), duel.InspectExhaustPile(One))).Success);
    }
    foreach (var block in new[] { 0, 30 })
    {
        var duel = new Duel(Setup("One", 80), Setup("Two", 20));
        NativeHit(duel, 8, KillReward.Gold, 15);
        NativeHit(duel, 30, KillReward.MaxHealth, 3);
        // Planning never grants the reward.
        Equal(80, duel.View(One).MaxHealth);
        Close(duel);
        if (block > 0)
            Play(duel, Two, Card(new CardEffect(EffectKind.Block, block)));
        var clash = Close(duel);
        var killed = block == 0;
        Equal(killed ? DuelOutcome.PlayerOneWins : DuelOutcome.InProgress, duel.Outcome);
        Equal(killed ? 83 : 80, duel.View(One).MaxHealth);
        Equal(killed ? 83 : 80, duel.View(One).Health);
        Equal(0, duel.View(One).Gold);
        Equal(killed ? 1 : 0, clash.Events.Count(e => e.Kind == CombatEventKind.Resource && e.Label.EndsWith("MaxHealth")));
    }
}

void PetAndArrowEvents()
{
    var duel = new Duel(Setup("One", 80) with { StartingShield = 4, StartingArrows = 1 }, Setup("Two", 80));
    duel.TakeEvents(One);
    Play(duel, One, Card(new CardEffect(EffectKind.OstyAttack, 2), new CardEffect(EffectKind.Shoot, 3),
        new CardEffect(EffectKind.SacrificeOsty, 1)));
    Equal("PetAttacked ArrowShot PetDied", string.Join(" ", duel.TakeEvents(One)
        .Where(e => e.Kind is DuelEventKind.PetAttacked or DuelEventKind.ArrowShot or DuelEventKind.PetDied)
        .Select(e => e.Kind)));
    // No Osty left: nothing to sacrifice, no event.
    Play(duel, One, Card(new CardEffect(EffectKind.SacrificeOsty, 1)));
    Equal(false, duel.TakeEvents(One).Any(e => e.Kind == DuelEventKind.PetDied));

    var clash = new Duel(Setup("One", 80) with { StartingShield = 5 }, Setup("Two", 80));
    Play(clash, Two, Attack(3));
    Play(clash, Two, Attack(4));
    Close(clash);
    var hits = Close(clash).Events.Where(e => e.Side == One && e.Kind == CombatEventKind.Hit).ToArray();
    Equal("False True", string.Join(" ", hits.Select(e => e.PetKilled)));
}

// A native card play: the plan runs, then commits the hand minus the card.
void Native(Duel duel, PlayerSide side, DuelCard spec, Action<Duel.NativePlay> plan)
{
    duel.AddToHand(side, spec);
    var card = duel.View(side).Hand[^1];
    using var play = duel.BeginNativePlay(side, card);
    plan(play);
    var view = duel.View(side);
    var state = view with { Hand = view.Hand.Take(view.Hand.Count - 1).ToArray() };
    Equal(true, play.Commit(new NativePlayerSnapshot(state, duel.DrawOrder(side).ToArray(),
        duel.InspectDiscardPile(side).Append(card).ToArray(), duel.InspectExhaustPile(side))).Success);
}

void RivalDebuffs()
{
    // Vulnerable 2 and Debilitate land before the hit: 10 x (2 x 1.5 - 1) = 20.
    var duel = Empty();
    Play(duel, One, Card(new CardEffect(EffectKind.Vulnerable, 2), new CardEffect(EffectKind.Debilitate, 2),
        new CardEffect(EffectKind.Attack, 10)));
    Equal(60, duel.View(One).ProjectedOpponentHealth);
    Close(duel);
    Close(duel);
    Equal(60, duel.View(Two).Health);
    Equal(1, duel.View(Two).Debilitate);

    // A Debilitated attacker's Weak halves its attack: 8 x 0.5 = 4.
    var weak = Empty();
    Play(weak, One, Card(new CardEffect(EffectKind.Debilitate, 3)));
    Close(weak);
    Play(weak, Two, Attack(8));
    Close(weak);
    Equal(2, weak.View(Two).Debilitate);
    Play(weak, One, Card(new CardEffect(EffectKind.Weak, 1)));
    Close(weak);
    Equal(76, weak.View(One).Health);

    // Two Hangs in one turn: the first hits x1, Hang becomes 2, the second hits x2, Hang becomes 4.
    var hang = Empty();
    var spec = new DuelCard("HANG", "Hang", 1);
    for (var count = 0; count < 2; count++)
        Native(hang, One, spec, play =>
        {
            play.Queue(new NativeOffense(EffectKind.Attack, 10));
            play.Queue(new NativeOffense(EffectKind.Hang, 2));
        });
    Equal(50, hang.View(One).ProjectedOpponentHealth);
    Close(hang);
    Close(hang);
    Equal(50, hang.View(Two).Health);
    Equal(4, hang.View(Two).Hang);
    // Only Hang's hits scale.
    Play(hang, One, Attack(10));
    Native(hang, One, spec, play => play.Queue(new NativeOffense(EffectKind.Attack, 10)));
    // 50 - 10 - 10 x 4.
    Equal(0, hang.View(One).ProjectedOpponentHealth);
    Close(hang);
    Close(hang);
    Equal(0, hang.View(Two).Health);
}

void TurnMarks()
{
    // Dislike You: the next arrow attack deals 50% more; other attacks do not, nor use it up.
    var arrows = new Duel(Setup("One", 80) with { StartingArrows = 1 }, Setup("Two", 80));
    Play(arrows, One, Card(new CardEffect(EffectKind.DislikeYou, 50), new CardEffect(EffectKind.Attack, 10),
        new CardEffect(EffectKind.Shoot, 10)));
    Equal(55, arrows.View(One).ProjectedOpponentHealth);
    var waiting = new Duel(Setup("One", 80) with { StartingArrows = 2 }, Setup("Two", 80));
    Play(waiting, One, Card(new CardEffect(EffectKind.DislikeYou, 50)));
    Close(waiting);
    Play(waiting, One, Card(new CardEffect(EffectKind.Shoot, 10)));
    Equal(65, waiting.View(One).ProjectedOpponentHealth);
    Play(waiting, One, Card(new CardEffect(EffectKind.Shoot, 10)));
    Equal(55, waiting.View(One).ProjectedOpponentHealth);

    // Conqueror doubles this turn's Sovereign Blade; Sword Sage replays it.
    var blade = Empty();
    Hosted(blade, One, Duel.SwordSagePowerId, 1);
    Play(blade, One, Card(new CardEffect(EffectKind.Conqueror, 1), new CardEffect(EffectKind.BladeAttack, 10)));
    Equal(40, blade.View(One).ProjectedOpponentHealth);
    Close(blade);
    // Conqueror has worn off: two plays of 10.
    Play(blade, One, Card(new CardEffect(EffectKind.BladeAttack, 10)));
    Equal(60, blade.View(One).ProjectedOpponentHealth);
    Close(blade);
    Equal(40, blade.View(Two).Health);

    // Oblivion and Strangle trigger on each later card this turn (effect path and native), not their own.
    var marks = Empty();
    Play(marks, One, Card(new CardEffect(EffectKind.Oblivion, 3), new CardEffect(EffectKind.Strangle, 2)));
    Equal(80, marks.View(One).ProjectedOpponentHealth);
    Equal(0, marks.View(One).ProjectedOpponentDoom);
    Play(marks, One, Attack(5));
    Native(marks, One, new DuelCard("NATIVE", "Native", 0), play => play.Queue(new NativeOffense(EffectKind.Attack, 5)));
    Equal(66, marks.View(One).ProjectedOpponentHealth);
    Equal(6, marks.View(One).ProjectedOpponentDoom);
    Close(marks);
    // The marks ended with the turn.
    Play(marks, One, Attack(5));
    Equal(75, marks.View(One).ProjectedOpponentHealth);
    Equal(6, marks.View(One).ProjectedOpponentDoom);
    Close(marks);
    Equal(66, marks.View(Two).Health);
    Equal(6, marks.View(Two).Doom);
}

void RetainArrowsAndHunt()
{
    var filler = Enumerable.Range(0, 30).Select(_ => Attack(1)).ToArray();
    var retain = new Duel(new DuelSetup("One", 80, filler), Setup("Two", 80));
    Play(retain, One, Card(new CardEffect(EffectKind.RetainHandAlways, 1)));
    retain.AddToHand(One, new DuelCard("KEEP", "Keep", 0, [new CardEffect(EffectKind.Attack, 1)]));
    Close(retain);
    Close(retain);
    Equal(1, retain.View(One).Hand.Count(card => card.Id == "KEEP"));
    Equal(0, retain.InspectDiscardPile(One).Count(card => card.Id != "TEST"));

    var duel = new Duel(Setup("One", 80) with { StartingArrows = 1, StartingShield = 4 }, Setup("Two", 80));
    duel.TakeEvents(One);
    Play(duel, One, Card(new CardEffect(EffectKind.Shoot, 3)));
    Play(duel, One, Attack(1));
    Play(duel, One, Attack(1));
    Play(duel, One, Attack(1));
    Play(duel, One, Card(new CardEffect(EffectKind.SacrificeOsty, 1)));
    var events = duel.TakeEvents(One).Where(e => e.Kind is DuelEventKind.ArrowShot or DuelEventKind.ArrowImpaled or
        DuelEventKind.ArrowDislodged or DuelEventKind.PetDied).ToArray();
    Equal("ArrowShot ArrowImpaled ArrowDislodged PetDied", string.Join(" ", events.Select(e => e.Kind)));
    Equal(4, events[^1].Amount);
    Equal(1, duel.View(One).Arrows);

    var hunt = new Duel(Setup("One", 80), Setup("Two", 10));
    Native(hunt, One, new DuelCard("THE_HUNT", "The Hunt", 1), play =>
    {
        play.Queue(new NativeOffense(EffectKind.Attack, 15));
        play.AddKillReward(KillReward.CardReward, 1);
    });
    Equal(0, hunt.View(One).CardRewards);
    Close(hunt);
    Close(hunt);
    Equal(1, hunt.View(One).CardRewards);
}

void Hosted(Duel duel, PlayerSide side, string id, int amount)
{
    using var hook = duel.BeginNativeHook(side, id);
    var state = duel.View(side) with { HostedPowers = amount > 0 ? [new DuelPowerView(id, amount)] : [] };
    Equal(true, hook.Commit(new NativePlayerSnapshot(state, duel.DrawOrder(side).ToArray(),
        duel.InspectDiscardPile(side), duel.InspectExhaustPile(side))).Success);
}

void LockAndDefend()
{
    var duel = Empty();
    Play(duel, One, Card(new CardEffect(EffectKind.Attack, 6, 3)));
    Equal(80, duel.View(Two).Health);
    Equal(0, duel.View(Two).IncomingDamage);
    Equal(62, duel.View(One).ProjectedOpponentHealth);
    Equal(false, duel.EndTurn(One).Progressed);
    Equal(true, duel.View(One).Locked);
    Equal(false, duel.AddToHand(One, Attack(20)));
    Equal(false, duel.EndTurn(One).Success);
    Equal(true, duel.EndTurn(Two).Progressed);
    Equal(2, duel.Round);
    Equal(18, duel.View(Two).IncomingDamage);
    Equal("6,6,6", string.Join(",", duel.View(Two).IncomingHits));
    Play(duel, Two, Card(new CardEffect(EffectKind.Block, 5, 2), new CardEffect(EffectKind.Attack, 6)));
    Equal(10, duel.View(Two).Block);
    Equal(0, duel.PublicView(Two).Block);
    Equal(0, duel.PublicView(Two).Hand.Count);
    Equal(0, duel.PublicView(Two).PlannedDamage);
    Close(duel);
    Equal(72, duel.View(Two).Health);
    Equal(6, duel.View(One).IncomingDamage);
}

void BlockSnapshotAndForecast()
{
    var duel = Empty();
    Play(duel, One, Card(new CardEffect(EffectKind.Block, 7), new CardEffect(EffectKind.AttackFromBlock, 1),
        new CardEffect(EffectKind.Poison, 3), new CardEffect(EffectKind.Doom, 5)));
    Play(duel, One, Card(new CardEffect(EffectKind.Block, 4)));
    Equal(73, duel.View(One).ProjectedOpponentHealth);
    Equal(3, duel.View(One).ProjectedOpponentPoison);
    Equal(5, duel.View(One).ProjectedOpponentDoom);
    Equal(0, duel.PublicView(One).ProjectedOpponentDoom);
    Equal(0, duel.PublicView(Two).Poison);
    Close(duel);
    Equal(7, duel.View(Two).IncomingDamage);
    Equal(0, duel.View(Two).Doom);
    Close(duel);
    Equal(73, duel.View(Two).Health);
    Equal(5, duel.View(Two).Doom);
    Equal(3, duel.View(Two).Poison);
}

void QueuedVulnerable()
{
    var duel = Empty();
    Play(duel, One, StarterCards.Get("ironclad").Deck.Single(card => card.Id == "BASH"));
    Close(duel);
    Equal(0, duel.PublicView(Two).Vulnerable);
    Equal(1, duel.View(One).ProjectedOpponentVulnerable);
    Equal(8, duel.View(Two).IncomingDamage);
    Play(duel, One, Attack(6));
    Equal(9, duel.View(One).PlannedDamage);
    Equal(8, duel.View(Two).IncomingDamage);
    Close(duel);
    Equal(9, duel.View(Two).IncomingDamage);
    Equal(0, duel.View(One).ProjectedOpponentVulnerable);
    Play(duel, One, Attack(6));
    Equal(6, duel.View(One).PlannedDamage);
    Close(duel);
    Equal(6, duel.View(Two).IncomingDamage);
}

void PerHitDefenses()
{
    var duel = Empty();
    Play(duel, One, Card(new CardEffect(EffectKind.Attack, 8, 2), new CardEffect(EffectKind.ChannelLightning, 1)));
    Play(duel, Two, Card(new CardEffect(EffectKind.Buffer, 1)));
    Close(duel);
    Equal(1, duel.View(One).ProjectedOpponentBuffer);
    Play(duel, One, Attack(6));
    Equal(0, duel.View(One).ProjectedOpponentBuffer);
    Equal(1, duel.PublicView(Two).Buffer);
    Play(duel, Two, Card(new CardEffect(EffectKind.Intangible, 1), new CardEffect(EffectKind.Block, 1)));
    Equal("1,1,1", string.Join(",", duel.View(Two).IncomingHits));
    Equal("Physical,Physical,Lightning", string.Join(",", duel.View(Two).IncomingHitSources));
    var result = Close(duel);
    var hits = result.Events.Where(e => e.Kind == CombatEventKind.Hit).ToArray();
    Equal(true, hits.All(e => e.Amount == 1));
    Equal(false, hits[0].BufferConsumed);
    Equal(true, hits[1].BufferConsumed);
    Equal(1, hits[2].HealthLost);
    Equal(1, result.Playback!.Two.BufferAtLock);
}

void RetaliationFeedback()
{
    var duel = Empty();
    Play(duel, Two, Card(new CardEffect(EffectKind.Thorns, 3)));
    Play(duel, One, Attack(2));
    Close(duel);
    Play(duel, One, Card(new CardEffect(EffectKind.Block, 4)));
    var attack = Card(new CardEffect(EffectKind.Attack, 2, 3));
    duel.AddToHand(One, attack);
    var result = duel.Play(One, duel.View(One).Hand.Count - 1);
    Equal("0,2,3", string.Join(",", result.Events.Where(e => e.Kind == CombatEventKind.Retaliation).Select(e => e.HealthLost)));
    Equal(5, duel.View(One).ProjectedRetaliationHealthLoss);
    Equal(80, duel.View(One).Health);
    Equal(0, duel.PublicView(One).ProjectedRetaliationHealthLoss);
    Play(duel, One, Card(new CardEffect(EffectKind.Block, 2)));
    Equal(3, duel.View(One).ProjectedRetaliationHealthLoss);
    Close(duel);
    Equal(80, duel.View(One).Health);
    var clash = Close(duel);
    var events = clash.Playback!.One.Actions.Single().Events;
    Equal("Hit,Retaliation,Hit,Retaliation,Hit,Retaliation", string.Join(",", events.Select(e => e.Kind)));
    Equal(false, clash.Playback.Aftermath.Any(e => e.Kind == CombatEventKind.Retaliation));
    Equal(71, duel.View(One).Health);
}

void OrbCounters()
{
    // A Defect-like player with three slots; a slotless player gets only one.
    var duel = new Duel(Setup("One", 80) with { StartingOrbSlots = 3 }, Setup("Two", 80));
    Play(duel, One, Card(new CardEffect(EffectKind.ChannelGlass, 1), new CardEffect(EffectKind.ChannelDark, 1),
        new CardEffect(EffectKind.Focus, 1)));
    Equal("Dark,Glass", string.Join(",", duel.View(One).OrbStates.Select(o => o.Kind)));
    Equal(0, duel.PublicView(One).OrbStates.Count);
    Close(duel);
    Equal("13,3", string.Join(",", duel.PublicView(One).OrbStates.Select(o => o.Amount)));
    Equal(5, duel.View(Two).IncomingDamage);
    Play(duel, One, Card(new CardEffect(EffectKind.Evoke, 1, 2)));
    Close(duel);
    Equal("8,13", string.Join(",", duel.View(Two).IncomingHits));
    Equal("Glass,Dark", string.Join(",", duel.View(Two).IncomingHitSources));
    Play(duel, One, Card(new CardEffect(EffectKind.ChannelGlass, 1)));
    for (var i = 0; i < 4; i++) Close(duel);
    Equal(0, duel.View(One).OrbStates.Count);

    var slotless = Empty();
    Play(slotless, One, Card(new CardEffect(EffectKind.ChannelGlass, 1), new CardEffect(EffectKind.ChannelDark, 1)));
    Equal(1, slotless.View(One).OrbSlots);
    Equal("Dark", string.Join(",", slotless.View(One).OrbStates.Select(o => o.Kind)));
}

void SlyAndPowers()
{
    var duel = Empty();
    var power = new DuelCard("ABRASIVE", "Abrasive", 3, new CardEffect(EffectKind.Thorns, 4))
        { Sly = true, Exhaust = true };
    var discard = new DuelCard("DISCARD", "Discard", 3, new CardEffect(EffectKind.Discard, 1));
    duel.AddToHand(One, power);
    Play(duel, One, discard);
    var result = duel.Discard(One, 0);
    Equal(true, result.Autoplayed);
    Equal(0, duel.View(One).Energy);
    Equal(4, duel.View(One).Thorns);
    Equal(power.Id, duel.InspectExhaustPile(One).Single().Id);
    Equal(false, duel.InspectDiscardPile(One).Contains(power));
    duel.AddToHand(One, power);
    Close(duel);
    Equal(4, duel.View(One).Thorns);
    Equal(1, duel.View(One).ExhaustCount);
    Equal(1, duel.View(One).Hand.Count(card => card.Id == power.Id));
}

void MelodyState()
{
    var duel = Empty();
    var wah = new DuelCard("WAH", "Wah", 0) { Melodies = new[] { "Wah" } };
    var ki = new DuelCard("KI", "Ki", 0) { Melodies = new[] { "Ki" } };
    Play(duel, One, wah);
    Play(duel, One, ki);
    Play(duel, One, wah);
    Equal("Wah,Ki", string.Join(",", duel.View(One).Melodies));
    Equal(0, duel.PublicView(One).Melodies.Count);
    duel.EndTurn(One);
    Equal(2, duel.View(One).Melodies.Count);
    duel.EndTurn(Two);
    Equal(0, duel.View(One).Melodies.Count);
}

void GrantedSly()
{
    var match = Empty();
    var skill = new DuelCard("GUARD", "Guard", 0, new CardEffect(EffectKind.Block, 3)) { IsSkill = true, Retain = true };
    var trick = Card(new CardEffect(EffectKind.GiveSkillSly, 1));
    match.AddToHand(One, skill);
    match.AddToHand(One, skill);
    match.AddToHand(One, Attack(7));
    Play(match, One, trick);
    Equal(true, match.View(One).ChoosingSlySkill);
    Equal(false, match.EndTurn(One).Success);
    Equal(false, match.GiveSkillSly(One, 2).Success);
    Equal(true, match.GiveSkillSly(One, 1).Success);
    Equal(false, match.View(One).Hand[0].Sly);
    Equal(true, match.View(One).Hand[1].TemporarySly);
    Close(match);
    Equal(false, match.View(One).Hand.Any(c => c.Sly));
    Play(match, One, Card(new CardEffect(EffectKind.MasterPlanner, 1)));
    Play(match, One, trick);
    Equal(true, match.GiveSkillSly(One, 0).Success);
    Play(match, One, Card(new CardEffect(EffectKind.Discard, 1)));
    Equal(true, match.Discard(One, 0).Autoplayed);
    var played = match.InspectDiscardPile(One).Single(c => c.Id == skill.Id);
    Equal(true, played.Sly);
    Equal(false, played.TemporarySly);
    Equal(false, skill.Sly);
    Equal(3, match.View(One).Block);
}

void ClashPlaybackOrder()
{
    var duel = Empty();
    var twin = new DuelCard("TWIN", "Twin Strike", 0, new CardEffect(EffectKind.Attack, 6, 2));
    Play(duel, One, twin);
    Play(duel, One, twin);
    Play(duel, Two, StarterCards.Get("ironclad").Deck.Single(card => card.Id == "BASH"));
    Equal(true, duel.EndTurn(One).Playback is null);
    var opening = duel.EndTurn(Two).Playback!;
    Equal(0, opening.One.Actions.Count);
    Equal(0, opening.Two.Actions.Count);

    Play(duel, One, Card(new CardEffect(EffectKind.Weak, 1), new CardEffect(EffectKind.SelfDoom, 80)));
    Play(duel, Two, Card(new CardEffect(EffectKind.Block, 5)));
    Equal(true, duel.EndTurn(Two).Playback is null);
    var result = duel.EndTurn(One);
    var playback = result.Playback!;
    Equal(80, playback.One.HealthAtLock);
    Equal(5, playback.Two.BlockAtLock);
    Equal(2, playback.One.Actions.Count);
    Equal("TWIN,TWIN", string.Join(",", playback.One.Actions.Select(action => action.CardId)));
    Equal("2,2", string.Join(",", playback.One.Actions.Select(action => action.Events.Count)));
    Equal(5, playback.One.Actions[0].Events[0].Blocked);
    Equal(Two, playback.One.Actions[0].Events[0].Side);
    Equal(true, playback.One.Actions.All(action => action.IsAttack));
    var bash = playback.Two.Actions.Single();
    Equal("BASH", bash.CardId);
    Equal(CombatEventKind.Hit, bash.Events[0].Kind);
    Equal(CombatEventKind.Debuff, bash.Events[1].Kind);
    Equal("Weak", playback.Prelude.Single().Label);
    Equal(CombatEventKind.DoomExecution, playback.Aftermath[0].Kind);
    Equal(DuelOutcome.PlayerTwoWins, result.Outcome);
    Equal(true, result.Events.SequenceEqual(playback.Prelude
        .Concat(playback.One.Actions.SelectMany(action => action.Events))
        .Concat(playback.Two.Actions.SelectMany(action => action.Events))
        .Concat(playback.Aftermath)));
}

void BashAndColossus()
{
    var duel = Empty();
    Play(duel, One, Card(new CardEffect(EffectKind.Attack, 6, 3)));
    var bash = StarterCards.Get("ironclad").Deck.Last();
    Play(duel, Two, bash);
    Play(duel, Two, StarterCards.Strike("ironclad"));
    Close(duel);
    Equal(17, duel.View(One).IncomingDamage);
    Equal(true, duel.View(One).IncomingDebuff);
    Equal(18, duel.View(Two).IncomingDamage);
    Play(duel, One, bash);
    Play(duel, One, Card(new CardEffect(EffectKind.Block, 5), new CardEffect(EffectKind.Colossus, 1)));
    Equal(8, duel.View(One).IncomingDamage);
    Equal(18, duel.View(Two).IncomingDamage);
    Close(duel);
    Equal(77, duel.View(One).Health);
    Equal(62, duel.View(Two).Health);
    Equal(1, duel.View(One).Vulnerable);
}

void WeakAndOpeningTick()
{
    var duel = Empty();
    Play(duel, One, Card(new CardEffect(EffectKind.Weak, 1), new CardEffect(EffectKind.Intangible, 1)));
    Play(duel, Two, Card(new CardEffect(EffectKind.Attack, 6, 3)));
    Close(duel);
    Equal(0, duel.View(One).Intangible);
    Equal(0, duel.View(Two).Weak);
    Equal(18, duel.View(One).IncomingDamage);
    Play(duel, One, Card(new CardEffect(EffectKind.Weak, 2)));
    Play(duel, Two, Attack(12));
    Equal(12, duel.View(One).IncomingDamage);
    Equal(0, duel.View(Two).Weak);
    Close(duel);
    Equal(68, duel.View(One).Health);
    Equal(1, duel.View(Two).Weak);
    Equal(9, duel.View(One).IncomingDamage);
}

void ConditionalWeak()
{
    var duel = Empty();
    var conditional = Card(new CardEffect(EffectKind.WeakIfIncomingAttack, 2));
    Play(duel, One, conditional);
    Play(duel, Two, Card(new CardEffect(EffectKind.NonAttackDamage, 12)));
    Close(duel);
    Equal(0, duel.View(Two).Weak);
    Play(duel, One, conditional);
    Play(duel, Two, Attack(12));
    Close(duel);
    Equal(0, duel.View(Two).Weak);
    Play(duel, One, conditional);
    Equal(9, duel.View(One).IncomingDamage);
    Close(duel);
    Equal(1, duel.View(Two).Weak);
}

void Fisticuffs()
{
    var duel = Empty();
    Play(duel, Two, Attack(12));
    Close(duel);
    Play(duel, One, Card(new CardEffect(EffectKind.Attack, 8), new CardEffect(EffectKind.ProjectedHitBlock, 1)));
    Equal(8, duel.View(One).Block);
    Close(duel);
    Equal(76, duel.View(One).Health);
    Play(duel, Two, Card(new CardEffect(EffectKind.Block, 8)));
    var result = Close(duel);
    Equal(80, duel.View(Two).Health);
    Equal(0, duel.View(One).Block);
    Equal(8, result.Events.Single(e => e.Kind == CombatEventKind.Hit).Blocked);

    var retainedBlockDuel = Empty();
    Play(retainedBlockDuel, Two, Card(new CardEffect(EffectKind.PersistentBlock, 1),
        new CardEffect(EffectKind.Block, 8)));
    Close(retainedBlockDuel);
    Play(retainedBlockDuel, One, Card(new CardEffect(EffectKind.Attack, 8),
        new CardEffect(EffectKind.ProjectedHitBlock, 1)));
    Equal(80, retainedBlockDuel.View(One).ProjectedOpponentHealth);
    Equal(8, retainedBlockDuel.View(One).Block);
}

void Osty()
{
    var duel = Empty();
    Play(duel, One, Card(new CardEffect(EffectKind.Shield, 5), new CardEffect(EffectKind.OstyAttack, 6),
        new CardEffect(EffectKind.SacrificeOsty, 1)));
    Equal(0, duel.View(One).Shield);
    Play(duel, Two, Attack(12));
    Close(duel);
    Equal(11, duel.View(Two).IncomingDamage);
    Play(duel, One, Card(new CardEffect(EffectKind.Block, 4), new CardEffect(EffectKind.Shield, 5)));
    var result = Close(duel);
    Equal(77, duel.View(One).Health);
    Equal(69, duel.View(Two).Health);
    var hit = result.Events.Single(e => e.Side == One && e.Kind == CombatEventKind.Hit);
    Equal(4, hit.Blocked);
    Equal(5, hit.Shielded);
    Equal(3, hit.HealthLost);
}

void Doom()
{
    var duel = new Duel(Setup("One", 15), Setup("Two", 80));
    Play(duel, Two, Card(new CardEffect(EffectKind.Doom, 10)));
    Close(duel);
    Play(duel, Two, Card(new CardEffect(EffectKind.Doom, 10)));
    Close(duel);
    Equal(10, duel.View(One).Doom);
    Close(duel);
    Equal(20, duel.View(One).Doom);
    Equal(15, duel.View(One).Health);
    Equal(DuelOutcome.InProgress, duel.Outcome);
    Close(duel);
    Equal(DuelOutcome.PlayerTwoWins, duel.Outcome);
}

void Poison()
{
    var duel = Empty();
    Play(duel, One, Card(new CardEffect(EffectKind.Poison, 4), new CardEffect(EffectKind.ForcePoisonTick, 0)));
    Close(duel);
    Equal(4, duel.View(Two).IncomingPoison);
    Play(duel, Two, Card(new CardEffect(EffectKind.Block, 4)));
    Close(duel);
    Equal(80, duel.View(Two).Health);
    Equal(3, duel.View(Two).Poison);
    Play(duel, Two, Card(new CardEffect(EffectKind.Block, 2)));
    Close(duel);
    Equal(79, duel.View(Two).Health);
    Equal(2, duel.View(Two).Poison);
}

void Thorns()
{
    var duel = Empty();
    Play(duel, One, Card(new CardEffect(EffectKind.Thorns, 2)));
    Play(duel, Two, Card(new CardEffect(EffectKind.Attack, 2, 3)));
    Equal(0, duel.View(Two).OpposingThorns);
    Close(duel);
    Equal(2, duel.View(Two).OpposingThorns);
    Play(duel, Two, Card(new CardEffect(EffectKind.Attack, 2, 3)));
    Close(duel);
    Equal(80, duel.View(Two).Health);
    Close(duel);
    Equal(74, duel.View(Two).Health);
}

void Reflect()
{
    var duel = Empty();
    Play(duel, One, Card(new CardEffect(EffectKind.Block, 8), new CardEffect(EffectKind.Reflect, 1)));
    Play(duel, Two, Attack(5));
    Close(duel);
    Equal(true, duel.View(Two).OpposingReflect);
    Play(duel, Two, Attack(5));
    Close(duel);
    Equal(false, duel.View(Two).OpposingReflect);
    Equal(80, duel.View(Two).Health);
    Play(duel, One, Card(new CardEffect(EffectKind.Block, 5)));
    Close(duel);
    Equal(75, duel.View(Two).Health);
}

void DoubleKnockout()
{
    foreach (var reverse in new[] { false, true })
    {
        var duel = new Duel(Setup("One", 5), Setup("Two", 5));
        Play(duel, One, Attack(10));
        Play(duel, Two, Attack(10));
        Close(duel, reverse);
        var final = Close(duel, reverse);
        Equal(DuelOutcome.Draw, duel.Outcome);
        Equal(2, final.Events.Count(e => e.Kind == CombatEventKind.Defeat));
    }
}

void Starters()
{
    Equal(6, StarterCards.Characters.Count);
    var sizes = new Dictionary<string, int>
    {
        ["ironclad"] = 10, ["silent"] = 12, ["defect"] = 10,
        ["necrobinder"] = 10, ["regent"] = 10, ["fool"] = 10,
    };
    foreach (var setup in StarterCards.Characters)
        Equal(sizes[setup.Id], setup.Deck.Count);
    var silentVsDefect = new Duel(StarterCards.Get("silent"), StarterCards.Get("defect"), 7);
    var repeat = new Duel(StarterCards.Get("silent"), StarterCards.Get("defect"), 7);
    Equal(7, silentVsDefect.View(One).Hand.Count);
    Equal(true, silentVsDefect.View(One).Hand.Select(c => c.Id).SequenceEqual(repeat.View(One).Hand.Select(c => c.Id)));
    Equal("Lightning", silentVsDefect.View(Two).Orbs.Single());
    var regentVsFool = new Duel(StarterCards.Get("regent"), StarterCards.Get("fool"));
    Equal(3, regentVsFool.View(One).Stars);
    Equal(6, regentVsFool.View(Two).Aim);
    Equal(1, regentVsFool.View(Two).Arrows);
    Play(regentVsFool, Two, StarterCards.Get("fool").Deck.Last());
    Equal(21, regentVsFool.View(Two).PlannedDamage);
    Equal(0, regentVsFool.View(Two).Arrows);
    Play(regentVsFool, Two, Card(new CardEffect(EffectKind.Attack, 1, 3)));
    Equal(1, regentVsFool.View(Two).Arrows);
}

void Survivor()
{
    var duel = Empty();
    Equal(true, duel.AddToHand(One, Attack(6)));
    Play(duel, One, StarterCards.Get("silent").Deck.Last());
    Equal(1, duel.View(One).PendingDiscard);
    Equal(false, duel.EndTurn(One).Success);
    Equal(false, duel.Play(One, 0).Success);
    Equal(true, duel.Discard(One, 0).Success);
    Equal(0, duel.View(One).PendingDiscard);
    Close(duel);
}

void InspectPiles()
{
    var setup = StarterCards.Get("ironclad");
    var duel = new Duel(setup, setup, 751);
    var control = new Duel(setup, setup, 751);
    var draw = duel.InspectDrawPile(One);
    Equal(true, draw.Select(c => c.Id).SequenceEqual(draw.Select(c => c.Id).Order(StringComparer.Ordinal)));
    var burned = new DuelCard("BURNED", "Exhaust on play", 0) { Exhaust = true };
    var fleeting = new DuelCard("FLEETING", "Ethereal", 0) { Ethereal = true };
    var spent = new DuelCard("SPENT", "Discard on play", 0);
    foreach (var match in new[] { duel, control })
    {
        Play(match, One, burned);
        Play(match, One, spent);
        Equal(true, match.AddToHand(One, fleeting));
    }
    Equal(spent.Id, duel.InspectDiscardPile(One).Single().Id);
    Equal(burned.Id, duel.InspectExhaustPile(One).Single().Id);
    Equal(0, duel.InspectExhaustPile(Two).Count);
    Close(duel);
    Close(control);
    Equal(true, duel.InspectExhaustPile(One).Select(c => c.Id).SequenceEqual(new[] { burned.Id, fleeting.Id }));
    Equal(2, duel.View(One).ExhaustCount);
    Equal(true, duel.View(One).Hand.Select(c => c.Id).SequenceEqual(control.View(One).Hand.Select(c => c.Id)));
}

void FullHand()
{
    var duel = Empty();
    var filler = Attack(1);
    for (var index = 0; index < Duel.HandLimit - 1; index++)
        Equal(true, duel.AddToHand(One, filler));
    var generateAndForge = Card(new CardEffect(EffectKind.AddShiv, 3), new CardEffect(EffectKind.Forge, 5));
    Equal(true, duel.AddToHand(One, generateAndForge));
    Equal(false, duel.AddToHand(One, filler));
    Equal(true, duel.Play(One, Duel.HandLimit - 1).Success);
    Equal(Duel.HandLimit, duel.View(One).Hand.Count);
    Equal(1, duel.InspectDiscardPile(One).Count(card => card.Id == "SOVEREIGN_BLADE"));
    Equal(true, duel.AddToHand(Two, filler));
}

void UnsupportedDevCard()
{
    var duel = Empty();
    var card = new DuelCard("EXPOSE", "Expose", 0) { IsSupported = false, UnsupportedReason = "Excluded." };
    Equal(true, duel.AddToHand(One, card));
    Equal("Expose", duel.View(One).Hand.Single().Name);
    Equal(false, duel.Play(One, 0).Success);
    Equal(3, duel.View(One).Energy);
}

void TransformDrawPile()
{
    var bomb = new DuelCard("MINION_DIVE_BOMB", "Minion Dive Bomb", 0, new CardEffect(EffectKind.Attack, 11));
    var charge = new DuelCard("CHARGE", "Charge", 1, new CardEffect(EffectKind.TransformDrawPile, 2))
        { Innate = true, TransformTarget = bomb };
    var deck = new[] { StarterCards.Strike("regent"), StarterCards.Defend("regent"), StarterCards.Strike("regent"), charge };
    var duel = new Duel(new DuelSetup("One", 80, deck, CardsPerTurn: 1), Setup("Two", 80));
    Equal(true, duel.Play(One, 0).Success);
    Equal(2, duel.PendingTransformCount(One));
    Equal(0, duel.PendingTransformCount(Two));
    Equal(0, duel.DrawPileChoices(Two).Count);
    Equal("DEFEND_REGENT,STRIKE_REGENT,STRIKE_REGENT", string.Join(",", duel.DrawPileChoices(One).Select(card => card.Id)));
    Equal(false, duel.ChooseDrawPileCards(One, [1, 1]).Success);
    Equal(false, duel.EndTurn(One).Success);
    Equal(true, duel.ChooseDrawPileCards(One, [1, 2]).Success);
    Equal(false, duel.ChooseDrawPileCards(One, [1, 2]).Success);
    Play(duel, One, Card(new CardEffect(EffectKind.Draw, 3)));
    Equal(2, duel.View(One).Hand.Count(card => card.Id == bomb.Id));
    Equal(1, duel.View(One).Hand.Count(card => card.Id == "DEFEND_REGENT"));
    Equal(0, duel.View(One).PlannedDamage);
}

void ForgeBlade()
{
    var duel = Empty();
    Play(duel, One, Card(new CardEffect(EffectKind.Block, 12), new CardEffect(EffectKind.Forge, 10)));
    Play(duel, One, Card(new CardEffect(EffectKind.Forge, 5)));
    Equal(1, duel.View(One).Hand.Count);
    Equal("SOVEREIGN_BLADE", duel.View(One).Hand.Single().Id);
    Equal(15, duel.View(One).Forge);
    Equal(12, duel.View(One).Block);
    Equal(0, duel.View(One).PlannedDamage);
    Equal(0, duel.View(Two).Hand.Count);
    Equal(0, duel.PublicView(One).Forge);
    Close(duel);
    Equal(0, duel.PublicView(One).Forge);
    var blade = duel.View(One).Hand.ToList().FindIndex(card => card.Id == "SOVEREIGN_BLADE");
    Equal(true, duel.Play(One, blade).Success);
    Equal(25, duel.View(One).PlannedDamage);
    Equal(80, duel.View(Two).Health);
    Play(duel, One, Card(new CardEffect(EffectKind.Forge, 3)));
    Equal(18, duel.View(One).Forge);
    Equal(false, duel.View(One).Hand.Any(card => card.Id == "SOVEREIGN_BLADE"));
    Close(duel);
    Equal(25, duel.View(Two).IncomingDamage);
    Equal(15, duel.PublicView(One).Forge);
    Close(duel);
    Equal(55, duel.View(Two).Health);
}

Duel Empty() => new(Setup("One", 80), Setup("Two", 80));
DuelSetup Setup(string name, int life) => new(name, life, Array.Empty<DuelCard>());
DuelCard Card(params CardEffect[] effects) => new("TEST", "Test", 0, effects);
DuelCard Attack(int damage) => Card(new CardEffect(EffectKind.Attack, damage));

void Play(Duel duel, PlayerSide side, DuelCard card)
{
    Equal(true, duel.AddToHand(side, card));
    var result = duel.Play(side, duel.View(side).Hand.Count - 1);
    if (!result.Success)
        throw new InvalidOperationException(result.Message);
}

void LockstepOrder()
{
    // Two PCs run the same duel but play the two sides' turns in opposite orders.
    var host = new Duel(StarterCards.Get("silent"), StarterCards.Get("fool"), 11);
    var guest = new Duel(StarterCards.Get("silent"), StarterCards.Get("fool"), 11);
    Equal(host.StateChecksum(), guest.StateChecksum());
    // Unrelated combat copies made elsewhere in the process do not shift duel ids.
    _ = Attack(1).NewInstance();
    var third = new Duel(StarterCards.Get("silent"), StarterCards.Get("fool"), 11);
    Equal(host.StateChecksum(), third.StateChecksum());
    Equal(true, host.View(One).Hand.All(card => card.InstanceId >> 40 == 1));
    Equal(true, host.View(Two).Hand.All(card => card.InstanceId >> 40 == 2));
    for (var round = 0; round < 3; round++)
    {
        void PlayOne(Duel duel) { Play(duel, One, Attack(4)); Play(duel, One, Card(new CardEffect(EffectKind.AddShiv, 2))); }
        void PlayTwo(Duel duel) { Play(duel, Two, Card(new CardEffect(EffectKind.Block, 5))); Play(duel, Two, Attack(3)); }
        PlayOne(host);
        PlayTwo(host);
        Close(host);
        PlayTwo(guest);
        PlayOne(guest);
        Close(guest, reverse: true);
        if (host.StateChecksum() != guest.StateChecksum())
        {
            var a = host.StateDump().Split((char)10);
            var b = guest.StateDump().Split((char)10);
            var first = a.Zip(b).FirstOrDefault(pair => pair.First != pair.Second);
            throw new InvalidOperationException($"Round {host.Round} diverged: {first.First} vs {first.Second}");
        }
    }
    Equal(true, host.StateDump().Contains("Health=", StringComparison.Ordinal));
    Play(guest, One, Attack(1));
    Equal(false, host.StateChecksum() == guest.StateChecksum());
}

void ReadyProtocol()
{
    // Direct cases: host and client with an instant link.
    var toClient = new Queue<ReadySignal>();
    var toHost = new Queue<ReadySignal>();
    var hostReady = new DuelReady(true, One, toClient.Enqueue);
    var clientReady = new DuelReady(false, Two, toHost.Enqueue);
    void Pump()
    {
        while (toClient.Count > 0 || toHost.Count > 0)
        {
            while (toClient.Count > 0) clientReady.Receive(toClient.Dequeue());
            while (toHost.Count > 0) hostReady.Receive(toHost.Dequeue());
        }
    }
    Equal(true, hostReady.SetReady());
    Pump();
    Equal(true, clientReady.RemoteReady);
    Equal(true, hostReady.Undo());
    Pump();
    Equal(false, clientReady.RemoteReady);
    Equal(true, clientReady.SetReady());
    Equal(true, clientReady.Undo());
    Equal(true, clientReady.UndoPending);
    Equal(false, clientReady.CanAct);
    Pump();
    Equal(false, clientReady.LocalReady);
    Equal(true, clientReady.CanAct);
    Equal(true, clientReady.SetReady());
    Pump();
    Equal(false, hostReady.Committed);
    Equal(true, hostReady.SetReady());
    Pump();
    Equal(true, hostReady.Committed && clientReady.Committed);
    Equal(false, hostReady.Undo());
    // A client undo crossing the host's ready: the commit wins on both PCs.
    hostReady.StartRound(2);
    clientReady.StartRound(2);
    clientReady.SetReady();
    while (toHost.Count > 0) hostReady.Receive(toHost.Dequeue());
    hostReady.SetReady();
    Equal(true, hostReady.Committed);
    Equal(true, clientReady.Undo());
    Pump();
    Equal(true, clientReady.Committed && !clientReady.UndoPending);
    // A ready for the next round arriving early waits for that round.
    hostReady.StartRound(3);
    hostReady.SetReady();
    Pump();
    Equal(2, clientReady.Round);
    clientReady.StartRound(3);
    Equal(true, clientReady.RemoteReady);
    // A final ready cannot be taken back.
    Equal(true, clientReady.SetReady(final: true));
    Equal(false, clientReady.Undo());
    Pump();
    Equal(true, clientReady.Committed);

    // Random delays (order kept per direction) and presses: both PCs commit the same rounds, and the client never acts after
    // the ready the host committed on.
    for (var seed = 0; seed < 400; seed++)
    {
        var random = new Random(seed);
        var wire = new List<(int Due, bool ToHost, ReadySignal Signal)>();
        var now = 0;
        // Reliable, ordered delivery per direction (as Steam and ENet reliable messages are).
        int lastToHost = 0, lastToClient = 0;
        var h = new DuelReady(true, One, signal => wire.Add((lastToClient = Math.Max(lastToClient, now + random.Next(1, 6)), false, signal)));
        var c = new DuelReady(false, Two, signal => wire.Add((lastToHost = Math.Max(lastToHost, now + random.Next(1, 6)), true, signal)));
        var hostCommits = new List<int>();
        var clientCommits = new List<int>();
        h.Commit += hostCommits.Add;
        c.Commit += clientCommits.Add;
        var clientActs = 0;
        var actsAtReady = new Dictionary<int, int>();
        for (var round = 1; round <= 4; round++)
        {
            var guard = 0;
            while (!(h.Committed && c.Committed) && guard++ < 2000)
            {
                now++;
                foreach (var item in wire.Where(item => item.Due <= now).OrderBy(item => item.Due).ToList())
                {
                    wire.Remove(item);
                    (item.ToHost ? h : c).Receive(item.Signal);
                }
                // Each PC: play, ready or undo at random; the client counts its plays.
                if (h.CanAct && random.Next(3) == 0) h.SetReady();
                else if (h.CanUndo && random.Next(4) == 0) h.Undo();
                if (c.CanAct && random.Next(4) == 0) clientActs++;
                if (c.CanAct && random.Next(3) == 0) { c.SetReady(); actsAtReady[c.Round] = clientActs; }
                else if (c.CanUndo && random.Next(4) == 0) c.Undo();
            }
            Equal(true, h.Committed && c.Committed);
            Equal(actsAtReady[c.Round], clientActs);
            if (round < 4)
            {
                h.StartRound(round + 1);
                c.StartRound(round + 1);
            }
        }
        Equal(string.Join(",", hostCommits), string.Join(",", clientCommits));
        Equal("1,2,3,4", string.Join(",", hostCommits));
    }
}

TurnResult Close(Duel duel, bool reverse = false)
{
    var first = duel.EndTurn(reverse ? Two : One);
    Equal(true, first.Success);
    Equal(false, first.Progressed);
    var second = duel.EndTurn(reverse ? One : Two);
    Equal(true, second.Success);
    Equal(true, second.Progressed);
    return second;
}

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"Expected {expected}, got {actual}.");
}

void StartingHealth()
{
    var half = new Duel(new DuelSetup("One", 80, Array.Empty<DuelCard>()) { StartingHealth = 40 }, Setup("Two", 70));
    Equal(40, half.View(One).Health);
    Equal(80, half.View(One).MaxHealth);
    Equal(70, half.View(Two).Health);
    var clamped = new Duel(new DuelSetup("One", 80, Array.Empty<DuelCard>()) { StartingHealth = 0 },
        new DuelSetup("Two", 70, Array.Empty<DuelCard>()) { StartingHealth = 99 });
    Equal(1, clamped.View(One).Health);
    Equal(70, clamped.View(Two).Health);
}

void RoundBonuses()
{
    var deck = Enumerable.Range(0, 20).Select(_ => Attack(6)).ToArray();
    var asked = new List<(PlayerSide, int)>();
    var duel = new Duel(new DuelSetup("One", 80, deck), new DuelSetup("Two", 80, deck), 7, (side, round) =>
    {
        asked.Add((side, round));
        return side == One && round == 1 ? new RoundBonus(2, 1) : default;
    });
    Equal(7, duel.View(One).Hand.Count);
    Equal(4, duel.View(One).Energy);
    Equal(5, duel.View(Two).Hand.Count);
    Equal(3, duel.View(Two).Energy);
    Equal(true, duel.EndTurn(One).Success);
    Equal(true, duel.EndTurn(Two).Progressed);
    Equal(5, duel.View(One).Hand.Count);
    Equal(3, duel.View(One).Energy);
    Equal(true, asked.Contains((One, 2)) && asked.Contains((Two, 2)));
}

Duel WithRelics(int health, params string[] relics) =>
    new(new DuelSetup("One", 80, Array.Empty<DuelCard>()) { Relics = relics, StartingHealth = health }, Setup("Two", 80), 3);

// P2's hits land on P1 at the second clash.
Duel Struck(int health, string[] relics, params int[] hits)
{
    var duel = WithRelics(health, relics);
    Play(duel, Two, Card(hits.Select(hit => new CardEffect(EffectKind.Attack, hit)).ToArray()));
    Close(duel);
    Close(duel);
    return duel;
}

void RetentionRelics()
{
    var duel = WithRelics(80, DuelRelics.IceCream, DuelRelics.RunicPyramid, DuelRelics.SturdyClamp);
    duel.AddToHand(One, Attack(6));
    Play(duel, One, Card(new CardEffect(EffectKind.Block, 25)));
    var left = duel.View(One).Energy;
    Close(duel);
    Equal(3 + left, duel.View(One).Energy);
    // The kept card plus the played one, reshuffled and drawn.
    Equal(2, duel.View(One).Hand.Count);
    Equal(10, duel.View(One).Block);
    Close(duel);
    Equal(6 + left, duel.View(One).Energy);
    Equal(10, duel.View(One).Block);

    var diadem = WithRelics(80, DuelRelics.DiamondDiadem);
    Equal(20, diadem.View(One).Block);
    Close(diadem);
    Equal(20, diadem.View(One).Block);
    Close(diadem);
    Equal(0, diadem.View(One).Block);
}

void HealthLossRelics()
{
    Equal(80 - 9 - 0, Struck(80, [DuelRelics.TungstenRod], 10, 1).View(One).Health);
    Equal(60, Struck(80, [DuelRelics.BeatingRemnant], 15, 15, 15).View(One).Health);
    var remnant = Struck(80, [DuelRelics.BeatingRemnant], 50);
    Equal(0, remnant.View(One).HealthLostThisRound);
    // The cap covers HP the owner spent itself this round.
    var spent = WithRelics(80, DuelRelics.BeatingRemnant);
    Play(spent, Two, Card(new CardEffect(EffectKind.Attack, 50)));
    Close(spent);
    Play(spent, One, Card(new CardEffect(EffectKind.LoseHealth, 8)));
    Close(spent);
    Equal(60, spent.View(One).Health);

    int Booted(int hit, int block, int intangible = 0)
    {
        var duel = WithRelics(80, DuelRelics.TheBoot);
        Play(duel, One, Card(new CardEffect(EffectKind.Attack, hit)));
        Close(duel);
        if (block > 0)
            Play(duel, Two, Card(new CardEffect(EffectKind.Block, block)));
        if (intangible > 0)
            Play(duel, Two, Card(new CardEffect(EffectKind.Intangible, intangible)));
        Close(duel);
        return 80 - duel.View(Two).Health;
    }
    Equal(5, Booted(2, 0));
    Equal(5, Booted(10, 8));
    Equal(0, Booted(10, 10));
    Equal(12, Booted(12, 0));
    Equal(5, Booted(12, 0, intangible: 1));
    var planned = WithRelics(80, DuelRelics.TheBoot);
    Play(planned, One, Card(new CardEffect(EffectKind.Attack, 2)));
    Equal(75, planned.View(One).ProjectedOpponentHealth);
}

void DeathPrevention()
{
    var both = new Duel(new DuelSetup("One", 80, Array.Empty<DuelCard>())
        { Relics = [DuelRelics.LizardTail], StartingPotions = ["FIRE_POTION", DuelRelics.FairyInABottle] }, Setup("Two", 80), 3);
    Play(both, Two, Card(new CardEffect(EffectKind.Attack, 100), new CardEffect(EffectKind.Attack, 30)));
    Close(both);
    Close(both);
    // Fairy: 24 HP; the next hit of the sequence kills again; Lizard Tail: 40.
    Equal(DuelOutcome.InProgress, both.Outcome);
    Equal(40, both.View(One).Health);
    Equal("FIRE_POTION", string.Join(",", both.View(One).Potions));
    Equal(DuelRelics.LizardTail, string.Join(",", both.View(One).UsedRelics));
    Play(both, Two, Card(new CardEffect(EffectKind.Attack, 100)));
    Close(both);
    Close(both);
    Equal(DuelOutcome.PlayerTwoWins, both.Outcome);

    var used = new Duel(new DuelSetup("One", 80, Array.Empty<DuelCard>())
        { Relics = [DuelRelics.LizardTail], UsedRelics = [DuelRelics.LizardTail] }, Setup("Two", 80), 3);
    Play(used, Two, Card(new CardEffect(EffectKind.Attack, 100)));
    Close(used);
    Close(used);
    Equal(DuelOutcome.PlayerTwoWins, used.Outcome);

    // Doom, Poison and the owner's own HP loss.
    var doomed = WithRelics(20, DuelRelics.LizardTail);
    Play(doomed, Two, Card(new CardEffect(EffectKind.Doom, 30)));
    Close(doomed);
    Close(doomed);
    Equal(20, doomed.View(One).Health);
    Close(doomed);
    Equal(40, doomed.View(One).Health);
    Equal(DuelOutcome.InProgress, doomed.Outcome);
    var self = WithRelics(5, DuelRelics.LizardTail);
    Play(self, One, Card(new CardEffect(EffectKind.LoseHealth, 9)));
    Equal(40, self.View(One).Health);
    Equal(true, self.UnplayableReason(One, 0) is not "This player cannot play cards right now.");
}

void AttackRelics()
{
    // Phrog: 1.75 instead of 1.5.
    var phrog = WithRelics(80, DuelRelics.PaperPhrog);
    Play(phrog, One, Card(new CardEffect(EffectKind.Vulnerable, 2), new CardEffect(EffectKind.Attack, 20)));
    Equal(45, phrog.View(One).ProjectedOpponentHealth);
    Close(phrog);
    Equal(35, phrog.View(Two).IncomingDamage);
    Close(phrog);
    Equal(45, phrog.View(Two).Health);

    // Krane: Weak attackers deal 60%.
    var krane = WithRelics(80, DuelRelics.PaperKrane);
    Play(krane, Two, Card(new CardEffect(EffectKind.Attack, 20)));
    Close(krane);
    Play(krane, One, Card(new CardEffect(EffectKind.Weak, 1)));
    Equal(12, krane.View(One).IncomingDamage);
    Close(krane);
    Equal(68, krane.View(One).Health);

    // Hand Drill: the breaking hit leaves the next one at 150%.
    var drill = WithRelics(80, DuelRelics.HandDrill);
    Play(drill, One, Card(new CardEffect(EffectKind.Attack, 10), new CardEffect(EffectKind.Attack, 10)));
    Close(drill);
    Play(drill, Two, Card(new CardEffect(EffectKind.Block, 5)));
    Close(drill);
    Equal(80 - 5 - 15, drill.View(Two).Health);
    Equal(1, drill.View(Two).Vulnerable);

    var shrunk = Empty();
    Play(shrunk, Two, Card(new CardEffect(EffectKind.Attack, 10), new CardEffect(EffectKind.NonAttackDamage, 10)));
    Close(shrunk);
    Play(shrunk, One, Card(new CardEffect(EffectKind.Shrink, 2)));
    Equal(17, shrunk.View(One).IncomingDamage);
    Close(shrunk);
    Equal(63, shrunk.View(One).Health);
    Equal(1, shrunk.View(Two).Shrink);
    Close(shrunk);
    Equal(0, shrunk.View(Two).Shrink);
}

void StrengthRelics()
{
    var skull = WithRelics(80, DuelRelics.RedSkull);
    Equal(0, skull.View(One).Strength);
    Play(skull, One, Card(new CardEffect(EffectKind.LoseHealth, 40)));
    Equal(3, skull.View(One).Strength);
    Play(skull, One, Card(new CardEffect(EffectKind.Heal, 1)));
    Equal(0, skull.View(One).Strength);
    Equal(3, WithRelics(40, DuelRelics.RedSkull).View(One).Strength);
    Equal(3, Struck(60, [DuelRelics.RedSkull], 20).View(One).Strength);

    var helmet = WithRelics(80, DuelRelics.RuinedHelmet);
    Play(helmet, One, Card(new CardEffect(EffectKind.Strength, 2)));
    Equal(4, helmet.View(One).Strength);
    Play(helmet, One, Card(new CardEffect(EffectKind.Strength, 2)));
    Equal(6, helmet.View(One).Strength);
    // A temporary gain: only the plain amount leaves at the turn's end.
    var flex = WithRelics(80, DuelRelics.RuinedHelmet);
    Play(flex, One, Card(new CardEffect(EffectKind.TemporaryStrength, 2)));
    Equal(4, flex.View(One).Strength);
    Close(flex);
    Equal(2, flex.View(One).Strength);
}

void CardAndOrbRelics()
{
    var deck = Enumerable.Range(0, 12).Select(_ => Attack(1)).ToArray();
    Duel Dealt(params string[] relics) => new(new DuelSetup("One", 80, deck, CardsPerTurn: 1) { Relics = relics }, Setup("Two", 80), 3);
    var top = Dealt(DuelRelics.UnceasingTop);
    top.SetResourcesForTesting(One, 9, 0);
    Equal(true, top.Play(One, 0).Success);
    Equal(1, top.View(One).Hand.Count);
    var stopped = Dealt(DuelRelics.UnceasingTop, DuelRelics.Fiddle);
    Equal(true, stopped.Play(One, 0).Success);
    Equal(0, stopped.View(One).Hand.Count);

    var discards = Empty();
    discards.AddToHand(One, Attack(1));
    Play(discards, One, Card(new CardEffect(EffectKind.Discard, 1)));
    Equal(true, discards.Discard(One, 0).Success);
    Equal(1, discards.TakeEvents(One).Count(item => item.Kind == DuelEventKind.Discarded));
    discards.AddToHand(One, Attack(1));
    Close(discards);
    Equal(0, discards.TakeEvents(One).Count(item => item.Kind == DuelEventKind.Discarded));

    var orbs = new Duel(new DuelSetup("One", 80, Array.Empty<DuelCard>())
        { StartingOrbSlots = 3, Relics = [DuelRelics.GoldPlatedCables, DuelRelics.InfusedCore] }, Setup("Two", 80), 3);
    Play(orbs, One, Card(new CardEffect(EffectKind.ChannelLightning, 2)));
    Equal(2, orbs.TakeEvents(One).Count(item => item is { Kind: DuelEventKind.OrbChanneled, Name: "Lightning" }));
    Close(orbs);
    Equal("4,4,4", string.Join(",", orbs.View(Two).IncomingHits));
    Play(orbs, One, Card(new CardEffect(EffectKind.Evoke, 1)));
    Equal(9, orbs.View(One).PlannedDamage);
}

void LastRoundAttack()
{
    var duel = Empty();
    var strike = new DuelCard("STRIKE", "Strike", 1, new CardEffect(EffectKind.Attack, 6)) { IsAttack = true };
    Play(duel, One, strike);
    Play(duel, One, Card(new CardEffect(EffectKind.Block, 5)));
    Equal(true, duel.LastRoundAttack(One) is null);
    Close(duel);
    var last = duel.LastRoundAttack(One)!;
    Equal("STRIKE", last.Id);
    var energy = duel.View(One).Energy;
    var discarded = duel.View(One).DiscardCount;
    Equal(true, duel.PlayDupe(One, last).Success);
    Equal(energy, duel.View(One).Energy);
    Equal(6, duel.View(One).PlannedDamage);
    Equal(discarded, duel.View(One).DiscardCount);
    Close(duel);
    // The dupe does not repeat itself.
    Equal(true, duel.LastRoundAttack(One) is null);
}

void BlitzHealth()
{
    Equal((60, 80), BlitzRules.DuelHealth(60, 80, 0, died: false));
    Equal((120, 160), BlitzRules.DuelHealth(60, 80, 1, died: false));
    Equal((180, 240), BlitzRules.DuelHealth(60, 80, 2, died: false));
    Equal((1, 80), BlitzRules.DuelHealth(0, 80, 0, died: true));
    Equal((1, 240), BlitzRules.DuelHealth(0, 80, 2, died: true));
    Equal((1, 240), BlitzRules.DuelHealth(60, 80, 2, died: true));
    Equal((1, 80), BlitzRules.DuelHealth(0, 80, 0, died: false));
}

void EnchantedDeckOrder()
{
    var imbued = new DuelCard("IMBUED_SKILL", "Imbued", 1, new CardEffect(EffectKind.Block, 5))
        .WithEnchantment("IMBUED", 0, playNatively: true, startsAtBottom: true);
    var bottom = new Duel(new DuelSetup("One", 80, Enumerable.Repeat(Attack(6), 10).Append(imbued).ToArray()), Setup("Two", 80), 5);
    Equal("IMBUED_SKILL", bottom.DrawOrder(One)[0].Id);
    var fit = new DuelCard("FIT", "Fit", 1, new CardEffect(EffectKind.Attack, 3))
        .WithEnchantment("PERFECT_FIT", 0, playNatively: true, topAfterShuffle: true);
    for (var seed = 1; seed <= 10; seed++)
    {
        // Round one draws all five; round two reshuffles them, Perfect Fit on top (drawn first).
        var duel = new Duel(new DuelSetup("One", 80, Enumerable.Repeat(Attack(6), 4).Append(fit).ToArray()),
            Setup("Two", 80), seed);
        Equal(5, duel.View(One).Hand.Count);
        duel.EndTurn(One);
        duel.EndTurn(Two);
        Equal("FIT", duel.View(One).Hand[0].Id);
    }
}

void DraftOffers()
{
    IReadOnlyList<string> Ids(string prefix, int count) => Enumerable.Range(0, count).Select(i => $"{prefix}{i:00}").ToArray();
    var pool = new Dictionary<DraftRarity, IReadOnlyList<string>>
    {
        [DraftRarity.Common] = Ids("C", 20), [DraftRarity.Uncommon] = Ids("U", 30), [DraftRarity.Rare] = Ids("R", 12)
    };
    var offers = DuelDraft.Offers(pool, 12345, One);
    Equal(7, offers.Count);
    Equal("CCCCUUR", string.Concat(offers.Select(offer => offer[0][0])));
    Equal(true, offers.All(offer => offer.Count == DuelDraft.OptionsPerReward));
    Equal(true, offers.All(offer => offer.All(id => id[0] == offer[0][0])));
    // No card is offered twice to one player while its rarity has fresh cards.
    Equal(21, offers.SelectMany(offer => offer).Distinct().Count());
    // Same seed and side: same offers, whatever the pool order. Other side or seed: different.
    var shuffled = pool.ToDictionary(entry => entry.Key, entry => (IReadOnlyList<string>)entry.Value.Reverse().ToArray());
    Equal(Flat(offers), Flat(DuelDraft.Offers(shuffled, 12345, One)));
    Equal(false, Flat(offers) == Flat(DuelDraft.Offers(pool, 12345, Two)));
    Equal(false, Flat(offers) == Flat(DuelDraft.Offers(pool, 12346, One)));
    // A small pool repeats cards across offers but never inside one.
    var small = new Dictionary<DraftRarity, IReadOnlyList<string>>
    {
        [DraftRarity.Common] = Ids("C", 4), [DraftRarity.Uncommon] = Ids("U", 2), [DraftRarity.Rare] = []
    };
    var tight = DuelDraft.Offers(small, 7, Two);
    Equal(true, tight.Take(4).All(offer => offer.Count == 3 && offer.Distinct().Count() == 3));
    Equal(2, tight[4].Count);
    Equal(0, tight[6].Count);
    // Picks: one per reward, null skips; anything outside its offer is refused.
    var picks = offers.Select((offer, index) => index == 2 ? null : offer[index % 3]).ToArray();
    var deck = DuelDraft.Deck(offers, picks)!;
    Equal(6, deck.Count);
    Equal(offers[0][0], deck[0]);
    Equal(offers[6][0], deck[5]);
    Equal(true, DuelDraft.Deck(offers, picks.Take(6).ToArray()) is null);
    Equal(true, DuelDraft.Deck(offers, picks.Select((pick, index) => index == 0 ? offers[1][0] : pick).ToArray()) is null);
    Equal(0, DuelDraft.Deck(offers, new string?[7])!.Count);

    static string Flat(IReadOnlyList<IReadOnlyList<string>> all) => string.Join("|", all.Select(offer => string.Join(",", offer)));
}
