using System.Diagnostics;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>
/// The loadout sweep's scripted checks: for relics and potions whose duel timing the mod handles
/// itself, a fresh duel plays the cards that should trigger them (through the native hand, as a
/// player would) and compares the result with the item's text.
/// </summary>
internal sealed partial class ArenaScreen
{
    private sealed class RelicBench(ArenaScreen session, CardLibrary library, Duel duel, PlayerSide me)
    {
        internal readonly Duel Duel = duel;
        internal readonly PlayerSide Me = me;
        internal PlayerView View => Duel.View(Me);
        internal PlayerView Rival => Duel.View(Other(Me));
        internal DuelCombatRoom Room => session.combatRoom!;
        internal T Relic<T>() where T : RelicModel => Room.LocalPlayer.Relics.OfType<T>().First();

        internal static void Expect(object? expected, object? actual, string what)
        {
            if (!Equals(expected, actual))
                throw new InvalidOperationException($"{what}: expected {expected}, got {actual}");
        }

        /// <summary>The acting side gets the card with energy for it, and plays it from its hand.</summary>
        internal async Task Play(string id, bool allowed = true)
        {
            var side = session.side;
            var spec = library.Get(id)?.Card ?? throw new InvalidOperationException($"No card {id}.");
            Duel.SetResourcesForTesting(side, spec.Cost, spec.StarCost);
            Expect(true, Duel.AddToHand(side, spec), $"adding {id} to the hand");
            session.Render("");
            await Frames(session.screen, 2);
            await PlayCard(Room.LocalPlayer.PlayerCombatState!.Hand.Cards.Last(model => model.Id.Entry == id), allowed);
        }

        internal Task PlayFirst() => PlayCard(Room.LocalPlayer.PlayerCombatState!.Hand.Cards.First(), allowed: true);

        /// <summary>Uses the belt's potion of that id, on the rival when it targets an enemy.</summary>
        internal async Task Drink(string id)
        {
            var potion = Room.LocalPlayer.Potions.First(model => model.Id.Entry == id);
            session.lastNativeResult = null;
            potion.EnqueueManualUse(potion.TargetType == TargetType.AnyEnemy ? Room.RivalPlayer.Creature : null);
            await Settle(() => session.lastNativeResult is not null);
            Expect(true, session.lastNativeResult?.Success, $"{id} ({session.lastNativeResult?.Message ?? "no result"})");
        }

        private async Task PlayCard(CardModel card, bool allowed)
        {
            var id = card.Id.Entry;
            session.lastNativeResult = null;
            var target = card.TargetType == TargetType.AnyEnemy ? Room.RivalPlayer.Creature : null;
            Expect(allowed, card.TryManualPlay(target), $"playing {id}");
            if (!allowed)
                return;
            await Settle(() => session.lastNativeResult is not null);
            Expect(true, session.lastNativeResult?.Success, $"{id} ({session.lastNativeResult?.Message ?? "no result"})");
        }

        internal async Task Settle(Func<bool>? done = null)
        {
            var clock = Stopwatch.StartNew();
            while ((session.combatInput?.Idle != true || session.transitioning || session.choosingCards || done?.Invoke() == false) &&
                   clock.Elapsed.TotalSeconds < SweepWaitSeconds)
                await Frames(session.screen, 1);
            await Frames(session.screen, 4);
        }

        /// <summary>The acting side ends its turn.</summary>
        internal async Task End()
        {
            await EndNativeTurn(session);
            await Settle();
        }

        /// <summary>Both sides end their turns (from this side's turn to its next one).</summary>
        internal async Task Round(params string[] rivalPlays)
        {
            await End();
            foreach (var id in rivalPlays)
                await Play(id);
            await End();
            if (Duel.Outcome == DuelOutcome.InProgress)
                Expect(Me, session.side, "the acting side");
        }

        internal void Health(int health)
        {
            Duel.SetHealthForTesting(Me, health);
            session.Render("");
        }

        /// <summary>No failed hook, and the native copy of the vitals matches the duel's.</summary>
        internal void Consistent()
        {
            if (NativePowerHost.Failures.Count > 0)
                throw new InvalidOperationException("hook failed: " + string.Join("; ", NativePowerHost.Failures));
            if (session.side != Me || Duel.Outcome != DuelOutcome.InProgress)
                return;
            session.Render("");
            var creature = Room.LocalPlayer.Creature;
            Expect($"{View.Health}/{View.MaxHealth} block {View.Block}", $"{creature.CurrentHp}/{creature.MaxHp} block {creature.Block}",
                "the native creature");
            Expect(string.Join(",", View.Potions), string.Join(",", Room.LocalPlayer.Potions.Select(potion => potion.Id.Entry)),
                "the native potion belt");
            Expect(string.Join(",", View.Hand.Select(card => card.Id)),
                string.Join(",", Room.LocalPlayer.PlayerCombatState!.Hand.Cards.Select(card => card.Id.Entry)), "the native hand");
        }
    }

    private sealed record RelicCheck(string Character, Func<RelicBench, Task> Run, string Rival = "SILENT", string[]? Relics = null,
        string[]? Potions = null, bool WithStarter = true, string?[]? States = null, BlitzCard[]? Cards = null);

    private static void Expect(object? expected, object? actual, string what) => RelicBench.Expect(expected, actual, what);

    private static readonly Dictionary<string, RelicCheck> relicChecks = new(StringComparer.Ordinal)
    {
        ["ICE_CREAM"] = new("IRONCLAD", async bench =>
        {
            await bench.Round();
            Expect(6, bench.View.Energy, "energy kept into round 2");
            await bench.Play("BASH");
            await bench.Round();
            Expect(7, bench.View.Energy, "energy kept into round 3");
        }),
        ["RUNIC_PYRAMID"] = new("IRONCLAD", async bench =>
        {
            await bench.Round();
            Expect(10, bench.View.Hand.Count, "hand in round 2");
        }),
        ["STURDY_CLAMP"] = new("IRONCLAD", async bench =>
        {
            await bench.Play("IMPERVIOUS");
            await bench.Round();
            Expect(10, bench.View.Block, "Block kept");
        }),
        ["DIAMOND_DIADEM"] = new("IRONCLAD", async bench =>
        {
            Expect(20, bench.View.Block, "Block in round 1");
            await bench.Round();
            Expect(20, bench.View.Block, "Block in round 2");
            await bench.Round();
            Expect(0, bench.View.Block, "Block in round 3");
        }),
        ["LIZARD_TAIL"] = new("IRONCLAD", async bench =>
        {
            // The rival's hit kills at the clash.
            await bench.Round("STRIKE_SILENT");
            bench.Health(3);
            await bench.Round();
            Expect(40, bench.View.Health, "HP after the prevented death");
            Expect(true, bench.Relic<LizardTail>().WasUsed, "the native relic's use");
            bench.Consistent();
            // Used up: the next death counts.
            await bench.Round("STRIKE_SILENT");
            bench.Health(3);
            await bench.Round();
            Expect(DuelOutcome.PlayerTwoWins, bench.Duel.Outcome, "the second death");
        }),
        // A card's own HP loss kills in the native play.
        ["LIZARD_TAIL/OFFERING"] = new("IRONCLAD", async bench =>
        {
            bench.Health(5);
            await bench.Play("OFFERING");
            Expect(40, bench.View.Health, "HP after the prevented death");
            Expect("LIZARD_TAIL", string.Join(",", bench.View.UsedRelics), "used relics");
        }, Relics: ["LIZARD_TAIL"]),
        ["LIZARD_TAIL/BLOODLETTING"] = new("IRONCLAD", async bench =>
        {
            bench.Health(2);
            await bench.Play("BLOODLETTING");
            Expect(40, bench.View.Health, "HP after the prevented death");
            bench.Consistent();
            Expect(true, bench.Relic<LizardTail>().WasUsed, "the native relic's use");
        }, Relics: ["LIZARD_TAIL"]),
        ["FAIRY_IN_A_BOTTLE"] = new("IRONCLAD", async bench =>
        {
            await bench.Round("STRIKE_SILENT");
            bench.Health(3);
            await bench.Round();
            // The Fairy goes first; Lizard Tail stays.
            Expect(24, bench.View.Health, "HP after the prevented death");
            Expect("FIRE_POTION", string.Join(",", bench.View.Potions), "the belt");
            Expect(0, bench.View.UsedRelics.Count, "used relics");
            bench.Consistent();
            await bench.Play("OFFERING");
            bench.Consistent();
            Expect("FIRE_POTION", string.Join(",", bench.View.Potions), "the belt after a native play");
        }, Relics: ["LIZARD_TAIL"], Potions: ["FAIRY_IN_A_BOTTLE", "FIRE_POTION"]),
        ["FAIRY_IN_A_BOTTLE/OFFERING"] = new("IRONCLAD", async bench =>
        {
            bench.Health(5);
            await bench.Play("OFFERING");
            Expect(24, bench.View.Health, "HP after the prevented death");
            Expect(0, bench.View.Potions.Count, "potions left");
        }, Relics: [], Potions: ["FAIRY_IN_A_BOTTLE"]),
        ["TUNGSTEN_ROD"] = new("IRONCLAD", async bench =>
        {
            await bench.Play("BLOODLETTING");
            Expect(78, bench.View.Health, "HP after losing 3");
            await bench.Play("OFFERING");
            Expect(73, bench.View.Health, "HP after losing 6 more");
            await bench.Round("STRIKE_SILENT");
            await bench.Round();
            Expect(68, bench.View.Health, "HP after a hit of 6");
        }),
        ["BEATING_REMNANT"] = new("IRONCLAD", async bench =>
        {
            await bench.Play("OFFERING");
            for (var count = 0; count < 5; count++)
                await bench.Play("BLOODLETTING");
            Expect(60, bench.View.Health, "HP after losing 21 in one round");
            await bench.Round("STRIKE_SILENT");
            Expect(60, bench.View.Health, "HP after the round");
            await bench.Play("BLOODLETTING");
            Expect(57, bench.View.Health, "HP in the next round");
            await bench.Round();
            Expect(51, bench.View.Health, "HP after a hit of 6");
        }),
        ["THE_BOOT"] = new("IRONCLAD", async bench =>
        {
            var rival = bench.Rival.Health;
            await bench.Play("ANGER");
            Expect(rival - 6, bench.View.ProjectedOpponentHealth, "projected rival HP");
            await bench.End();
            await bench.End();
            await bench.End();
            // 5 Block against 6 damage: 1 becomes 5.
            await bench.Play("DEFEND_SILENT");
            await bench.End();
            Expect(rival - 5, bench.Rival.Health, "rival HP");
        }),
        ["RED_SKULL"] = new("IRONCLAD", async bench =>
        {
            bench.Health(42);
            await bench.Play("BLOODLETTING");
            Expect(3, bench.View.Strength, "Strength at 39/80 HP");
            await bench.Play("INFLAME");
            Expect(5, bench.View.Strength, "Strength with Inflame");
            bench.Health(80);
            Expect(2, bench.View.Strength, "Strength at full HP");
        }),
        ["RUINED_HELMET"] = new("IRONCLAD", async bench =>
        {
            await bench.Play("INFLAME");
            Expect(4, bench.View.Strength, "Strength after the first Inflame");
            await bench.Play("INFLAME");
            Expect(6, bench.View.Strength, "Strength after the second");
        }),
        ["UNCEASING_TOP"] = new("IRONCLAD", async bench =>
        {
            bench.Duel.SetResourcesForTesting(bench.Me, 30, 0);
            // The last hand card's play draws one.
            while (bench.View.Hand.Count > 1)
                await bench.PlayFirst();
            await bench.PlayFirst();
            Expect(1, bench.View.Hand.Count, "hand after emptying it");
            bench.Consistent();
        }),
        ["FIDDLE"] = new("IRONCLAD", async bench =>
        {
            Expect(7, bench.View.Hand.Count, "opening hand");
            await bench.Play("POMMEL_STRIKE");
            Expect(7, bench.View.Hand.Count, "hand after Pommel Strike");
            await bench.Play("OFFERING");
            Expect(7, bench.View.Hand.Count, "hand after Offering");
            await bench.Round();
            Expect(7, bench.View.Hand.Count, "hand in round 2");
        }),
        ["GOLD_PLATED_CABLES"] = new("DEFECT", async bench =>
        {
            await bench.Round();
            Expect("3,3", string.Join(",", bench.Rival.IncomingHits), "Lightning passives");
        }),
        ["INFUSED_CORE"] = new("DEFECT", async bench =>
        {
            Expect(3, bench.View.Orbs.Count, "orbs");
            await bench.Play("DUALCAST");
            Expect(18, bench.View.PlannedDamage, "Dualcast's damage");
            await bench.Round();
            Expect("9,9,4,4", string.Join(",", bench.Rival.IncomingHits), "Lightning hits");
        }, WithStarter: false),
        ["HAND_DRILL"] = new("IRONCLAD", async bench =>
        {
            var rival = bench.Rival.Health;
            await bench.Play("STRIKE_IRONCLAD");
            await bench.Play("STRIKE_IRONCLAD");
            await bench.Round();
            await bench.End();
            await bench.Play("DEFEND_SILENT");
            await bench.End();
            // 1 through the Block, then 6 at 150%.
            Expect(rival - 10, bench.Rival.Health, "rival HP");
            Expect(1, bench.Rival.Vulnerable, "rival Vulnerable");
        }),
        ["PAPER_PHROG"] = new("IRONCLAD", async bench =>
        {
            await bench.Play("BASH");
            var planned = bench.View.PlannedDamage;
            await bench.Play("STRIKE_IRONCLAD");
            Expect(10, bench.View.PlannedDamage - planned, "Strike's damage after Bash");
        }),
        ["PAPER_KRANE"] = new("SILENT", async bench =>
        {
            await bench.Round("STRIKE_IRONCLAD");
            await bench.Play("NEUTRALIZE");
            var health = bench.View.Health;
            await bench.Round();
            Expect(health - 3, bench.View.Health, "HP after a Weak Strike");
        }, Rival: "IRONCLAD"),
        ["TINGSHA"] = new("SILENT", async bench =>
        {
            await bench.Play("SURVIVOR");
            await bench.Settle(() => bench.View.PlannedDamage > 0);
            Expect(3, bench.View.PlannedDamage, "damage from one discard");
            bench.Consistent();
        }),
        ["TOUGH_BANDAGES"] = new("SILENT", async bench =>
        {
            await bench.Play("SURVIVOR");
            await bench.Settle(() => bench.View.Block > 8);
            Expect(11, bench.View.Block, "Survivor's Block and one discard");
            bench.Consistent();
        }),
        ["UNSETTLING_LAMP"] = new("IRONCLAD", async bench =>
        {
            await bench.Play("BASH");
            Expect(4, bench.View.ProjectedOpponentVulnerable, "Vulnerable from the first debuff card");
            await bench.Play("BASH");
            Expect(6, bench.View.ProjectedOpponentVulnerable, "Vulnerable after the second");
        }),
        ["METRONOME"] = new("DEFECT", async bench =>
        {
            // The starting Lightning is the first; the seventh orb deals 30.
            for (var count = 0; count < 5; count++)
                await bench.Play("ZAP");
            var planned = bench.View.PlannedDamage;
            await bench.Play("ZAP");
            Expect(true, bench.View.PlannedDamage - planned >= 30, $"the seventh orb's damage ({bench.View.PlannedDamage - planned})");
        }),
        ["GREMLIN_HORN"] = new("IRONCLAD", async bench =>
        {
            Expect(true, bench.Rival.Shield > 0, "the rival's Osty");
            await bench.Play("BASH");
            await bench.Round();
            await bench.Round();
            Expect(4, bench.View.Energy, "energy after the rival's Osty died");
            Expect(6, bench.View.Hand.Count, "hand after the rival's Osty died");
        }, Rival: "NECROBINDER"),
        ["BONE_FLUTE"] = new("NECROBINDER", async bench =>
        {
            var block = bench.View.Block;
            await bench.Play("POKE");
            Expect(true, bench.View.Block >= block + 2, $"Block after Osty's attack ({block} -> {bench.View.Block})");
        }),
        ["GHOST_SEED"] = new("IRONCLAD", bench =>
        {
            var hand = bench.View.Hand.Where(card => card.Id.StartsWith("STRIKE_") || card.Id.StartsWith("DEFEND_")).ToArray();
            Expect(true, hand.Length > 0 && hand.All(card => card.Ethereal), "Ethereal starter cards");
            return Task.CompletedTask;
        }),
        ["BOOKMARK"] = new("IRONCLAD", async bench =>
        {
            await bench.Round();
            Expect(1, bench.View.Hand.Sum(card => BlitzMatch.Library.Get(card.Id)!.Card.Cost - card.Cost), "energy a retained card costs less");
        }, Relics: ["RUNIC_PYRAMID", "BOOKMARK"]),
        ["VELVET_CHOKER"] = new("IRONCLAD", async bench =>
        {
            Expect(4, bench.View.Energy, "energy");
            for (var count = 0; count < 6; count++)
                await bench.Play("ANGER");
            await bench.Play("ANGER", allowed: false);
            await bench.Round();
            await bench.Play("ANGER");
        }),
        ["PHILOSOPHERS_STONE"] = new("IRONCLAD", async bench =>
        {
            Expect(4, bench.View.Energy, "energy");
            await bench.Round();
            Expect(1, bench.Rival.Strength, "the rival's Strength");
        }),
        ["HISTORY_COURSE"] = new("IRONCLAD", async bench =>
        {
            await bench.Play("BASH");
            await bench.Play("DEFEND_IRONCLAD");
            await bench.Round();
            await bench.Settle(() => AutoPlays.Count > 0);
            Expect("HISTORY_COURSE:BASH:ok", string.Join(" ", AutoPlays), "auto-plays");
            Expect(12, bench.View.PlannedDamage, "the repeated Bash on a Vulnerable rival");
            Expect(3, bench.View.Energy, "energy");
            bench.Consistent();
        }),
        ["WHISPERING_EARRING"] = new("SILENT", async bench =>
        {
            await bench.Settle(() => AutoPlays.Count > 0);
            Expect(true, AutoPlays.Count >= 3, $"auto-plays ({string.Join(" ", AutoPlays)})");
            Expect(true, bench.View.Energy == 0 || bench.View.Hand.All(card => card.Cost > bench.View.Energy), "energy spent");
            Expect(0, bench.View.PendingDiscard, "pending discards");
            bench.Consistent();
            await bench.Round();
            Expect(4, bench.View.Energy, "energy in round 2");
        }),
        ["TWINE"] = new("FOOL", async bench =>
        {
            // The arrow lodges when it lands (the second clash) and comes back on the third hit after.
            await bench.Play("FOOLISH_SHOT");
            await bench.Round();
            await bench.Round();
            var block = bench.View.Block;
            for (var hit = 0; hit < 3; hit++)
            {
                Expect(3 - hit, bench.View.ImpaledHitsRemaining, $"hits before the arrow comes back (after {hit})");
                await bench.Play("EPIC_RETRIEVAL");
            }
            Expect(0, bench.View.ImpaledHitsRemaining, "hits left after the third");
            Expect(1, bench.View.Arrows, "arrows after the third hit");
            Expect(true, bench.View.Block > block, $"Block from a dislodged arrow ({block} -> {bench.View.Block})");
        }),
        ["BIIIG_HUG"] = new("IRONCLAD", async bench =>
        {
            for (var round = 0; round < 3; round++)
                await bench.Round();
            var all = bench.View.Hand.Concat(bench.Duel.DrawOrder(bench.Me)).Concat(bench.Duel.InspectDiscardPile(bench.Me));
            Expect(true, all.Any(card => card.Id == "SOOT"), "Soot after a shuffle");
        }),
        ["BEETLE_JUICE"] = new("IRONCLAD", async bench =>
        {
            await bench.Round("STRIKE_SILENT");
            var health = bench.View.Health;
            await bench.Drink("BEETLE_JUICE");
            await bench.Round();
            Expect(health - 4, bench.View.Health, "HP after a shrunk Strike");
            Expect(3, bench.Rival.Shrink, "Shrink left");
        }, Potions: ["BEETLE_JUICE"]),
        ["GIGANTIFICATION_POTION"] = new("IRONCLAD", async bench =>
        {
            await bench.Drink("GIGANTIFICATION_POTION");
            await bench.Play("STRIKE_IRONCLAD");
            Expect(18, bench.View.PlannedDamage, "a tripled Strike");
            await bench.Play("STRIKE_IRONCLAD");
            Expect(24, bench.View.PlannedDamage, "a normal Strike after it");
        }, Potions: ["GIGANTIFICATION_POTION"]),
        // Killing yourself: the duel goes on to the clash, which decides it.
        ["FOUL_POTION"] = new("IRONCLAD", async bench =>
        {
            bench.Health(5);
            await bench.Drink("FOUL_POTION");
            Expect(0, bench.View.Health, "HP after the own potion's 12 damage");
            Expect(12, bench.View.PlannedDamage, "damage to the rival");
            await bench.Round();
            Expect(DuelOutcome.PlayerTwoWins, bench.Duel.Outcome, "the outcome");
        }, Potions: ["FOUL_POTION"]),
        ["FOUL_POTION/OFFERING"] = new("IRONCLAD", async bench =>
        {
            bench.Health(5);
            await bench.Play("OFFERING");
            Expect(0, bench.View.Health, "HP after losing 6");
            await bench.Round();
            Expect(DuelOutcome.PlayerTwoWins, bench.Duel.Outcome, "the outcome");
        }, Potions: ["FOUL_POTION"]),
        // What the run saved on a relic or card is there in the duel.
        ["GIRYA"] = new("IRONCLAD", bench =>
        {
            Expect(2, bench.View.Strength, "Strength from two lifts");
            return Task.CompletedTask;
        }, States: ["TimesLifted=2"]),
        ["HAPPY_FLOWER"] = new("IRONCLAD", bench =>
        {
            Expect(4, bench.View.Energy, "energy on the flower's third turn");
            return Task.CompletedTask;
        }, States: ["TurnsSeen=2"]),
        ["PEN_NIB"] = new("IRONCLAD", async bench =>
        {
            await bench.Play("STRIKE_IRONCLAD");
            Expect(12, bench.View.PlannedDamage, "the doubled tenth attack");
            await bench.Play("STRIKE_IRONCLAD");
            Expect(18, bench.View.PlannedDamage, "a normal Strike after it");
        }, States: ["AttacksPlayed=9"]),
        ["LIZARD_TAIL/USED"] = new("IRONCLAD", async bench =>
        {
            await bench.Round("STRIKE_SILENT");
            bench.Health(3);
            await bench.Round();
            Expect(DuelOutcome.PlayerTwoWins, bench.Duel.Outcome, "a death with the tail used up in the run");
        }, Relics: ["LIZARD_TAIL"], States: ["WasUsed=1"]),
        ["GIRYA/GROWN_CARDS"] = new("DEFECT", async bench =>
        {
            var grown = bench.View.Hand.First(card => card.Id == "GENETIC_ALGORITHM");
            Expect("CurrentBlock=10;IncreasedBlock=9", grown.SavedState, "the card's saved growth");
            await bench.PlayFirst();
            Expect(10, bench.View.Block, "Block from the grown card");
            Expect(1, bench.Room.LocalPlayer.Deck.Cards.Count(card => SavedState.Full(card) == "CurrentBlock=13;IncreasedBlock=12"),
                "deck cards that grew");
        }, Relics: [], Cards: Enumerable.Repeat(new BlitzCard("GENETIC_ALGORITHM", State: "CurrentBlock=10;IncreasedBlock=9"), 6).ToArray())
    };

    // The item's scripted checks (its own id, and "ID/case" variants), each in a fresh duel.
    private static async Task RunRelicChecks(ArenaScreen session, CardLibrary library, string id, SweepRow row)
    {
        foreach (var (name, check) in relicChecks.Where(pair => pair.Key == id || pair.Key.StartsWith(id + "/", StringComparison.Ordinal)))
        {
            row.Stage = "check " + name;
            var character = Character(library, check.Character);
            var starters = check.WithStarter ? character.StartingRelics.Select(starter => starter.Id.Entry) : [];
            NativePowerHost.Failures.Clear();
            AutoPlays.Clear();
            var (duel, me) = await StartLoadoutDuel(session, library, character, SweepLoadout(character,
                check.Cards ?? character.StartingDeck.Select(card => new BlitzCard(card.Id.Entry)),
                [.. starters, .. check.Relics ?? (check.Potions is null ? [id] : [])], check.Potions) with
                {
                    RelicStates = [.. starters.Select(_ => (string?)null), .. check.States ?? []]
                }, check.Rival);
            var bench = new RelicBench(session, library, duel, me);
            await bench.Settle();
            try
            {
                await check.Run(bench);
                bench.Consistent();
            }
            catch (InvalidOperationException error)
            {
                row.Fail($"{name}: {error.Message}");
                return;
            }
            row.Stats += $"; {name} ok";
        }
    }
}
