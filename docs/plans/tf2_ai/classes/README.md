# P7: the TF2 bots' class plans

P7 of [plan_bots_teams_tf2.md](../../plan_bots_teams_tf2.md) ("the other eight classes"). One plan per class: what
the class does in each mode, its archetypes by weapon set, what the port and the AI could do at the start, and the
rules a code lane builds from. Each plan was written by a research lane at main `225fe2e96` (2026-11-20), then
reviewed by Fable against the code, the stock `tf_bot` code and the TF2 wiki. **Where a review and its plan
differ, the review's fixes win.**

| Class | Plan | Review |
|---|---|---|
| Scout | [scout.md](scout.md) | [review-scout-soldier-pyro.md](review-scout-soldier-pyro.md) |
| Soldier | [soldier.md](soldier.md) | [review-scout-soldier-pyro.md](review-scout-soldier-pyro.md) |
| Pyro | [pyro.md](pyro.md) | [review-scout-soldier-pyro.md](review-scout-soldier-pyro.md) |
| Demoman | [demoman.md](demoman.md) | [review-demoman-heavy-engineer.md](review-demoman-heavy-engineer.md) |
| Heavy | [heavy.md](heavy.md) | [review-demoman-heavy-engineer.md](review-demoman-heavy-engineer.md) |
| Engineer | [engineer.md](engineer.md) | [review-demoman-heavy-engineer.md](review-demoman-heavy-engineer.md) |
| Medic | [medic.md](medic.md) | [review-medic-sniper-spy.md](review-medic-sniper-spy.md) |
| Sniper | [sniper.md](sniper.md) | [review-medic-sniper-spy.md](review-medic-sniper-spy.md) |
| Spy | [spy.md](spy.md) | [review-medic-sniper-spy.md](review-medic-sniper-spy.md) |

The code lanes build on the P7 foundation (branch `tf2ai-P7`): a file per class
(`src/ai/tf2/server/Classes/TF<Class>.cs`), its ability-row block, its archetype table, its HUD meters and its
`Ready` flag. [lane-instructions.md](lane-instructions.md) is the foundation's guide to those files;
[lane-notice-1.md](lane-notice-1.md) corrects it (item 1 replaces its "A meter" section) and adds the rules
learned from the first hand-backs.

Line citations (`path:line`) in the plans and reviews are at `225fe2e96`; later commits move them.

## The request

User, 2026-11-20: "spin up sub agents working on AI for each character make sure to research meta classes and play
styles for tf2 and ensure the AI can use them and play differently with different weapon sets. Use fable to
review".

Standing ruling, 2026-11-15: "A measure of how good they are is how long they take to get to the objective and
progress in the map". Earlier class ruling, 2026-11-02 (C.4): "bots should evaluate changing class on respawn but
have a global cool down for all bots to not thrash".

## Decisions

### User

- **2026-11-21:** "Make sure the plan for each class is committed to main". These plans are committed ahead of the
  user's own review of them, at the user's request.

### Coordinator, from the Fable reviews (2026-11-20 and 2026-11-21)

- **Archetype tables are C#** in each class's own file, not plan C.3.1's `tf2_subclasses.json`.
- **Senses are a player's.**
  - Exact health is readable only for the bot's heal target and the player under its crosshair. A Spy may read the
    health of the enemy under its crosshair; a disguised Spy shows its disguise's health.
  - A teammate calling for a Medic (75 % or less, within 1,000 u) is a flag and a place, not a number.
  - Nothing else reads another player's health; a census fact holds that only `TFHudReader` does.
- **Stock over the plan's numbers:** where the stock `tf_bot` code and a plan differ, stock wins (for example, the
  Engineer's building distances).
- **Game-side gaps:** an item marked `works` that is not is ported if it is small and in the class's own game
  code, with a fact. Otherwise it is marked `partial` in `game/mod_tf2/scripts/items/items_working.tsv`, with the
  evidence, so bots never draw it.
- **Ship orders:**
  - Demoman: Hybrid, Trapper, Demoknight, Loch-n-Load, Combo, Hybrid knight.
  - Pyro: the airblast-and-flare combo second.
  - The Sniper splits rifle aim (it waits on recorded human Sniper sessions) from its positions and Huntsman play.
- **The Medic** answers any teammate's call, not only its pocket's.
- **The Spy's disguise** is an alias owned by the core: one per disguise, shared by every viewer it fools.
- **A class is `Ready`** (the composition may field it) once its stock archetype is at least as fast to the
  objective as the all-Soldier control on cp_granary, and on ctf_2fort where the class has a CTF job. A support
  or defending class uses its plan's own objective measure.
- **Shared code:** a class lane does not edit shared files. It asks, with the exact change, at hand-back. The
  coordinator granted these exceptions:
  - the Scout: the navigation follower's double jump;
  - the Soldier: the jump planner;
  - the Pyro: the projectile owner and the airblast's reflect list;
  - the Spy: the core's alias identity, the kill feed, aim resolution, the sapped flag, and (2026-11-21) the
    suspicion and bump cue in `TFDecider.ChooseTarget` and `TFDecider.Voice.cs`;
  - the Medic: its crosshair target ID;
  - the Heavy (2026-11-21): the applier holding a minigun's spin while a shot waits for the eye.
- **A class file that restates stock `tf_bot` logic** carries the Valve header and a row in
  `docs/valve-header-new.tsv` (2026-11-21).
- **The class harness** (`tools/ai-tf-class`, on the foundation's branch until it lands) counts the first arrival on an objective from the start of the round
  it happened in. A round that restarts straight back to Preround (waiting for players, about 31 s in) is not
  counted (2026-11-21).

## Where it stands, 2026-11-27

All of round 1 and round 2's shared hooks are on main:

| Batch | What landed | main |
|---|---|---|
| P7 foundation | class files, kit reads, archetypes, the class pick, the harness | `fba000b8f` |
| 6 | Scout, Demoman, Heavy | `82333f6ab` |
| 7 | Soldier, Spy, Medic, Sniper, Engineer; the per-class cap; captures counted | `0c68a93e2` (now `a2f8df8ab` after main's rebuild on GitHub) |
| 8 | Pyro (the user's airblast tactics, death-pit pushes); S9, S10, S11; S2, S13, S3's sticky sim | `e2b68e996` |
| 9 | S5, S7, S8; the game gaps (projectile convergence, Huntsman headshot, Steak lock, reflected mini-crits, Heatmaker, Quick-Fix jump share, kill feed names); the jump sim's convergence | `c0479fd35` |
| 10 | server and client hitboxes agree: pose dials on the server, the networked eye pitch drawn each frame | `b310a2227` |
| 11 | round 2 wave 2: S1 (the hands in flight: Market Gardener, B.A.S.E. Jumper), S4 (enemy conditions, recording format 12), S14 (CTF guards, defend spots, failed hops); the Engineer (Ready), Medic and Sniper class lanes; grenades fly as stock's (physics bodies, stock's spin, ray and contact rules), the Flying Guillotine, func_nobuild and trigger_hurt read | `597fd806a` |
| 12 | round 2 wave 3, first three lanes: collision groups with stock's numbers (TF's 20 to 27, players in COLLISION_GROUP_PLAYER, grenades meet players by the ray and the trigger touch); the Heavy (defend spots, the Fat Scout and the Boxer, the friend gate's held spin, `ClassPlay.AirborneBonus`); the Demoman (every sticky he launched known, flanking knights, trimps, stock's sentry kill); the shared step out of a charge's line | the coordinator's fast-forward of `tf2ai-B12` |
| 13 | round 2 wave 3, five lanes: S14's path wall margin; the Sniper (bow draw tally, Jarate and the Bushwacka's crit, airborne jumpers first, stock's spot band); the Soldier (splash on a sentry's Engineer, the Direct Hit on the sentry, the Market Gardener's planned look); the Half-Zatoichi's honourbound; the Pyro (the push as stock's, the pit kill's credit, the Pybro, the Pyroshark pin-only); the Scout (Mad Milk and the cleaver thrown, the Sandman's ball, Crit-a-Cola's mark); a switch to an empty weapon refused | the coordinator's fast-forward of `tf2ai-B13` |
| 14 | round 2 wave 3, the last three lanes: the Medic (stock's class keep, inert here; the Pocket, pin-only); the honest hit sense (what the bot's client showed of its hit, recording format 13, the hit sound on); the Spy (the alias identity, stock's sapper rules, round 2's styles, the building credit and `object_destroyed`; the touched-victim rule off) | the coordinator's fast-forward of `tf2ai-B14` |
| wave 5, Sniper | r5snp: the spot draw by rank among a team's Snipers, the hit tally without burn and bleed ticks, the Bushwacka's jar inside its swing's reach and the close behind it, the bow's mark held through a draw, the tree's mutation lock (tools/mutation-lock). Measured on one frozen build (dedicated, real speed, six runs an arm): the Sniper's team reached the objective in 46 s against the Soldier control's 40 s on cp_granary and 96 s against 90 s on ctf_2fort, so the Sniper stays not Ready; the Bushwacka made 16 crit swings from 39 crit jars (tables in sniper.md §4.10) | the coordinator's fast-forward of `tf2ai-R5-snp` |

Ready (the composition fields them): Scout, Soldier, Pyro, Demoman, Heavy, Spy, Engineer. Not ready, playing when
pinned: Medic, Sniper. Their leftovers and the open game gaps are in [round2.md](round2.md) §3, §5 and §8.

Every round 2 shared hook (S1 to S14) is on main. S12's hurt zones are now read from `trigger_hurt`; granary and
2fort have none, and cp_foundry's four hang over its floor (no pits); the Pyro's pit kill was shown on cp_mossrock.
Round 2's class lanes so far: Engineer, Medic, Sniper (batch 11); Heavy, Demoman and the collision groups (batch 12);
S14, Sniper, Soldier, Pyro and Scout (batch 13); Medic, the hit feedback and Spy (batch 14), the last of wave 3.
The rulings of batches 12 to 14 are in [round2.md](round2.md) §9; batches 13 and 14's open items are rows in
`docs/todo.md`.

### More rulings, 2026-11-22

- **User:** "pryos should also use their air blast to push people of objectes, push ubered medics away from the
  person they are healing and also push people off the cliffs to their death when posible. Pryos should also
  refelect projectiles and try and guess when they are in bound".
- **User:** "I would skip friendly ai": no friendly or joke bots.
- **Coordinator:**
  - Ready on a noisy map is judged on six runs per arm: the class's median must be no worse than the control's, or
    within the control's own spread with the other map clearly better.
  - The Spy is ready with two suspicion refinements moved to round 2.
  - The Pyro may add the shared hurt-zone sense (S12).
