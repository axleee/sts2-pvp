# Card audit for Ironclad, Silent, and Regent

Main branch v0.111.1. Review includes the base and upgraded forms under each catalog ID. Clean means the effect follows the shared duel rules. Timing means a hook or duration needs an explicit mapping. Design means the duel needs a ruling. PvE means the card stays in cooperative or campaign combat.

Card data was checked against the extracted [Spire Codex catalog](https://github.com/ptrlrd/spire-codex) and [Mega Crit's main-branch patch notes](https://store.steampowered.com/news/app/2868840/view/708914425087656392). The rulings apply to the proposed [combat model](COMBAT.md).

See [shared case lookup](CARD-AUDIT-CASES.md) for the case labels and [proposed rulings](CARD-AUDIT.md#shared-edge-cases).

## Ironclad

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Aggression | AGGRESSION | Clean | — | Resolve discard retrieval and temporary upgrade at the start of planning. |
| Anger | ANGER | Clean | — | Queue the hit and add the copy to discard during play. |
| Armaments | ARMAMENTS | Clean | — | Block and upgrade eligible hand cards immediately. |
| Ashen Strike | ASHEN_STRIKE | Clean | — | Record the exhaust-pile count when played. |
| Barricade | BARRICADE | Clean | — | Keep remaining Block between clashes as usual. |
| Bash | BASH | Timing | A | Enable current defensive Vulnerable checks, then put offensive Vulnerable after the queued hit. Count one application. |
| Battle Trance | BATTLE_TRANCE | Clean | — | Draw now and close further draws for this planning turn. |
| Blaze | BLAZE | PvE | I | Ally-only Strength grant has no intended recipient in a duel. |
| Blood Wall | BLOOD_WALL | Clean | — | Pay HP and gain Block now. |
| Bloodletting | BLOODLETTING | Clean | — | Pay HP and gain energy now. |
| Bludgeon | BLUDGEON | Clean | — | Queue the single large hit. Review burst balance separately. |
| Body Slam | BODY_SLAM | Clean | — | Snapshot your Block when played, before incoming hits consume it. |
| Brand | BRAND | Clean | — | Pay HP, exhaust a hand card, and gain Strength for later plays this turn. |
| Break | BREAK | Timing | A | Use Bash timing with a larger Vulnerable application and an announced heavy hit. |
| Breakthrough | BREAKTHROUGH | Clean | — | Pay HP now and queue the area hit against the opposing side. |
| Bully | BULLY | Timing | A | Calculate the stack-based bonus from Vulnerable already in force or applied earlier in the announced sequence. |
| Burning Pact | BURNING_PACT | Clean | — | Resolve the player's exhaust choice and draw immediately. |
| Cascade | CASCADE | Timing | F | Resolve autoplay in deck order. Local effects happen now and attacks queue once. |
| Cinder | CINDER | Clean | — | Exhaust the selected random hand card now and queue the hit. |
| Colossus | COLOSSUS | Timing | A | Gain Block now. Read current defensive Vulnerable on the attacker and expire after this clash. |
| Conflagration | CONFLAGRATION | Clean | — | Keep all hits separate and queue them against the opposing side. |
| Corruption | CORRUPTION | Clean | — | Skill costs and exhaust apply during planning. |
| Crimson Mantle | CRIMSON_MANTLE | Clean | — | At planning start, pay HP and gain Block after the usual reset. |
| Cruelty | CRUELTY | Timing | A | Include its Vulnerable damage modifier in the announced sequence. No late amplification of old intent. |
| Dark Embrace | DARK_EMBRACE | Clean | — | Draw on each actual exhaust event during planning. |
| Defend | DEFEND_IRONCLAD | Clean | — | Gain Block against this clash immediately. |
| Demon Form | DEMON_FORM | Clean | — | Gain Strength at planning start and use it on newly queued attacks. |
| Demonic Shield | DEMONIC_SHIELD | PvE | I | Block transfer is intended for an ally rather than your rival. |
| Dismantle | DISMANTLE | Timing | A | Determine whether it hits twice using committed Vulnerable and prior events in the same sequence. |
| Dominate | DOMINATE | Timing | A | Count projected stacks once to grant Strength while planning and queue the offensive Vulnerable. |
| Drum of Battle | DRUM_OF_BATTLE | Clean | — | Draw during play. Grant energy when the card is exhausted. |
| Evil Eye | EVIL_EYE | Clean | — | Use the planning turn's exhaust log when awarding immediate Block. |
| Expect a Fight | EXPECT_A_FIGHT | Clean | — | Read current Strength for immediate Block. Check PvP scaling in playtests. |
| Feed | FEED | Design | G, L | Resolve Fatal at impact. Decide if and how the max-HP gain persists between bouts. |
| Feel No Pain | FEEL_NO_PAIN | Clean | — | Award Block when each exhaust occurs. |
| Fiend Fire | FIEND_FIRE | Clean | — | Exhaust now and queue one distinct hit per card consumed. |
| Fight Me! | FIGHT_ME | Timing | A | Own Strength helps later plays. Grant the enemy Strength without increasing their already announced strike. |
| Flame Barrier | FLAME_BARRIER | Timing | C | Block is immediate. Announce the retaliation and attach eligibility only to later attack choices. |
| Forgotten Ritual | FORGOTTEN_RITUAL | Clean | — | Gain energy and exhaust during planning. |
| Havoc | HAVOC | Timing | F | Autoplay and exhaust in planning. Queue the played card's offense normally. |
| Headbutt | HEADBUTT | Clean | — | Queue the hit and choose the recovered card immediately. |
| Hellraiser | HELLRAISER | Timing | F | A drawn Strike can autoplay now, but its damage joins the next intent. Preserve chain ordering. |
| Hemokinesis | HEMOKINESIS | Clean | — | Pay HP at play and queue the hit. |
| Howl from Beyond | HOWL_FROM_BEYOND | Timing | F | Exhaust-pile autoplay belongs to the owner's end-of-planning hooks and queues for next clash. |
| Impervious | IMPERVIOUS | Clean | — | Gain current Block and exhaust now. |
| Infernal Blade | INFERNAL_BLADE | Clean | — | Generate immediately from the approved pool. Keep the free-play window on this planning turn. |
| Inferno | INFERNO | Timing | E, F | Decide whether clash HP loss qualifies as own-turn damage. Any generated offense must be announced for a later clash. |
| Inflame | INFLAME | Clean | — | Current Strength supports new attacks, leaving old intent fixed. |
| Iron Wave | IRON_WAVE | Clean | — | Block now, damage next clash. |
| Juggernaut | JUGGERNAUT | Timing | E | Block remains immediate and its triggered damage enters the next announced sequence. |
| Juggling | JUGGLING | Clean | — | Count Attack plays at commit time and add the copy immediately. |
| Mangle | MANGLE | Timing | A | Apply temporary Strength loss against the current clash. Queue the attack separately. |
| Midnight | MIDNIGHT | Design | K | A shared exhaust discount depends on private rival actions. Exclude in v1 or define a public count cutoff. |
| Molten Fist | MOLTEN_FIST | Timing | A | Queue the hit before doubling offensive Vulnerable. Preview later hits with the doubled stacks. |
| Not Yet | NOT_YET | Clean | — | Heal immediately and exhaust. |
| Offering | OFFERING | Clean | — | Pay HP, gain energy, and draw during planning. |
| One-Two Punch | ONE_TWO_PUNCH | Timing | F | Replay the card in planning, carrying each replayed offensive sequence and its effects into intent. |
| Outrage | OUTRAGE | Design | I | Its multiplayer copy enters enemy zones. Decide whether announced discard injection is allowed. |
| Pact's End | PACTS_END | Clean | — | Check the exhaust threshold during planning and queue the area hit. |
| Perfected Strike | PERFECTED_STRIKE | Clean | — | Snapshot the relevant Strike card count at play. |
| Pillage | PILLAGE | Clean | — | Draw through the first non-Attack immediately and queue the hit. |
| Pommel Strike | POMMEL_STRIKE | Clean | — | Draw now and queue the hit. |
| Primal Force | PRIMAL_FORCE | Clean | — | Transform hand attacks immediately. Generated Giant Rock uses the usual attack queue. |
| Pyre | PYRE | Clean | — | Grant extra energy during the owner's planning start. |
| Rage | RAGE | Clean | — | Award immediate Block when Attacks are played, before their hits land. |
| Rampage | RAMPAGE | Clean | — | Queue this play's damage and increment the card for future plays. |
| Rupture | RUPTURE | Timing | F | Define whether clash HP loss is own-turn loss. New Strength never raises already announced damage. |
| Second Wind | SECOND_WIND | Clean | — | Exhaust non-Attacks and award Block immediately. |
| Setup Strike | SETUP_STRIKE | Timing | B | Queue its hit before granting temporary Strength to subsequent plays. Snapshot that bonus for their arrival. |
| Shrug It Off | SHRUG_IT_OFF | Clean | — | Block and draw now. |
| Spite | SPITE | Timing | B, F | Read qualifying HP loss when played and commit the hit count. Decide which clash damage counts for this-turn effects. |
| Stampede | STAMPEDE | Timing | F, K | Autoplay while closing the owner's planning window and queue its attack. Respect deterministic hand selection. |
| Stoke | STOKE | Clean | — | Exhaust and generate from the approved card pool during play. |
| Stomp | STOMP | Clean | — | Use this plan's completed Attack plays to compute its cost. |
| Stone Armor | STONE_ARMOR | Timing | C | Place Plating's Block before incoming hits, then apply wear after qualifying hits. |
| Strike | STRIKE_IRONCLAD | Clean | — | Queue one hit. |
| Sword Boomerang | SWORD_BOOMERANG | Clean | — | Preserve separate hits. Against a single eligible target all hit the rival. |
| Tank | TANK | PvE | I | The ally protection and self-damage trade belong to teams. |
| Taunt | TAUNT | Timing | A | Block now. Use defensive Vulnerable immediately if relevant and queue the offensive application once. |
| Tear Asunder | TEAR_ASUNDER | Timing | B, F | Snapshot the HP-loss event count for announced hit count rather than growing mid-clash. |
| Thrash | THRASH | Clean | — | Select and exhaust the random hand Attack at play. Carry the computed bonus on both hits. |
| Thunderclap | THUNDERCLAP | Timing | A | Queue damage before offensive Vulnerable. Apply the latter to subsequent hits within the sequence. |
| Tremble | TREMBLE | Timing | A | Use the shared Vulnerable timing even without attached attack damage. |
| True Grit | TRUE_GRIT | Clean | — | Gain Block and exhaust the random or chosen hand card now. |
| Twin Strike | TWIN_STRIKE | Clean | — | Queue two separate hits. |
| Unmovable | UNMOVABLE | Clean | — | Double the first qualifying immediate card Block grant in each planning window. |
| Unrelenting | UNRELENTING | Clean | — | Queue the hit and discount the next Attack play now. |
| Uppercut | UPPERCUT | Timing | A | Weak helps against the current clash. Queue damage followed by offensive Vulnerable. |
| Vicious | VICIOUS | Timing | G | Choose when the draw fires. A planning-time draw preserves combos but must count the Vulnerable application only once. |
| Whirlwind | WHIRLWIND | Clean | — | Lock X on play and queue separate area hits. |

## Silent

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Abrasive | ABRASIVE | Timing | C | Dexterity is immediate. Announce Thorns before the opponent chooses attacks it can punish. |
| Accelerant | ACCELERANT | Timing | D | Specify extra Poison ticks in the preview and use the same tick and decay order at resolution. |
| Accuracy | ACCURACY | Clean | — | Carry its Shiv damage bonus into newly queued hits. |
| Acrobatics | ACROBATICS | Clean | — | Draw, then discard immediately. Sly can fire normally. |
| Adrenaline | ADRENALINE | Clean | — | Resolve energy and draw during planning. |
| Afterimage | AFTERIMAGE | Clean | — | Grant Block as each card is played, including queued attacks. |
| Anticipate | ANTICIPATE | Clean | — | Temporary Dexterity changes Block earned during this planning turn. |
| Assassinate | ASSASSINATE | Timing | A | Opening hit arrives next clash. Queue Vulnerable immediately after that hit. |
| Backflip | BACKFLIP | Clean | — | Block and draw now. |
| Backstab | BACKSTAB | Clean | — | Innate attack is queued on the setup round. Review free-opening burst. |
| Blade Dance | BLADE_DANCE | Clean | — | Create Shivs now. When played each queues a distinct hit. |
| Blade of Ink | BLADE_OF_INK | Timing | A | Generated Inky Shivs use immediate Weak and delayed hit rules. |
| Blade Symphony | BLADE_SYMPHONY | Design | I | A mutual hand gift changes both players' planning. Exclude in v1 or deliver at a shared boundary. |
| Blur | BLUR | Clean | — | Carry remaining Block through the next planning start. |
| Bouncing Flask | BOUNCING_FLASK | Timing | D, K | Queue distinct Poison applications. Resolve bounce targets and stack count under the Poison rules. |
| Bubble Bubble | BUBBLE_BUBBLE | Timing | D | Read active or earlier queued Poison when evaluating this announced application. |
| Bullet Time | BULLET_TIME | Clean | — | Apply current hand discounts and the draw lock while planning. |
| Burst | BURST | Timing | F | Replay the Skill in planning. Repeat its offensive events in order without advancing the clash. |
| Calculated Gamble | CALCULATED_GAMBLE | Clean | — | Discard and redraw now, resolving Sly in deterministic order. |
| Cloak and Dagger | CLOAK_AND_DAGGER | Clean | — | Block now and generate Shivs immediately. |
| Concoct | CONCOCT | PvE | I | Its on-hit Poison buff is meant for a teammate's attacks. |
| Corrosive Wave | CORROSIVE_WAVE | Timing | D | Count actual planning draws and queue Poison applications; no surprise same-clash damage. |
| Dagger Spray | DAGGER_SPRAY | Clean | — | Queue both area hits separately. |
| Dagger Throw | DAGGER_THROW | Clean | — | Queue the attack and resolve draw and discard now. |
| Dash | DASH | Clean | — | Block now and queue damage. |
| Deadly Poison | DEADLY_POISON | Timing | D | Queue the application. Show active Poison separately once it can tick. |
| Defend | DEFEND_SILENT | Clean | — | Gain Block immediately. |
| Deflect | DEFLECT | Clean | — | Gain Block immediately. |
| Dodge and Roll | DODGE_AND_ROLL | Clean | — | Give Block now and once next planning turn after the reset. |
| Echoing Slash | ECHOING_SLASH | Design | I | There is one opposing target in a duel. Test how the repeat behaves when that target is defeated. Osty never supplies a second target. |
| Envenom | ENVENOM | Timing | D | Apply Poison only after each unblocked qualifying hit. Newly added stacks follow the normal tick delay. |
| Escape Plan | ESCAPE_PLAN | Clean | — | Draw now and award Block immediately if the drawn card qualifies. |
| Expertise | EXPERTISE | Clean | — | Apply temporary Retain to exactly the cards drawn. |
| Expose | EXPOSE | PvE | A | Excluded from duels and duel card generation. |
| Fade | FADE | PvE | I | The temporary Dexterity gain targets an ally. |
| Fan of Knives | FAN_OF_KNIVES | Clean | — | Generate Shivs immediately and apply the new target pattern to later plays. |
| Finisher | FINISHER | Clean | — | Capture the number of prior Attacks played. Queue separate hits. |
| Flanking | FLANKING | PvE | I | Damage bonus needs a teammate attacking the same enemy. |
| Flechettes | FLECHETTES | Clean | — | Snapshot Skills in hand at play and queue one hit each. |
| Flick-Flack | FLICK_FLACK | Clean | — | A Sly autoplay happens during planning and queues area damage normally. |
| Footwork | FOOTWORK | Clean | — | Dexterity increases immediate Block grants. |
| Grand Finale | GRAND_FINALE | Clean | — | Check empty draw pile during play and queue the burst. Stress-test its dueling damage. |
| Hand Trick | HAND_TRICK | Clean | — | Gain Block and alter the chosen Skill's current planning version. |
| Haze | HAZE | Timing | A, D | Apply Weak now for defense. Queue Poison for the offensive sequence. |
| Hidden Daggers | HIDDEN_DAGGERS | Clean | — | Discard and create Shivs immediately. |
| Infinite Blades | INFINITE_BLADES | Clean | — | Generate the Shiv during planning start. |
| Knife Trap | KNIFE_TRAP | Timing | F | Replay each eligible exhaust-pile Shiv in a deterministic order and queue its applicable hits. |
| Leading Strike | LEADING_STRIKE | Clean | — | Create Shivs now and queue the played attack. |
| Leg Sweep | LEG_SWEEP | Timing | A | Block and Weak both help immediately. Any surviving Weak carries over after the clash. |
| Malaise | MALAISE | Timing | A | Take X on play and reduce the current barrage. Persistent Strength loss and surviving Weak carry forward. |
| Master Planner | MASTER_PLANNER | Clean | — | Add Sly during planning. Its resulting replays obey normal queue rules. |
| Memento Mori | MEMENTO_MORI | Clean | — | Snapshot actual discards in the planning turn for the queued hit. |
| Mirage | MIRAGE | Timing | D | Compute current Block from active Poison. Decide whether previewed but unapplied Poison counts. |
| Murder | MURDER | Clean | — | Snapshot total cards drawn for this hit when played. |
| Neutralize | NEUTRALIZE | Timing | A | Weak affects current incoming damage while Neutralize's own hit waits. |
| Nightmare | NIGHTMARE | Clean | — | Choose during planning and deliver copies next planning start. |
| Noxious Fumes | NOXIOUS_FUMES | Timing | D | Queue recurring Poison as a visible offensive event, including when triggered at planning start. |
| Outbreak | OUTBREAK | Design | D | Announce the forced tick as queued blockable damage. Test its decay and interaction with the ordinary tick and Accelerant. |
| Phantom Blades | PHANTOM_BLADES | Clean | — | Apply Retain and first-Shiv bonus by planning turn, carrying the bonus on that queued hit. |
| Piercing Wail | PIERCING_WAIL | Timing | A | Apply temporary Strength Down before incoming hits and restore it after this clash. |
| Pinpoint | PINPOINT | Clean | — | Use current planning Skill count for the cost. |
| Poisoned Stab | POISONED_STAB | Timing | D | Queue the hit, then Poison. The new stacks wait for their ordinary tick. |
| Pounce | POUNCE | Clean | — | Queue the attack and immediately discount the next played Skill. |
| Precise Cut | PRECISE_CUT | Clean | — | Lock remaining hand size on play for the queued hit. |
| Predator | PREDATOR | Clean | — | Queue damage and schedule the next-turn draw from play time. |
| Prepared | PREPARED | Clean | — | Draw and discard now. |
| Reflex | REFLEX | Clean | — | Sly draw resolves immediately during planning. |
| Ricochet | RICOCHET | Clean | — | Sly can queue several distinct hits. Targeting is simple with one eligible rival. |
| Serpent Form | SERPENT_FORM | Timing | E | Count cards when played and queue the power's damage per event. |
| Shadow Step | SHADOW_STEP | Timing | B | Discard now and bind the following planning turn's doubled damage to its queued attacks. |
| Shadowmeld | SHADOWMELD | Clean | — | Current Block grants are doubled during planning. |
| Sidestep | SIDESTEP | Clean | — | Schedule energy for the next planning turn. |
| Skewer | SKEWER | Clean | — | Snapshot X and preserve its individual hits. |
| Slice | SLICE | Clean | — | Queue one hit. |
| Snakebite | SNAKEBITE | Timing | D | Retain during planning and announce Poison before its later application. |
| Sneaky | SNEAKY | PvE | I | Its ally attack trigger presupposes a shared target. |
| Speedster | SPEEDSTER | Timing | E | Every qualifying planning draw queues damage for the next clash. |
| Storm of Steel | STORM_OF_STEEL | Clean | — | Discard and create Shivs now. Resolve Sly and generation in game order. |
| Strangle | STRANGLE | Timing | E | Track subsequent plays this planning turn and announce their direct HP loss by itself. |
| Strike | STRIKE_SILENT | Clean | — | Queue one hit. |
| Sucker Punch | SUCKER_PUNCH | Timing | A | Apply Weak defensively now. Queue its damage for next clash. |
| Suppress | SUPPRESS | Timing | A, F | Weak applies immediately and ticks even on the empty opening. Damage lands next round. |
| Survivor | SURVIVOR | Clean | — | Gain Block and discard now. |
| Tactician | TACTICIAN | Clean | — | Gain energy when Sly plays it during planning. |
| The Hunt | THE_HUNT | Design | G, L | Award Fatal only on actual impact. Decide whether a duel kill grants a campaign reward. |
| Tools of the Trade | TOOLS_OF_THE_TRADE | Clean | — | Run its draw and discard at planning start. |
| Tracking | TRACKING | Timing | A | Current Weak can reduce incoming damage but cannot boost your already announced attacks. Include the bonus in future intent. |
| Untouchable | UNTOUCHABLE | Clean | — | Immediate Block whether played directly or via Sly. |
| Up My Sleeve | UP_MY_SLEEVE | Clean | — | Create Shivs and update this card's cost now. |
| Well-Laid Plans | WELL_LAID_PLANS | Clean | — | Skip hand discard at the owner's planning close. |
| Wraith Form | WRAITH_FORM | Timing | C, F | Intangible applies now and ticks after clash. Its Dexterity drain occurs at the owner's following planning starts. |

## Regent

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Alignment | ALIGNMENT | Clean | — | Trade Stars for energy immediately. |
| Arsenal | ARSENAL | Clean | — | Gain Strength upon card creation. Apply it to later queued attacks. |
| Astral Pulse | ASTRAL_PULSE | Clean | — | Queue two distinct area hits. |
| Beat into Shape | BEAT_INTO_SHAPE | Design | G | Its Forge depends on hits this turn. Decide if projected earlier hits count in planning or Forge waits for actual impact. |
| BEGONE! | BEGONE | Clean | — | Transform the chosen hand card immediately. |
| Big Bang | BIG_BANG | Clean | — | Draw, grant resources, and Forge immediately. |
| Black Hole | BLACK_HOLE | Timing | E | Record each qualifying Star transaction and queue triggered damage separately. |
| Bombardment | BOMBARDMENT | Timing | F | Autoplay from exhaust at planning start and queue damage. The target still receives warning. |
| Bulwark | BULWARK | Clean | — | Block and Forge now. |
| Bundle of Joy | BUNDLE_OF_JOY | Clean | — | Generate from the approved Colorless pool during planning. |
| Celestial Might | CELESTIAL_MIGHT | Clean | — | Preserve the individual hits in the intent. |
| CHARGE!! | CHARGE | Clean | — | Transform the selected cards in the draw pile now. |
| Child of the Stars | CHILD_OF_THE_STARS | Clean | — | Grant immediate Block when paying Stars. |
| Cloak of Stars | CLOAK_OF_STARS | Clean | — | Gain Block on play. |
| Collision Course | COLLISION_COURSE | Clean | — | Add your own Debris now and queue the hit. |
| Comet | COMET | Timing | A | Weak mitigates the current trade. Queue damage and then offensive Vulnerable. |
| Conqueror | CONQUEROR | Timing | A | Apply the Forge now and carry the specific target's double-damage effect on newly queued Blade hits. |
| Constellation | CONSTELLATION | PvE | I | Draw, resources, and Block target a teammate. |
| Convergence | CONVERGENCE | Clean | — | Retain now and grant resources at the next planning turn. |
| Cosmic Indifference | COSMIC_INDIFFERENCE | Clean | — | Block now and choose discard retrieval immediately. |
| Crash Landing | CRASH_LANDING | Clean | — | Create Debris in your own hand now and queue offensive damage. |
| Crescent Spear | CRESCENT_SPEAR | Clean | — | Snapshot your Star-cost card count for the queued hit. |
| Crush Under | CRUSH_UNDER | Timing | A | Reduce the rival's current outgoing Strength. Queue your area hit for next clash. |
| Decisions, Decisions | DECISIONS_DECISIONS | Timing | F | Resolve repeated Skill plays and their local effects now. Queue their damage and offensive effects each time. |
| Defend | DEFEND_REGENT | Clean | — | Grant Block immediately. |
| Devastate | DEVASTATE | Clean | — | Queue the high single hit. Evaluate burst balance separately. |
| Dying Star | DYING_STAR | Timing | A | Apply temporary Strength Down now and queue the area hit. |
| Falling Star | FALLING_STAR | Timing | A | Apply Weak now, then announce hit and offensive Vulnerable together. |
| Foregone Conclusion | FOREGONE_CONCLUSION | Clean | — | Schedule the draw-pile selection for your next planning start. |
| Furnace | FURNACE | Clean | — | Forge at planning start. |
| Gamma Blast | GAMMA_BLAST | Timing | A | Apply Weak now and queue damage followed by offensive Vulnerable. |
| Gather Light | GATHER_LIGHT | Clean | — | Award Block and Stars immediately. |
| Genesis | GENESIS | Clean | — | Grant Stars at planning start. |
| Glimmer | GLIMMER | Clean | — | Draw and choose topdeck now. |
| Glitterstream | GLITTERSTREAM | Clean | — | Grant Block now and again after the next normal reset. |
| Glow | GLOW | Clean | — | Grant Stars and draw now, then resolve the independent delayed draw at planning start. |
| GUARDS!!! | GUARDS | Clean | — | Transform selected hand cards now. Apply the token's own rules when played. |
| Guiding Star | GUIDING_STAR | Clean | — | Queue damage and schedule draw from play time. |
| Hammer Time | HAMMER_TIME | PvE | I | Shared Forge requires teammates. |
| Heavenly Drill | HEAVENLY_DRILL | Clean | — | Snapshot X and commit the announced individual hit count. |
| Hegemony | HEGEMONY | Clean | — | Queue damage and schedule energy for next planning. |
| Heirloom Hammer | HEIRLOOM_HAMMER | Clean | — | Choose and create the copy now, then preserve the queued hit. |
| Hidden Cache | HIDDEN_CACHE | Clean | — | Grant the immediate and scheduled Stars at their ordinary planning windows. |
| I Am Invincible | I_AM_INVINCIBLE | Timing | F | Run the top-deck autoplay before current clash so its Block can help. |
| Kingly Kick | KINGLY_KICK | Clean | — | Apply cost reduction on actual draws. |
| Kingly Punch | KINGLY_PUNCH | Clean | — | Each draw updates later plays without inflating previously announced hits. |
| Knockout Blow | KNOCKOUT_BLOW | Design | G, L | Kill reward resolves at impact. Extra Stars only matter if other enemies remain or the campaign carries them forward. |
| Know Thy Place | KNOW_THY_PLACE | Timing | A | Weak affects current defense and Vulnerable goes into the offensive sequence once. |
| Largesse | LARGESSE | PvE | I | Card generation targets a teammate's hand. |
| Lunar Blast | LUNAR_BLAST | Clean | — | Count Skills played up to this point for the queued hit. |
| Make It So | MAKE_IT_SO | Clean | — | Count Skill plays when they occur and move the card to the hand at the threshold. |
| Manifest Authority | MANIFEST_AUTHORITY | Clean | — | Gain Block and generate an approved Colorless card immediately. |
| Meteor Shower | METEOR_SHOWER | Timing | A | Weak now. Queue each target's damage and then offensive Vulnerable. |
| Monarch's Gaze | MONARCHS_GAZE | Timing | A | Apply temporary Strength loss on an Attack play during planning, with no second application when damage lands. |
| Monologue | MONOLOGUE | Timing | B | Accumulate temporary Strength through card play and lock eligible bonus into the corresponding queued attacks. |
| Neutron Aegis | NEUTRON_AEGIS | Timing | C | Plating grants Block for the current clash and can wear from actual received hits. |
| Orbit | ORBIT | Clean | — | Track actual energy spent and return energy in planning. |
| Pale Blue Dot | PALE_BLUE_DOT | Clean | — | Count planning plays and schedule the qualifying draw. |
| Parry | PARRY | Clean | — | Grant Block immediately when you play Sovereign Blade, while its damage queues. |
| Particle Wall | PARTICLE_WALL | Clean | — | Grant Block and return the card to the hand now. |
| Patter | PATTER | Timing | B | Block is immediate. Bind Vigor to the next qualifying Attack play. |
| Photon Cut | PHOTON_CUT | Clean | — | Draw and topdeck now. Queue its damage. |
| Pillar of Creation | PILLAR_OF_CREATION | Clean | — | Award Block at each qualifying creation event. |
| Plot | PLOT | Design | I | Mutual draw can work on a shared future planning boundary if included in the duel pool. |
| Prophesize | PROPHESIZE | Clean | — | Draw now. |
| Quasar | QUASAR | Clean | — | Offer a deterministic random selection from the eligible card pool. |
| Radiate | RADIATE | Clean | — | Snapshot Stars gained this planning turn and queue the result. |
| Refine Blade | REFINE_BLADE | Clean | — | Forge now and schedule energy for the next planning turn. |
| Reflect | REFLECT | Timing | C | Block immediately. Announce reflection eligibility for later attack choices and decide how its temporary protection travels. |
| Resonance | RESONANCE | Timing | A | Self Strength affects newly committed hits. Enemy Strength loss aids current defense and persists. |
| Royal Gamble | ROYAL_GAMBLE | Clean | — | Spend and gain Stars now. Preserve upgraded Retain. |
| Royalties | ROYALTIES | Design | L | Define whether a duel counts as a combat that awards persistent campaign Gold. |
| Seeking Edge | SEEKING_EDGE | Clean | — | Forge immediately and update targeting for later Blade plays. |
| Seven Stars | SEVEN_STARS | Clean | — | Queue all seven distinct hits. Make the count visible for retaliation and mitigation decisions. |
| Shining Strike | SHINING_STRIKE | Clean | — | Gain Stars and topdeck the card now. Preserve this play's queued damage. |
| Solar Strike | SOLAR_STRIKE | Clean | — | Gain Stars now and queue the attack. |
| Spectrum Shift | SPECTRUM_SHIFT | Clean | — | Generate a legal Colorless card at planning start. |
| Spoils of Battle | SPOILS_OF_BATTLE | Clean | — | Forge and draw now. |
| Stardust | STARDUST | Clean | — | Lock X and preserve the individual random-target hits. |
| Strike | STRIKE_REGENT | Clean | — | Queue one hit. |
| Summon Forth | SUMMON_FORTH | Clean | — | Retrieve the Blade and apply Forge immediately. |
| Supermassive | SUPERMASSIVE | Clean | — | Lock the creation counter into this play's damage. |
| Sword Sage | SWORD_SAGE | Timing | F | Replay Blade plays in order. Queue damage and apply any associated immediate Block for each qualifying play. |
| Terraforming | TERRAFORMING | Timing | B | Consume Vigor on the qualifying Attack play and carry its bonus to impact. |
| The Sealed Throne | THE_SEALED_THRONE | Clean | — | Grant Stars as qualifying cards are played. |
| The Smith | THE_SMITH | Clean | — | Forge immediately. |
| Tutor | TUTOR | PvE | I | The search and draw are meant for a teammate. |
| Tyranny | TYRANNY | Clean | — | Draw and choose exhaust at planning start, retaining the game's ordering relative to other hooks. |
| Venerate | VENERATE | Clean | — | Gain Stars immediately. |
| Void Form | VOID_FORM | Timing | F, J | End only the owner's planning window and run its hooks. The rival can still finish their choices before the clash. |
| Wrought in War | WROUGHT_IN_WAR | Clean | — | Forge now and queue the attack. |
