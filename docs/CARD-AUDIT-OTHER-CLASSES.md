# PvP card audit for Necrobinder, Defect, and Colorless

Main branch v0.111.1. Each row assesses the card against the delayed offense and immediate defense rules in [COMBAT.md](COMBAT.md). The table includes the upgrade with the same card ID. A clean fit still needs ordinary balance testing.

- **Clean** means the general rules already cover it.
- **Timing** means the interaction needs an explicit event, ordering, or preview rule.
- **Design** means the adaptation changes choices enough to require a decision or playtest.
- **PvE** means keep it for its original PvE or cooperative context.

Card IDs and effects come from the [Spire Codex card catalog](https://spire-codex.com/cards). The [Mega Crit v0.111.1 notes](https://store.steampowered.com/news/app/2868840/view/708914425087656392) establish the main branch boundary.

See [shared case lookup](CARD-AUDIT-CASES.md) for the case labels and [proposed rulings](CARD-AUDIT.md#shared-edge-cases).

## Necrobinder (91)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Afterlife | AFTERLIFE | Timing | I | Summon immediately so Osty can protect this clash. Verify summon routing and any overflow. |
| Banshee's Cry | BANSHEES_CRY | Clean | — | Calculate the cost from planning play history and queue the fixed area hit. |
| Blight Strike | BLIGHT_STRIKE | Timing | D, G | Use actual damage at impact for the Doom amount and give the new Doom its announced grace before execution. |
| Bodyguard | BODYGUARD | Timing | I | Summon Osty in time to intercept the current clash. Apply the ordinary Osty damage-routing rules at impact. |
| Bone Shards | BONE_SHARDS | Design | I | Check living Osty at play. Grant Block and sacrifice him immediately. His committed hit still lands next clash. Test the interaction with any other queued Osty hits. |
| Borrowed Time | BORROWED_TIME | Clean | — | Gain energy and apply the extra card cost to your own current planning turn. This build's card does not apply self-Doom or an opponent penalty. |
| Bury | BURY | Clean | — | Queue the fixed hit. |
| Cacophony | CACOPHONY | Design | I, K | Its global draw counter can cross the threshold during private planning. Test owner-only counting or count both only after lock, with the emitted damage announced for next clash. |
| Calcify | CALCIFY | Timing | B | Apply the buff as a modifier to subsequent Osty commitments. It cannot surprise the rival by boosting an already announced attack. |
| Call of the Void | CALL_OF_THE_VOID | Clean | — | Generate a legal card during the owner's planning start and apply Ethereal. |
| Capture Spirit | CAPTURE_SPIRIT | Timing | E | Insert Souls immediately. Queue the HP-loss event and keep it distinct from blockable attack damage. |
| Cleanse | CLEANSE | Timing | I | Summon and select the card to Exhaust during planning. Osty is eligible to intercept this clash. |
| Countdown | COUNTDOWN | Timing | D | Emit a Doom intent from the start-of-planning trigger. Apply on schedule and begin the same grace period as card-applied Doom. |
| Danse Macabre | DANSE_MACABRE | Clean | — | Apply Block at the qualifying play, using cost measured at that event. |
| Death March | DEATH_MARCH | Timing | B | Snapshot the current planning turn's draw count at play. Later draws cannot change the hit. |
| Deathbringer | DEATHBRINGER | Timing | A, D | Weak applies to the current clash. Announce Doom for the next clash and start its grace when it lands. |
| Death's Door | DEATHS_DOOR | Design | D, G | Keep the Block combo by counting Doom commitments made this planning turn. Confirm that this intentional interpretation does not grant a second trigger when Doom lands. |
| Debilitate | DEBILITATE | Design | A | Let amplified Weak benefit current defense in play order. Announce amplified Vulnerable for the offensive sequence and decide whether one visible counter can represent both timing windows. |
| Defend | DEFEND_NECROBINDER | Clean | — | Grant Block immediately. |
| Defile | DEFILE | Clean | — | Queue the fixed hit. |
| Defy | DEFY | Timing | A | Grant Block and apply the defensive Weak immediately. |
| Delay | DELAY | Clean | — | Grant Block now and schedule energy next planning. |
| Demesne | DEMESNE | Clean | — | Grant energy and extra draw at the usual planning-start hooks. |
| Devour Life | DEVOUR_LIFE | Timing | I | Summon from Soul played during planning. It can help against this clash immediately. |
| Dirge | DIRGE | Timing | I | Snapshot X. Summon and add Souls immediately, preserving the repeated summon events. |
| Drain Power | DRAIN_POWER | Clean | — | Upgrade random cards in your own discard pile now and queue the hit. |
| Dredge | DREDGE | Clean | — | Choose and retrieve cards during planning. |
| Eidolon | EIDOLON | Timing | F | Use a stable order for the Exhaust-pile snapshot. Autoplay each eligible card during planning and queue its harmful effects. Test any generated replay chains. |
| End of Days | END_OF_DAYS | Design | D | Announce Doom and the execution threat. Fresh stacks cannot contribute to the clash's lock-time threshold even though the base card can execute immediately. |
| Enfeebling Touch | ENFEEBLING_TOUCH | Timing | A | Reduce the incoming attacker Strength for the current clash and restore it after the exchange. |
| Eradicate | ERADICATE | Clean | — | Record X at play and announce each separately resolved hit. |
| Fear | FEAR | Timing | A | Queue damage followed by Vulnerable. Allow the existing immediate defensive-read rule without boosting old attacks. |
| Fetch | FETCH | Timing | F | Check whether the same card has already been played during this planning turn, draw immediately if eligible, and queue Osty's hit. |
| Flatten | FLATTEN | Timing | F | Count an Osty attack as played when committed for the cost check, then queue this hit. |
| Forbidden Grimoire | FORBIDDEN_GRIMOIRE | Design | G, L | Decide if duel wins award persistent removals and whether a double KO can award one. The PvE reward can stay as designed. |
| Friendship | FRIENDSHIP | Timing | B | Apply the self Strength loss during planning and schedule energy normally. Preserve the announced ceiling on earlier hits. |
| Glimpse Beyond | GLIMPSE_BEYOND | PvE | I | The shared Soul insertion is a co-op effect. A self-only PvP version would change its card economy. |
| Grave Warden | GRAVE_WARDEN | Clean | — | Grant Block and insert the Soul immediately. |
| Graveblast | GRAVEBLAST | Clean | — | Retrieve a discard-pile card during planning and queue damage. |
| Hang | HANG | Timing | B | Apply scaling after the current Hang hit. Later hits in the same sequence may benefit, but previously announced intents cannot gain an untelegraphed increase. |
| Haunt | HAUNT | Timing | E | Each Soul play emits an announced HP-loss event. Keep it separate from blockable attacks. |
| High Five | HIGH_FIVE | Timing | A | Osty damage precedes the offensive Vulnerable. The shared defensive-read rule can expose the projected Vulnerable to your defense immediately. |
| Invoke | INVOKE | Timing | I | Schedule energy and Summon for the next planning start, so the summon can protect that clash. |
| Legion of Bone | LEGION_OF_BONE | PvE | I | Its shared Summon assumes allied players. Converting it to self-only or summoning for the rival would change its role. |
| Lethality | LETHALITY | Timing | B | Choose the first qualifying Attack at play and attach its bonus to the queued hit. |
| Melancholy | MELANCHOLY | Timing | G | Block is immediate. Reduce future cost only after confirmed deaths. Specify which summon deaths qualify under the original card hook. |
| Misery | MISERY | Timing | I | In a duel only the attack matters. Osty does not count as a second target for copied statuses. |
| Necro Mastery | NECRO_MASTERY | Design | C, I | Summon immediately. Treat damage from Osty being hit as visible retaliation restricted to attacks committed after reveal. Define self-sacrifice and guard against recursive backlash. |
| Negative Pulse | NEGATIVE_PULSE | Timing | D | Grant Block now. Announce Doom for the next clash and distinguish it from already eligible Doom. |
| Neurosurge | NEUROSURGE | Design | D | Energy and draw are immediate. Schedule the self-Doom separately and decide whether voluntary self-Doom shares the grace given to opponent-inflicted Doom. |
| No Escape | NO_ESCAPE | Design | D | Test counting public Doom and earlier applications in the same sequence. The added amount enters execution checks starting at the next lock. |
| Oblivion | OBLIVION | Timing | D | Record each planning-play application as separate queued Doom. The shared count and execution deadline become public when appropriate. |
| Pagestorm | PAGESTORM | Clean | — | Resolve its extra draw during the owner's draw chain. |
| Parse | PARSE | Clean | — | Draw immediately and keep normal Ethereal cleanup. |
| Poke | POKE | Timing | I | Queue an Osty attack under common rules for committed hits and summon death. |
| Protector | PROTECTOR | Timing | B, I | Snapshot Osty's Max HP at play and queue the hit under common rules for Osty's survival. |
| Pull Aggro | PULL_AGGRO | Timing | I | Summon and grant Block immediately. Use the agreed routing between Block and Osty's HP. |
| Pull from Below | PULL_FROM_BELOW | Timing | B | Snapshot the Ethereal play history at play and publish the resulting attack. |
| Putrefy | PUTREFY | Timing | A | Weak helps this clash. Queue offensive Vulnerable for next clash without boosting already announced hits. |
| Rattle | RATTLE | Timing | B, I | Use Osty attack commitments made earlier in the current planning turn for hit count, not last clash's impacts. |
| Reanimate | REANIMATE | Timing | I | Summon immediately so Osty can intercept the announced incoming clash. |
| Reap | REAP | Clean | — | Queue the fixed hit. |
| Reaper Form | REAPER_FORM | Timing | D, G | Read damage at actual impact and convert it to fresh Doom with its own grace. No Doom is generated by an attack that dealt none. |
| Reave | REAVE | Clean | — | Insert the Soul during planning and queue the hit. |
| Right Hand Hand | RIGHT_HAND_HAND | Timing | F, I | Use the owner's cost-qualified planning play to return the card. Each Osty hit queues normally. |
| Sacrifice | SACRIFICE | Timing | I | Read Osty's Max HP, remove him, and apply Block immediately. His already committed attacks follow the common Osty rule. |
| Scourge | SCOURGE | Timing | D | Draw immediately and queue Doom as its own harmful effect. |
| Sculpting Strike | SCULPTING_STRIKE | Clean | — | Choose the card becoming Ethereal during planning and queue the attack. |
| Seance | SEANCE | Clean | — | Choose and transform the draw-pile card during planning. |
| Sentry Mode | SENTRY_MODE | Clean | — | Add the token each planning start. Its Osty hits follow their own event rule. |
| Severance | SEVERANCE | Clean | — | Create the Souls during planning and queue the hit. |
| Shared Fate | SHARED_FATE | Timing | A | Apply the opposing Strength loss for defense immediately. Preserve the advantage or cost of the self loss without changing an announced hit upward. |
| Shroud | SHROUD | Design | D, G | Use projected Doom to grant the defensive Block immediately. Test the preview when the Doom amount depends on a projected hit. Grant no duplicate Block on impact. |
| Sic 'Em | SIC_EM | Design | G, I | Queue the hit and use qualifying projected Osty hits to grant the defensive shield gain during planning. Test the interaction when the shield or tag changes before impact. |
| Sleight of Flesh | SLEIGHT_OF_FLESH | Design | E, G | Tie the damage to one debuff application and announce it. An immediate defensive Weak play may queue a future damage event, never secretly add damage to the current clash. |
| Snap | SNAP | Timing | I | Choose the card gaining Retain now and use the Osty attack queue for the hit. |
| Soul Storm | SOUL_STORM | Timing | B | Snapshot the owner's exhausted Souls at play to determine the announced damage. |
| Soulbound | SOULBOUND | PvE | I | Requires an ally receiving Souls. |
| Sow | SOW | Clean | — | Queue damage against legal enemy targets. |
| Spirit of Ash | SPIRIT_OF_ASH | Clean | — | Apply Block immediately from each qualifying play. |
| Spur | SPUR | Timing | I | Summon and heal Osty immediately so his improved HP can protect against incoming damage. |
| Squeeze | SQUEEZE | Timing | B, I | Snapshot the qualifying cards when committing. Queue the hit under the common Osty rule. |
| Strike | STRIKE_NECROBINDER | Clean | — | Queue its fixed attack. |
| The Scythe | THE_SCYTHE | Design | L | Queue the current hit and apply the permanent upgrade at its specified play event. Decide if PvP bouts count toward between-fight growth. |
| Time's Up | TIMES_UP | Design | B, D | Use public Doom and earlier Doom in the same sequence when projecting the hit. Later hidden Doom must not raise the committed total above its preview. |
| Transfigure | TRANSFIGURE | Clean | — | Apply Replay and the cost increase locally. Resolve repeated plays independently when the card is later played. |
| Undeath | UNDEATH | Clean | — | Grant Block and add the copy immediately. |
| Underworld | UNDERWORLD | PvE | D, I | The Doom trigger observes allied attacks on an enemy. Do not count the rival attacking you as allied damage. |
| Unleash | UNLEASH | Timing | B, I | Read Osty's HP when played and queue the committed hit. It still lands if the shield disappears before impact. |
| Veilpiercer | VEILPIERCER | Clean | — | Apply the local cost modifier immediately and queue damage. |
| Wisp | WISP | Clean | — | Gain energy immediately. |

## Defect (91)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Adaptive Strike | ADAPTIVE_STRIKE | Clean | — | Add the discounted copy during planning and queue the original hit. |
| All for One | ALL_FOR_ONE | Clean | — | Retrieve eligible zero-cost cards during planning and queue the damage. |
| Ball Lightning | BALL_LIGHTNING | Timing | H | Queue the card hit and channel immediately. Any triggered orb damage queues separately in order. |
| Barrage | BARRAGE | Timing | B | Snapshot the active Orb count at play and record that many distinct hits. |
| Beam Cell | BEAM_CELL | Timing | A | Queue the hit then its offensive Vulnerable. Use the agreed immediate defensive read only where a current defense checks the attacker. |
| Biased Cognition | BIASED_COGNITION | Timing | H | Apply the Focus buff and scheduled losses at their owner-side hooks. Never recalculate a previously committed Orb payload due to later Focus loss. |
| Boost Away | BOOST_AWAY | Clean | — | Grant Block and add the local Status immediately. |
| Boot Sequence | BOOT_SEQUENCE | Clean | — | Grant Block immediately. Preserve Innate and Exhaust. |
| Buffer | BUFFER | Timing | C | Activate immediately and consume a charge only on a qualifying HP-loss event, in resolution order. |
| Bulk Up | BULK_UP | Timing | H | Change Orb capacity and local Strength and Dexterity immediately. Any triggered Orb event follows the Orb timing rules. |
| Capacitor | CAPACITOR | Clean | — | Increase the owner's Orb capacity immediately. |
| Chaos | CHAOS | Timing | H, K | Select the Orb with deterministic RNG at play. Route any evoke caused by channeling by payload type. |
| Charge Battery | CHARGE_BATTERY | Clean | — | Grant Block now and schedule energy for next planning. |
| Chill | CHILL | Timing | H, I | Count legal enemy units when played. Channel Frost immediately and route overflow evokes by payload type. |
| Claw | CLAW | Timing | B | Capture this hit before increasing the scaling for future Claw commitments. |
| Cold Snap | COLD_SNAP | Timing | H | Queue the attack and channel Frost now. Any immediate Frost evoke Block can help defend this clash. |
| Compact | COMPACT | Clean | — | Grant Block and transform local Status cards into Fuel immediately. |
| Compile Driver | COMPILE_DRIVER | Timing | H | Measure distinct Orbs and draw immediately. Queue only the attack damage. |
| Consuming Shadow | CONSUMING_SHADOW | Timing | H | Channel Dark now and evoke at planning cleanup. Local effects happen at the hook and harmful ones enter the next sequence. |
| Coolant | COOLANT | Clean | — | Count Orb types and grant Block at the start of planning. |
| Coolheaded | COOLHEADED | Timing | H | Channel Frost and draw immediately. Route a displaced Orb's effects according to its own timing. |
| Creative AI | CREATIVE_AI | Clean | — | Generate a legal Power at the start of planning. |
| Darkness | DARKNESS | Timing | H | Channel now and grow Dark at its passive event. Freeze evoked damage when the Orb fires. |
| Defend | DEFEND_DEFECT | Clean | — | Grant Block immediately. |
| Defragment | DEFRAGMENT | Timing | H | Increase Focus immediately. It does not retroactively change an Orb event already queued. |
| Double Energy | DOUBLE_ENERGY | Clean | — | Double available planning energy immediately. |
| Dualcast | DUALCAST | Timing | H | Evoke the selected Orb twice now. Resolve resource or defensive effects immediately and queue offensive payloads as distinct events. |
| Echo Form | ECHO_FORM | Timing | F | Repeat the full card play during planning. Apply immediate components and append each repeated harmful event in order. |
| Energy Surge | ENERGY_SURGE | PvE | I | Its party-wide energy grant has no co-op recipient in a 1v1 duel. |
| Feral | FERAL | Clean | — | Check cost at play and return the eligible card immediately. Its delayed hit stays queued. |
| Fight Through | FIGHT_THROUGH | Clean | — | Grant Block and put Wounds into the owner's discard pile immediately. |
| Flak Cannon | FLAK_CANNON | Timing | B | Exhaust Status cards now and record the resulting hit count and legal targeting before reveal. |
| Focused Strike | FOCUSED_STRIKE | Timing | H | Queue the hit and apply temporary Focus during current planning. Freeze offensive Orb values as they fire before expiring Focus. |
| FTL | FTL | Clean | — | Check the planning play count and draw now if eligible. Queue the attack. |
| Fusion | FUSION | Timing | H | Channel Plasma immediately. Overflow evokes follow the displaced Orb's rules. Plasma energy follows its usual owner-side hook. |
| Genetic Algorithm | GENETIC_ALGORITHM | Design | L | Block is immediate. Decide whether play in practice bouts and all rivalry bouts contributes to permanent growth between fights. |
| Glacier | GLACIER | Timing | H | Grant Block and channel Frost immediately. Evoked offensive effects go to the queue. |
| Glasswork | GLASSWORK | Timing | H | Grant Block and channel Glass immediately. Queue Glass damage when it is emitted with Focus and decay accounted for at that event. |
| Go for the Eyes | GO_FOR_THE_EYES | Timing | A | Check for a committed incoming attack this round. Weak helps now and the hit queues. The free opening and Poison-only intents do not qualify. |
| Gunk Up | GUNK_UP | Clean | — | Queue three separate hits and add the Slimed to your discard pile immediately. |
| Hailstorm | HAILSTORM | Timing | E, H | Check Frost at the planning-end hook. Queue and announce its damage instead of adding surprise damage to the current clash. |
| Helix Drill | HELIX_DRILL | Timing | B | Snapshot the energy spent on other cards at play. Later energy spending cannot change the committed hit. |
| Hibernate | HIBERNATE | PvE | I | Keep the co-op Frost sharing rule in co-op. A self-only duel version would be a redesign of its shared effect. |
| Hologram | HOLOGRAM | Clean | — | Grant Block and choose a discard-pile card during planning. |
| Hotfix | HOTFIX | Timing | H | Temporary Focus modifies Orbs while active. Record values of harmful Orb events when emitted. |
| Hyperbeam | HYPERBEAM | Timing | H | Queue the damage and apply the current-turn Focus loss immediately so subsequent Orb emissions use it. |
| Ice Lance | ICE_LANCE | Timing | H | Queue damage and channel Frost now. Immediate Block and delayed overflow damage use their normal windows. |
| Ignition | IGNITION | PvE | I | The Plasma channel requires another allied player. |
| Imitation Learning | IMITATION_LEARNING | PvE | I, K | Copying an ally's private plays is co-op behavior. A duel version would need deliberate public replication rules. |
| Iteration | ITERATION | Clean | — | Resolve its extra draw as soon as the owner's first Status draw triggers. |
| Leap | LEAP | Clean | — | Grant Block immediately. |
| Lightning Rod | LIGHTNING_ROD | Timing | H | Grant Block now. Run scheduled channel actions before planning and queue offensive overflow evokes. |
| Loop | LOOP | Timing | H | Trigger the appropriate Orb at the start of planning. Immediate effects help now and damage enters the next sequence. |
| Machine Learning | MACHINE_LEARNING | Clean | — | Increase the owner's normal planning draw. |
| Meteor Strike | METEOR_STRIKE | Timing | H | Queue the hit. Channel Plasma now and route the overflow Orb payloads independently. |
| Modded | MODDED | Clean | — | Increase capacity, draw, and raise this card's future cost during planning. |
| Momentum Strike | MOMENTUM_STRIKE | Clean | — | Queue the hit and set the card's future cost at play. |
| Multi-Cast | MULTI_CAST | Timing | H | Resolve the repeated evoke at play using the exact chosen Orb and X. Preserve all separately queued harmful events. |
| Null | NULL | Timing | A, H | Apply Weak defensively and channel Dark now. Queue damage separately and preserve any offensive Orb events in order. |
| One for All | ONE_FOR_ALL | PvE | I | Keep the shared Power in co-op. Applying it to the rival would let a player's hidden play alter the rival's attack damage. |
| Overclock | OVERCLOCK | Clean | — | Draw immediately and add Burn to the owner's discard pile. |
| Quadcast | QUADCAST | Timing | H | Queue each offensive evoke separately. Resolve Frost Block or Plasma energy immediately at the evoke. |
| Rainbow | RAINBOW | Timing | H | Channel the Orbs in order during planning, routing each overflow separately. |
| Reboot | REBOOT | Clean | — | Shuffle and draw during planning with deterministic RNG. |
| Refract | REFRACT | Timing | H | Queue the separate card hits and channel both Glass Orbs now. Preserve offensive overflow events in queue order. |
| Rocket Punch | ROCKET_PUNCH | Clean | — | Resolve the local Status-triggered discount until played, draw now, and queue the hit. |
| Scavenge | SCAVENGE | Clean | — | Exhaust the chosen card now and schedule the energy grant next planning. |
| Scrape | SCRAPE | Clean | — | Draw and filter the cards immediately. Queue the attack. |
| Shadow Shield | SHADOW_SHIELD | Timing | H | Block and channel Dark now. Queue offensive damage caused by an overflow evoke. |
| Shatter | SHATTER | Timing | H | Queue the attack. Run each evoke at play and preserve offensive events in order while granting defense or energy immediately. |
| Signal Boost | SIGNAL_BOOST | Timing | F | Repeat the eligible Power during planning. Its emitted effects go through normal timing independently. |
| Skim | SKIM | Clean | — | Draw immediately. |
| Smokestack | SMOKESTACK | Timing | E | A local Status creation creates a distinct announced non-Attack damage event for next clash. |
| Spinner | SPINNER | Timing | H | Channel at the start of planning. Queue Glass damage when it fires and apply its state changes at that event. |
| Storm | STORM | Timing | H | Channel at the Power's planning play hook and queue any damage from a displaced Orb. |
| Strike | STRIKE_DEFECT | Clean | — | Queue its fixed attack. |
| Subroutine | SUBROUTINE | Clean | — | Gain energy as each Power is played. |
| Sunder | SUNDER | Design | G | The projected hit can show lethal. Award the kill refund only for a real kill. Breaking Osty's shield is not a kill, and a duel-ending refund has no planning window to use it. |
| Supercritical | SUPERCRITICAL | Clean | — | Gain energy immediately. |
| Sweeping Beam | SWEEPING_BEAM | Clean | — | Draw immediately and queue the attack against legal enemy targets. |
| Synchronize | SYNCHRONIZE | Timing | H | Check unique Orb types and apply temporary Focus during planning. Capture affected payloads before expiration. |
| Synthesis | SYNTHESIS | Clean | — | Make the next eligible Power free immediately and queue the attack. |
| Tempest | TEMPEST | Timing | H | Snapshot X and channel in order now. Each overflow evoke keeps its own timing and event. |
| Tesla Coil | TESLA_COIL | Timing | H | Queue the attack, trigger Lightning now, and preserve its separately queued non-Attack events and chosen targets. |
| Thunder | THUNDER | Timing | H | Attach damage to the actual Lightning evoke and its selected targets. Announce the resulting offensive events together. |
| Trash to Treasure | TRASH_TO_TREASURE | Timing | H, K | Trigger the channel at local Status creation and route overflow effects in order. Keep RNG deterministic. |
| TURBO | TURBO | Clean | — | Gain energy and add your own Void during planning. |
| Uproar | UPROAR | Timing | F | Queue both hits and autoplay the selected Attack in planning. Resolve local effects and append any harmful payload in generated order. |
| Voltaic | VOLTAIC | Timing | H | Snapshot the Lightning channel count before emitting the new channels and preserve each overflow event. |
| White Noise | WHITE_NOISE | Clean | — | Generate a legal Power and apply its temporary cost immediately. |
| Zap | ZAP | Timing | H | Channel immediately. If a full rack causes an evoke, split immediate resource or defensive effects from the queued damage. |

## Colorless (65)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Alchemize | ALCHEMIZE | Design | K | Procure immediately, but require a duel-legal potion pool and apply the same offense, defense, and warning rules to any potion played. |
| Anointed | ANOINTED | Clean | — | Move eligible Rare cards into the hand during planning. |
| Automation | AUTOMATION | Clean | — | Count the owner's draws as they happen and grant energy on the triggering draw. |
| Beacon of Hope | BEACON_OF_HOPE | PvE | I | Sharing the owner's Block with allies has no recipient in 1v1. |
| Beat Down | BEAT_DOWN | Timing | F, K | Pick the random Attacks during planning and apply ordinary play hooks to each. Queue damaging components in selection order. |
| Believe in You | BELIEVE_IN_YOU | PvE | I | The required ally does not exist in a 1v1 bout. |
| Bolas | BOLAS | Clean | — | Return the card next planning turn independently of its queued hit. |
| Calamity | CALAMITY | Clean | — | Generate the random Attack on play rather than when the owner's queued attack lands. |
| Catastrophe | CATASTROPHE | Timing | F | Autoplay on the planning turn. Queue each harmful payload in the generated order and apply local or defensive components immediately. |
| Coordinate | COORDINATE | PvE | I | Retain the ally-targeted Strength grant in co-op. |
| Dark Shackles | DARK_SHACKLES | Timing | A | Apply temporary Strength loss per hit to the current incoming sequence and restore it after the clash. |
| Discovery | DISCOVERY | Clean | — | Generate choices and apply the temporary cost to the selected card during planning. |
| Dramatic Entrance | DRAMATIC_ENTRANCE | Clean | — | Queue one announced attack per legal enemy target. Preserve Innate and Exhaust. |
| Entropy | ENTROPY | Clean | — | Transform a legal card at the start of planning. The generated pool still respects duel legality. |
| Equilibrium | EQUILIBRIUM | Clean | — | Grant Block immediately and retain the hand at the normal planning cleanup. |
| Eternal Armor | ETERNAL_ARMOR | Timing | C | Apply Plating now. Schedule Block generation before the incoming trade and consume Plating on qualifying HP loss. |
| Fasten | FASTEN | Clean | — | Boost Defend when its Block is granted in planning. |
| Finesse | FINESSE | Clean | — | Grant Block and draw immediately. |
| Fisticuffs | FISTICUFFS | Timing | G | Grant Block immediately from the projected hit. Keep that Block even if the actual hit is blocked later. Do not award Block again at impact. |
| Flash of Steel | FLASH_OF_STEEL | Clean | — | Draw on play and queue the attack damage. |
| Gang Up | GANG_UP | PvE | I | Its conditional bonus requires another player fighting the same enemy. The rival's attacks cannot fulfill that role in 1v1. |
| Gold Axe | GOLD_AXE | Timing | B, I, K | Snapshot the owner's count on play. If the base co-op count includes the rival, only use their previously revealed plays to avoid hidden ordering dependence. |
| Hand of Greed | HAND_OF_GREED | Design | G, L | Award Gold only for an attributable qualifying lethal at impact. Decide whether duel Gold carries into the climb and how a double KO awards it. |
| Hidden Gem | HIDDEN_GEM | Clean | — | Select and mark a deterministic eligible card. Replay uses the ordinary planning pipeline when that card is later played. |
| Huddle Up | HUDDLE_UP | PvE | I | The shared draw effect assumes a co-op party. Giving the rival cards midplanning would change the card's role and privacy. |
| Impatience | IMPATIENCE | Clean | — | Check the owner's current hand and draw immediately. |
| Intercept | INTERCEPT | PvE | I | Redirecting an ally's incoming attacks needs a friendly recipient distinct from the rival. |
| Jack of All Trades | JACK_OF_ALL_TRADES | Clean | — | Generate a card immediately from the duel-legal Colorless pool. |
| Jackpot | JACKPOT | Clean | — | Generate the free cards during planning and queue the fixed attack. |
| Knockdown | KNOCKDOWN | PvE | I | Its signature bonus requires an ally attacking the marked enemy. |
| Lift | LIFT | PvE | I | The targeted Block recipient must be an ally. |
| Master of Strategy | MASTER_OF_STRATEGY | Clean | — | Draw immediately during planning. |
| Mayhem | MAYHEM | Timing | F | Autoplay from the owner's pile when planning starts. Harmful output joins the next announced sequence. |
| Mimic | MIMIC | PvE | I, K | The intended Block donor is another ally. Copying privately played rival Block would also reveal hidden information. |
| Mind Blast | MIND_BLAST | Timing | B | Snapshot the draw pile size at play so future draws cannot change the announced damage. |
| Nostalgia | NOSTALGIA | Clean | — | Move the first eligible card at its planning play hook while preserving its committed attack event independently. |
| Omnislice | OMNISLICE | Timing | G, I | In 1v1 there is no secondary target. Osty is a shield and cannot receive a separate cleave. |
| Panache | PANACHE | Timing | E | Count planning plays immediately and announce the triggered non-Attack damage as its own queued event. |
| Panic Button | PANIC_BUTTON | Timing | F | Grant the initial Block now. Define the two-turn restriction to cover planning windows explicitly so its first tick cannot erase a future restriction. |
| Prep Time | PREP_TIME | Timing | B | Grant Vigor at the start of planning. Consume and attach it to the next eligible attack when played. |
| Production | PRODUCTION | Clean | — | Gain energy during planning. |
| Prolong | PROLONG | Timing | B | Snapshot the Block amount at the card's defined evaluation point before it is spent in the clash. Grant that amount next turn. |
| Prowess | PROWESS | Timing | B | Dexterity helps current Block. Strength boosts attacks committed after the gain and cannot secretly raise an announced hit. |
| Purity | PURITY | Clean | — | Select and Exhaust the owner's cards during planning. |
| Rally | RALLY | PvE | I | The shared Block assumes a co-op party. Do not grant a rival hidden defensive resources by substituting them for an ally. |
| Rend | REND | Timing | A | Count offensive-eligible debuffs in queue order. Include a same-sequence application if due before Rend and exclude defensive-only projections. |
| Restlessness | RESTLESSNESS | Clean | — | Check the current hand, then resolve draw and energy gain immediately. |
| Rolling Boulder | ROLLING_BOULDER | Timing | E | Publish the next forecastable damage event before its defense window and advance the counter at the scheduled hook exactly once. |
| Salvo | SALVO | Clean | — | Apply Retain for current planning cleanup and queue the attack. |
| Scrawl | SCRAWL | Clean | — | Fill the current hand during planning. |
| Secret Technique | SECRET_TECHNIQUE | Clean | — | Search the owner's pile for the chosen Skill during planning. |
| Secret Weapon | SECRET_WEAPON | Clean | — | Search the owner's pile for the chosen Attack during planning. |
| Seeker Strike | SEEKER_STRIKE | Clean | — | Make the draw-pile choice now and queue damage. |
| Shockwave | SHOCKWAVE | Timing | A | Apply Weak defensively now and put offensive Vulnerable in the next sequence. Count each debuff once. |
| Splash | SPLASH | Clean | — | Offer legal cross-character Attacks during planning. Each chosen card follows its own duel ruling. |
| Stratagem | STRATAGEM | Clean | — | Make the card choice when your pile shuffles using deterministic ordering for network play. |
| Tag Team | TAG_TEAM | PvE | I | Replaying the next attack from another player assumes a teammate attacking the same target. |
| The Ball | THE_BALL | PvE | I | There is no eligible ally to receive and continue its combat-wide scaling. |
| The Bomb | THE_BOMB | Timing | E | Publish a countdown. Announce the blast before the last planning window and fire in the advertised clash without an extra turn of delay. |
| The Gambit | THE_GAMBIT | Timing | G | Resolve Block now. Flag defeat on qualifying unblocked attack damage and adjudicate after both players' commitments and retaliation resolve. |
| Thinking Ahead | THINKING_AHEAD | Clean | — | Draw and top-deck the selected card immediately. |
| Thrumming Hatchet | THRUMMING_HATCHET | Clean | — | Return the card next planning turn independently of its queued hit. |
| Ultimate Defend | ULTIMATE_DEFEND | Clean | — | Grant Block immediately. |
| Ultimate Strike | ULTIMATE_STRIKE | Clean | — | Queue its fixed attack. |
| Volley | VOLLEY | Timing | B, I, K | Snapshot X and queue separate hits. In 1v1 the opposing player is the sole target, with Osty routing as defense. |
