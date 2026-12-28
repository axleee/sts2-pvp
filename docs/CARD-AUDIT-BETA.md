# Public-beta card audit

Public beta v0.113.1 adds 121 card IDs and changes 19 other entries in the fields reviewed. The other 576 IDs inherit their main ruling. The Fool, Tarot, and these changes are experimental. See [audit scope and sources](CARD-AUDIT.md) and [case lookup](CARD-AUDIT-CASES.md).

## The Fool (90)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| All Is Well | ALL_IS_WELL | Clean | — | New. Gain Block when your planning actions create Sadness. |
| Anguish | ANGUISH | Timing | B | New. Snapshot the Sadness creation count when you commit the attack. |
| Archery | ARCHERY | Clean | — | New. Gain Aim at start of planning. |
| Arrow Stab | ARROW_STAB | Timing | M | New. Check local Arrow availability now and retrieve the chosen Shot card immediately. |
| Blossom Shot | BLOSSOM_SHOT | Design | G, M | New. Reserve the Arrow now. Damage-based Stretch is earned only on hit and must survive into a planning window where it can be used. |
| Blot out the Sky | BLOT_OUT_THE_SKY | Timing | K, M | New. Generate a legal Shoot card now and keep its local discount. |
| Bounce | BOUNCE | Clean | — | New. Gain Stretch now and return the card at next planning start. |
| Bow Smack | BOW_SMACK | Design | G, M | New. For the immediate energy reward, decide whether Impaled means public state or includes the projected earlier Shot in this hand. |
| Brace | BRACE | Clean | — | New. Spend X and resolve each Aim gain locally. |
| Brighten Up | BRIGHTEN_UP | Clean | — | New. Create Sadness and Joy in hand now. |
| Cho Barbs | CHO_BARBS | Timing | C | New. Grant Block immediately and announce the one-window Thorns before eligible commitments. |
| Cho Chorus | CHO_CHORUS | Timing | F, M | New. Grant local Block and autoplay the named cards in native order before lock. |
| Cho Firm | CHO_FIRM | Timing | M | New. Check local Arrow availability and grant both Block events now when eligible. |
| Cho Ki | CHO_KI | Clean | — | New. Grant Block and restore spent Stretch in the same planning turn. |
| Cho Limbs | CHO_LIMBS | Clean | — | New. Check current melodies for cost and grant two Block events immediately. |
| Cho Ready | CHO_READY | Clean | — | New. Grant Block and Aim immediately. |
| Coda | CODA | Clean | — | New. Price from current melodies and queue its hit. |
| Compost | COMPOST | Design | G, I | New. Decide how enemy death and a reward to all players work in a duel that usually ends on lethal. |
| Covering Fire | COVERING_FIRE | PvE | I | New. Requires an allied player to receive Block from Shoot. |
| Deep Stretch | DEEP_STRETCH | Clean | — | New. Gain Stretch and draw now. |
| Defend | DEFEND_FOOL | Clean | — | New. Grant Block immediately. |
| Dislike You | DISLIKE_YOU | Timing | A, M | New. Queue the shot vulnerability after its hit and apply it to later Shots in that sequence. |
| Divine Shot | DIVINE_SHOT | Timing | M | New. Reserve an Arrow and Aim now, then land the queued Shot. |
| Ecstasy | ECSTASY | Timing | K | New. Transform an eligible Sadness at start of planning using local seeded RNG. |
| Encore | ENCORE | Clean | — | New. Grant resources and enforce the new local play limit immediately. |
| Ennui | ENNUI | Clean | — | New. Create Sadness and draw at the native round-start hook. |
| Enrapture | ENRAPTURE | PvE | I | New. Requires an allied player for the targeted grants. |
| Ensemble | ENSEMBLE | PvE | I | New. Giving other players free cards needs an explicit versus redesign. |
| Epic Retrieval | EPIC_RETRIEVAL | Design | G, M | New. Decide when Dislodge becomes authoritative and where its energy payout can be spent. |
| Explosive Arrows | EXPLOSIVE_ARROWS | Timing | G, M | New. Trigger the area damage when Impale actually happens. Include it in the announced Shot payload when predictable. |
| Florescence | FLORESCENCE | Timing | B, M | New. Exhaust the selected pool now and attach that count to The Shot token. |
| Foolish Shot | FOOLISH_SHOT | Timing | M | New. Reserve and consume the Shot resources at planning and queue the hit. |
| Growth | GROWTH | Clean | — | New. Exhaust current Sadness cards and grant Stretch immediately. |
| Harmonic Shield | HARMONIC_SHIELD | Clean | — | New. Count current melodies and grant Block now. |
| Heavy Shot | HEAVY_SHOT | Timing | B, M | New. Capture doubled Aim contribution at commitment and queue the hit. |
| Hidden Roots | HIDDEN_ROOTS | Clean | — | New. Gain Stretch at planning start. |
| Hobbling Shot | HOBBLING_SHOT | Timing | A, M | New. Apply defensive Weak now and queue the Shot with its ordered offensive Vulnerable. |
| Honing | HONING | Timing | B, M | New. Apply the Arrow damage bonus to future commitments without inflating a locked attack. |
| Jest | JEST | Clean | — | New. Gain Block and add Sadness immediately. |
| Ki Chant | KI_CHANT | Clean | — | New. Resolve the private top-card selection and discard now. |
| Ki Hop | KI_HOP | Design | G, M | New. Choose public or projected Impaled for the draw gate. Preserve any immediate Adroit Block. |
| Ki Rest | KI_REST | Clean | — | New. Schedule energy and determine Retain from current melodies. |
| Ki Verse | KI_VERSE | Timing | F, M | New. Repeat the matching play locally, preserving its immediate and queued parts. |
| Ki Whip | KI_WHIP | Clean | — | New. Queue the hit and schedule energy for next planning. |
| Locked In | LOCKED_IN | Clean | — | New. Tutor a Shoot card from the local draw pile immediately. |
| Lost Lute | LOST_LUTE | Timing | F, M | New. Autoplay on the local melody event and preserve native play order. |
| Lullaby | LULLABY | Clean | — | New. Apply Block when the local melody condition completes. |
| Melodic Shot | MELODIC_SHOT | Timing | B, M | New. Capture melody hit count and Aim at commitment for a multi-hit Shot. |
| Motif | MOTIF | Clean | — | New. Draw as soon as a local melody is gained. |
| Mourning Blow | MOURNING_BLOW | Clean | — | New. Queue the damage and transform the played card immediately. |
| Mythic Form | MYTHIC_FORM | Timing | K, M | New. Generate seeded Tarot cards from the legal pool at start of planning. |
| Nail | NAIL | Design | A, G, M | New. Settle the Impaled gate, then split immediate Weak from its queued hit and Vulnerable. |
| Nock | NOCK | Clean | — | New. Gain Aim immediately. |
| Punch of Joy | PUNCH_OF_JOY | Timing | K | New. Queue damage and transform a local seeded Sadness immediately. |
| Quick Shot | QUICK_SHOT | Timing | M | New. Reserve Arrow and Aim at play and queue its damage. |
| Quietus | QUIETUS | Timing | B, M | New. Attach the multiplier and destroyed-Arrow outcome to the chosen Shot. Avoid also creating a recoverable Arrow. |
| Quiver | QUIVER | Clean | — | New. Increase local Arrow availability immediately. |
| Rain Shot | RAIN_SHOT | Design | G, I, M | New. No splash target in 1v1. Osty absorbs damage through shield routing, with no additional hit. |
| Rapid Shot | RAPID_SHOT | Timing | B, M | New. Reserve resources once for the Shot and keep separate hit events. |
| Recall | RECALL | Design | G, M | New. An actual Dislodge controls pile retrieval. Projected same-hand Impale needs a consistent rule. |
| Repeat Shot | REPEAT_SHOT | Timing | B, M | New. Capture X and the Shot modifiers at commitment. Keep each planned hit. |
| Rhythm Strike | RHYTHM_STRIKE | Timing | B | New. Capture current melody count and queue each hit. |
| Rummage | RUMMAGE | Clean | — | New. Draw then create Sadness in the current hand. |
| Self Deprecate | SELF_DEPRECATE | PvE | I | New. Local sadness works, but Joy distribution needs an allied team. |
| Serrated Arrows | SERRATED_ARROWS | Timing | A, M | New. An announced sequence can benefit from existing or its own projected Impale. Later plans cannot increase earlier intents. |
| Show Off | SHOW_OFF | Design | G, L, M | New. Grant Aim now and decide whether a duel kill can improve its permanent value. |
| Simpleton | SIMPLETON | Timing | F, K | New. Autoplay before publishing the next intent, with deterministic tie handling. |
| Sky Shot | SKY_SHOT | Timing | M | New. Reserve Archer resources at play and queue the Shot. |
| Song Path | SONG_PATH | Clean | — | New. Grant Block immediately on the owner's Cho event. |
| Sorrowful Strike | SORROWFUL_STRIKE | Clean | — | New. Create Sadness locally and queue damage. |
| Steady Cadence | STEADY_CADENCE | Clean | — | New. Draw from current melody count and queue the hit. |
| Strike | STRIKE_FOOL | Clean | — | New. Queue the single hit. |
| Timber | TIMBER | Design | G, I | New. Derive the area follow-up from an actual kill and settle whether any surviving targets remain. |
| Trick Shot | TRICK_SHOT | Timing | F, M | New. Return the card at play while reserving an Arrow per use and retaining each queued hit. |
| Tune | TUNE | Clean | — | New. At lock, check the melody and carry the discount into the next eligible play. |
| Uproot | UPROOT | Design | A, G, M | New. Resolve the Impaled gate and Arrow return consistently, then queue offensive Vulnerable. |
| Violent Chord | VIOLENT_CHORD | Timing | F, M | New. A melody event queues non-Attack damage for the next announced clash. |
| Vitriol | VITRIOL | Timing | A | New. Apply Weak against the incoming sequence and create Sadness now. |
| Wah Blast | WAH_BLAST | Timing | B | New. Capture the melody gate and queue one or two hits. |
| Wah Cho | WAH_CHO | Clean | — | New. Grant Block now and queue damage. |
| Wah Cho Ki | WAH_CHO_KI | Clean | — | New. Grant Block and draw now. Queue damage. |
| Wah Hammer | WAH_HAMMER | Timing | A, M | New. Include any qualifying Impaled multiplier in the announced hit. |
| Wah Ki | WAH_KI | Clean | — | New. Queue both hits and schedule next-round resources. |
| Wah Sweep | WAH_SWEEP | Clean | — | New. Queue area damage against the normal opposing side. |
| Wah Symphony | WAH_SYMPHONY | Timing | B | New. Snapshot the name-based card count at commitment. |
| Wah Touch | WAH_TOUCH | Timing | A | New. Use the same split Vulnerable rule as Bash. |
| Whistling Arrows | WHISTLING_ARROWS | Timing | F, M | New. Return the card on the planning Shoot event so its Block can help this turn. |
| Wrest | WREST | Design | G, M | New. Decide when Dislodge is confirmed and when its draw is usable. |
| Yah! | YAH | Design | G, M | New. First actual Dislodge per planning/impact window needs a consistent energy payout. |
| Yoga | YOGA | Design | I | New. Define whether all players includes a rival here or reserve the card for PvE. |

## Ironclad (6)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Conflagration | CONFLAGRATION | Clean | — | Changed. Upgrade change preserves ordered area hits. |
| Dismantle | DISMANTLE | Timing | A, B | Changed. Preserve announced Vulnerable-dependent hit count. Extracted hit metadata differs. |
| Expect a Fight | EXPECT_A_FIGHT | Clean | — | Changed. Beta grants Block and applies hand Attack discounts until played. |
| Forgotten Ritual | FORGOTTEN_RITUAL | Clean | — | Changed. Use local Exhaust history to award energy under the revised condition. |
| Spite | SPITE | Timing | B, F | Changed. Evaluate same-planning HP loss at commitment. Later clash damage cannot add a surprise hit. |
| Sword Boomerang | SWORD_BOOMERANG | Timing | I, K | Changed. Upgrade changes preserve the per-hit seeded target choice where multiple bodies exist. |

## Silent (6)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Expertise | EXPERTISE | Clean | — | Changed. Use the revised draw and hand retention immediately. |
| Memento Mori | MEMENTO_MORI | Timing | B, I | Changed. With multiple bodies, lock the lowest-HP target or a clearly announced target rule before defense. |
| Phantom Blades | PHANTOM_BLADES | Timing | B | Changed. Retain Shivs locally and capture the beta first-Shiv bonus at commitment. |
| Ricochet | RICOCHET | Timing | B, I, K | Changed. Queue all individual hits. Use seeded targeting if more than one legal target exists. |
| Speedster | SPEEDSTER | Timing | E, F | Changed. Every eligible draw emits a queued area damage event under the beta rule. |
| Tracking | TRACKING | Timing | A | Changed. Its beta bonus reads Weak for queued offense. A new defensive Weak cannot boost old attacks. |

## Regent (2)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Celestial Might | CELESTIAL_MIGHT | Clean | — | Changed. Upgrade damage change preserves the queued triple hit. |
| Knockout Blow | KNOCKOUT_BLOW | Design | G, L | Changed. Award stars from attributed lethal only if a surviving planning window can use them. |

## Colorless (2)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| My Shinies | MY_SHINIES | Design | B, L | New. Snapshot gold at commitment. Duel balance depends on whether PvE wallets carry in. |
| Salvo | SALVO | Clean | — | Changed. Queue damage and retain this planning hand under the revised beta text. |

## Event and Ancient (6)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| DingyDagger | DINGY_DAGGER | Design | B, L | New. Queue the upgraded damage. Repeated upgrades matter to campaign balance. |
| Enlightenment | ENLIGHTENMENT | Clean | — | Changed. Beta keyword metadata change leaves local pricing timing intact. |
| God Byrd | GOD_BYRD | Timing | E | New. Publish the known scheduled damage before the target plans and resolve at the next advertised clash. |
| Mighty Shield | MIGHTY_SHIELD | Clean | — | New. Grant Block now and insert Dazed into the local deck. |
| Mighty Weapon | MIGHTY_WEAPON | Clean | — | New. Queue area damage and insert Dazed in the local draw pile now. |
| Peck | PECK | Clean | — | Changed. Upgrade change preserves ordered multi-hit timing. |

## Quest (1)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Dowsing | DOWSING | PvE | L | Changed. Revised room count remains a run-only mechanic. |

## Status (1)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Sadness | SADNESS | Clean | — | New. Keep as a retained local unplayable card. |

## Generated and token (26)

| Card | ID | Fit | Cases | Evaluation |
|---|---|---|---|---|
| Amnesia | AMNESIA | Timing | F | New. When present, apply its draw and energy penalties at the owner's designated planning window. |
| Death | DEATH | Timing | D | New. Announce the Doom. It first counts toward execution at the next lock. |
| Joy | JOY | Clean | — | New. Gain energy and draw immediately. |
| Judgement | JUDGEMENT | Design | D, G | New. An execute needs an announced threshold check and a chance for the target to respond. |
| Justice | JUSTICE | Clean | — | New. Queue the single hit. |
| Minion Dive Bomb | MINION_DIVE_BOMB | Timing | I | Changed. The revised damage keeps the same target and source rule as main. |
| Strength | STRENGTH | Timing | B | New. Gain Strength now. Only later commitments receive the new offensive value. |
| Temperance | TEMPERANCE | Clean | — | New. Grant Block immediately. |
| The Chariot | THE_CHARIOT | Clean | — | New. Queue damage against the opposing side. |
| The Devil | THE_DEVIL | Timing | F, K | New. Exhaust the hand then process native autoplay order before publishing intent. |
| The Emperor | THE_EMPEROR | Clean | — | New. Gain energy now. |
| The Empress | THE_EMPRESS | Timing | A | New. Split immediate Weak from offensive Vulnerable with the same defensive check rules. |
| The Fool | THE_FOOL | Timing | F, K | New. Choose local random plays deterministically and queue their offensive results. |
| The Hanged Man | THE_HANGED_MAN | Design | F, J | New. Self-HP loss can resolve now. An extra turn needs a shared-clash scheduling rule before inclusion. |
| The Hermit | THE_HERMIT | Clean | — | New. Resolve local discard, Curse exhaustion and draw immediately. |
| The Hierophant | THE_HIEROPHANT | Timing | K | New. Generate legal Colorless options and apply local discounts. |
| The High Priestess | THE_HIGH_PRIESTESS | Clean | — | New. Draw immediately. |
| The Lovers | THE_LOVERS | Timing | K | New. Cross-character generation needs a legal pool and available-resource checks. |
| The Magician | THE_MAGICIAN | Design | H, K | New. Enable usable Orb state across characters and seed the random emissions. |
| The Moon | THE_MOON | Clean | — | New. Generate the local Shivs now and queue hits as they are played. |
| The Shot | THE_SHOT | Timing | B, M | New. Bind the Florescence count and Shot resources to its queued payload. |
| The Star | THE_STAR | Clean | — | New. Schedule both benefits for next planning. |
| The Sun | THE_SUN | Clean | — | New. Draw, gain energy and insert Soot into the local discard pile. |
| The Tower | THE_TOWER | Design | B, L | New. Snapshot the run's traveled-floor count or supply an arena value for standalone duels. |
| The World | THE_WORLD | Timing | K | New. Use seeded selection from the private discard pile. |
| Wheel of Fortune | WHEEL_OF_FORTUNE | Clean | — | New. Discard and draw immediately. |
