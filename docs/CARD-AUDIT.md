# PvP card audit

This is a design review against [COMBAT.md](COMBAT.md). A card can fit the timing model and still be too strong in PvP. Damage values, costs, and upgrade paths are assumed to stay native unless a ruling explicitly requires a change.

## Coverage

- [Ironclad, Silent, and Regent](CARD-AUDIT-CLASSES.md)
- [Necrobinder, Defect, and Colorless](CARD-AUDIT-OTHER-CLASSES.md)
- [Event, quest, curse, status, and generated cards](CARD-AUDIT-SPECIAL.md)
- [Public-beta additions and changes](CARD-AUDIT-BETA.md)
- [Card lookup by shared edge case](CARD-AUDIT-CASES.md)

The main branch review covers the 595 unique card IDs in the extracted English v0.111.1 catalog, including multiplayer, Ancient, event, curse, quest, status, and generated cards. The v0.113.1 public-beta supplement covers the 121 new IDs and 19 existing IDs with relevant card-data changes. The remaining 576 beta IDs inherit their main-branch ruling. Each ID covers the base and upgraded forms. Mad Science includes its three base forms and all nine riders. The audit covers these catalog snapshots and their visible mechanics. Engine-only models, native hook details, and combinations with relics, enchantments, or mode-specific powers may require a local follow-up. [Mega Crit main patch notes](https://store.steampowered.com/news/app/2868840/view/708914425087656392) · [Mega Crit beta hotfix notes](https://store.steampowered.com/news/app/2868840/view/708914425087656682)

**Clean** follows the shared rules. **Timing** needs an explicit event, snapshot, or preview rule. **Design** needs a gameplay decision. **PvE** keeps the card in its original cooperative or campaign context in the first duel prototype. These are design classifications, with no in-game validation yet.

| Catalog | Clean | Timing | Design | PvE | Total |
|---|---:|---:|---:|---:|---:|
| Main v0.111.1 | 306 | 217 | 33 | 39 | 595 |
| Public beta v0.113.1, including inherited rulings | 352 | 268 | 53 | 43 | 716 |

## Shared edge cases

| Group | Conundrum | Proposed ruling and first test |
|---|---|---|
| **A. Defensive debuffs and offensive bonuses** | Bash, Colossus, Uppercut, Tracking, Go for the Eyes, Expose | Defensive Weak and Strength Down help now. Let Bash count immediately for Colossus, and carry its offensive application once in the ordered next sequence. Use offensive-eligible state when projecting damage bonuses or hit counts. Expose stays out of duels and duel card generation. |
| **B. Values captured when played** | Body Slam, Setup Strike, Tear Asunder, Sovereign Blade, Time's Up | Capture owner's stats and local counts at play. Keep explicitly ordered effects in the same announced sequence. Check later defenses per hit at impact. Test Body Slam after gaining Block and then losing that Block to the current clash. The queued hit should retain its advertised value. |
| **C. Retaliation and one-hit defenses** | Flame Barrier, Caltrops, Reflect, Necro Mastery, Buffer | Show retaliation before the attack that can trigger it is chosen. Write eligibility onto that attack, preserve native trigger granularity, then resolve backlash after both main sequences. Resolve ordinary protections such as Buffer when damage happens. Test an old multi-hit attack next to one chosen with retaliation visible. |
| **D. Poison, Doom, and delayed execution** | Outbreak, Accelerant, End of Days, Reaper Form, Judgement | Label Poison damage and let Block absorb it. Queue forced ticks as announced damage. Snapshot applied Doom just before the clash and compare that amount to HP after damage. New Doom becomes eligible at the next lock. Treat other executes as a design decision with a visible threshold window. |
| **E. Automatic and scheduled damage** | The Bomb, Rolling Boulder, Juggernaut, Speedster | Put harmful trigger output into an announced sequence. A scheduled blast can use its advertised clash without picking up an extra delay. If damage depends on a private new play, use the next disclosed sequence. Test whether a scheduled blast appears early enough to change a Block decision. |
| **F. Planning hooks, self-costs, and replays** | Stampede, Mayhem, Void Form, Doubt, Panic Button | Use ordinary play, draw, discard, Exhaust, and repeat hooks during planning, with a lock-time pass for end-of-turn effects. Replays repeat their local effects and queue their harmful effects. Distinguish self-paid HP, ordinary damage, and clash damage. The empty opening ticks active statuses. Test autoplay Block, autoplay damage, and an opening one-turn status. |
| **G. Payoffs from projected and actual outcomes** | Sunder, Fisticuffs, Sic 'Em, Vicious, Beat into Shape | Use projected hits to grant immediate defense, including Fisticuffs Block and defensive Osty gains. Pay once at planning time, even if the real hit is blocked later. The audit keeps true kills and Fatal tied to the real clash as a working assumption. Test non-defensive payoffs and conditional offensive riders before settling whether they use projected or actual outcomes. |
| **H. Orb state versus orb output** | Dualcast, Focused Strike, Tesla Coil, Shatter | Channel and evoke locally. Frost and Plasma benefits use their native hooks, while harmful output gets an announced slot. Capture Focus and charged values when an Orb emits and preserve separate non-Attack events. Test one overflow that evokes Frost and one that evokes Lightning. |
| **I. Teams, global effects, and shields** | Bodyguard, Omnislice, Outrage, Plot, One for All | Preserve ally-only cards in PvE. Effects that address both players need a public boundary. Osty shields the Necrobinder and never counts as a second enemy target. His committed strikes survive his loss. Test damage routing through Block and Osty, plus an area hit into a defended Necrobinder. |
| **J. Turn denial and extra turns** | Whistle, The Hanged Man | Keep Stun out of the first pool. Hold extra turns until there is a testable shared-clash rule specifying whose cards resolve and how long the other player waits. |
| **K. Randomness, generation, and hidden information** | Alchemize, Abundance, Gold Axe, Midnight | Use deterministic RNG and a duel-legal generation pool, including for potions. Keep private draws and choices private. Cards that want a rival's current play or Exhaust count need a public snapshot or a redesign. Test with an excluded card in an otherwise valid generation pool. |
| **L. Campaign persistence** | Feed, The Hunt, Royalties, Genetic Algorithm, The Scythe | Decide whether duels count for permanent growth, rewards, and combat counters. The first prototype can preserve these effects in PvE while leaving duel payouts undecided. Test how a normal victory and double KO would each affect the next deckbuilding stretch. |
| **M. Fool resources and Impale** | Quick Shot, Blossom Shot, Epic Retrieval, Quietus | Reserve Arrow and Aim when choosing a Shot. Apply Impale and Dislodge in declared order with explicit handling for what planning can read before impact. Test Shot → Dislodge → Shot to see whether a projected Arrow return makes native sequencing possible without creating two Arrows or hiding damage. This group is beta-only. |

## First design checkpoints

1. **Validate the core promise.** Bash → Strike against Bash → Colossus, and a multi-hit attack against immediate Weak. The defender can trust the announced attack ceiling and still change the damage they receive.
2. **Validate consequences and information.** Test Fisticuffs granting Block during the planning animation even when its real hit is later blocked. Test newly revealed Thorns against an old and a new attack, and double lethal with retaliation.
3. **Validate delayed engines.** Use one Poison tick, one Doom execution, one Orb overflow, and one Osty sacrifice. These cases stress different kinds of timing and targeting.
4. **Decide the duel pool.** Keep co-op-only, run-only, Stun, and unresolved extra turns out of the first paper test. Review clean cards for PvP balance separately from their timing fit.

## Source snapshots

- Main card data, Git blob `f5b7f5dcdbc898ceae7ef97a13f319bcb269129d`. The archived v0.111.0 snapshot has the same 595 IDs and matches the reviewed card fields except for Mad Science variant asset metadata. [Main catalog](https://github.com/ptrlrd/spire-codex/blob/main/data/eng/cards.json) · [Archived v0.111.0 catalog](https://github.com/ptrlrd/spire-codex/blob/main/data-beta/v0.111.0/eng/cards.json)
- Public beta card data, Git blob `d2feb4083ae34e2512f2f807a2893b5277fe1e07`. The delta compares combat-facing card fields and ignores image paths, display order, and redundant extracted hit-count aliases. Dismantle is called out because the hit metadata differs and the actual two-hit condition must be preserved. [Archived v0.113.1 catalog](https://github.com/ptrlrd/spire-codex/blob/main/data-beta/v0.113.1/eng/cards.json)
