using System.Diagnostics;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>
/// Card sweep (STSPVP_SWEEP=1): plays every admitted native-play card once in a
/// fresh duel through the real dev-picker and hand dispatch path, then runs the
/// clash rounds so queued offense lands. Choices are auto-picked. Writes one
/// TSV row per card to STSPVP_SWEEP_REPORT. STSPVP_SWEEP_CARDS limits the run to
/// a comma-separated ID list; STSPVP_SWEEP_CLASH=0 skips the clash rounds;
/// STSPVP_SWEEP_SEED fixes the duel seed (default 1).
/// </summary>
internal sealed partial class ArenaScreen
{
    private const double SweepWaitSeconds = 20;
    private const double CardTimeoutSeconds = 90;
    // Fixed duel seed for reproducible sweeps (STSPVP_SWEEP_SEED, default 1).
    private static int? testSeed;

    internal static void RunCardSweep(Control parent) => Callable.From((Action)(async () =>
    {
        var rows = new List<string> { "id\tcharacter\tstatus\tdetail\tenergy\tplanned\trival_loss\tpicks\tstats\thosted\tfollowup" };
        int pass = 0, warn = 0, fail = 0, skip = 0;
        try
        {
            var library = new CardLibrary();
            var only = System.Environment.GetEnvironmentVariable("STSPVP_SWEEP_CARDS")?
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var clash = System.Environment.GetEnvironmentVariable("STSPVP_SWEEP_CLASH") != "0";
            testSeed = int.TryParse(System.Environment.GetEnvironmentVariable("STSPVP_SWEEP_SEED"), out var seed) ? seed : 1;
            var cards = Shard(library.Entries.Where(entry => entry.Card is { IsSupported: true, NativePlay: true } &&
                (only is null || only.Contains(entry.Card.Id)))).ToArray();
            var ironclad = library.Characters.First(model => model.Id.Entry == "IRONCLAD");
            var session = Open(parent, ironclad, ironclad) ?? throw new InvalidOperationException("The arena did not open.");
            await Frames(parent, 3);
            await WaitForPresentation(parent);
            NativeChoiceAutoPick.Enabled = true;
            GD.Print($"[PvP Test] SWEEP START: {cards.Length} cards, clash {(clash ? "on" : "off")}, seed {testSeed}");
            foreach (var entry in cards)
            {
                var row = new SweepRow(entry.Card.Id);
                try
                {
                    // Watchdog: a native task that never completes would otherwise
                    // stall the whole sweep with no report.
                    var work = SweepCard(session, library, entry, clash, row);
                    var clock = Stopwatch.StartNew();
                    while (!work.IsCompleted && clock.Elapsed.TotalSeconds < CardTimeoutSeconds)
                        await Frames(parent, 1);
                    if (work.IsCompleted)
                        await work;
                    else
                        row.Fail($"timed out after {CardTimeoutSeconds}s at stage: {row.Stage}");
                }
                catch (Exception error)
                {
                    row.Fail("exception: " + error.GetBaseException().Message.ReplaceLineEndings(" "));
                }
                row.Picks = string.Join(" ", NativeChoiceAutoPick.Picks);
                NativeChoiceAutoPick.Picks.Clear();
                switch (row.Status)
                {
                    case "PASS": pass++; break;
                    case "WARN": warn++; break;
                    case "SKIP": skip++; break;
                    default: fail++; break;
                }
                rows.Add(row.ToString());
                GD.Print($"[PvP Test] SWEEP {row.Status} {row.Id}: {row.Detail}");
            }
            GD.Print($"[PvP Test] SWEEP DONE: {pass} pass, {warn} warn, {fail} fail, {skip} skip of {cards.Length}");
        }
        catch (Exception error)
        {
            GD.PushError($"[PvP Test] SWEEP ABORT: {error}");
        }
        finally
        {
            NativeChoiceAutoPick.Enabled = false;
            var path = System.Environment.GetEnvironmentVariable("STSPVP_SWEEP_REPORT");
            if (!string.IsNullOrWhiteSpace(path))
                File.WriteAllLines(path, rows);
            if (System.Environment.GetEnvironmentVariable("STSPVP_SMOKE_EXIT") == "1")
            {
                active?.Close();
                await Frames(parent, 3);
                parent.GetTree().Quit();
            }
        }
    })).CallDeferred();

    /// <summary>This game's part of a sweep split over several (STSPVP_SWEEP_SHARD "index/count").</summary>
    private static IEnumerable<T> Shard<T>(IEnumerable<T> items)
    {
        var part = System.Environment.GetEnvironmentVariable("STSPVP_SWEEP_SHARD")?.Split('/');
        if (part is not { Length: 2 } || !int.TryParse(part[0], out var index) || !int.TryParse(part[1], out var count) || count < 2)
            return items;
        return items.Where((_, position) => position % count == index);
    }

    private sealed class SweepRow(string id)
    {
        internal string Id { get; } = id;
        internal string Character = "", Status = "PASS", Detail = "ok", Energy = "", Picks = "", Stage = "start", Stats = "", Hosted = "", Followup = "";
        internal int Planned, RivalLoss;
        private readonly List<string> warnings = [];

        internal void Fail(string detail)
        {
            Status = "FAIL";
            Detail = detail;
        }

        internal void Warn(string detail)
        {
            warnings.Add(detail);
            if (Status == "PASS")
                Status = "WARN";
            Detail = string.Join("; ", warnings);
        }

        public override string ToString() =>
            string.Join('\t', Id, Character, Status, Detail.Replace('\t', ' '), Energy, Planned, RivalLoss, Picks, Stats, Hosted, Followup);
    }

    // Strength/Dexterity/Focus/Thorns changes, for spotting temporary stats
    // that wrongly became permanent (or rival stats changed twice).
    private static string StatDelta(PlayerView from, PlayerView to)
    {
        var parts = new[] { ("S", to.Strength - from.Strength), ("D", to.Dexterity - from.Dexterity),
                ("F", to.Focus - from.Focus), ("T", to.Thorns - from.Thorns) }
            .Where(stat => stat.Item2 != 0).Select(stat => $"{stat.Item1}{stat.Item2:+0;-0}");
        return string.Join(' ', parts) is { Length: > 0 } text ? text : "-";
    }

    // A hosted power that reacts to card plays must also hear effect-path
    // cards (DuelCombatInput.CommitWithHostedHooks). Play one starter-style
    // card from hand and record what changed.
    // An effect-path library card that causes a duel event the hosted powers hear
    // (generated cards, stars gained or spent, draws), or null.
    private static DuelCard? EventProbe(CardLibrary library, DuelCombatRoom room)
    {
        bool Hears(string hook) => NativePowerHost.Hosted(room).Any(power => NativePowerHost.Overrides(power.GetType(), [hook]));
        Func<DuelCard, bool>? wanted =
            Hears("AfterCardGeneratedForCombat") ? card => card.Effects.Any(effect => effect.Kind is EffectKind.AddShiv or EffectKind.AddSoul or EffectKind.Forge) :
            Hears("AfterStarsGained") ? card => card.Effects.Any(effect => effect.Kind == EffectKind.Stars) :
            Hears("AfterStarsSpent") ? card => card.StarCost > 0 && !card.XStarCost :
            Hears("AfterCardDrawn") ? card => card.Effects.Any(effect => effect.Kind == EffectKind.Draw) : null;
        // No pending choice afterwards (it would hold End Turn); effect-path first.
        return wanted is null ? null : library.Entries.Select(entry => entry.Card)
            .Where(card => card.IsSupported && !card.Unplayable && !card.XCost && card.Cost <= 3 && wanted(card) &&
                !card.Effects.Any(effect => effect.Kind is EffectKind.Discard or EffectKind.GiveSkillSly or
                    EffectKind.TransformDrawPile))
            .OrderBy(card => card.NativePlay).ThenBy(card => card.Id, StringComparer.Ordinal).FirstOrDefault();
    }

    // An effect-path library card with no pending choice, fewest effects first.
    private static DuelCard? EffectCard(CardLibrary library, Func<DuelCard, bool> wanted) =>
        library.Entries.Select(entry => entry.Card)
            .Where(card => card.IsSupported && !card.NativePlay && !card.Unplayable && !card.XCost && !card.XStarCost &&
                card.Cost <= 3 && card.StarCost == 0 && wanted(card) &&
                !card.Effects.Any(effect => effect.Kind is EffectKind.Discard or EffectKind.GiveSkillSly or
                    EffectKind.TransformDrawPile))
            .OrderBy(card => card.Effects.Count).ThenBy(card => card.Id, StringComparer.Ordinal).FirstOrDefault();

    private static bool Has(DuelCard card, EffectKind kind) => card.Effects.Any(effect => effect.Kind == kind);

    // Cards that make the played card's power react: a debuff for powers that
    // hear debuffs (and Cruelty), Poison for Accelerant, an evoke for orb
    // powers, own HP loss for damage-received powers, and a second copy of a
    // card whose mark rewards later hits (Sic 'Em).
    private static IEnumerable<DuelCard> ReactionProbes(CardLibrary library, DuelCombatRoom room, CardEntry played)
    {
        var powers = room.LocalPlayer.Creature.Powers;
        bool Hears(string hook) => powers.Any(power => NativePowerHost.Overrides(power.GetType(), [hook]));
        var probes = new List<DuelCard?>();
        if (powers.Any(power => power is MegaCrit.Sts2.Core.Models.Powers.ShroudPower))
            probes.Add(EffectCard(library, card => Has(card, EffectKind.Doom)));
        else if (Hears("AfterPowerAmountChanged") || powers.Any(power => power is MegaCrit.Sts2.Core.Models.Powers.CrueltyPower))
            probes.Add(EffectCard(library, card => Has(card, EffectKind.Vulnerable)));
        if (powers.Any(power => power is MegaCrit.Sts2.Core.Models.Powers.AccelerantPower))
            probes.Add(EffectCard(library, card => Has(card, EffectKind.Poison)));
        if (Hears("AfterOrbEvoked"))
            probes.Add(EffectCard(library, card => Has(card, EffectKind.Evoke)));
        if (Hears("AfterDamageReceived"))
            probes.Add(EffectCard(library, card => Has(card, EffectKind.LoseHealth)));
        if (played.Card.Id == "SIC_EM")
            probes.Add(played.Card);
        // Later plays this turn show the marks a card left on the rival, Hang's
        // doubling, and the Blade's replays.
        var attack = EffectCard(library, card => !card.IsSkill && card.Effects.Count == 1 && Has(card, EffectKind.Attack));
        switch (played.Card.Id)
        {
            case "OBLIVION" or "STRANGLE":
                probes.Add(attack);
                break;
            case "HANG":
                probes.Add(played.Card);
                break;
            case "SWORD_SAGE":
                probes.Add(EffectCard(library, card => Has(card, EffectKind.Forge)));
                probes.Add(library.Get("SOVEREIGN_BLADE")?.Card);
                break;
            case "CONQUEROR":
                probes.Add(library.Get("SOVEREIGN_BLADE")?.Card);
                break;
        }
        // Arrow powers and marks: shoot (lodges the arrow), then three hits bring it back.
        if (played.Card.Id == "DISLIKE_YOU" || powers.Any(power => power is MegaCrit.Sts2.Core.Models.Powers.QuietusPower or
                MegaCrit.Sts2.Core.Models.Powers.SerratedArrowsPower) || Hears("AfterArrowImpaled") || Hears("AfterArrowDislodged"))
            probes.Add(EffectCard(library, card => Has(card, EffectKind.Shoot)));
        if (Hears("AfterArrowDislodged") || powers.Any(power => power is MegaCrit.Sts2.Core.Models.Powers.SerratedArrowsPower))
            probes.AddRange([attack, attack, attack]);
        // Own Osty HP loss (Necro Mastery).
        if (Hears("AfterCurrentHpChanged"))
            probes.Add(EffectCard(library, card => Has(card, EffectKind.SacrificeOsty)) ?? library.Get("BONE_SHARDS")?.Card);
        return probes.OfType<DuelCard>();
    }

    // A pile card that listens (Stomp, Pinpoint, Flatten, Melancholy ...): a
    // fresh copy waits in hand while effect-path probes cause the events it
    // hears; its native cost before and after is the evidence.
    private static async Task<bool> ListenerProbe(ArenaScreen session, CardLibrary library, DuelCombatRoom room, Duel duel,
        PlayerSide me, CardEntry entry, SweepRow row)
    {
        var type = entry.Model.GetType();
        bool Hears(params string[] hooks) => NativePowerHost.Overrides(type, hooks);
        if (!Hears([.. NativePowerHost.CardHooks]) || !duel.AddToHand(me, entry.Card))
            return true;
        session.Render("");
        await Frames(session.screen, 1);
        var copy = room.LocalPlayer.PlayerCombatState!.Hand.Cards.LastOrDefault();
        if (copy?.Id.Entry != entry.Card.Id)
            return true;
        int Cost() => copy.EnergyCost.GetWithModifiers(CostModifiers.All);
        var start = Cost();
        var probes = new List<DuelCard?>();
        if (Hears("BeforeCardPlayed", "AfterCardPlayed", "AfterCardPlayedLate"))
        {
            probes.Add(EffectCard(library, card => !card.IsSkill && card.Effects.Count == 1 && Has(card, EffectKind.Attack)));
            probes.Add(EffectCard(library, card => card.IsSkill && card.Effects.Count == 1 && Has(card, EffectKind.Block)));
        }
        if (Hears("AfterAttack"))
            probes.Add(EffectCard(library, card => Has(card, EffectKind.OstyAttack)));
        if (Hears("BeforeCardPlayed", "AfterCardPlayed", "AfterCardPlayedLate"))
            probes.Add(EffectCard(library, card => card.Ethereal));
        // No effect-path card sacrifices Osty; Bone Shards kills it natively.
        if (Hears("AfterDeath"))
            probes.Add(EffectCard(library, card => Has(card, EffectKind.SacrificeOsty)) ?? library.Get("BONE_SHARDS")?.Card);
        if (Hears("AfterArrowShot"))
            probes.Add(EffectCard(library, card => Has(card, EffectKind.Shoot)));
        foreach (var probe in probes.OfType<DuelCard>())
            if (!await SweepFollowup(session, room, duel, me, row, probe))
                return false;
        row.Followup += $"; listener copy cost {start}->{Cost()} in {copy.Pile?.Type.ToString() ?? "none"}";
        return true;
    }

    private static async Task<bool> SweepFollowup(ArenaScreen session, DuelCombatRoom room, Duel duel, PlayerSide me,
        SweepRow row, DuelCard? probe = null)
    {
        row.Stage = probe is null ? "follow-up play" : $"probe play {probe.Id}";
        if (probe is not null && !duel.AddToHand(me, probe))
        {
            row.Followup += $"; probe {probe.Id} not added";
            return true;
        }
        duel.SetResourcesForTesting(me, 3, probe?.StarCost ?? 0);
        session.Render("");
        await Frames(session.screen, 1);
        var view = duel.View(me);
        var hand = room.LocalPlayer.PlayerCombatState!.Hand.Cards;
        var playable = Enumerable.Range(0, Math.Min(hand.Count, view.Hand.Count))
            .Where(index => (probe is not null || !view.Hand[index].NativePlay) && duel.UnplayableReason(me, index) is null)
            .ToArray();
        // Event powers hear the duel's own Block and draws; prefer a card that causes them.
        var index = probe is not null ? playable.LastOrDefault(index => view.Hand[index].Id == probe.Id, -1) :
            NativePowerHost.ObservesEvents(room)
            ? playable.OrderByDescending(index => view.Hand[index].Effects
                .Count(effect => effect.Kind is EffectKind.Block or EffectKind.Draw)).FirstOrDefault(-1)
            : playable.FirstOrDefault(-1);
        if (index < 0)
        {
            row.Followup += probe is null ? "no effect-path card to play" : $"; probe {probe.Id} not playable";
            return true;
        }
        var model = hand[index];
        var routed = view.Hand[index].NativeCapable && NativePowerHost.ModifiesPlays(room);
        var before = duel.View(me);
        session.lastNativeResult = null;
        var target = model.TargetType == TargetType.AnyEnemy ? room.RivalPlayer.Creature : null;
        if (!model.TryManualPlay(target))
        {
            row.Fail($"follow-up {model.Id.Entry} was rejected");
            return false;
        }
        var clock = Stopwatch.StartNew();
        while ((session.combatInput?.PlayingNative == true || session.lastNativeResult is null) &&
               clock.Elapsed.TotalSeconds < SweepWaitSeconds)
            await Frames(session.screen, 1);
        if (session.lastNativeResult is not { Success: true })
        {
            row.Fail($"follow-up {model.Id.Entry} did not complete: {session.lastNativeResult?.Message ?? "timeout"}");
            return false;
        }
        await Frames(session.screen, 2);
        var after = duel.View(me);
        row.Followup += $"{(probe is null ? "" : "; probe ")}{model.Id.Entry}{(routed ? " (native)" : "")}: block {before.Block}->{after.Block}, planned {before.PlannedDamage}->" +
            $"{after.PlannedDamage}, energy {before.Energy}->{after.Energy}, hand {before.Hand.Count}->{after.Hand.Count}, " +
            StatDelta(before, after);
        var nativeHand = room.LocalPlayer.PlayerCombatState!.Hand.Cards.Select(card => card.Id.Entry);
        if (!nativeHand.SequenceEqual(after.Hand.Select(card => card.Id)))
        {
            row.Fail("native hand differs from the duel hand after the follow-up play");
            return false;
        }
        if (NativePowerHost.Failures.Count > 0)
        {
            row.Fail("hosted power hook failed: " + string.Join("; ", NativePowerHost.Failures));
            return false;
        }
        return true;
    }

    private static async Task SweepCard(ArenaScreen session, CardLibrary library, CardEntry entry, bool clash, SweepRow row)
    {
        var arena = session.screen;
        var character = library.Characters.FirstOrDefault(model => ReferenceEquals(model.CardPool, entry.Model.Pool))
            ?? library.Characters.First(model => model.Id.Entry == "IRONCLAD");
        row.Character = character.Id.Entry;
        row.Stage = "character selection";
        row.Stage = "combat start";
        await session.Restart(character, Character(library, character.Id.Entry == "SILENT" ? "IRONCLAD" : "SILENT"));
        await Frames(arena, 3);
        await WaitForPresentation(arena);
        row.Stage = "dev picker";
        var duel = session.duel ?? throw new InvalidOperationException("Combat did not start.");
        var room = session.combatRoom!;
        var me = session.side;
        var them = Other(me);

        // X-cost cards get 3 so X is meaningful; the check below expects all of it spent.
        duel.SetResourcesForTesting(me, Math.Max(entry.Card.Cost, entry.Card.XCost ? 3 : 0),
            Math.Max(entry.Card.StarCost, entry.Card.XStarCost ? 3 : 0));
        session.Render("");
        await Frames(arena, 1);
        Press(arena, "SpawnCards");
        var picker = arena.FindChild("CardPicker", true, false) as AcceptDialog
            ?? throw new InvalidOperationException("Spawn Cards did not open the picker.");
        var search = picker.FindChild("SearchCards", true, false) as LineEdit
            ?? throw new InvalidOperationException("Picker has no search input.");
        search.Text = entry.Card.Id;
        search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
        picker.EmitSignal(AcceptDialog.SignalName.Confirmed);
        await Frames(arena, 2);
        var model = room.LocalPlayer.PlayerCombatState!.Hand.Cards.LastOrDefault();
        if (model?.Id.Entry != entry.Card.Id)
        {
            row.Fail("dev picker did not add the card to the native hand");
            return;
        }

        // Kill riders: a rival at 1 HP dies to the card's hit at clash two.
        if (NativeCardAdmission.KillRewardOf(model) is not null || entry.Card.Id is "TIMBER" or "ECHOING_SLASH")
        {
            duel.SetHealthForTesting(them, 1);
            session.Render("");
            await Frames(arena, 1);
            row.Followup += "; rival at 1 HP";
        }
        // Enthralled in hand forbids playing other cards, effect-path ones too.
        if (entry.Card.Id == "ENTHRALLED")
        {
            var other = room.LocalPlayer.PlayerCombatState!.Hand.Cards.FirstOrDefault(card => card != model &&
                !card.Keywords.Contains(CardKeyword.Unplayable));
            if (other is null || other.CanPlay(out _, out _))
            {
                row.Fail($"Enthralled did not block {other?.Id.Entry ?? "another card"}");
                return;
            }
            row.Followup += $"; blocks {other.Id.Entry}";
        }
        var before = duel.View(me);
        var rivalBefore = duel.View(them);
        var rivalHp = room.RivalPlayer.Creature.CurrentHp;
        var rivalBlock = room.RivalPlayer.Creature.Block;
        session.lastNativeResult = null;
        if (!model.CanPlay(out var reason, out _))
        {
            row.Status = "SKIP";
            row.Detail = $"not playable in a fresh duel ({reason})";
            return;
        }
        row.Stage = "card play";
        NativeDuelExecution.LostRivalPowers.Clear();
        NativePowerHost.Failures.Clear();
        AutoPlays.Clear();
        var target = model.TargetType == TargetType.AnyEnemy ? room.RivalPlayer.Creature : null;
        if (!model.TryManualPlay(target))
        {
            row.Fail("hand dispatch rejected the play");
            return;
        }

        var clock = Stopwatch.StartNew();
        while ((session.combatInput?.PlayingNative == true || session.lastNativeResult is null) &&
               clock.Elapsed.TotalSeconds < SweepWaitSeconds)
            await Frames(arena, 1);
        if (session.combatInput?.PlayingNative == true || session.lastNativeResult is null)
        {
            row.Fail($"play did not complete within {SweepWaitSeconds}s (waiting on a choice or hook?)");
            return;
        }
        if (!session.lastNativeResult.Success)
        {
            row.Fail("play failed: " + session.lastNativeResult.Message);
            return;
        }
        if (NativeDuelExecution.LostRivalPowers.Count > 0)
        {
            row.Fail("rival power deferred as a native payload: " +
                string.Join(", ", NativeDuelExecution.LostRivalPowers));
            return;
        }
        await Frames(arena, 2);
        // A play that ends its owner's turn (Void Form) hands over to the rival;
        // nothing more is played this turn.
        await WaitForPresentation(arena);
        var endedTurn = duel.View(me).Locked;
        if (endedTurn)
            row.Followup += "turn ended by the play";

        var after = duel.View(me);
        var rivalAfter = duel.View(them);
        row.Energy = $"{before.Energy}->{after.Energy}";
        row.Planned = after.PlannedDamage;
        row.Stats = "plan " + StatDelta(before, after) +
            (before.Block != after.Block || before.Shield != after.Shield
                ? $" block {before.Block}->{after.Block} osty {before.Shield}->{after.Shield}" : "");
        if (rivalAfter.Health != rivalBefore.Health || room.RivalPlayer.Creature.CurrentHp != rivalHp)
        {
            row.Fail($"planning changed the rival's HP ({rivalBefore.Health}->{rivalAfter.Health}, native {rivalHp}->{room.RivalPlayer.Creature.CurrentHp})");
            return;
        }
        if (rivalAfter.Block != rivalBefore.Block || room.RivalPlayer.Creature.Block != rivalBlock)
        {
            row.Fail("planning changed the rival's Block");
            return;
        }
        var owned = after.Hand.Concat(duel.DrawOrder(me)).Concat(duel.InspectDiscardPile(me))
            .Concat(duel.InspectExhaustPile(me)).ToArray();
        var duplicates = owned.GroupBy(card => card.InstanceId).Where(group => group.Count() > 1)
            .Select(group => group.First().Id).ToArray();
        if (duplicates.Length > 0)
        {
            row.Fail("duplicate card instances: " + string.Join(",", duplicates));
            return;
        }
        var nativeHand = room.LocalPlayer.PlayerCombatState!.Hand.Cards.Select(card => card.Id.Entry);
        if (!endedTurn && !nativeHand.SequenceEqual(after.Hand.Select(card => card.Id)))
        {
            row.Fail("native hand differs from the duel hand after the play");
            return;
        }
        if (entry.Card.XCost && after.Energy != 0 || entry.Card.XStarCost && after.Stars != 0)
        {
            row.Fail($"X cost left resources unspent (energy {after.Energy}, stars {after.Stars})");
            return;
        }
        if ((entry.Card.XCost || entry.Card.XStarCost) && entry.Model.Type == CardType.Attack && after.PlannedDamage == 0)
        {
            row.Fail("X attack with X=3 queued no damage");
            return;
        }
        // Every unmodeled power on the creature, including duel-resolved ones.
        row.Hosted = string.Join(" ", room.LocalPlayer.Creature.Powers.Where(power => !NativeCardAdmission.IsModeledPower(power))
            .Select(power => $"{power.Id.Entry}:{power.Amount}"));
        if (!endedTurn && (NativePowerHost.ReactsToCardPlays(room) || NativePowerHost.ModifiesPlays(room) ||
             NativePowerHost.ObservesEvents(room)) &&
            !await SweepFollowup(session, room, duel, me, row))
            return;
        if (!clash)
            return;

        if (!endedTurn && NativePowerHost.ObservesEvents(room) && EventProbe(library, room) is { } probe &&
            !await SweepFollowup(session, room, duel, me, row, probe))
            return;
        // An ethereal card for event powers to hear exhausted at the flush.
        if (!endedTurn && NativePowerHost.ObservesEvents(room) && library.Get("DAZED") is { } dazed &&
            duel.AddToHand(me, dazed.Card))
        {
            session.Render("");
            await Frames(session.screen, 1);
            row.Followup += "; +DAZED";
        }

        // A card the play enchanted (Blade of Ink's Inky Shivs) plays natively.
        if (!endedTurn && room.LocalPlayer.PlayerCombatState!.Hand.Cards.LastOrDefault(card => card.Enchantment is not null) is { } enchanted)
        {
            row.Stage = $"enchanted play {enchanted.Id.Entry}";
            duel.SetResourcesForTesting(me, 3, 0);
            session.Render("");
            await Frames(arena, 1);
            var ahead = duel.View(me);
            session.lastNativeResult = null;
            var aim = enchanted.TargetType == TargetType.AnyEnemy ? room.RivalPlayer.Creature : null;
            if (!enchanted.TryManualPlay(aim))
            {
                row.Fail($"enchanted {enchanted.Id.Entry} was rejected");
                return;
            }
            var waited = Stopwatch.StartNew();
            while ((session.combatInput?.PlayingNative == true || session.lastNativeResult is null) &&
                   waited.Elapsed.TotalSeconds < SweepWaitSeconds)
                await Frames(arena, 1);
            if (session.lastNativeResult is not { Success: true })
            {
                row.Fail($"enchanted {enchanted.Id.Entry} did not complete: {session.lastNativeResult?.Message ?? "timeout"}");
                return;
            }
            var behind = duel.View(me);
            row.Followup += $"; enchanted {enchanted.Id.Entry} ({enchanted.Enchantment!.Id.Entry}): planned {ahead.PlannedDamage}->" +
                $"{behind.PlannedDamage}, weak {ahead.WeakAppliedThisRound}->{behind.WeakAppliedThisRound}";
        }
        foreach (var reaction in endedTurn ? Array.Empty<DuelCard>() : ReactionProbes(library, room, entry).ToArray())
            if (!await SweepFollowup(session, room, duel, me, row, reaction))
                return;
        if (!endedTurn && !await ListenerProbe(session, library, room, duel, me, entry, row))
            return;
        // Encore's extra play is used by the follow-up: nothing else may be played this turn.
        if (entry.Card.Id == "ENCORE")
        {
            duel.SetResourcesForTesting(me, 3, 0);
            session.Render("");
            await Frames(arena, 1);
            var second = room.LocalPlayer.PlayerCombatState!.Hand.Cards.FirstOrDefault(card =>
                !card.Keywords.Contains(CardKeyword.Unplayable));
            if (second is null || second.CanPlay(out var refusal, out _))
            {
                row.Fail($"Encore did not block a second play ({second?.Id.Entry ?? "empty hand"})");
                return;
            }
            row.Followup += $"; blocks {second.Id.Entry} ({refusal})";
        }

        // Powers that hear clash damage (or change it) need some: both sides
        // queue an effect-path attack now, which lands at clash two; the rival
        // attacks again in round two (landing at clash three).
        var strike = !endedTurn && room.LocalPlayer.Creature.Powers.Any(power =>
                NativePowerHost.Overrides(power.GetType(), NativePowerHost.ClashHooks) ||
                power is MegaCrit.Sts2.Core.Models.Powers.CrueltyPower)
            ? EffectCard(library, card => card.Effects.Count == 1 && Has(card, EffectKind.Attack) && card.Cost <= 2) : null;
        void RivalStrike()
        {
            duel.SetResourcesForTesting(them, strike!.Cost, 0);
            var rivalPlay = duel.AddToHand(them, strike) ? duel.Play(them, duel.View(them).Hand.Count - 1) : null;
            row.Followup += $"; rival r{duel.Round} {strike.Id} {(rivalPlay?.Success == true ? "queued" : "not queued: " + rivalPlay?.Message)}";
        }
        if (strike is not null)
        {
            if (!await SweepFollowup(session, room, duel, me, row, strike))
                return;
            RivalStrike();
        }

        var ownerLast = System.Environment.GetEnvironmentVariable("STSPVP_SWEEP_OWNER_LAST") == "1";
        // A turn-end-in-hand card (Beckon, Toxic): a copy stays in hand through the turn end.
        if (entry.Model.HasTurnEndInHandEffect && duel.AddToHand(me, entry.Card))
        {
            session.Render("");
            await Frames(arena, 1);
            row.Followup += $"; copy kept in hand (hp {duel.View(me).Health})";
        }
        // Opening offense lands after both players lock round two.
        for (var turn = 0; turn < 4 && duel.Outcome == DuelOutcome.InProgress; turn++)
        {
            row.Stage = $"clash end-turn {turn + 1} (round {duel.Round})";
            // STSPVP_SWEEP_OWNER_LAST=1: the rival takes round two first, so the
            // card's owner ends last and hears clash two right after its playback.
            if (ownerLast && turn == 2 && session.side == me && !duel.View(them).Locked)
            {
                Press(arena, $"Perspective{(int)them + 1}");
                await WaitForPresentation(arena);
                row.Followup += "; owner last";
            }
            if (strike is not null && duel.Round == 2 && !duel.View(them).Locked && !row.Followup.Contains("rival r2"))
                RivalStrike();
            await EndNativeTurn(session);
            // My round start after the post-clash and turn-start hooks: hand size,
            // energy, Block, and what each side has announced for the next clash.
            if (session.side == me && duel.View(me) is { Locked: false } mine)
            {
                var rivalView = duel.View(them);
                row.Stats += $"; r{duel.Round} hp {mine.Health} hand {mine.Hand.Count} energy {mine.Energy} block {mine.Block} vigor {mine.Vigor}" +
                    $" shield {mine.Shield} sent [{string.Join(",", rivalView.IncomingHits)}]{(rivalView.IncomingDebuff ? "+debuff" : "")}" +
                    $" poison>{mine.ProjectedOpponentPoison} doom>{mine.ProjectedOpponentDoom}" +
                    $" rivalpoison {rivalView.IncomingPoison} taken [{string.Join(",", mine.IncomingHits)}]";
                // Rival debuffs the duel resolves (Debilitate, Hang) and cards a cost power makes free (Void Form).
                if (rivalView.Debilitate > 0 || rivalView.Hang > 0)
                    row.Stats += $" rival debilitate {rivalView.Debilitate} hang {rivalView.Hang}";
                var free = session.combatRoom!.LocalPlayer.PlayerCombatState!.Hand.Cards
                    .Count(card => card.EnergyCost.GetWithModifiers(CostModifiers.None) > 0 && card.EnergyCost.GetWithModifiers(CostModifiers.All) == 0);
                if (free > 0)
                    row.Stats += $" free {free}";
            }
            // What the opponent's room shows of our hosted powers (public from the next round).
            if (session.side == them && row.Hosted.Length > 0 && session.combatRoom is { } other)
                row.Hosted += $" seen@r{duel.Round}:" + string.Join(",", other.RivalPlayer.Creature.Powers
                    .Where(power => !NativeCardAdmission.IsModeledPower(power) && power is not MegaCrit.Sts2.Core.Models.Powers.ImpaledPower)
                    .Select(power => $"{power.Id.Entry}:{power.Amount}"));
            if (NativePowerHost.Failures.Count > 0)
            {
                row.Fail("hosted power hook failed: " + string.Join("; ", NativePowerHost.Failures));
                return;
            }
            if (NativeDuelExecution.LostRivalPowers.Count > 0)
            {
                row.Fail("hosted power deferred a rival payload: " + string.Join(", ", NativeDuelExecution.LostRivalPowers));
                return;
            }
        }
        var rivalFinal = duel.View(them);
        var mineFinal = duel.View(me);
        row.Stats += "; end " + StatDelta(before, mineFinal) + "; rival end " + StatDelta(rivalBefore, rivalFinal) +
            $"; maxhp {before.MaxHealth}->{mineFinal.MaxHealth} gold {mineFinal.Gold} stars {mineFinal.Stars}" +
            (mineFinal.CardRewards > 0 ? $" card rewards {mineFinal.CardRewards}" : "") +
            (mineFinal.Potions.Count > 0 ? $" potions [{string.Join(",", mineFinal.Potions)}]" : "");
        if (row.Hosted.Length > 0)
            row.Hosted += " -> " + string.Join(" ", NativePowerHost.Hosted(session.perspectives[me])
                .Select(power => $"{power.Id.Entry}:{power.Amount}"));
        row.RivalLoss = rivalBefore.Health - rivalFinal.Health;
        if (duel.Outcome != DuelOutcome.InProgress)
            row.Stats += $"; outcome {duel.Outcome}";
        if (AutoPlays.Count > 0)
            row.Followup += "; auto " + string.Join(" ", AutoPlays);
        if (duel.Outcome == DuelOutcome.InProgress && duel.Round != 3)
            row.Fail($"clash rounds did not advance (round {duel.Round})");
        else if (row.Planned > 0 && row.RivalLoss == 0)
            row.Warn($"planned {row.Planned} damage but the rival lost no HP");
    }
}
