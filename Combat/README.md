# Duel rules test

The duel engine implements the first playable [combat rules](../docs/COMBAT.md) independently of Godot. The test arena reads the game build's native character and card catalog, then uses the mapped effects in this engine. Both sides have a private hand and a seeded draw order. A round advances after both sides lock.

Each resolved clash returns both sides' lock-time HP, Block, and shield and their ordered committed actions. An action contains the result of every hit and rider from that card. The native room presents the rival sequence, local sequence, and aftermath from that result. A perspective switch or animation never resolves a clash a second time.

Run the headless checks with `dotnet run --project Combat/tests/Combat.Tests.csproj` on a machine with the .NET 9 SDK. The tests cover the two-lock round flow, hidden plans, the delayed clash, status timing, projected defense, shield routing, retaliation, Doom, Poison, and the six starter decks.

## Prototype scope

- The six v0.113.1 starters have their usual deck cards, HP, and starting energy. The relevant starting relic effects are represented by starting Stars, extra opening draws, initial Lightning, recurring Osty shield, or starting Aim. Ironclad's post-bout heal has no use in the standalone duel.
- Native card scripts, relic hooks, network actions, and rewards are outside this engine. The dev picker can insert any native card. A card needs a supported effect mapping to be playable. Card descriptions remain available for inspecting unsupported cards.
- Each side is one target, and the initial damage routing is Block, Osty shield, Buffer, then HP. Osty-sourced hits capture his HP at play and survive subsequent shield loss. Native summon exceptions and attack-source modifiers need further tests.
- The Defect's default Lightning loop is included, along with basic Orb channel and evoke effects for dev tests. The Fool's starter uses a single Arrow, consumes Aim on a Shot, and counts subsequent planned attack hits for retrieval. More complex Arrow, Orb, and other card engines need individual testing.
- The planning preview starts from the opponent's revealed state. It can show local projected damage and award immediate defense without exposing the opponent's private card plays. The clash applies the real queued hits against both players' final defenses.
- Known queued debuffs contribute to the dealer's following-hand preview after their expected duration tick. Per-hit Intangible, Buffer consumption, source colors, and retaliation forecasts use the same damage routing as clash resolution. Thorns feedback accompanies its triggering attack, with defense allocation computed in the specified aftermath order.
- Powers move to the exhaust pile. Sly uses the ordinary effect resolver with free resources when discarded by a card effect. End-turn cleanup discards normally. Hand Trick and Master Planner attach their keyword change to the individual pile entry.
- Dark charge and Glass countdown are carried per slot into native orb models. Glass evokes for twice its current passive amount and leaves the slot when its countdown reaches zero.
- Ordinary Poison uses the lock-time stack count and runs after the main hits. A forced tick is an announced blockable damage event. Doom compares post-clash HP against the stack count before hits traded. Combined Poison tick and decay cases can be refined with more cards.
