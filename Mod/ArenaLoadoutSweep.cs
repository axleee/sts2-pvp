using System.Diagnostics;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>
/// Loadout sweep (STSPVP_SWEEP=loadout): one practice duel per enchantment (and, as they are
/// wired, per relic and potion) built from a Blitz-style loadout, through the same arena, native
/// rooms and hand dispatch a real duel uses. Each item's effect is checked where it is visible in
/// the plan, then both sides end two rounds so its turn-end and clash hooks run. Writes one TSV
/// row per item to STSPVP_SWEEP_REPORT. STSPVP_SWEEP_ITEMS limits the run to a comma-separated id
/// list; STSPVP_SWEEP_KINDS to a comma-separated list of kinds (enchantment).
/// </summary>
internal sealed partial class ArenaScreen
{
    internal static void RunLoadoutSweep(Control parent) => Callable.From((Action)(async () =>
    {
        var rows = new List<string> { "kind\tid\tcharacter\tstatus\tdetail\tcard\tstats" };
        int pass = 0, warn = 0, fail = 0, skip = 0;
        try
        {
            var library = BlitzMatch.Library;
            var only = Split("STSPVP_SWEEP_ITEMS");
            var kinds = Split("STSPVP_SWEEP_KINDS") ?? ["enchantment"];
            testSeed = int.TryParse(System.Environment.GetEnvironmentVariable("STSPVP_SWEEP_SEED"), out var seed) ? seed : 1;
            var items = new List<(string Kind, string Id, Func<ArenaScreen, SweepRow, Task> Run)>();
            if (kinds.Contains("enchantment"))
                items.AddRange(ModelDb.DebugEnchantments.Where(model => !model.GetType().Name.StartsWith("Deprecated") &&
                        model.GetType().Namespace?.EndsWith("Mocks") != true)
                    .OrderBy(model => model.Id.Entry, StringComparer.Ordinal)
                    .Select(model => ("enchantment", model.Id.Entry,
                        (Func<ArenaScreen, SweepRow, Task>)((session, row) => SweepEnchantment(session, library, model, row)))));
            if (kinds.Contains("relic"))
                items.AddRange(ModelDb.AllRelics.GroupBy(model => model.Id.Entry).Select(group => group.First())
                    .OrderBy(model => model.Id.Entry, StringComparer.Ordinal)
                    .Select(model => ("relic", model.Id.Entry,
                        (Func<ArenaScreen, SweepRow, Task>)((session, row) => SweepRelic(session, library, model, row)))));
            if (kinds.Contains("potion"))
                items.AddRange(ModelDb.AllPotions.GroupBy(model => model.Id.Entry).Select(group => group.First())
                    .OrderBy(model => model.Id.Entry, StringComparer.Ordinal)
                    .Select(model => ("potion", model.Id.Entry,
                        (Func<ArenaScreen, SweepRow, Task>)((session, row) => SweepPotion(session, library, model, row)))));
            items = Shard(items.Where(item => only is null || only.Contains(item.Id))).ToList();
            relicBaselines.Clear();
            var ironclad = Character(library, "IRONCLAD");
            var session = Open(parent, ironclad, Character(library, "SILENT"), cards: library)
                ?? throw new InvalidOperationException("The arena did not open.");
            await Frames(parent, 3);
            await WaitForPresentation(parent);
            NativeChoiceAutoPick.Enabled = true;
            GD.Print($"[PvP Test] LOADOUT SWEEP START: {items.Count} items ({string.Join(",", kinds)}), seed {testSeed}");
            if (kinds.Contains("relic"))
            {
                var relics = ModelDb.AllRelics.GroupBy(model => model.Id.Entry).Select(group => group.First()).ToArray();
                var gapped = relics.Where(model => NativeRelicAdmission.Gap(model.GetType()) is not null).ToArray();
                GD.Print($"[PvP Test] RELIC CENSUS: {relics.Length} relics; " +
                    $"{relics.Count(model => NativeRelicAdmission.Gap(model.GetType()) is null && NativeRelicAdmission.ActsInCombat(model.GetType()))} act in duels, " +
                    $"{relics.Count(model => !NativeRelicAdmission.ActsInCombat(model.GetType()) && NativeRelicAdmission.Gap(model.GetType()) is null)} have no combat effect, " +
                    $"{gapped.Length} inactive");
                foreach (var group in gapped.GroupBy(model => NativeRelicAdmission.Gap(model.GetType())!).OrderByDescending(group => group.Count()))
                    GD.Print($"[PvP Test] RELIC GAP {group.Count()}x {group.Key}: {string.Join(",", group.Select(model => model.Id.Entry))}");
            }
            foreach (var (kind, id, run) in items)
            {
                var row = new SweepRow(id);
                try
                {
                    var work = run(session, row);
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
                NativeChoiceAutoPick.Picks.Clear();
                switch (row.Status)
                {
                    case "PASS": pass++; break;
                    case "WARN": warn++; break;
                    case "SKIP": skip++; break;
                    default: fail++; break;
                }
                rows.Add(string.Join('\t', kind, id, row.Character, row.Status, row.Detail.Replace('\t', ' '), row.Followup, row.Stats));
                GD.Print($"[PvP Test] LOADOUT SWEEP {row.Status} {kind} {id}: {row.Detail} | {row.Followup} | {row.Stats}");
            }
            GD.Print($"[PvP Test] LOADOUT SWEEP DONE: {pass} pass, {warn} warn, {fail} fail, {skip} skip of {items.Count}");
        }
        catch (Exception error)
        {
            GD.PushError($"[PvP Test] LOADOUT SWEEP ABORT: {error}");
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

    private static HashSet<string>? Split(string variable) =>
        System.Environment.GetEnvironmentVariable(variable)?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    // A plain loadout of five copies of one card (enchanted when given) for the sweep's own side.
    private static BlitzLoadout SweepLoadout(CharacterModel character, IEnumerable<BlitzCard> deck,
        IReadOnlyList<string>? relics = null, IReadOnlyList<string>? potions = null) =>
        new(character.Id.Entry, 80, 80, deck.ToArray(), relics ?? [], potions ?? []);

    // A character's round-one state without the swept relic (its starter deck and starter relic).
    private static readonly Dictionary<string, string> relicBaselines = [];

    private static string Opening(PlayerView view, PlayerView rival) =>
        $"hand {view.Hand.Count} energy {view.Energy} block {view.Block} str {view.Strength} dex {view.Dexterity} " +
        $"focus {view.Focus} thorns {view.Thorns} stars {view.Stars} aim {view.Aim} osty {view.Shield} " +
        $"orbs {view.Orbs.Count} vigor {view.Vigor} buffer {view.Buffer} intangible {view.Intangible} " +
        $"hp {view.Health}/{view.MaxHealth} planned {view.PlannedDamage} rivaldebuff {(rival.IncomingDebuff ? 1 : 0)} " +
        $"hosted {string.Join(",", view.HostedPowers.Select(power => $"{power.Id}:{power.Amount}"))}";

    // Starts a duel from the loadout and waits for its first turn-start hooks.
    private static async Task<(Duel Duel, PlayerSide Me)> StartLoadoutDuel(ArenaScreen session, CardLibrary library,
        CharacterModel character, BlitzLoadout loadout, string rival = "SILENT")
    {
        await session.Restart(character, Character(library, rival == character.Id.Entry ? "IRONCLAD" : rival),
            firstRun: loadout);
        var arena = session.screen;
        await Frames(arena, 3);
        await WaitForPresentation(arena);
        // The combat-start and turn-start hooks run once the room is shown.
        for (var frame = 0; frame < 900 && (session.combatInput?.Idle != true || session.transitioning ||
                 session.duel?.NativeTransactionOpen == true); frame++)
            await Frames(arena, 1);
        await Frames(arena, 45);
        var duel = session.duel ?? throw new InvalidOperationException("Combat did not start.");
        return (duel, session.side);
    }

    // Plays cards from the hand while energy lasts (at most six plays), so card-play relics react.
    private static async Task<int> PlayHand(ArenaScreen session, SweepRow row)
    {
        var arena = session.screen;
        var played = 0;
        for (var attempt = 0; attempt < 6; attempt++)
        {
            var room = session.combatRoom!;
            var card = room.LocalPlayer.PlayerCombatState!.Hand.Cards.FirstOrDefault(card => card.CanPlay(out _, out _));
            if (card is null || session.duel?.View(session.side).Locked != false)
                break;
            session.lastNativeResult = null;
            var target = card.TargetType == TargetType.AnyEnemy ? room.RivalPlayer.Creature : null;
            if (!card.TryManualPlay(target))
                break;
            var clock = Stopwatch.StartNew();
            while ((session.combatInput?.PlayingNative == true || session.lastNativeResult is null) &&
                   clock.Elapsed.TotalSeconds < SweepWaitSeconds)
                await Frames(arena, 1);
            if (session.lastNativeResult is not { Success: true })
            {
                row.Fail($"play of {card.Id.Entry} failed: {session.lastNativeResult?.Message ?? "no result"}");
                return played;
            }
            played++;
            await Frames(arena, 2);
            await WaitForPresentation(arena);
        }
        return played;
    }

    private static async Task SweepRelic(ArenaScreen session, CardLibrary library, RelicModel relic, SweepRow row)
    {
        var id = relic.Id.Entry;
        var type = relic.GetType();
        if (NativeRelicAdmission.ModeledStarters.ContainsKey(id))
        {
            row.Status = "SKIP";
            row.Detail = "starter relic modeled by the duel setup";
            return;
        }
        if (NativeRelicAdmission.Gap(type) is { } gap)
        {
            row.Status = "SKIP";
            row.Detail = "inactive in duels: " + gap;
            return;
        }
        if (!NativeRelicAdmission.ActsInCombat(type))
        {
            row.Status = "SKIP";
            row.Detail = "no combat effect";
            return;
        }
        var character = library.Characters.FirstOrDefault(model => model.RelicPool.AllRelics.Any(other => other.Id == relic.Id))
            ?? Character(library, "IRONCLAD");
        row.Character = character.Id.Entry;
        var deck = character.StartingDeck.Select(card => new BlitzCard(card.Id.Entry)).ToArray();
        var starters = character.StartingRelics.Select(starter => starter.Id.Entry).ToArray();
        var arena = session.screen;
        row.Stage = "baseline";
        if (!relicBaselines.TryGetValue(character.Id.Entry, out var baseline))
        {
            var (plain, mine) = await StartLoadoutDuel(session, library, character, SweepLoadout(character, deck, starters));
            relicBaselines[character.Id.Entry] = baseline = Opening(plain.View(mine), plain.View(Other(mine)));
        }
        row.Stage = "combat start";
        NativePowerHost.Failures.Clear();
        AutoPlays.Clear();
        var (duel, me) = await StartLoadoutDuel(session, library, character, SweepLoadout(character, deck, [.. starters, id]));
        var room = session.combatRoom!;
        var native = room.LocalPlayer.Relics.FirstOrDefault(model => model.Id.Entry == id);
        if (native is null || !NativeRelicAdmission.Listens(native) && !DuelRelics.Resolved.Contains(id))
        {
            row.Fail("the relic is not in the duel's native room, or does not listen");
            return;
        }
        var opening = Opening(duel.View(me), duel.View(Other(me)));
        var changed = opening.Split(' ').Zip(baseline.Split(' ')).Where(pair => pair.First != pair.Second)
            .Select(pair => pair.First).ToArray();
        row.Followup = changed.Length > 0 ? "opening differs" : "opening same";
        row.Stats = $"base [{baseline}] with [{opening}]";
        if (NativePowerHost.Failures.Count > 0)
        {
            row.Fail("hook failed at the start: " + string.Join("; ", NativePowerHost.Failures));
            return;
        }
        row.Stage = "card plays";
        var plays = await PlayHand(session, row);
        if (row.Status == "FAIL")
            return;
        row.Stats += $"; played {plays}, after [{Opening(duel.View(me), duel.View(Other(me)))}]";
        row.Stage = "turn ends";
        for (var turn = 0; turn < 4 && duel.Outcome == DuelOutcome.InProgress; turn++)
        {
            if (session.side == me && turn == 2)
                await PlayHand(session, row);
            await EndNativeTurn(session);
            if (NativePowerHost.Failures.Count > 0)
            {
                row.Fail("hook failed: " + string.Join("; ", NativePowerHost.Failures));
                return;
            }
        }
        if (duel.Outcome == DuelOutcome.InProgress && duel.Round != 3)
            row.Fail($"the rounds did not advance (round {duel.Round})");
        row.Stats += $"; round 3 [{Opening(duel.View(me), duel.View(Other(me)))}]";
        if (native.Status == MegaCrit.Sts2.Core.Entities.Relics.RelicStatus.Disabled && row.Status == "PASS" &&
            native.GetType().GetProperty("Status")?.DeclaringType == typeof(RelicModel))
            row.Stats += "; shows disabled now (used up?)";
        if (row.Status != "FAIL")
            await RunRelicChecks(session, library, id, row);
    }

    private static async Task SweepPotion(ArenaScreen session, CardLibrary library, PotionModel potion, SweepRow row)
    {
        var id = potion.Id.Entry;
        if (NativePotionAdmission.Gap(potion) is { } gap)
        {
            row.Status = "SKIP";
            row.Detail = "not usable in duels: " + gap;
            return;
        }
        if (NativePotionAdmission.IsAutomatic(potion))
        {
            row.Followup = "automatic";
            await RunRelicChecks(session, library, id, row);
            return;
        }
        var character = library.Characters.FirstOrDefault(model => model.PotionPool.AllPotions.Any(other => other.Id == potion.Id))
            ?? Character(library, "IRONCLAD");
        row.Character = character.Id.Entry;
        var deck = character.StartingDeck.Select(card => new BlitzCard(card.Id.Entry)).ToArray();
        var starters = character.StartingRelics.Select(starter => starter.Id.Entry).ToArray();
        NativePowerHost.Failures.Clear();
        row.Stage = "combat start";
        var (duel, me) = await StartLoadoutDuel(session, library, character, SweepLoadout(character, deck, starters, [id]));
        var arena = session.screen;
        var room = session.combatRoom!;
        var before = duel.View(me);
        if (!before.Potions.SequenceEqual([id]))
        {
            row.Fail($"the duel starts with potions [{string.Join(",", before.Potions)}]");
            return;
        }
        var native = room.LocalPlayer.Potions.FirstOrDefault(model => model.Id.Entry == id);
        if (native is null)
        {
            row.Fail("the potion is not in the native belt");
            return;
        }
        row.Stage = "potion use";
        var rivalBefore = duel.View(Other(me));
        session.lastNativeResult = null;
        var log = DuelInputs.Log.Count;
        native.EnqueueManualUse(native.TargetType == TargetType.AnyEnemy ? room.RivalPlayer.Creature : null);
        if (!DuelInputs.Log.Skip(log).Any(input => input.Kind == DuelInputKind.Potion))
        {
            row.Fail("the use was refused");
            return;
        }
        var clock = Stopwatch.StartNew();
        while ((session.combatInput?.Idle != true || session.lastNativeResult is null) && clock.Elapsed.TotalSeconds < SweepWaitSeconds)
            await Frames(arena, 1);
        if (session.lastNativeResult is not { Success: true })
        {
            row.Fail("use failed: " + (session.lastNativeResult?.Message ?? "no result"));
            return;
        }
        await Frames(arena, 2);
        var after = duel.View(me);
        if (after.Potions.Contains(id) && !room.LocalPlayer.Potions.Any(model => model.Id.Entry == id && model != native))
        {
            row.Fail("the potion is still in the belt");
            return;
        }
        if (room.LocalPlayer.Potions.Contains(native))
        {
            row.Fail("the used potion is still in the native belt");
            return;
        }
        row.Followup = native.TargetType.ToString();
        row.Stats = $"before [{Opening(before, rivalBefore)}] after [{Opening(after, duel.View(Other(me)))}] " +
            $"potions [{string.Join(",", after.Potions)}]";
        row.Stage = "turn ends";
        for (var turn = 0; turn < 4 && duel.Outcome == DuelOutcome.InProgress; turn++)
        {
            await EndNativeTurn(session);
            if (NativePowerHost.Failures.Count > 0)
            {
                row.Fail("hook failed: " + string.Join("; ", NativePowerHost.Failures));
                return;
            }
        }
        if (duel.Outcome == DuelOutcome.InProgress && duel.Round != 3)
            row.Fail($"the rounds did not advance (round {duel.Round})");
        var rivalFinal = duel.View(Other(me));
        row.Stats += $"; rival hp {rivalBefore.Health}->{rivalFinal.Health}";
        if (row.Status != "FAIL")
            await RunRelicChecks(session, library, id, row);
    }

    private static int Sum(DuelCard card, EffectKind kind) =>
        card.Effects.Where(effect => effect.Kind == kind).Sum(effect => effect.Amount * effect.Repeat);

    /// <summary>
    /// A card the enchantment can go on, whose plain play the duel captured (so the enchanted
    /// play has a baseline): starter cards first (Spiral and Goopy need Strike or Defend tags).
    /// </summary>
    private static CardEntry? EnchantableCard(CardLibrary library, EnchantmentModel enchantment)
    {
        var ironclad = Character(library, "IRONCLAD").CardPool.AllCards.Select(card => card.Id).ToHashSet();
        bool Usable(CardEntry entry) =>
            entry.Card is { IsSupported: true, Unplayable: false, XCost: false, XStarCost: false, NativePlay: false, NativeCapable: true } &&
            entry.Card.Cost <= 2 && entry.Card.StarCost == 0 && BlitzMatch.IsDuelCard(entry.Card.Id) &&
            entry.Model.TargetType is TargetType.AnyEnemy or TargetType.Self or TargetType.None;
        bool Fits(CardEntry entry)
        {
            try { return enchantment.CanEnchant(entry.Model.ToMutable()); }
            catch (Exception) { return false; }
        }
        return library.Entries.Where(Usable)
            .OrderBy(entry => entry.Model.Rarity == CardRarity.Basic ? 0 : 1)
            .ThenBy(entry => ironclad.Contains(entry.Model.Id) ? 0 : 1)
            .ThenBy(entry => entry.Card.Id, StringComparer.Ordinal)
            .FirstOrDefault(Fits);
    }

    private static async Task SweepEnchantment(ArenaScreen session, CardLibrary library, EnchantmentModel enchantment, SweepRow row)
    {
        var id = enchantment.Id.Entry;
        row.Stage = "card choice";
        if (EnchantableCard(library, enchantment) is not { } entry)
        {
            row.Status = "SKIP";
            row.Detail = "no captured duel card it can enchant";
            return;
        }
        var character = library.Characters.FirstOrDefault(model => model.CardPool.AllCards.Any(card => card.Id == entry.Model.Id))
            ?? Character(library, "IRONCLAD");
        row.Character = character.Id.Entry;
        row.Followup = entry.Card.Id;
        const int amount = 2;
        // Five enchanted copies and five plain ones, so draws and the draw pile have cards.
        var loadout = SweepLoadout(character, Enumerable.Repeat(new BlitzCard(entry.Card.Id, 0, id, amount), 5)
            .Concat(Enumerable.Repeat(new BlitzCard(entry.Card.Id), 5)));
        row.Stage = "combat start";
        NativePowerHost.Failures.Clear();
        AutoPlays.Clear();
        await session.Restart(character, Character(library, character.Id.Entry == "SILENT" ? "IRONCLAD" : "SILENT"),
            firstRun: loadout);
        var arena = session.screen;
        await Frames(arena, 3);
        await WaitForPresentation(arena);
        var duel = session.duel ?? throw new InvalidOperationException("Combat did not start.");
        var room = session.combatRoom!;
        var me = session.side;
        // The turn-start hooks (and Imbued's auto-play) run after the room is shown.
        await Frames(arena, 30);
        await WaitForPresentation(arena);

        row.Stage = "loadout";
        var spec = library.Card(entry.Card.Id, 0, id, amount);
        var plain = entry.Card;
        var owned = duel.View(me).Hand.Concat(duel.DrawOrder(me)).Concat(duel.InspectDiscardPile(me))
            .Concat(duel.InspectExhaustPile(me)).ToArray();
        if (owned.Length != 10 || owned.Count(card => card.Enchantment == id) != 5)
        {
            row.Fail($"the duel holds {owned.Count(card => card.Enchantment == id)}/{owned.Length} {id} cards");
            return;
        }
        if (!spec.NativePlay)
        {
            row.Fail("the enchanted card does not play natively");
            return;
        }
        var notes = new List<string>();
        if (spec.Retain != plain.Retain) notes.Add($"retain {spec.Retain}");
        if (spec.Innate != plain.Innate) notes.Add($"innate {spec.Innate}");
        if (spec.Exhaust != plain.Exhaust) notes.Add($"exhaust {spec.Exhaust}");
        if (spec.Cost != plain.Cost) notes.Add($"cost {plain.Cost}->{spec.Cost}");
        if (spec.StartsAtBottom) notes.Add("starts at bottom");
        if (spec.TopAfterShuffle) notes.Add("top after shuffle");

        // Imbued: its five auto-plays run with the first turn-start hooks.
        if (spec.StartsAtBottom)
        {
            var waited = Stopwatch.StartNew();
            while (AutoPlays.Count < 5 && waited.Elapsed.TotalSeconds < SweepWaitSeconds)
                await Frames(arena, 1);
            await Frames(arena, 10);
        }
        if (AutoPlays.Count > 0)
            notes.Add("auto " + string.Join(" ", AutoPlays));
        if (enchantment.GetType().Name == "Imbued" && !AutoPlays.Any(play => play.EndsWith(":ok")))
        {
            row.Fail("Imbued did not auto-play at the first turn");
            return;
        }
        // None drawn (or all auto-played): one more enchanted copy in hand to play.
        if (!duel.View(me).Hand.Any(card => card.Enchantment == id) && duel.AddToHand(me, spec))
        {
            session.Render("");
            await Frames(arena, 2);
        }
        var view = duel.View(me);
        var nativeHand = room.LocalPlayer.PlayerCombatState!.Hand.Cards;
        var model = nativeHand.FirstOrDefault(card => card.Enchantment?.Id.Entry == id);
        if (view.Hand.Count > 0 && model is null)
        {
            row.Fail("the native hand cards are not enchanted");
            return;
        }
        if (model is not null)
        {
            row.Stage = "enchanted play";
            duel.SetResourcesForTesting(me, Math.Max(spec.Cost, 3), 0);
            session.Render("");
            await Frames(arena, 1);
            var before = duel.View(me);
            session.lastNativeResult = null;
            var target = model.TargetType == TargetType.AnyEnemy ? room.RivalPlayer.Creature : null;
            if (!model.TryManualPlay(target))
            {
                row.Fail("hand dispatch rejected the enchanted play");
                return;
            }
            var clock = Stopwatch.StartNew();
            while ((session.combatInput?.PlayingNative == true || session.lastNativeResult is null) &&
                   clock.Elapsed.TotalSeconds < SweepWaitSeconds)
                await Frames(arena, 1);
            if (session.lastNativeResult is not { Success: true } played)
            {
                row.Fail("enchanted play failed: " + (session.lastNativeResult?.Message ?? "no result"));
                return;
            }
            await Frames(arena, 2);
            var after = duel.View(me);
            var rival = duel.View(Other(me));
            var damage = after.PlannedDamage - before.PlannedDamage;
            var block = after.Block - before.Block;
            notes.Add($"plain dmg {Sum(plain, EffectKind.Attack)} block {Sum(plain, EffectKind.Block)}; " +
                $"played dmg {damage} block {block} energy {before.Energy}->{after.Energy} hand {before.Hand.Count}->{after.Hand.Count} " +
                $"hp {before.Health}->{after.Health}{(rival.IncomingDebuff || after.WeakAppliedThisRound > 0 ? " +debuff" : "")}");
            // What each enchantment visibly changes in a plan.
            string? wrong = enchantment.GetType().Name switch
            {
                "Sharp" or "Vigorous" or "TezcatarasEmber" or "Corrupted" when damage <= Sum(plain, EffectKind.Attack) =>
                    "no extra damage",
                "Nimble" or "Adroit" when block <= Sum(plain, EffectKind.Block) => "no extra Block",
                "Spiral" or "Glam" when damage + block < 2 * (Sum(plain, EffectKind.Attack) + Sum(plain, EffectKind.Block)) =>
                    "not played twice",
                "Sown" when after.Energy != before.Energy - spec.Cost + amount => "no energy",
                "Swift" when after.Hand.Count != before.Hand.Count - 1 + amount && duel.DrawOrder(me).Count + duel.InspectDiscardPile(me).Count > 0 =>
                    "no draw",
                "Corrupted" when after.Health != before.Health - 2 => "no HP loss",
                "Inky" when after.WeakAppliedThisRound <= before.WeakAppliedThisRound && !rival.IncomingDebuff => "no Weak",
                _ => null
            };
            if (wrong is not null)
            {
                row.Fail($"{wrong} ({string.Join("; ", notes)})");
                return;
            }
        }
        else
            notes.Add("no enchanted card left in hand to play");

        row.Stage = "turn ends";
        for (var turn = 0; turn < 4 && duel.Outcome == DuelOutcome.InProgress; turn++)
        {
            await EndNativeTurn(session);
            if (NativePowerHost.Failures.Count > 0)
            {
                row.Fail("hook failed: " + string.Join("; ", NativePowerHost.Failures));
                return;
            }
        }
        if (duel.Outcome == DuelOutcome.InProgress && duel.Round != 3)
            row.Fail($"the rounds did not advance (round {duel.Round})");
        row.Stats = string.Join("; ", notes);
    }
}
