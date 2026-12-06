# To do

Work that has been decided on but has no plan of its own. Each entry says
what is wrong or missing and its evidence (file:line, a command or a number,
with the commit it was measured at), whose it is, and the next step. Entries
re-checked on 2026-10-20 say so, with the sha.

Pruned 2026-10-20 at 4c808928c: the closed entries and the duplicates left,
and their text stays in `git show 4c808928c:docs/todo.md`. The last section
lists the closed ones that code or docs still cite.

Entries by owner (the file keeps its order; this is the index):

- **The live gate** (tools/live-gate, tools/daily-gate): live-gate's
  fault check across a hot reload; chat's second
  client exits during connect; no step covers screen shakes and fades; a
  rename cannot be driven on a Steam client; gib-ragdoll's budget and the
  fan debris' friction crossings.
- **The server lane** (plan_server_native_v2): player-movement controls and
  entity fields; player weapon and score questions; managed decisions whose
  native caller went in T2; the sound emit path (T4a); temp entities and
  datatables (T4b); entity API and world (T4d); the trace filter (T4f); the
  player commands (T4g); substrate collapse (T5); bitvec.h's two tables (T6);
  the spectator port's gaps; trigger_push's two divergences.
- **The client port** (plan_client_novalve C7/C9):
  entity dissolve (client render first); the client's sound emit path; client
  port follow-ups (small); the render plan (C7) follow-ups; the render debug
  views to Debug.Api; one managed input system; C7 particles; the new-style
  effects' camera object; QueueOverlayRenderView; the client flashlight;
  Client C9; entity entry 264 after the second map load.
- **The ABI tail**: the serialised pass ran 2026-10-20 (docs/abi-retirements.md);
  its follow-up is "Game logic the ABI pass left unreferenced" under client
  port follow-ups.
- **TF2**: Pyro vision's facts; the convar callbacks and waiting-for-players default.
- **descent and the host**: the hosted-reload hazard; descent-death P3-P6.
- **Unowned infrastructure**: the vtable trap's re-entry; -assertstack per
  DLL; sdk-links/windows.txt.
- **The perf pass** (after the port, user ruling 2026-10-12): the ViewEffects
  fold; the render budget and trace cost rows inside the client and T4f
  entries.
- **User directions waiting on a stage**: the usercmd wire format.
- **Stock A/B** (tools/stock-ab): what running stock hl2mp beside the test
  mod found and this mod still does differently.
- **TF2 AI, round 2** (the Scout's lane): a Baby Face's Blaster bot's reach by
  its own boost meter.
- **TF2 AI, round 2** (lane r2s14): two derived jump edges on ctf_2fort no body
  can take.
- **TF2 AI, round 2** (lane r3dem): the Demoman's sentry aim's cost on the
  pool.
- **TF2 AI, round 2** (lane r3s14): the path's wall margin's drive cost; the
  rooms fact's teardown race; forced hops beside a jamb (2fort's up door); the
  margin's side points: their height, a shallow exit from a wall, the 12 u
  boundary.
- **TF2 AI, round 2** (batch 13: lanes r3sol, r3pyr, r3snp, r3sct): the open
  items its reviews listed, one row each.
- **TF2 AI, round 2** (batch 14: lanes r3med, r3hit, r3spy): the open items
  its reviews and hand-backs listed, one row each.
- **Not open work**: the rulings and divergences kept only here, and the
  closed entries still cited, in the last two sections.

## Bot games faster than real time (lane r4fast, 2026-11-28)

Measured at 3e782abf80 (debug), cp_granary and ctf_2fort, 8 bots, `tools/ai-tf-class --class soldier`, six runs an arm
(`.scratch/r4eq2` in the lane's worktree). A dedicated server in lockstep plays as the listen server does at the real
speed on ctf_2fort (stuck lines 23±6 against 25±5, kills 13.5±3.3 against 11.7±3.5); at host_timescale 8 (5.6-6.4 times
the real speed) ctf_2fort's bots were stuck 43±21 times. That ts 8 arm ran before d76516a590: the jump desk's lockstep
settle (3a7c5ddd22) was not registered then and never ran, so the desk still answered by the wall clock, and the two
causes below are not shown to be the whole of the 43±21. Measured again with the settle wired (117cc312cb, six runs,
the same arm): 33.7±21.2 pinned stuck lines (47.2±27.2 for every bot), still above the real speed's 23-25, so the desk
was not the cause. Owner: whoever takes bot-game speed next.

- Built by lane r5fast (74a83e782e..f364ab40c0): each player's PreThink once a usercmd (not once a frame), the
  movement's CheckStuck stamped per player and on the game's clock in the fast mode, and `ss_benchmark_mode` (the
  engine's `SetDedicatedServerBenchmarkMode`, one tick a frame and no wait, `sv_stressbots` put back) as `tools/ai-tf-class
  --fast`. Measured at f364ab40c0 (debug, dedicated, 8 bots, `--class soldier`, six runs an arm, the pinned Soldier's
  stuck lines; reports `bin/debug/ai-class/*-r5fast-f364ab40c0-*`): cp_granary plays as the real speed does (fast
  6.8±2.6 at 5.3x against real 5.8±3.0), ctf_2fort does not (fast 23.7±1.8 at 4.5x, range 21-26, against real 17.2±1.3,
  range 16-19). The real speed in lockstep (`--lockstep 1`) gave 19.5±1.6, so lockstep accounts for about 2 of the 6.5
  lines and the benchmark mode itself for the rest. `--fast` stays opt-in and the default speed stays the real one.
  **Next:** find what the benchmark mode changes on ctf_2fort beyond the tick rate (a 2-arm A/B of `--fast` against
  `--lockstep 1` per suspect, six runs each); make `--fast` the default (`tools/ai-tf-class` DEFAULT_TIMESCALE's comment)
  once ctf_2fort's fast arm falls within the real speed's range.
- The benchmark mode across a managed reload: `DedicatedBenchmarkMode.On` (`src/server/managed/DedicatedBenchmarkMode.cs`)
  is the composition's, so a managed reload in a fast game builds a new one at off while the engine keeps the mode, and
  the movement's CheckStuck goes back to the wall clock (`MovementClock.Now`). Change: on composition, read the engine's
  flag back (or have `ss_benchmark_mode` re-sent by the reload), with a fact that a rebuilt mode starts at the engine's.

## TF2 bots: batch 13's open items (2026-11-27)

From batch 13's lane reviews (round 2 wave 3), one row each with its change pointer. Owner: the class lane named.

- r3sol: the Direct Hit's sentry focus is entered little. Lane r5sol led its look onto the gun (5b35df41ff) and set its
  view gate at the gun's half width (f5c22d4397); A/B at 85055e6b3c, cp_granary, dedicated, 6 runs an arm: Soldier-scored
  sentry kills 1.7+-1.7 focus on, 0.7+-0.5 off (not significant); direct rockets 3.5 a run [5 3 0 0 4 9], held decides
  9.5 a run at 14.7 degrees off (19.6 before the lead). The branch is small: in the first A/B the focus arm held 40 of its
  155 loaded decides and the off arm took 203, two runs of six never entered it, and a run killed a sentry with no direct
  rocket, so most Soldier sentry kills come from outside it. More would need the Soldiers to seek the sentry's scene
  (`TFSoldierSplash.cs`, `Scene`; `TFSoldierPlay.cs`, `Shell`). The default stays 1 (user 2026-11-26).
- r3pyr: the Pybro's sapper swing, its reach and how long it holds (`TFPyro.Pybro.cs`, `6e59017de2`).
- r3pyr: a one-team Pyroshark A/B with a cap on its wait (`TFPyro.cs`, the Pyroshark pin-only at `62c829c680`).
- r3pyr: the build stamp in `tools/ai-tf-class`'s report, so a measure names the DLLs it ran.
- r5snp: the scoreboard's class column is never sent: `src/ai/server/Senses/CombatTap.cs:453` sends
  `AiEvent.ScoreboardRow` with no team and no class, so `KnownActor.BoardClass` is 0 in every game and a Sniper counts
  a teammate Sniper (`TFSniper.cs` `TeamSnipers`) only once it has drawn him. The change (review r5-snp2):
  `ScoreRow` and `RowsInTheGame` carry the team and the class (a class source the tap does not have yet; HL2MP answers
  0); rows are told per bot, as `TellTeams` does (`CombatTap.cs:404`), in place of the per-actor `_shown`, with team
  and class in what is compared (a bot added after its mate's row was sent was never told it, and a class change with
  no score change sent nothing); the class goes only to bots on the row's team; a fact for a bot added after its
  mate's row was sent. Then two Snipers who have not seen each other at a map's first spawn stop sharing one spot.
- r5snp: `tools/mutation-lock`'s lows (review r5-snp2 section 4):
  - a harness killed outright leaves its mutant in the file and the lock free, and the next build compiles it: the
    harness writes the mutated path into `bin/mutation.pending` and removes it on restore, and the build refuses while
    it exists;
  - the wait line names no holder: the holder writes its pid and `--say` into the lock file and the wait prints them;
  - `lock_path()` and the wiring have no check (every self-test case passes `path=`; removing the re-exec from
    `buildsourcesharp` or a harness stays green): a case that runs `lock_path()` and a check that each of the four
    callers re-execs;
  - `SS_MUTATION_LOCK_HELD` names no tree (a holder building another tree skips its lock; an exported `=1` turns the
    lock off): set it to the lock's path and compare.
- r5snp: the Sniper's small lows (review r5-snp2): the 0.6 s after a crit jar closes on whatever target is inside
  350 u, not only the jar's (`TFSniper.cs` `CritJarPending`: compare `_jarOn[0]`); with two or more Snipers the first
  spot is `rank % n` with no coin, so rank 0 starts at the band's first spot every life (`TFSniperClass.FirstSpot`).
- r3sct: the cleaver's aim when the dragged solve has no answer (a raised or far target): the drag-free arc at the
  capped speed with the dragged flight's extra fall, or no throw; `CleaverFar` inside the solver's reach; facts for a
  target 128 u up at 600 u and one at 1,400 u (`TFScoutThrows.cs`, `793baf77f4`).
- r3sct: the same-build cleaver A/B with the lead apart from the arc (`ai_tf_scout_cleaver_aim`, `f254a6280b`), and
  the lead kept or scaled on its result.

## TF2 bots: batch 14's open items (2026-11-27)

From batch 14's lane reviews and the landing (round 2 wave 3), one row each with its change pointer. Owner: the class
lane named.

- r3spy: the sap's look by recognition time (`TFSpySap.cs`, `SapLookSeconds`: the bot's recognition and 0.1 s, the
  landing's change for the lane's fixed 0.75 s) is unmeasured live; under the fixed 0.75 s the unguarded-nest arm
  went from 3.5 to 0.5 saps a run, so re-measure that arm and the guarded one on one build.
- r3spy: stock names the scorer's Medic as `object_destroyed`'s assister when no sapper is on (`tf_obj.cpp:2357-2366`);
  the port names only the sapper's owner (`TFObjectAnnouncer.KilledBy`, `TFBaseObject.cs`).
- r3spy: the Engineer's `engineer.sentry_up_s` counts a sapped gun's time as up (`TFEngineer.cs`); skip it while sapped.
- r3spy: the Engineer-first hold ignores the let-go (`TFSpySap.cs`, `EngineerFirst`): an Engineer between and facing the
  Spy holds the sap with no swing while he stands there, where stock suspends into `CTFBotSpyAttack`.
- r3spy: Your Eternal Reward's weight, 0.05 like the Kunai's and the Cloak and Dagger's; the lane recommends 0.10
  (`TFSpy.cs`, the table of `e2f49e55c0`).
- r4hit: a sentry is learnt from a hit (`SentriesFoundByHit`) only when the hit's number shows over it while the bot's
  sight line to it is blocked (the number's line is brush-only, tf_hud_account.cpp:622-625; sight's mask stops at
  props and moveables, not players). Building hits are told since the hurt-hook fix (pinned ctf_2fort Demoman/Engineer,
  6 runs an arm: 8 and 3 building hits, against 0), but none found a sentry the bot had not seen, and no live stage has
  yet hidden one from sight and shown its number (a spawned prop_dynamic crate in front of it did not).
- r4hit: one HL2MP A/B of the sense (the r3hit row's last part), not run.
- r3med: the spawn-room class re-evaluation (stock's `tf_bot_reevaluate_class_in_spawnroom`,
  `tf_bot_behavior.cpp:152-173`), without which the Medic's class keep never acts (`TFMedicClassKeep.cs`).
- r3med: the Medic's `Push()` (`TFMedicHeal.cs`, the Über pop's push) changed as the lane's hand-back proposes.
- r3med: a Pocket whose beam is lost with his Medic out of view holds 5 s at his own last beamed place
  (`TFMedicPocket.cs`, `MedicPlace`, `GoPocketPlace`); he should look for the Medic, or let go.
- r3med: the Pocket's jump hold refuses a blast link after `JumpPays` accepted it, so the route is not told
  (`TFDecider.Soldier.cs`, `PocketHoldsJump`); tell it through `Jumps.Floor`/`LinkRefused`, or veto only the book's jumps.
- r3med: no hysteresis at the beam's 450 u reach (`TFMedicPocket.cs`): hold a taken pocket to `BeamHold` (540 u).
- r5sol: the jump simulation takes no water scale (`BlastJumpSim.cs`, `SelfDamageScale(..., inWater: false)`),
  so a rocket jump from water is planned with the airborne 0.6; the bot now senses water (`SelfFlags.InWater`,
  2a19ccdbc8): pass it to the sim (owner: the jump lane).
- r5sol (review r5-sol3): the weapon-script test fixtures are stale against the live scripts (read from the game's VPK by
  review r5-sol3): `src/tf2/tests/TestData/weapons-extra/tf_weapon_rocketlauncher_directhit.txt` and
  `tf_weapon_rocketlauncher_airstrike.txt` say Damage 100 and `tf_weapon_particle_cannon.txt` 12, where the live scripts
  say 90 for all three. A rocket's own pass now takes the script's damage (85055e6b3c), so a fact that loads them would
  price a self blast at 100 or 12: refresh them from the live scripts (owner: tf2).
- landing: the Demoman's sentry laying could end on the feed's building line (`AiEventKind.BuildingDestroyed`, now
  fired) instead of two unseen sets (`TFDemomanSentry.cs`, the `LayingEnds` divergences row).

## Two derived jump edges on ctf_2fort no body can take (2026-11-24)

At each bridge end the derived graph has a plain Jump two columns along from
the deck (z 3) to a strip 50 u up, over a column with no floor below the sky's
cells at z 1536: cells 72837 -> 72834 at the blue end (-168 -856), 114965 ->
114966 at the red end (168 856) (ctf_2fort.nav3d 7ee026d58b2a, map-tools
dc1e00abbdb1; the lane r2s14 probe, `NavGraph` cells and edges). Bots
crouch-jump to z 71 at the column's face and fall back: 15 stuck lines at those
cells in six base runs of 8 Soldiers (7e79f0290c), a chaser standing 28 s and
an escort 14 s. The follower now leaves out a face whose jumps up failed twice
(r2s14, `NavFollower.WatchHop`), per bot and per chain of goals, so each bot
still learns the trap with two falls. The edge is the derivation's: the near
moves' two-column step (`NavGraphFromNav3d.cs`, `k == 2`, `OpenOver` /
`CrossedAbove`) or map-tools' jump links pass a column that is solid to the
sky. Next step: find which builds the edge, and refuse a two-column jump whose
middle column holds no open space between the two floors. Owner: the nav
derivation (src/ai/nav) or map-tools (another repo: ask first).

Re-read 2026-11-27 (lane r3s14, ad514045c4): the middle column is open from
the deck up at both ends (leaves 855599..855602, 1125807..1125810), so the
rule above would not remove the edge. At the red end the landing is a block,
the bsp's brushes 307 (playerclip, top 64) and 5208 (detail solid, top 62) over
x 192..318, y 796..880, which the nav has at z 53.3 on the one 16 u row y
848..864; a body comes up onto it from the south (live: from (168 790 4) a
crouch-jump at (168 850 15) landed at z 64), and along y 856 the wall brush 49
(y 880..896) is 24 u off the line, so a body a unit north of it catches. The
path's wall margin (`PathSmoother.WallMargin`) cannot help on a one-row strip.
What is left is map-tools' floor height and rows of that block: ask its owner.

## The path's wall margin makes a drive dearer (2026-11-27)

`PathSmoother`'s wall margin (lane r3s14) asks for floor 12 u to each side of
each shortcut candidate every 8 u. dm_lockdown, 8 bots, 300 s, debug, three
runs a side interleaved on frozen builds (lane r3s14's soaks, `ai.drive.*` from
`/ai/counters`): base ad514045c4 mean 91.0 us, late 0.24% of 478,659 steps; at
b8eb62b527 135.9 us, late 0.31%; at cbc1042bed (portal ends ordered) 102.7 us
against 142.2, max 47,665..82,148 against 37,876..75,885, late 2,690 of
477,866 (0.56%) against 2,580 of 478,005 (0.54%), in a busier session. Stuck
lines there 29.0 against 16.0 a run. The ctf_2fort measure (six pairs) predates
cbc1042bed. The corridor is rebuilt and smoothed every tick. Next step: smooth
once per corridor until the route changes (a per-corridor cache), then
re-measure three runs a side. Owner: the nav follower (src/ai/core,
src/ai/nav).

## A forced hop beside a jamb is met off its line (2026-11-27)

ctf_2fort's red up door (door_red1_2_up) is crossed by a forced two-column Door
hop, cell 122469 to 122467, centres (952 1368) to (920 1368); the door is 192 u
wide (y 1344..1536) and its south jamb 24 u from the hop's line. A bot's long
shortcut from the spawn room arrives with a drift south and stops 2 u south of
the line against the jamb. Every approach in the run samples (lane r3s14's
batches; the review of r3s14, round 4):

| build | approaches | from north of the line | stops, from north | stops, from south |
|---|---|---|---|---|
| base ad514045c4 (first batch) | 72 | 52 | 20 of 52 | 0 of 1 |
| 469c8a0bb4 | 64 | 18 | 1 of 18 | 2 of 21 |
| base (second batch) | 70 | 48 | 25 of 48 | 1 of 6 |
| b8eb62b527 | 63 | 38 | 18 of 38 | 1 of 4 |

It is main's behaviour, not the wall margin's (469c8a0bb4's drop was a side
effect of a shortcut test since replaced). The margin adds a little: a forced
hop's centre is 4 u on the wall's side of the one-walled portals round it, so
the path steps towards the jamb onto the take-off (the ai-world golden's
corner (580 240) before the hop at (584 248)). The blue hop at (1368 -1800 256)
is the same kind (2 stuck lines at base, 7 at b8eb62b527, and two of that
batch's Fetch stands, 54 s and 41 s). Next step: bring the path onto a forced
hop's own line before its take-off, as Descent's horde does
(`HordePaths.SquareDoors` / `DoorApproach`, `src/tf2_descent/server/Horde/Nav/HordePaths.cs:397-409`).
Owner: src/ai/core/Nav/PathSmoother.cs.

## The wall margin's side points (2026-11-27)

`PathSmoother.Clear` (lane r3s14) asks for floor 12 u to each side of a
shortcut every 8 u. Three shortfalls the review of r3s14 (round 4) found, none
worse than main, which took all these lines:
- **Height.** Each point takes its height from the straight line between the
  shortcut's ends. Over a flat and then a stair that is more than a step off
  the real floor, both points read "no place", which passes as a strip
  narrower than the margin: a line 6 u from a post on a flat floor is refused,
  the same line ending 228 u up a stair beyond the post is taken. Next step:
  the points' height from the floor the line walks (the cell `WalkableLine`
  is in at that sample).
- **A shallow exit from a wall.** The first 12 u are forgiven, so a line
  leaving an edge cell's centre at under about 14 degrees still fails its first
  sample, and the furthest collinear corner down the wall is taken instead:
  the ai-world golden's route is (648 248) (648 56) (700 40), 246 u, against
  main's (648 248) (700 40), 214 u, 192 u of it on the edge cells' centre line.
  Next step: a rule for a line leaving a wall (forgive the samples while the
  line's distance from the wall grows).
- **The exact 12 u boundary.** `NavGraph.Holds` is half-open, so a line
  exactly 12 u off a wall passes beside a south or west wall and fails beside
  a north or east one; and points 8 u apart let a wall cell's corner slip
  between them (the nearest line taken past a one-cell post was 8.2 u off it,
  over 3,630 simulated lines). Next step: ask the points 12 u + a hair out,
  and 4 u apart near a wall's corner, or measure the distance to the nearest
  non-place cell instead of sampling.
Owner: src/ai/core/Nav/PathSmoother.cs.

## AiNavRoomsTests' teardown races the nav cache writer (2026-11-27)

`AiNavRoomsTests.Dispose` (`src/ai/tests/ServerNav/AiNavRoomsTests.cs:61`)
calls `Directory.Delete(_dir, recursive: true)` after `AiNav.OnShutdown`, and
once in four full `make ai-test` runs (lane r3s14, 2026-11-27) it threw
`IOException: Directory not empty`: a writer was still putting the cache under
`maps/ai-nav`. `OnShutdown` joins the room job with a timeout
(`StopRoomJob`, `BuildStopSeconds`) and does not wait for that write. Next
step: find the writer the shutdown leaves running and join it there (not a
retry in the test). Owner: src/ai/server/Nav.

## A first spawn into a class may read the eye height before the class (2026-11-22)

Every still dev bot reads an eye height of 72 over its feet
(`cs_sv_model_heights`, lane hb at 238de0835c), TF's VEC_VIEW, not its
class's (65..75, `TFViewVectors.ClassEyeHeight`); the human Sniper reads 75.
The spawn asks the class eye height (`ServerModule.SelectSpawnPoint`, after
stock's `SetViewOffset( GetClassEyeHeight() )`, tf_player.cpp:3733) and
movement re-applies it each command (`Movement.cs:1376`), so a bot reading 72
was classless (or had no predicted record) when its spawn asked and has run
no movement command since: the first spawn into a class likely reads the eye
height before the class is written (code-read, not run). Any player's eye is
VEC_VIEW for the first tick in a new class, a commandless bot's for good; it
does not touch hitboxes, only a still dev bot used as a shooter. Owner: TF2
player spawn.

## Depth 13 at seed 1 does not lint clean (2026-11-22)

`MapGen descent-rooms <dir> --seed 1 --depth 13` refuses its library:
`stope_b-ew-h-j.b1` dresses a nature/underworld_rockwall001 set brush
(950 882 16)-(1034 958 22) past the cell's east edge (`inside_cell`,
`dress_in_brush`). Found comparing every depth at seeds 0 and 1 before and
after the dresser speedup (PR #43): the old code refuses it identically, and
every other depth at both seeds lints clean. The facts dress seed 0, so
nothing holds seed 1. Owner: the Descent map work.

## A bot standing on an enemy's head is not on the ground for its jump program (2026-11-24)

Staged on ss_ai_tf_jump (round 2 lane r2s1, `.scratch/r2s1-stage3-garden` at 5a213e3755): a Soldier's 250 u ledge
link landed on a Heavy standing by its touch, and the bot stood there ("stuck at (1128 1144 348)": the ledge's 266 and
the Heavy's 82) while its program counted it in the air: air 2.4 to 7.6 s against the plan's 1.59 s, ending Landed when
it walked off or Moved when the try teleported it. The program reads the ground from the bot's facts
(`AbilityBody.OnGround`, `BotSelfFacts.OnGround`), which a player resting on another player's box evidently does not set (the air times say so; not traced); so its
flight, the hands it lends in the air (round 2's S1) and the jump's tally run on until it steps off. Open: whether the
game's own ground entity is the player under it (stock's `CGameMovement::CategorizePosition` traces the hull down and takes what it meets),
and which of the facts or the program should see it. Owner: the game's movement lane,
then the jump program.

## A Baby Face's Blaster bot plans the double jump whatever its boost (2026-11-22)

Stock spends 75 boost on each of a BFB Scout's dashes, the meter clamped at 0
(tf_gamemovement.cpp:1008-1016; SetScoutHypeMeter, tf_player_shared.cpp:14129):
free at spawn, dear with a full meter. The coordinator's ruling (2026-11-22,
round 2 lane r2j) keeps the BFB planning `JumpReach.Double` as any Scout
(TFJumpKit.ReachOf, src/ai/tf2/server/Nav/TFJumpKit.cs), the behaviour before
r2j. Open: plan by the meter, `Double` while the bot's own hype is under a
dash's cost and none above it, with hysteresis so NavFollower.ReachChanged
does not rebuild on every flicker; the profile needs the bot's own meter
(TFScoutMeters). Owner: the Scout's round 2 lane.

## The client prediction still walks through box-solid entities (2026-11-15)

`PredictionEntityClip` (src/client/managed/PredictionEntityClip.cs, lane
cpbob at 492f1c760) clips the props and brush entities the client's engine
trace misses (SOLID_BSP and SOLID_VPHYSICS), so standing on a control point
no longer mispredicts (cp_granary middle point: 119 of 119 compares to 0).
Box-solid entities are left out: TF2's buildings (an Engineer standing on
his dispenser), NPCs and projectiles. The server's filter passes a mover's
own projectiles and its owner (`TraceFilterRules`' owner clause), and no
owner is on the standalone wire, so the client cannot decide them as the
server does. Next step: put the owner handle on the wire (stock sends
m_hOwnerEntity in DT_BaseEntity), then widen the clip to SOLID_BBOX with the
owner clause. Owner: the client port.

## The daily gate's rope and overlay flake follows knock-loose (2026-11-08)

`rope-settle` and `debug-overlay` came back FLAKY (2 of 3) in the daily gate. Lanes F143 and
F152 (no code changed) found: each step alone passes 3/3, and so do `join,<step>,rope-settle,debug-overlay`
for `projectile`, `skinned-model`, `viewmodel-merge` and `gib-ragdoll`; with `knock-loose`
it went PASS FAIL FAIL, then 5/5 and 8/8 on reruns, so it is about 1 in 3 and load (50-80)
modulates it. The failure is a delay, not a loss: after the between-pass `map`, the client's
rope strips freeze for 4-10 s while the spans' thinks keep advancing, then recover by
themselves; `cs_cl_rope_spans` shows all four spans throughout. So the stall is upstream of
`ClientRopeSystem.Draw` (engine renderables or the draw call not arriving), not its own
early-outs. `debug-overlay`'s UI check failed the same way on passes 2-4 of one run.
**Next:** sample the `ClientStandaloneDraw` and `ClientStandaloneDrawBatch` crossings across a
failing pass (the dev API; lanes could not reach it). What `knock-loose` leaves that the reload
doesn't reset is unknown.

`gib-ragdoll`'s position check is a race, not a divergence: it reads the first ragdoll root
0.5 s after a 400 u/s shot and wants it within 256 u, which holds only for reads within about
0.64 s; the failing point `[-3468.3, 2907.0, 10.5]` lies on the shot axis. The port matches
stock (`Gibs.cs` `ThrowRagdoll`). **Next:** bound it by the flight envelope or read the root
at rest.

## Collision rule changes stock tells vphysics of and ours does not (2026-11-03)

A 12-bot game's segfault in `vphysics.so` was a player's rules changing with no recheck: a
player's physics is its shadow hull, the entity's own object is NULL, so `SetSolidity` told
nobody. vphysics re-asks the filter for an object as it wakes and deletes what it refuses, here a
mindist whose impact was running, and the friction pair lookup read the freed one (the fix's commit
has the stack). Fixed for solidity and group. Stock's `CollisionRulesChanged` also runs from
`SetOwnerEntity`, `SetMoveType` and `SetParent`; ours are in `SetOwnerHandle` and managed's block
writes and do not recheck. 0 stale pairs measured without them (88 game-minutes, debug, 12
bots), and `live-gate`'s log check now fails on any: `DebugCheckContacts` prints the pair. Next
if a pair shows: call it from that setter. Debug builds only: release does not check its contacts.

## live-gate's render budget went over once, on ClientDetailPrepare (2026-11-02)

`tools/live-gate --steps render`: 119.798 crossings per frame against a ceiling
of 100.876, in pass 2 of 2 at d62efcdcb, with ClientDetailPrepare at 13,846 for
302 frames where a normal pass has about 2,400 for 300. It passed in the other
pass there and in 3 of 3 re-runs (84-85 per frame), so 1 failure in 5 passes,
and 0 in 2 at a19c7d1bc (78 per frame). Load average was about 50 during the
run. Cause not known; the commit only removed a pointer nothing read, and main
has not been run as a control. Next step, if it recurs: log the view count in
the step, since the extra crossings look like extra views. Whose: the live gate.

## A game outlives a launcher that names no owner (2026-11-01; owner tie 2026-12-05)

Three ss-tf2-healpred games ran on for 1h20m after their driver died unclean, and a Pyro lane's game for 3 hours
(2026-12-05). source# now stops a game when the pid named by `-owner <pid>` / `SOURCESHARP_OWNER` dies, and when
source# itself is killed (`setpriv --pdeathsig KILL`); `tools/ai-scenario` and `tools/ai-tf-class` name themselves
unless `--keep` (`own_games`). Still unowned, so a SIGKILL of the tool leaves the game: `tools/live-gate`,
`tools/tf2-gate`, `tools/concurrent-start`, `tools/stock-ab/stock-ab`, `tools/loadprof/lp`, `tools/debug-api run`, and
a `make headless` run by hand. **Next:** in each, add `SOURCESHARP_OWNER=str(os.getpid())` (bash: `$$`) to the game's
launch environment unless its keep switch (`--keep`, `--keep-stalled`) is given, with a self-test check of that choice.

## Games that still need the Steam client (2026-12-05)

A dedicated game started by `tools/ai-scenario` or `tools/ai-tf-class` runs with Steam unreachable: the tools hand
source# both installs (`SOURCESHARP_ENGINE_DIR`, `SOURCESHARP_EXE_DIR`, read from the Steam libraries on disk), and
srcds_linux64 goes on after "Unable to load Steam support library" with the game server off (2026-12-05 at 25ea30b35f:
a 30 s cp_granary soldier arm under a HOME with no `.steam/sdk64` booted, added 8 bots, 0 exception lines). Still
needing Steam: every listen game (`make headless`, `make run`, the tools' `--listen`), whose hl2_linux64 calls
SteamAPI_Init itself; and a dedicated game started by `make dedicated` by hand or by `tools/live-gate`,
`tools/tf2-gate` and the other launchers, which name no installs, so source# asks Steam. Also, without Steam the
game server is off (`gameserver=no` where a Steam-up run logs `gameserver=yes, loggedon=yes`), and bots have no
SteamID, so `[TF2/Inventory]` keeps their inventory for the session only. Decided in 13e20cd54e: they are separate baselines.
`tools/ai-tf-class`'s report and each arm record `steam` (off, on or loggedon, read at the end of the run through
`cs_sv_steam_status`), as hitcorner's arm files do, and the table, `--rescore` and hitcorner's report refuse arms whose
states differ, naming each arm's. **Next:** have the other dedicated launchers (`make dedicated` by hand,
`tools/live-gate`, `tools/tf2-gate`) pass the installs the way `dedicated_installs` does, to dedicated games only.

## The particle dev read calls a running system in slots 1-3 released (2026-11-02)

`CParticleSystemsClient::ParticleSystemsRead` works out `Stopped` and `FollowMask`
from slot 0 only, so `/client/{slot}/particles` lists a live `peejar_drips`,
`peejar_drips_milk` or `critgun_weaponmodel_red` as `released` with no follow points
(seen on `cp_granary` at f0aedbdc3 with `addcond 24`, `27` and `11`). The systems
themselves run and follow their owner: only the read is wrong, as it was before they
moved into the class. Look the owner's effect up in all four slots, with a test.

## client.so re-finds a loaded library every frame (2026-11-01)

The G0 `dlopen` tracer (`tools/probes/dl-trace`, docs/gameui-census.md) saw
client.so `dlopen` an engine library with `RTLD_NOLOAD` about every 16 ms for
the whole session: an `ss::FindLoadedSymbol` caller that does not cache its
answer (`keyvalues_client.cpp`'s `KVSystem()` is one candidate). Each call is
a `dl_iterate_phdr` walk plus a `dlopen`/`dlclose`. Find the caller with the
tracer, cache the pointer, and measure the frame before and after.

## live-gate's kill-feed icon check fails on main since 582926fef

"and its icon is drawn from the icon atlas through the surface's texture (3
textured quads)" fails 3 of 3 at 654e16363 and 2 of 2 at 582926fef (2026-10-27,
`tools/live-gate --steps join,kill-feed`); every other kill-feed check passes,
the death line included. It passed 1 of 1 on lane t6-globals at a d22e4b864
base the same day, so it arrived with d22e4b864..582926fef: the pickup-history,
weapon-selection and icon-atlas commits (4ff041332 makes the atlas a power of
two tall). **Owner:** the HUD lane. **Next:** bisect the step over those 13
commits (`tools/3f-gatebisect --steps kill-feed`).

## live-gate's second-client step fails when its pass runs slow

"the newcomer's own input moved its player 0.0 units on the server" (2026-10-27,
lane t6-globals, the game-rules conversion): 3 of 4 passes failed in one
window, each taking 22.6-23.2 s and 1548-1579 ticks, then 3 of 3 passed on the
same build at 13.7-15.4 s; 0ff873533 passed 3 of 3 at 13.9-15.9 s. The
newcomer's input is read inside a window the slow passes outrun.
Again 2026-10-27 at the edict-mark change (lane t6-globals): 2 of 8 passes
failed, both at 21.9 s / 1480-1535 ticks; the 6 at 13.8-15.4 s passed. Main
4544b0f1e passed 8 of 8 at 13.9-19.7 s.
**Owner:** the live gate. **Next:** wait for the newcomer's first usercmd
before timing its movement, and print the pass's tick count beside the verdict.

## live-gate's damage step depends on the spawn point

`tools/live-gate --steps damage,pickup` (at 95e7543c9 plus the hierarchy
conversion, 2026-10-27) failed once with the player at spawn
[-4116.0, 4600.0, 3.0]: the damage reply said 100 -> 60 and the entity then
read 85, 25 over (a health kit's amount), and the pickup step's kit then
healed 85 -> 85. Six passes each on 15776d06d and on the lane, from three
other spawns, all passed. The step reads health back after the server has
run ticks in which a respawned or joined player can stand on a kit.

**Owner:** the live gate. **Next:** read the health back in the same tick as
the damage, or place the player away from items before the step, and confirm
which spawn sits on an item_healthkit.

## live-gate's fault check does not see across a hot reload

Every step fails on a managed EXCEPTION IN or `could not acquire "` line in
its log (c0902624e). The hot-reload step restarts the managed log, so the
step's window is re-read from the new log's start and reported "NOT ALL": the
lines between the step's start and the reload are not looked at (500 lines
read in each pass at 760ca80fc). Reading the native console feed (/console,
epoch-aware, which ConsoleFeed already pages) beside the managed log, or
marking the log before the reload, would close it.

**Owner:** the live gate. The window's line count is printed with "NOT ALL"
(tools/live-gate:9828 at 4c808928c). **Next:** mark the managed log before the
reload, or read /console beside it, and give the hot-reload step a self-test
row that fails when a pre-reload EXCEPTION line goes unread.

## Player-movement controls and entity fields that answer nothing: ports owed

Added 2026-10-18 by plan_server_native_v2 T2, which deleted sixteen more
server slots whose native bodies were empty or constant. The no-ops and
constants are EngineBinding's now, each commented; nothing changed for a
caller. What the managed entities ask for, and nobody does yet:
- the player command path: a lagged-movement factor and disabled buttons
  (player_speedmod), forced buttons and no auto-movement
  (trigger_playermovement, trigger_camera), freezing and reading held buttons
  (trigger_camera), the movement constraint sphere
  (point_playermoveconstraint), FOV (env_zoom);
- entity state that left with CBaseEntity/CBasePlayer: armour (Armour.cs owns
  it in managed; GetArmor answers 0), the take-damage mode (always DAMAGE_YES),
  per-entity friction (func_friction), the server-ragdoll flag
  (trigger_serverragdoll), the texture frame index (env_texturetoggle), and
  whether an entity sits in the 3D skybox (env_smokestack; GetArea against the
  managed sky cameras is the port).

Re-measured 2026-10-20 at 4c808928c: the constants are still EngineBinding.cs's
(src/shared/interop: GetArmor :641, SetFriction :804, Get/SetTextureFrame
:895/:1140, DetectInSkybox :1142, SetForceServerRagdoll :1172,
SetTakeDamageMode :1174, SetFov :1267, ForceButtons :1297, SetLaggedMovement
:1317). **Owner:** the server lane (plan_server_native_v2 named them in T2).
**Next:** not chosen; each port gives its state a managed owner and replaces
one constant.

## Player weapon and score questions answer constants: the Arsenal and a score store are the port

Added 2026-10-18 by plan_server_native_v2 T2, which deleted eleven IShimPlayers/
IShimInventory slots whose native bodies were constants (the IShimInventory area
went with them). The constants now live in EngineBinding's EnginePlayers, each
with a comment, and nothing changed for a caller. They are gaps, not answers:
- HolsterActiveWeapon / DeployLastWeapon answer false: player_speedmod
  (PlayerSpeedMod.cs) asks the Arsenal to holster and redeploy.
- GetActiveWeaponEntity / GetWeaponEntity / GetViewModelEntity answer
  EntityHandle.None: trigger_camera and WeaponInventory ask for entities the
  Arsenal does not name yet.
- AddScore does nothing: the engine's frag counter left with CBasePlayer, and
  game_score has no managed score store to add to.
GetActiveWeapon, DropActiveWeapon, RemoveAllItems, GiveAmmo and GiveItem are
answered by ArsenalPlayers for its players; the constants are the no-Arsenal arm.

Re-measured 2026-10-20 at 4c808928c: EngineBinding.cs:1237-1259 still holds
AddScore, DeployLastWeapon, GetActiveWeaponEntity, GetViewModelEntity and
HolsterActiveWeapon as constants. **Owner:** the server lane, with whoever
owns the Arsenal. **Next:** the Arsenal names its weapon and view-model
entities and holsters; a managed score store gives game_score a target.

## Entity dissolve (stock's env_entity_dissolver look) is not ported

Added 2026-10-18 by plan_server_native_v2 T2, which deleted the server's
`EntityDissolve` slot: it was a declared refusal (Warning, answered 0) that no
managed code called. Stock's dissolve is a CLIENT effect: a material proxy run
over the target's studio model for a while, driven by the target's render mode
and a dissolve entity parented to it. The standalone client hierarchy has
neither, so a managed env_entity_dissolver or combine-ball kill has nothing to
ask. Porting it is client render work (a render-mode override and the proxy
driver), then a managed server decision that sends it; no native server slot is
needed for that.

**Owner:** the client port (the render-mode override and the proxy driver),
then the server lane (the decision that sends it). anim_cluster_ledger_test
pins this heading: keep it verbatim. **Next:** not started; no plan names it.

## Managed decisions whose native caller went in plan_server_native_v2 T2

Each is ported stock behaviour with no native path left to reach it.
Managed callers should call these directly; the managed-built slot goes in T3.

- **PlayerRelationship.** `IManagedClients.GetPlayerRelationship` and
  `ServerModule.GetPlayerRelationship` hold the teammate rule. Its native caller,
  `CSourceSharpGameRules::PlayerRelationship`, had no caller and went.
- **The bubble trail clamp.** `TE_BubbleTrail` clamped its count to 255
  (`BUBBLE_TRAIL_MAX_COUNT`) before writing it. The native forward went in the
  server gc cull, and the orphaned enum in T2. A managed sender of `TeBubbleTrail`
  owes the clamp.

`IManagedClients GetPlayerRelationship` was retired 2026-10-20 by the
serialised ABI pass (docs/abi-retirements.md). No managed code sends a
TeBubbleTrail yet (grep, 4c808928c). **Owner:** the server lane. **Next:** add
the 255 clamp with the first managed TeBubbleTrail sender.

## Client managed-built slots with no native caller (plan_client_native_t6)

- **The view shake's rumble.** `IManagedInputClient.InputRumbleScreenShake` and
  the input mailbox's `nShakeSkip` / `nShakeBits` words were for c_rumble.h's
  `UpdateScreenShakeRumble`, which no native code called (stock's caller,
  view_effects.cpp, is managed; `ClientModule` calls the rumble directly). The
  native function and `ShakeIsNoop` went in client T6 C1. **Owner:** the client
  lane. **Next:** retire the slot and the two words in the next serialised ABI
  pass (docs/abi-retirements.md), with `ShakeSkip` / `PublishShake` in
  InputMailbox.cs.

## The sound emit path in C# (plan_server_native_v2 T4a step 1): follow-ups

- **env_microphone's OnSoundPlayed.** Stock's `EmitSoundByHandle` let
  `CEnvMicrophone::OnSoundPlayed` hear (and swallow) every script emit; neither
  the native emitter nor the managed `SoundEmitter` that replaced it calls one.
  The emitter is managed now, so `EnvMicrophone` can be offered each emit there.
- **The `_DEBUG` "Sound %s was not precached" line.** Stock printed it from
  the emit in debug builds; the managed emitter drops it. The forwarder it
  needs, `IEngineSound::IsSoundPrecached`, exists since T4a's precache path
  (`IFwdEngineSoundServer.IsSoundPrecached`); `ISoundEmitterEngine` would
  carry it to the emit.
- **No runtime decal reached the client state file in the live save run**
  (2026-10-19, the client save codec lane): with sv_cheats 1, an SMG burst at
  the floor and an env_explosion's scorch (spawnflags 1) left the engine's decal
  list at the map's own 76 (ClientDecalTranslate 15, ClientSaveWriteFields 76
  before and after). Either this build's impact and scorch decals are not
  engine decals or they are not placed; until that is answered the live save
  check cannot tell a reapplied decal from one the map placed again.

Re-measured 2026-10-20 at 4c808928c: no managed code calls OnSoundPlayed, and
"was not precached" appears only in SoundEmitterCore.cs:55's remark.
**Owner:** the server lane (the first two rows); the client port's save
codec (the decal row). **Next:** offer EnvMicrophone each emit in
SoundEmitter; carry IsSoundPrecached on ISoundEmitterEngine for the debug
line; for the decal row, find whether impact and scorch decals reach the
engine's decal list at all before the live save check relies on them.

## Temp entities and datatables in C# (plan_server_native_v2 T4b): what stayed native, and why

Measured at the lane's tip (2026-10-19). The server plans its temp entity
tables in C# (TePropPlanner, TeSchemaRegistry, SendPropPlan, ServerTempEntEngine)
and plays them through the PlaybackTempEntity forwarder; native stores the plan
(shell_tempents_store.cpp) because the engine walks SendProp/SendTable/ServerClass
by layout. What is left, each with its exit:

- **shell_te_forwards.cpp's TE_* forwards, DispatchEffect and ss::Effects()**,
  and **SourceSharpTe_Forward** (shell_tempents.cpp), the round trip that packs
  a native caller's arguments in managed and sends them with the caller's own
  IRecipientFilter. They stay while their native callers do. Re-measured
  2026-10-20 at 4c808928c (grep): the forwards left are TE_BloodStream,
  TE_Decal, TE_DispatchEffect, TE_Smoke, TE_Sparks and TE_WorldDecal, called
  from world_adapter.cpp (CWorld::DecalTrace's TE_Decal / TE_WorldDecal),
  util_shared_library.cpp (Tracer, bloodimpact, ss::Effects()->Sparks),
  server_util_library.cpp (TE_BloodStream, ss::Effects()->Smoke),
  particle_manifest.cpp ("ParticleEffect") and shell_absent.cpp ("bloodspray").
  shell_worldquery.cpp calls none of them since T4d moved its five effect slots
  and T4f its traces.
- **EffectNameIndex** (shell_te_forwards.cpp) serves the native TE_DispatchEffect
  only; managed asks the same table through EffectDispatchNames.
- **dt_send.cpp's SendPropInt, SendPropVector (with AssignRangeMultiplier) and
  SendPropString**: their callers are shell_standalone.cpp's tiers and
  generic_payload.cpp, which build their tables at DLL init from native
  constants. SendPropPlan already ports all three; they go with the standalone
  shell's own move.
- **generic_nettable.h** (the tiers, FNV class hash, CSourceSharpTypeTable,
  SchemaNeedsRestamp): its server readers are CStandaloneEntity's
  GetServerClass (the engine calls it per entity through the networkable's
  vtable, so the answer has to be native-local), shell_standalone.cpp's
  NetPublishType / NetHierarchyDeclare slots (shared with the client's
  shell_recvtable.cpp) and the reload restamp. Moving the decisions means the
  shell taking its tier, type id and schema hash from managed at create: the
  standalone entity base's move, not this lane's.
- **ss_sandbox.bsp is not built in a fresh worktree** (it needs the map-tools
  checkout beside this one), so live-gate's map-change step fails there on the
  map's absence; T4b ran it and saw 473/61 dm_lockdown both passes. The sandbox
  map's ss_te_tester fires every temp entity and is the fullest live exercise of
  the managed send; run it from a tree with the map built.

**Owner:** the server lane; the sandbox-map row is the live gate's (this
worktree has bin/debug/mods/test/maps/ss_sandbox.vmf and no .bsp at
4c808928c). **Next:** each row's exit, as written; the forwards go caller by
caller.

## Entity API and world in C# (plan_server_native_v2 T4d): what stayed native, and why

Measured at the lane's tip (2026-10-19). T4d moved: the five effect slots
EffectsOverTempEnts already answered, four collision compositions, a player's
respawn / shoot origin / aim, the trace mask table (TraceMasks), the decal
precache (onto IVEngineServer), the area portal records and their per-client
walk (AreaPortals), worldspawn's own keys, the default light styles, and the two
TE forwards left without callers. What is left in the lane's files, each with
its exit:

- **BloodEffect**: g_pGameRules->IsMultiplayer() (the amount x5) has no managed
  route (BloodEffectPortabilityTests says so); UTIL_BloodStream keeps
  TE_BloodStream, UTIL_Smoke and UTIL_BloodDrips keep ss::Effects()'s Smoke and
  Sparks and their TE forwards.
- **CWorld::DecalTrace** (world_adapter.cpp:703) holds TE_Decal and
  TE_WorldDecal. Its native caller, UTIL_DecalTrace, went in T2 and
  UTIL_ImpactTrace / CWorld::ImpactTrace in T5; grep at 4c808928c finds no
  other caller, but ss_world.h:48 lists DecalTrace in CWorld's engine-facing
  vtable. Next: check whether the engine calls that slot; if not, delete it and
  the two TE forwards with it.
- **W_Precache and CPrecacheRegister** fill g_sModelIndex* globals the native
  util libraries and TE forwards read; they go when those readers do.
- **CWorld::Precache's sequence** (game rules install, sound ent, the
  pre-entity pass, standard entities, W_Precache, ClientGamePrecache) is the
  lifecycle lane's (P3e: kServerSystems' order to LifecycleStages).
- **CWorldCollideable::GetCollisionModel** is an ICollideable method the engine
  calls through the vtable; its FOLD row is wrong for that reason.
- **EntityGetHealth / EntitySetHealth / PlayerIsAlive, EntityGetEyePosition /
  EyeAngles, EntityGetVelocity / SetVelocity / Teleport, EntityAddBaseVelocity**:
  the native movement block reads health and deadflag (MvIsAlive), v_angle sits
  in the CPlayerState the engine reads by layout (GetPlayerState), and the
  velocity home is the native physics object's: the movement lane's (P3g).
- **EntityGetOrigin / Angles / ModelName** are both-sided slots with client
  bodies; the server half moving to block reads needs the row split per side.
- **Not reached this lane, no blocker found**: EntityIsPlayer, EntityGetClassName,
  GetPlayerHandle and FindEntityByClassname (the directory answers them; the
  EngineSide members are shared and [SuppressGCTransition]),
  TemplateSpawnKeyed, EntitySetKeyValue,
  EntitiesInSphere, EntityGetState, EntityTakeDamage, EntityModelSurfaceProp (it
  wants IMaterial / IMaterialVar forwarders) and AngleVectorsFromForward (the
  client's pane split is native and the two must agree to the bit).

**Owner:** the server lane (P3e is the lifecycle lane's, P3g the movement
lane's). **Next:** CWorld::DecalTrace's engine question first: it frees
TE_Decal and TE_WorldDecal.

## The server trace filter in C# (plan_server_native_v2 T4f): what stayed native, and follow-ups

Measured at the lane's tip (2026-10-19). T4f moved the per-candidate trace rule
to managed (TraceFilterRules over libss_fwd_server's ITraceFilter), and every
server trace with it: TraceLine/TraceHull/EntityTraceHull, WaterSurfaceBelow,
PaintDecal's traced and permanent forms, BubbleEffect and the movement hull's
MoveTrace.

- **r_visualizetraces draws nothing for server traces any more.** The native
  UTIL_Trace* inlines drew each trace when the engine's ConVar was set; the
  managed route has no debug-overlay draw. A divergence of a debug aid only; a
  managed draw over IVDebugOverlay would restore it.
- **Trace cost.** Debug, dm_lockdown, 30 s at rest: line trace mean 3.9 -> 4.7 us
  (+1 ShouldHitEntity crossing a frame). Levers if the perf pass wants it: cache
  the candidate's block pointer by handle for the trace's duration, or batch the
  candidates of one trace.
- **MovePass has no fact**: its slot (GetPlayerHandle) is [SuppressGCTransition],
  which a managed fake cannot stand in for in a test host. The live gate's move
  and jump steps cover it.
- **The native recipient filters left**: shell_usermessage_send.cpp's three
  (UserMessageSend), CWorld::DecalTrace's broadcast filter (UTIL_DecalTrace
  went in T2; see the T4d row), TE_DispatchEffect and the TE forwards'
  debug arms. The managed recipient filter object (fwd_recipient_filter.cpp) is
  the exit for each; none is a trace.
- **Stock shape-clause divergences kept** (TraceFilterRules' summary): the
  transparent / MOVETYPE_PUSH / debris skips stock makes were never answered for
  this hierarchy, and a move is not where they change. The client's filter still
  reads every entity as the static-prop case (trace_filter_library.cpp).

**Owner:** the server lane; the trace cost row is the perf pass's.
**Next:** the managed recipient filter for the native filters left.

## The server's player commands in C# (plan_server_native_v2 T4g): what stayed native, and follow-ups

Measured at the lane's tip (2026-10-19). T4g moved the server's user-command
path to managed: the tick base adjust, RunCommand's prepare (clock, angle
sanity, fixangle, base-velocity fold, SetupMove), the movement loop called
directly over a per-player managed record (ServerPlayerMoves), FinishMove and
the body pitch, the move helper's decisions (ServerMoveWorld: touches, sounds,
fall damage, the surface), the 30-word PlayerSync copy (PlayerMovePublisher
writes the movement words; native writes origin, health and alive), the
movement constants (ServerMoveConstants), the view punch, the slow-movement
word and a player's base velocity. Debug server.so .text 389,111 -> 359,607
bytes; native C++ -1,094 lines; movemath and 3d-cmdgate pass before and after.

What stayed native, and why (each is an engine vtable, a struct the engine
reads by layout, or a pointer it holds):

- **PlayerCommandBegin / View / Finish** (shell_standalone_player.cpp): the
  facts a command needs from the engine-held player (v_angle, fixangle, the
  CPlayerState the engine reads by layout), SetAbsOrigin / SetAbsAngles on the
  edict the engine networks, and TouchTriggers (engine's trigger sweep).
- **MoveTraceServer**: the hull trace is IEngineTrace through the managed
  filter (T4f); native hands back the hit and the ground as handles.
- **PlayerFallDamage**: the shell's damage path (TakeDamage on the standalone
  player); its decision is managed's (ServerMoveWorld.PlayerFallingDamage).
- **PlayerSyncEngineSide / SyncToBlob**: origin, health and alive are the
  engine side's words in the blob the client reads by layout.
- **QueuedUsercmds**: the count of decoded commands waiting for the frame's
  one PlayerRunCommands crossing; the commands are managed's.
- **The native mirrors** (flags, move type, view offset, velocity, base
  velocity, ground, fall velocity), written by PlayerCommandFinish, because
  native readers remain: shell_worldquery's EntityGetState (overlaid by the
  managed route for players), standalone_relays' move type,
  shell_entityapi's PlayerSetMoveType return and EntityGetEyePosition
  (EyePosition over the view offset, which GetPlayerShootOrigin also reads),
  and shell_standalone_player_debug.cpp. Each reader is the exit: move it to the
  record and the mirror goes.

Follow-ups:

- **IMovementPlayer on the server's CStandalonePlayer.** Nothing on the server
  runs the loop over it now (MvCurrentCommandNumber answers 0). Dropping the
  base and the members only the loop read (water jump, swim/step sound
  times, surface data, ladder normal, stuck, crouch counts) needs a
  per-use audit of the shared headers the client still compiles.
- **shell_movement.cpp's server-dead parts** are behind CLIENT_DLL in the
  shared file (the client's preprocessed TU is byte-identical, __LINE__
  masked). Moving them to src/client/native is the server-dead-to-client-only
  ruling's next step.
- **The client never calls SetAreaState**: the area bits had no wire since T2;
  T4g deleted the server's copy.
- **Divergence: damage between commands no longer republishes the movement
  words** (stock's TakeDamage did not either; the old native SyncToBlob did).
  The next command publishes them.
- **A hot reload seeds the record from the published state**, so the ground
  handle is not restored until the next ground trace.

**Owner:** the server lane (movement). **Next:** the IMovementPlayer audit of
the shared headers, then shell_movement.cpp's server-dead parts to
src/client/native.

## Substrate collapse (plan_server_native_v2 T5): what stayed native, and follow-ups

Measured at the lane's tip (2026-10-19; nm U over both link edges, the
symbol in the linked .so as the liveness check). T5 deleted or moved every
definition server.so's objects no longer import, except these, each with the
reason it was left:

- **Client-only imports kept in a shared TU as a seam.** `Tier0_DevSpewV`
  (tier0_spew_port.cpp) is imported only by tier0_spew_client.cpp's
  DevWarning/DevMsg( level ), and `SourceSharp_LogStub` (shell_diagnostics.cpp)
  only by client objects' SOURCESHARP_STUB macros; both are thin bodies over the
  file's own static helpers (SpewV and DeveloperAt; SourceSharp_DiagPrint).
  Moving them means exporting those helpers: a header change, not a deletion.
- **UTIL_Tracer** (util_shared_library.cpp) is server-dead; its one client
  importer is client_util_library.cpp's UTIL_ParticleTracer, itself dropped by
  the client's --gc-sections. blood_family_move_test and
  client_entity_resolve_test pin it where it is. Delete both with the client's
  dead-tail pass, or move it beside its importer.
- **shell_movement.cpp's server-dead arms** (the T4g bullet above), including
  `SourceSharp_MovementParams`, live on the client through the TU's own caller.
- **The header-inline relays.** `StandaloneEntity_IsPlayer`,
  `PhysicsStandaloneToucher` (with `CStandaloneEntity::AsToucher`) and
  `GameEntity_ModelIndex` have no importer, but physicsowner.h's inline
  accessors name them, so they go with an audit of that header
  (PhysicsOwner_t), which the client compiles too. anyentity.h, which nothing
  included, went 2026-10-27 with `StandaloneEntity_OwnerHandle` and
  `CStandaloneEntity::OwnerHandleEntity`.
- **dt_send.cpp**: `SendTable::SendTable()`, `~SendTable()` and the
  `CNonModifiedPointerProxy` constructor have no importer. The proxy
  constructor is what builds `s_pNonModifiedPointerProxyHead`, a D6 FLOOR row;
  both go with the standalone shell's move (the SendPropInt/Vector/String
  bullet above), not on their own.
- **Managed-table slots with no native caller**: `IManagedHierarchy.HierarchyResolveParentNames`,
  `IManagedSoundEnt.ServerSoundEntInsert` and the `ManagedSoundEmitter()` accessor's
  interface were retired 2026-10-20 by the serialised ABI pass (docs/abi-retirements.md).
- **Kept on purpose**: alloc_check.cpp's `__wrap_*` set (the debug allocation
  checker; a wrap with no caller is the guard for the day one appears),
  exit_watch.cpp's `ExitWatch_*ForTest` (test hooks that drive the live exit
  watch), `CStandaloneEntity::operator delete( void *, int )` (the pair of its
  placement new), and `SourceSharpPlayerSync_WriteEngineSide`, a server-only
  arm in the shared standalone_player_sync.cpp.
- **mathlib_port.h's ss_mathlib:: twins with no non-test caller**
  (AngleQuaternion, Approach, BasisToQuaternion, Catmull_Rom_Spline,
  MatrixVectors, the three-argument VectorAngles, kPower2N), held to stock by
  mathlib_port_stock_test. (The client members only collisionutils.cpp reached
  went with it at C7 S2, mathlib_port_client.cpp's header.)

**Owner:** the server lane, and the client's dead-tail pass for UTIL_Tracer. **Next:** each row's
exit, as written.

## The client's sound emit path in C#: follow-ups and divergences

- **A client entity with no managed half has no speaker gender.** The client's
  `SpeakerModel` asks the client registry by index (`IClientStandalones`); a
  shell with no managed instance answers nothing, so its gendered script plays
  its GENDER_NONE wave. sound_emitter.cpp asked the slot table, which held
  every shell. Players (the gendered voices) are managed, so nothing audible
  changed; an index-addressed model-name read would close it.
- **An entity sound from a handle that names nothing, or a client-only entity,
  sounds from the world.** `ClientSounds.EmitFrom` maps `GetIndex`'s -1 to
  SOUND_FROM_WORLD; the native executor emitted from -1 (the engine's "the
  view entity") for a resolving client-only shell. Telling the two apart needs
  a resolve answer the entity API does not give yet.
- **No caption is shown on the client.** Stock dispatched a caption straight to
  the HUD's `CHudCloseCaption`, which this client does not have
  (`NoCloseCaptionHud`; sound_emitter.cpp's `GET_HUDELEMENT` found nothing
  either), and `fromplayer` is false (`ClientSoundContext.FromPlayer`: no SDK
  players). A managed caption element would take `ICloseCaptionHud` and the
  owner walk.
- **The sound patch still crosses twice.** `CSoundPatch` (shell_soundenvelope_client.cpp)
  keeps its script-or-wave choice, its filter copy and its state natively, so a
  patch's emit goes managed controller -> native patch -> managed emitter.
  Moving the patch's state to managed (the envelope's native half, C2) makes it
  one crossing.
- **The team-255 broadcast is a native game-event listener** (shell_client.cpp's
  `FireGameEvent`); a managed listener would take it, and the RPG's
  `RPGShotDown` effect (managed since C7: RpgShotDownEffect) has no sender in this
  build.

**Owner:** the client port. **Next:** not chosen; the cheapest is the
index-addressed model-name read for the speaker gender.

## Client temp entities, impacts and the schema gate in C# (lane M1-C, 2026-10-25): follow-ups

- **Dead slots for the serialised ABI pass.** Lane M1-C could only append, so
  these stay until the pass retires them: `IManagedDiagnosticsClient::Md5PseudoRandom`
  (md5_pseudorandom.cpp left client.so), `IManagedTempEntsClient::OnImpactChoice`
  with `ImpactChoicePolicy.Choose(span)` (the native impact chain is gone;
  `BulletImpactEffect` decides), `IShimTempEntBackendsClient::ClientPlayerDecalShoot`
  (empty; `PlayerSprays` decides, through `ClientPlayerLogoDecal`) with
  `IEngineEffects.ClientPlayerDecalShoot`, and `IShimStandaloneClient::ClientSchemaRefusal`
  (empty; the refusals are `ClientSchemaGate`'s, and `ShimAreaTypedCallsTests`
  waives it by name until it goes). The client `SourceSharpTe_Forward`
  (shell_tempents_client.cpp) has no caller since TE_Bubbles and TE_Smoke left.
- **FindTempEntByID's search is still native** (`SourceSharpTePool_Find`,
  ruled LOGIC): its only stock caller is TF's tf_fx_christmaslights.cpp, so
  nothing in this build reaches it, and the managed pool holds neither field
  it matches (skin and hitSound). It moves with the TF stage that brings the
  caller.
- **Divergences recorded by the lane:** the warp-shield impact particle is
  dispatched by name; an impact's control-point entity resolves from the hit's
  index; a spray checks its files before the logo material;
  `cs_cl_schema_status` counts the declared types, not the published ones.

**Owner:** the client port. **Next:** the serialised ABI pass for the slots.

## The weapon catalogue orders mod sources by raw assembly name, which differs per side

Added 2026-10-25 at tf2 1.9 (branch tf2-wpn).

`HookOrder.Sorted` (`src/shared/managed/WeaponCatalog.cs`, used by
`WeaponCatalog`, `AmmoCatalog` and `WeaponBehaviours`) sorts sources by
`Assembly.GetName().Name`, ordinal. A mod's assemblies are named per side, so
`TF2.Descent.Server` sorts before `TF2.Server` while `TF2.Client` sorts before
`TF2.Descent.Client`: once a second mod layered on TF2 adds weapon or ammo rows,
the server and the client number them differently, and the index is the wire
format (`WeaponTypeId`, the ammo wire index). TF2's `TFWeaponHookChain` sorts by
the name without its `.Server`/`.Client` suffix (`TFWeaponHookChain.Layer`) for
this reason. Fix in the core: sort by that layer name, with a fact over two
emitted assembly pairs. **Owner:** core. **Next:** before Descent adds a weapon row.

## TF2's convar change callbacks and its waiting-for-players default

Added 2026-10-25 at tf2 1.3 (branch tf2-data).

Two TF2 convars carry a server-side change callback in stock that the
declarations in `src/tf2/shared/ConVars/TFSharedConVars.cs` do not run:
`mp_winlimit` (`WinlimitChanged`, teamplayroundbased_gamerules.cpp:188-195,
fires `winlimit_changed`) and `tf_flag_caps_per_round`
(`ValidateCapturesPerRound`, tf_gamerules.cpp:1256-1272, zeroes every team's
flag captures when it drops to 0). Both need the round rules and the TF teams.
And stock TF declares `mp_waitingforplayers_time` itself with "30"
(tf_gamerules.cpp:1088, FCVAR_DEVELOPMENTONLY in a release build), where the
core declares multiplay_gamerules.cpp's "0" (`MultiplayerConVars.cs`); a mod
cannot redeclare it (a duplicate throws), so under TF2 the wait is 0 s.
**Owner:** TF2. **Next:** Stage 2.1 (round machine) ports the callbacks and
chooses how TF2 gets its 30 s (a mod cfg line or a core default seam).

Decided at tf2 2.1 (2026-10-25, branch tf2-rules): **a mod cfg line**. TF2's
cfg seed (`game/mod_tf2/cfg-seed/server.cfg` and `listenserver.cfg`) sets
`mp_waitingforplayers_time 30`, stock TF2's default; no core seam, since a
cfg line is how a server already changes a default and it keeps the core's
declaration stock HL2's. A tree seeded before this keeps its own cfg (the
seed copies only when absent). The round machine reads the convar live. The
callbacks are not needed by the machine: `mp_winlimit` is read live each
second, so `winlimit_changed` (read by the HUD only) is a deferred row
(`docs/plans/tf2/deferred.tsv`, Stage 3.1), and `tf_flag_caps_per_round`'s
zeroing belongs to CTF (2.5), which owns the captures.

## default_fov's client half is managed now; TF's 75 no longer warns

Added 2026-11-02 (branch tf2-minigun). Stock TF declares `default_fov` "75"
(clientmode_tf.cpp:113); the core declared "90", which moved TF's viewmodel
FOV to 54 - (90 - 75) = 39 (view.cpp:724-729) and dropped the heavy's firing
and spinning minigun below the screen. TF2.Server's `TFDefaultFovDefault` row
redefaults the server half, which replicates. The client half was the native
`ConVar` in `src/shared/native/shell_shared.cpp` ("90"), so a listen server
logged `Parent and child ConVars with different default values! default_fov
child: 90 parent: 75 (parent wins)`.

Landed 2026-11-02 (branch tf2-fovclient, at 271c2c586): the client half moved
to `SourceSharp.Client`/ConVars.cs with the core's 90, TF2.Client's
TFClientModeConVars carries TF's `ConVarDefault` 75 row beside `fov_desired`,
and the native declaration in shell_shared.cpp is deleted — its last stock
importer (game/client/view.cpp's `extern`) no longer compiles, measured zero
importers by `nm -u` over the objects the client link line names. The
convar-ledger, client globals ledger and native-symbols rows moved with it;
PolicyKnobDeclarationTests pins both halves against the old C++ shape.
**Owner:** core convars.

## The vtable trap's report can recurse before it fails the process: open

`ManagedVtables.FailFast` (src/abi/ManagedVtable.cs) writes its message
through the side's log before `Environment.FailFast`. When the trapped slot
is one that a print reaches (IManagedConsoleOutput, through the console
forwarder), the report re-enters the trap. It recursed until the stack ran
out: a SIGABRT whose core held 1,789 copies of the message, and no clean
FailFast line in any log (the nightly's hot-reload step, 10-10 and 10-11).
The cause, the forwarder staying installed across the reload gap, is fixed
(CConsoleDisplayReloadGap). The trap still needs a re-entry guard, so that
any future trapped print fails once and plainly. The fact needs an injected
fail action, because the default one kills the test host.

Re-measured 2026-10-20 at 4c808928c: `FailFast` (src/abi/ManagedVtable.cs:235-244)
has no guard; the constructor's `onTrap` argument (:228) is the injection
point a fact can use. **Owner:** none named (managed ABI infrastructure).
**Next:** a re-entry guard in FailFast and a fact that traps a print through an
injected onTrap.

## Hazard: a hosted mod that reloads its level loses every player's lease

Added 2026-10-11 from the k3s round-end run (branch client-r-k3sfix, base 2eafcb77).

On a level change the engine disconnects every client, and tf2_descent's
`PlayerService.OnClientDisconnected` takes each one as a real leave: it sends
PlayerLeft, the host releases the lease and the gateway ends the player's
Steam auth, so the client times out instead of following the change. A
hosted instance that changes map is also refused its next Booting
(`not_booting`, retried silently), after which the server turns every connect
away as "starting". tf2_descent no longer reloads (`RoundEndGate` refuses the
core's round end), so nothing triggers this today. Any hosted mod that does
reload a level (a round end, `changelevel` from the console or the dev API, a
map vote) needs, first: disconnects during a level change kept apart from
leaves, and a same-instance reload the host accepts.

**Owner:** descent and the host. **Next:** none until a hosted mod reloads a
level; then the two changes above come first.

## descent-death: P1+P2 on main; P3-P6 remain the plan's own work

Added 2026-10-05 at main 8ec65287; status re-taken 2026-10-06 at main 043862af; P2 re-taken 2026-10-08; landed on main with the todo batch 2026-10-09.

P1 landed as `bc10ca92` (host-side hooks: `IPlayerDeathHook`, `IRespawnGate`, `Corpses.Keep`).
P2 landed 2026-10-08 on todo-list (`01e24de3`..`1561f57d`, retired to `archive/descent-death-p2`):
`IHostLink.RecordDeath/LootCorpse/TravelDirection.Corpse` and `DeathService`
(keep-the-body, death screen, host told, hop-hold + respawn-gate + retry + 60 s kick,
161 descent-leg facts; the lane's plan §5 note carries the gate record).
Resume P3-P6 from main's tip following
`docs/plans/plan_descent_death.md` §5 (P3 needs host SDK 2.5.0's anchor calls; P5 is a k3s live session).

Re-checked 2026-10-20 at 4c808928c: P3 has not started (no teleporter entity
in src/tf2_descent, no PlaceAnchor call anywhere in src). **Owner:** descent.
**Next:** P3, once host SDK 2.5.0's anchor calls ship.

## Client port follow-ups (small)

Added 2026-10-05 from the client no-Valve lanes (plan_client_novalve.md), merged to main with the client port squash.

- **Server browser has no data source.** No master-server or LAN query exists yet; it opens empty (C4: Steam matchmaking over the managed flat API).
- **MOTD HTML.** HTML/URL MOTDs fall back to `motd_text` as stock does with HTML off; a web view (Steam HTML surface, already probed in C0) is the later option.
- **Client physics props: what ClientPhysicsProps still does not carry** (it ports CTempEnts::PhysicsProp and C_PhysPropClientside, 73b64446d): the respawn zones (no map prop_physics_multiplayer path), a piece's motion-disabled flag, the skin-family clamp, and prop shadows (temp entities cast none).
- **The client ammo table is written and never read** (lane M1-B, 2026-10-25). `GetAmmoDef` had no importer on client.so's link edge and is deleted, so `SourceSharp_RegisterAmmoType` (shell_client.cpp, the `RegisterAmmoType` row of `IShimStandaloneClient` in docs/engineapi-areas.tsv) fills a `CAmmoDef` nothing reads, from `ClientModule`'s ammo registration. Retire the row, the native body and the managed call together in the serialised ABI pass (rows only append in a lane); until then the slot is ruled LOGIC in its rulings file.
- **Two client LOGIC rows lane M1-B left, each blocked outside its files** (2026-10-25; rulings in docs/shim-scope/client; `UTIL_IsLowViolence` is C# since 2026-10-26, ClientLowViolence): `FormatViewModelAttachment` (shell_client_orphans.cpp, stock's viewmodel FOV squash) is called per particle by the native particle renderer's local-space emitter (shell_managed_particles.cpp) and moves with that transform; `SourceSharp_RegisterAmmoType` is the dead ammo table below.
- **Game logic the ABI pass left unreferenced** (2026-10-20, docs/abi-retirements.md): `ShellLessRoutes.Find`, `PropData.RandomChunkModel`, the `Templates.Add` the native map parse used, `PhysRagdollMagnet.Best` and `C_StandaloneEntity::SetShadowCast` lost their last callers with their slots (SetShadowCast was deleted by lane M1-A, ab53190cc: it set the block's ShadowChoice, which managed reads, and stock's choice is managed's own). Each is a port of stock logic, so the next dead-code pass decides each one (port-dead-stock-arms ruling) rather than the ABI pass. The pass's census was two levels deep (a slot's wrapper, then the wrapper's callers) plus the compiler; a third-level chain the census could not see is that pass's question too.
- **Lane M1-A (2026-10-25): what moved to managed and is not yet seen live.** The standalone shell's remaining decisions left client.so (tools/shim-scope R7 7435 -> 5241 at the lane's tip): the distance fade (StandaloneFade), a broken surface's materials and plan (BreakableSurfaceDraw), the colour-correction table and the frame's weight reset (ColorLookupTable, ColorCorrections at FRAME_RENDER_START), the viewer's own body (ClientRenderPolicy's OwnerSeenRule) and the interpolation filter and delay (InterpolatedSet). No live-gate step breaks a window or stands in a color_correction volume, so the glass draw and the colour-correction fix (the weights were zeroed before every render: ClientDLL_Update runs after _Host_RunFrame_Render) are proven by facts only; a gate step for each is owed. `ViewSubject::ViewEntityOverridesTheEye` is the lane's one LOGIC row: its caller is shell_viewrender_client.cpp's SetUpView, and it moves with that port. The engine block's fingerprint moved with the OwnerSeenRule rename (0x027436fc -> 0xb4839a12): a hosted server must be rebuilt with the client.
- **Render budget headroom:** `ClientStandaloneDraw` (4-7 per client frame, the standalone entity shell's per-entity draw) is now the main driver of the `render` step; batching it is C7 render-plan work. `ClientFxSmokeFogPlan` costs a steady 1 per frame and could fold into a per-frame call.
- **IManagedRuntimeClient::MapMaterialReload (slot 8) has no native caller** (2026-10-25, lane M1-D): the spawn's material-reload window moved to managed (`MapMaterialReloadWindow`), and the hooks call the three slots appended after it (`MapMaterialSearchPath`, `MapMaterialMapAccess`, `MapMaterialReloadPlan`). Slot 8, its binding (`ClientRuntimeBinding.MapMaterialReload`, `IClientRuntimeHost.MapMaterialReloadSet`) and its facts in MapMaterialReloadTests retire with the next ABI cleanup's renumber (rows only append between lanes).
- **A stock rule is C# with no caller yet** (2026-10-25, lane M1-D; its native header was included by no compiled TU; BulletGlass is wired since 2026-10-28). `ClientCollisionSolver.SelfPenetrationSolvedByOwner` is the client CCollisionEvent::ShouldSolvePenetration ragdoll arm's rule: carrying it out needs `IPhysicsConstraintGroup::SolvePenetration` appended to the constraint group's forwarders and the ragdoll's group found by owner; until then every pair goes to the default solver, as the fork's armed build did.
- **The interpolation gate's per-frame reads are unmeasured** (2026-10-25, lane M1-D): `InterpolationGate.Open` asks cl_interpolate by name (`FindConVarValue`, one string a frame), three IVEngineClient forwarders and the net channel row once per frame at RenderStart. A ConVar watch (`IClientConVarSlots.Watch`) would drop the string; the perf pass's.
- **Stock undefined behaviour in the Int and SelectFirstIfNonZero proxies, ported as four-wide.** Added 2026-10-11 (lane c5-proxies, 37ad7f31, ported to f56bc32c). mathproxy.cpp reads a four-wide result through a three-wide `Vector`; in the recorded debug build the fourth float overruns onto the `vecSize` local, so stock writes `SetVecValue( a, 0 )`. The port writes all four components (`Vec4Temp`, `MathProxies.cs`), and the oracle replay names exactly those writes as the allowed disagreements (`TheOverrunBindsAreTheFourWideVectorResultsOnly`). A different compiler or the release build may lay the stack out differently, so the oracle's ruling holds for the recorded build only; re-record in release before relying on it there.

**Owner:** the client port; the unreferenced game logic is the next
dead-code pass's. **Next:** the server browser waits on
C4's matchmaking; the MOTD web view and the physics props' gaps have no
date; re-record the proxy oracle in release before a release build relies
on it; the render budget row is the perf pass's.

## Spectator (observer) port: what stock does that ours does not yet

Added 2026-10-11 from the playermsgs lane (`Observers.cs`, ported forward
from `archive/client-player-msgs` onto main 2eafcb77). The observer port
follows CHL2MP_Player::StartObserverMode (observe only on `spectate` /
`jointeam 1`, never on a death timeout); these parts are named as not
ported in `Observers`' remarks:

- **The team-change rate limit.** The team itself changes now: TF2 Stage 0
  (1c170dac2) made it `Teams.Join`'s (Teams.cs), which stores it through
  IEnginePlayers.SetTeam (a managed store since 2026-10-26) and fires `player_team`; the model switch and the
  side-change suicide it does not make are a docs/divergences.md row.
  HL2MP's `TEAM_CHANGE_INTERVAL` (5 s, `m_flNextTeamChangeTime`, set by
  CHL2MP_Player::ChangeTeam) is still not ported (grep at 4c808928c: no
  match in src/server), so team commands have no rate limit. Observers.cs:77
  still says the team change is not ported; that remark is stale.
- **Hide-HUD bits and life state.** Stock's observer has `HIDEHUD_HEALTH`,
  health 1 and `LIFE_DEAD`; ours keeps its own life, so `jointeam` respawns
  it rather than waiting for a button (a DIVERGENCE in `Observers.JoinTeam`).
- **mp_fadetoblack.** CBasePlayer::ClientCommand refuses `spec_mode` under
  it (player.cpp), and the dead player's screen fade; neither is ported.
- **Fog.** CheckObserverSettings copies the target's fog controller (and its
  ground and duck flags) in in-eye; only the view offset is copied.
- **spec_player by SteamID.** UTIL_PlayerByCommandArg's SteamID forms are
  not handled; `#userid`, a unique partial name and a bare userid are.
- **spec_goto** (fixed / roaming, five arguments) is not ported.
- **The watched player's viewmodel in in-eye** (added 2026-11-15, lane spec).
  Stock's in-eye observer draws the target's viewmodel and reads its
  weapon (C_BasePlayer::GetViewModel and GetActiveWeapon's in-eye arms,
  c_baseplayer.cpp:2203-2235); ours draws no
  viewmodel in in-eye, only the target's body is hidden (4c9d31fdb). The
  client's viewmodel entity is the local player's own, so this needs the
  target's weapon state on the observer's client: a piece of its own.
- **HL2MP's eye angles** (added 2026-11-15, lane spec). TF2's in-eye view
  follows `m_angEyeAngles` (TFEyeAngles, TF's 8/10 bits on the TF carrier);
  the test mod's in-eye still takes the body's facing. CHL2MP_Player sends
  them as two 11-bit angles (hl2mp_player.cpp) on a core field it would need.
- **TF2's freeze-cam leftovers** (added 2026-11-15, lane spec). A killer that
  is no player (a sentry, a boss) is not watched (the observer target holds
  players only), so such a death keeps the death cam; the freeze panel's
  callouts (`ShowCalloutsIn( 1.0 )`), the freeze-cam sound mixer and the
  `TFPlayer.FreezeCam` sound are not ported.

**Owner:** the server lane (HL2MP gameplay). **Next:** the rate limit is the
smallest; the rest have no order.

## A rename cannot be driven on a Steam client

Added 2026-10-11 from the playermsgs lane. `player_changename` fires from
`PlayerNames` (CTeamplayRules::ClientSettingsChanged's name half, through
`IManagedClients::OnClientSettingsChanged`). A Steam client's engine puts
its persona name back on every `name` change (measured 2026-10-05: client
2's `name` convar stayed the account's after `name x` and after a direct
convar set), so a real rename cannot be driven from a client on this box.
`cs_sv_rename` (a cheat) drives the same rule with a given name, and the
live `changename` step uses it (the client's event declarations came with
the UI lane's 1c0d494b). A client-driven rename
needs a non-Steam client or a Steam account rename.

**Owner:** the live gate. **Next:** none on this box; `cs_sv_rename` covers
the rule.

## Render plan (C7) follow-ups

Added 2026-10-11 by the C7 lane (client-r-c7, on client-novalve 7289d410).

- **ssmap marks almost no leaf `CONTENTS_TESTFOGVOLUME`**: 2 of `ss_sandbox`'s 2345 leaves, where vvis flags every leaf of every cluster that can see water. The engine's visible-fog-volume query (`R_GetVisibleFogVolume`) only searches from a flagged leaf, so from above any pool it answers -1 and stock never draws a water reflection or refraction view in this tree (measured at the sandbox's mirror pool: -1 from three poses above it, volume 1 with the eye under it). The fix is source-sdk-map-tools' `VisWater` (another repo: ask first). Until then the render plan's above-water views are held only by `RenderPlannerTests`' synthetic inputs, and the water oracle is the under-water fixture.
- **The fog volume is asked up front**: the executor gathers `GetVisibleFogVolume` at RenderView's entry, where stock asks it after `ViewSetupVisEx`. The search through `CONTENTS_TESTFOGVOLUME` leaves reads `r_visframecount` and the frustum, both set mid-frame, so once a map flags those leaves (item above) the two can disagree. Then: split the plan at DrawWorldAndEntities (re-gather the water inputs after the vis setup and plan the rest), and record an above-water fixture.
- **A clip-planed entity under fast clipping** (C7 step 2): stock's `DrawOpaqueRenderable`/`DrawTranslucentRenderable` draw a clipped depth box first when `materials->UsingFastClipping()` and the renderable has a render clip plane (`DrawClippedDepthBox`, a static in viewrender.cpp). The view program's `DrawEntity` pushes the clip plane in the other case and skips the box in this one. No entity in either map answers a clip plane; port the box (its mesh is geometry the executor can carry) before one does.
- **View programs allocate per view** (C7 step 2): `ViewSceneData.FromBytes` copies the scene's leaves and entries into arrays and `ViewDrawProgram` builds a context list per view, a few KB a world view a frame. Measure with `RenderPlanAllocationTests`' method before reusing buffers.
- **A monitor view draws no water** (C7 item 6): the render plan's monitor pass reuses the frame's water inputs, which are the main eye's, so it plans the monitor dry rather than asking GetVisibleFogVolume at the monitor's origin as stock's DrawOneMonitor does. Gather a fog-volume answer per queued monitor when a second camera can look at water.
- **The native second-camera draw is still the fallback** (C7 item 6; re-measured 2026-10-20 at 4c808928c): `cs_cl_render_plan` is gone (grep finds no reader), but ViewCameraService.Pass hands a view to native's queue (`targets.Render`, shell_view_targets.cpp's ShellViewTargets_RenderQueued from the client mode's PreRender, as VIEW_MAIN with pixel visibility off) whenever `PlannedQueue` is unset or refuses (ViewCameraService.cs:83). Next: find whether a running game ever takes that arm; if not, delete the native draw and its IShimViewClient slot.
- **Reflective glass is the one frame the plan hands back** (re-measured 2026-10-20 at 4c808928c): RenderPlanner.Plan returns null when `IsReflectiveGlassInView` answers true (false in this build), and its remarks (RenderPlanner.cs:24-26) say stock's code then draws the frame, but viewrender.cpp left client.so on 2026-10-12 (docs/client_evictions.md). A freeze frame is planned now (FreezeFrame.cs, RenderInputs.FreezeActive). Next, before any map has reflective glass: port the glass view, or say what a null plan draws today.
- **FX_AntlionImpact needs entity world bounds** (lane c5-particles, 2026-10-11 at the port-forward f40c9d78). Stock's gate reads the hit entity's bounding radius and returns without one; the client ABI carries no entity bounds, so `ShardEffects.AntlionImpact` (ported, `AntlionImpactStockTests`) is reached by no caller yet. Needs a client read of an entity's world-space bounds, then the impact route can pass the radius. — re-read 2026-10-20 against the pristine c_impact_effects.cpp (621-655): the radius is NOT needed. Stock computes vWorldMins/vWorldMaxs from `BoundingRadius()` and never reads them (the emitter's box is `spawnOffset ± 32`), so the gate is only "the trace hit an entity", and every hit of UTIL_ImpactTrace has one (the world is an entity). What stops it is the native arm: `ApplyImpactChoice`'s SS_IMPACT_ACT_ANTLION case (shell_impact_effects.cpp) has no managed call to make, and adding one is a new IManagedParticlesClient slot (beside ImpactMetalSpark: start, end, hit-an-entity), so it WAITS FOR THE ABI CLEANUP. Then ShardEffects.AntlionImpact takes a bool for the gate instead of the radius. Unreachable in this mod meanwhile: CHAR_TEX_ANTLION is an antlion model's surface, and neither map has one.
- **Numbered muzzle flashes use the local player as the view entity** (lane c5-particles). `CL_EVENT_MUZZLEFLASH*` (FireObsoleteEvent) puts the world-space flash on the client's view entity; this ABI does not read the engine's view entity, so `IViewEntity` answers the local player and a `point_viewcontrol` camera is not it. — checked 2026-10-20: stock reads `render->GetViewEntity()` (c_baseanimating.cpp:4372), an IVRenderView method no client forwarder row carries yet. The fix is one appended FORWARD row for it on the client side and an `IViewEntity` over it (the index through `IClientStandalones.GetByIndex`, as LocalViewEntity does now), so it WAITS FOR THE ABI CLEANUP. No map here has a point_viewcontrol that fires a numbered muzzle flash, so it is not reachable live.
- **The debris dust's draw order** (lane c5-particles). `ImpactSprays` hands each burst's sheets to the executor in first-use material order; stock's sheets sort within the particle manager by their own insertion. Not seen to differ live; check against a recorded multi-material burst when the sort is next touched. — re-read 2026-10-20 against the pristine particlemgr.cpp: stock draws ONE emitter's materials in first-use order (GetEffectMaterial appends a CEffectMaterial on a material group's first particle, :1033, and RenderEffect walks that list, :348), within one renderable. The port's order inside a sheet is the same, but ImpactSprays starts one effect per sheet (ImpactSprays.cs:139-140), so the order BETWEEN two materials is the leaf system's translucent sort of separate renderables sharing one sort origin, not first use. Not a few lines: the fix is one effect that draws its sheets in list order (or a per-effect sub-order key). Testable then by a planner fact, no recording needed.
- **The debris dust's wind bit** (lane c5-particles). Stock never writes `SimpleParticle::m_iFlags` on a spawn, so a puff is wind-blown whenever the reused pool memory's bit 0 is set; the port spawns 0 (no wind) by decision, and the oracle replays the recorded byte (`SimpleEmitter.cs`, Fixtures/README-smoketrail-stock.md). Decide whether any effect should be wind-blown on purpose. — 2026-10-20: a choice, not a bug (stock's bit is whatever the pool's reused memory held); nothing to fix until someone wants wind.
- **particle/particledefault is missing** from the mounted content too (lane c5-particles, 2026-10-11): the debug line and blood stream temp entities (TeParticles) draw the missing-material checker; the VMT exists only in sourcetest_pak_dir.vpk, which this mod does not mount, so stock's CTEParticleRenderer asked for the same absent material. Ship it or mount it.
- **sprites/flare6 is missing** from this content (lane c5-particles): the large funnel (`LargeFunnel`) draws the missing-material checkerboard, in stock's build and ours alike (side-by-side screenshots taken when the funnel temp entity was wired to LargeFunnel). Ship the material or pick an existing one.
- **7e: the client never sees a managed particle owner move** (measured 2026-10-11 on plain main 20ebb23a, scratch worktree, `tools/7e-particle-sound-gate`, 3 runs: 3 of 3 red, identically). The harness moves the flame's owner 400 units on the server ("the harness actually MOVED the entity" PASS), and the client's copy moves 0.0 units ("the CLIENT saw the move" FAIL), so "the system FOLLOWED the handle" and "the sort origin followed" are NOT REACHED. The sound half of the gate passes. Same result on lane client-r-particles at b4a7d443, so the lane did not cause it. Suspect: the moved origin is not networked to the client copy of a managed entity (or the harness's move bypasses the networked origin).
- **The view-model edge checker artefact** (lane c5-particles): a checker-pattern artefact along the view model's edge, seen in the lane's first-person screenshots. Its measurements were in the lane's uncommitted notes, lost with the worktree (2026-10-06), so it is unattributed: re-take a first-person screenshot pair (effects on and off) before working on it.

**Owner:** the client port (C7); the TESTFOGVOLUME fix is map-tools' (ask
first). **Next:** each row's own next step. The 7e particle-owner row was last
measured on 2026-10-11 and has not been re-run since.

## The render debug views move to Debug.Api routes (later stage)

Added 2026-10-12 by the C7 lane (client-r-c7, on client-novalve 0945d192a), from a user direction relayed by the integrator.

viewdebug.cpp's debug views are to become dev API routes (Debug.Api) rather than convar-driven overlays, at a later stage. Until then they stay as render plan ops (`DebugQuad` .. `PopRenderTargetAndViewport`, kinds 111-121): that is still the path to evicting viewdebug.cpp. The inventory, each with the convars or command that switch it:

- **Wireframe**: `mat_wireframe` (and `vcollide_wireframe` for collision models).
- **Lightmap page**: `mat_showlightmappage` (the engine's convar).
- **Shadow texture**: `cl_drawshadowtexture`, sized by `cl_shadowtextureoverlaysize`.
- **Flashlight depth**: `r_flashlightdrawdepth`.
- **Render-target panels**:
  - water: `mat_showwatertextures` / `mat_wateroverlaysize`;
  - framebuffer copy: `mat_showframebuffertexture` / `mat_framebuffercopyoverlaysize`;
  - camera target: `mat_showcamerarendertarget` / `mat_camerarendertargetoverlaysize`;
  - a named texture: `mat_drawTexture` / `mat_drawTextureScale`.
- **Material over the frame**: `cl_drawmaterial`.
- **Colour views**: `mat_yuv`, `mat_hsv`.
- **Colour test pattern**: `mat_drawColorRamp` (1 = 0..255, 2 = 0..127).
- **Overdraw test**: `cl_overdraw_test`.
- **Screen overlay**: the `r_screenoverlay` command (a material drawn over the frame).
- **3D debug overlays and the line file**: `Draw3DDebugOverlays` and `DrawLineFile` (pointfile), drawn every frame.

Re-checked 2026-10-20 at 4c808928c: RenderOpKind DebugQuad is 111 and
PopRenderTargetAndViewport 121 (src/client/interop/RenderPlanAbi.cs:704,721).
**Owner:** the client port, at a later stage (user direction). **Next:** not
scheduled.

## Pyro vision's facts move to TF2.Tests

Added 2026-10-12 by the C7 lane (client-r-c7), at the integrator's direction.

`src/tf2_descent/tests/PyroVisionTests.cs` holds the facts for TF2.Client's `PyroVision`. The condition this waited on is met: `src/tf2/tests/TF2.Tests.csproj` is on main since TF2 Stage 0 (1c170dac2; re-measured 2026-10-20 at 4c808928c). Next: move the file there, unchanged apart from its namespace and the fixture lookup.

PyroVision's `pyro_*` convars are TF2.Client's own declarations since viewpostprocess.cpp left (`PyroConVars.cs`); it reads them by name.

**Owner:** TF2.

## One managed input system: ClientInputDevices and the UI's InputSystem

Added 2026-10-11 by lane c6-input, on its port onto main 2eafcb77.

The client binds the engine's IInputSystem (`InputSystemVersion001`, the generated
`InputSystemVtbl`) twice, each acquiring it through the app-system factory on its own:

- `ClientInputDevices` (`src/client/interop/Input/ClientInputNative.cs`, the game input's
  `IInputDevices`): raw mouse accumulators, the joystick axes, rumble, the analog pad and
  the Steam Controller (over libsteam_api's flat API).
- `InputSystem` (`src/client/interop/InputSystem.cs`, `IFwdInputSystem`): only
  `ButtonCodeToString`, for the UI's key bindings form (`EngineKeyBindingStore`,
  acquired by `ClientModule.AcquireInputSystem`).

Fold them into one service registered in the client container, with the two contracts as
its faces (or `IFwdInputSystem` as one more member of the input's device surface), so
the vtable is acquired once, a missing input system is reported once, and the UI and the
game input cannot disagree about whether there is one. Pure plumbing, no behaviour change:
the facts to keep green are `InputStockOracleTests` (the device reads in the replay) and the
key bindings form's `ui-keys` live step.

Re-checked 2026-10-20 at 4c808928c: both bindings still name
InputSystemVersion001 (InputSystem.cs:20, ClientInputNative.cs:130).
**Owner:** the client port. **Next:** the fold, as written.

## C7 particles: what is still open

- **Ownerless particle effects do not cross cs_cl_reload** (2026-10-12,
  found by C7 particles phase 2.3). Muzzle flashes and impacts are lost.
  ClientParticleEffects.Restore destroys every ownerless effect, because
  nothing registers a kind in ParticleEffectKinds (the registry is empty).
  Firing an SMG through a reload on ss_sandbox, the native ownerless
  executors went 22 -> 2 on the base and 23 -> 3 with phase 2.3, so this is
  not a regression. Owned emitters (the smoke stack, steam jets, trails)
  cross intact. Fix: register `simple-sheet` (SimpleSheet, PoolEmitters'
  muzzle flashes) and the other kinds in ParticleEffectKinds, and make each
  sheet's state, its emitter rules included, restorable.

Re-checked 2026-10-20 at 4c808928c: ParticleEffectKinds is registered empty
(ClientModule.cs:1168) and nothing calls its Register. **Owner:** the client
port. **Next:** register `simple-sheet` first (Sparks.cs:338 already names it).

## New-style particle effects are handed no camera object

- **Queued (2026-10-19): the new-style effects' camera object.**
  shell_new_particles_client.cpp passes CameraObject 0 (stock: the
  C_BaseEntity at render->GetViewEntity()), so managed NewParticleEffect's
  skip-render test (a first-person view hiding its own control-point entity's
  particles) is never taken. Feeding it SourceSharp_ClientShellFromIndex(
  render->GetViewEntity() ) makes it live, with SkipObject, which is the shell
  pointer since lane ige: a behaviour change that wants its own stock
  recording first.

**Owner:** the client port (particles). **Next:** record stock's skip-render
case, then feed the view entity.

## -assertstack covers one DLL since the client's spew slot is its own (2026-10-12)

`SourceSharp_InstallAssertStacks` (shell_diagnostics.cpp) claims `-assertstack`
once per process through `SOURCESHARP_ASSERTSTACK_CLAIMED`, on the reasoning
that tier0 was shared. Since C9 tier0 both server.so and client.so own their
assert-notify slot (tier0_spew_port.cpp), so only the DLL that initialises first
prints native backtraces. Install per DLL (each has its own slot) and keep the
one-per-process claim only for the terminal line.

Re-checked 2026-10-20 at 4c808928c: the claim is still per process
(shell_diagnostics.cpp:1014-1017). **Owner:** none named (native
diagnostics). **Next:** as written.

## Simplify the usercmd wire format (user direction 2026-10-12; after C9's managed encoder)

Both ends of the usercmd codec are C# (UserCmdCodec: the server's decode, the
client's encode), and its format lives in one place (`UserCmdCodec.Format`, Write
and Read side by side), so a later commit can replace it with whatever makes the
managed code simplest, changing both ends together. Engine-side constraints, observed
in the engine's behaviour, to respect before changing it:

- clc_Move only FRAMES the payload: it sends the bit count as a 16-bit word
  (`WriteWord( m_nLength )`, so at most 65,535 bits a packet) and copies the bits;
  `CLC_Move::ReadFromBuffer` skips them. The server engine hands the buffer to
  ProcessUsercmds and disconnects the client unless the DLL consumed EXACTLY
  m_nLength bits. The client's move buffer is MAX_CMD_BUFFER bytes.
- Demos: CDemoRecorder::RecordUserInput asks the client DLL to encode one command
  (EncodeUserCmdToBuffer) into a 256-byte buffer and stores its bytes;
  playback hands them back to DecodeUserCmdFromBuffer. Nothing else reads them, but a
  format change makes demos recorded under the old format undecodable (their
  usercmds only; the rest of the demo is unaffected) -- decide whether to keep a
  reader for the stock format for those.
- SourceTV/HLTV: CHLTVClient::ProcessMove ignores moves; no relay of usercmds.
- Nothing in the engine parses the usercmd bits themselves. Verify against
  engine.so before the change: search it for any other
  caller of the three IBaseClientDLL slots and of ProcessUsercmds.

**Owner:** the client port, at the user's direction; no date. **Next:** the
engine.so search above, then the demo-reader decision.

## Perf pass: fold ViewEffects CalcShake/FadeParams into the per-frame crossing (2026-10-12)

Batch 4's daily gate measured render at 42.188 crossings a frame against a
42.138 ceiling, likely the two ViewEffects crossings the view makes about once
a frame each (ClientViewEffectsCalcShake, ClientViewEffectsFadeParams; C7,
271265e15). The user ruled that crossing-budget rises from the port are
allowed and that a perf pass runs once the port is complete. The fold then:
carry CalcShake's offset and roll and GetFadeParams' colour in an existing
per-frame crossing (ViewSetUp's out, or RenderFrame's), so screen effects cost
no crossing of their own on a normal frame; Fade and Reset stay their own rare
crossings. Measure the render row before and after, and re-record it down.

Re-checked 2026-10-20 at 4c808928c: both crossings exist
(src/abi/Crossings.cs:823, :825). **Owner:** the perf pass, after the port.

## QueueOverlayRenderView is not shipped (C7 step 3, 2026-10-12)

CViewRender::QueueOverlayRenderView kept a view that stock's RenderView then
drew after the 3D scene (before the 2D half), its FOV widened to the view's
aspect and with bloom off. Nothing in this build calls it (no caller in our
code or the fork's compiled client; the engine does not reach IViewRender),
so CShellViewRender's says SourceSharp_NotShipped instead of keeping a view
nothing would draw. When something needs it: an overlay-view arm in
RenderPlanner (the view in RenderInputs, a nested RenderView's ops after
ScreenSpaceEffects), held to viewrender.cpp's order.

**Owner:** the client port. **Next:** none until something calls it
(shell_viewrender_client.cpp:229 says NotShipped).

## Client flashlight: ported (C7 cluster 12); what it left open

Added 2026-10-12 at main c46cb63eb (lane c6-input, C9 survey; integrator
ruling); ported 2026-10-18 (lane C7 flashlight, on main e070a68e7).

flashlighteffect.cpp left client.so: the local player's flashlight is
SourceSharp.Client.Flashlight (docs/client_evictions.md has the row,
docs/client-novalve-rulings.tsv the `ported` reason). Left open, each small:

- **Other players' flashlights.** Stock's C_BaseEntity::CreateLightEffects
  gives a non-local entity with EF_DIMLIGHT a dynamic light at its origin.
  Only the local player's projected texture is ported; another player with
  the light on shows nothing on this client.
- **The debris arm of the trace filter cannot fire.** A client shell's
  collision group is not networked (C_StandaloneEntity answers NONE), so
  stock's skip of COLLISION_GROUP_DEBRIS / INTERACTIVE_DEBRIS never matches.
  It fires once the collision group reaches the client.
- **CBasePlayer::SetFlashlightEnabled** (the server's per-player "may use the
  flashlight" switch) is not ported; cs_sv_allow_flashlight is the one gate.

**Owner:** the client port; SetFlashlightEnabled is the server lane's.
**Next:** other players' lights, which need EF_DIMLIGHT's dynamic light on a
non-local entity.

## Client C9 (tier libraries): what is still open

Added 2026-10-12 at client-r-input efb6197b7 on main 432d2e9f1 (lane c6-input;
the lane stopped here on the user's instruction). Measured with lld
`--why-extract` on a relink of client.so (debug), `nm -D -u` over
out/client.so, and `tools/client-novalve-census`.

- **Lip sync wiring** (2026-10-18, lane t1): SourceSharp.Client.LipSync (Visemes, Sentence) is
  held to stock by LipSyncOracleTests but has no caller: CBaseFlex is in neither build. When a
  flexed client entity exists, it needs engine GetSentence / GetSentenceLength through the
  client FORWARD row (plan_engine_forwarders.md), a native reader of the engine's CSentence
  (runtime phonemes, emphasis samples), the entity's CMouthInfo voice sources, the .vfe files,
  and the phonemedelay/phonemefilter/phonemesnap ConVars (VisemeSettings.Stock holds their defaults).
  Then the ruling's live PROOF (a mouth moving) can be run.
- **libss_particles.so still needs libtier0 and libvstdlib** (client.so needs
  neither since fa6353435). The client's binding of vstdlib's thread pool is
  held by tier_bindings_client_test alone: no live run reaches a client job on
  that pool.

Re-measured 2026-10-20 at 4c808928c: `readelf -d` on
bin/debug/bin/linux64/libss_particles.so lists libtier0.so and libvstdlib.so;
client.so lists neither, and tools/client-novalve-census reads every
imports: row 0. **Owner:** the client port (lip sync); the particles lane
(libss_particles.so's needs). **Next:** none for lip sync until a flexed
client entity exists.

## Live gate: chat's second client exits during connect (flaky, 2026-10-12)

The daily gate at main 891126a2c ruled `chat` FLAKY: red in 1 of 2 night
passes and 0 of 3 confirm passes. The second game client exited during
`connect 127.0.0.1:<port>` ("the game process ... has exited"); the gate log
holds no backtrace or exit code for it, and the next step (spectate) started
a client 2 normally. Nothing in the batch touched chat or the second client's
connect. To do: capture the client's exit status and console on a red, and
measure a rate with `tools/live-gate --steps join,chat --passes 10`.

**Owner:** the live gate. **Next:** as written; no rate has been taken
since 2026-10-12.

## Live gate: no step covers screen shakes and fades

ViewEffects (shakes, fades) moved to C# and its native stand-in left
(d0d288632); the only live evidence is the probe session
tools/probes/sessions/c7-shake-fade.steps. Add a live-gate step that fires an
env_shake and an env_fade and checks the drawn fade colour and the view's
offset and roll, with a control frame before them.

Re-checked 2026-10-20 at 4c808928c: tools/live-gate's STEPS and RUN_ORDER
name no shake or fade step. **Owner:** the live gate.

## sdk-links follow-ups (from the 2026-10-19 reconciliation)

- **sdk-links/windows.txt** still lists bitmap.lib, tier2.lib, tier3.lib and
  vtf.lib. No CMake target on any platform links sdk::bitmap, sdk::tier2,
  sdk::tier3 or sdk::vtf, so they look dead. Only GitHub CI verifies the
  Windows build: delete them in a commit that CI then checks.

Re-checked 2026-10-20 at 4c808928c: sdk-links/windows.txt:13,19,20,22 still
list the four, and no CMakeLists.txt or cmake/ file names sdk::bitmap,
sdk::tier2, sdk::tier3 or sdk::vtf. **Owner:** none named (build; CI checks
it). **Next:** delete the four lines and let CI's Windows job prove it.

## Belt riding is not predicted; trigger_push leftovers (2026-10-20)

Found by the client bugs lane at 44b552294 (debug, ss_sandbox, `make map`).
- **trigger_push lifts a player: fixed 2026-10-20.** Root cause: a velocity
  impulse on a player went to its physics object, the shadow, which the next
  move overwrites (the player's velocity is the movement record's since T4g).
  EngineSide.EntityApplyVelocityImpulse now asks the player movement route
  first, and TriggerPush is stock's CTriggerPush::Touch arm for arm: not
  solid, MOVETYPE_PUSH/NONE, parented or noclip is skipped; push-once
  impulses and removes; VPHYSICS gets ApplyForceCenter(speed*dir*100*
  frametime) every tick; a player gets AddBaseVelocity(speed*dir) on entry
  and after each of their commands (stock's ProcessImpacts, through
  PlayerCommandTouches), never per tick: pushed per tick, the ticks between
  one batch's commands added the push up two or three times and the
  commands it was not renewed for folded it into the velocity for good
  (dm_lockdown's fan_wind flung the live gate's player). Left as
  divergences: (1) a non-player that is not VPHYSICS is not pushed, where
  stock gives it base velocity: only a player has a base-velocity channel
  here (before the fix its impulse reached no object either); (2) the
  volume's `wait` gates entry, so a toucher entering within `wait` of the
  last entry is not pushed unless the push think is already running, where
  stock's Touch has no wait. The HL2_DLL ladder hack does not apply: no
  server TU is built with HL2_DLL.
- **The sandbox's `forces` push cannot lift a player, in stock either.**
  Stock's StartGravity (gamemovement.cpp) folds a vertical base velocity
  into the velocity as base.z * frametime per command and zeroes it, so an
  upward push only beats gravity above sv_gravity (600): forces_push's 200
  holds a player about a unit off the floor (the push's unstick), measured
  at 98db7cb6f as z 10.1-12.4 over a floor at 9.25 (9.25 flat at
  c5c8df3d2). Raise its speed in Sandbox.cs if the station should show a
  lift.
- **A volume switched on ignores who is already in it.** TriggerVolume
  drops OnTouch while disabled and keeps no occupant it was off for, and
  Enable re-scans nothing, so a player standing in a trigger when it is
  enabled is not inside until they leave and come back. Stock's
  CBaseTrigger::Enable calls PhysicsTouchTriggers, which touches them at
  once. Found by the live gate's trigger step (2026-10-20), which crosses
  into dm_lockdown's fan_wind after enabling it for that reason.
- **Riders push per tick (suspected, not measured).** Riders.Ride hands a
  belt's rider AddBaseVelocity every tick, the cadence trigger_push was
  found to multiply and fold into the velocity above; stock's conveyor
  reaches the player per command. It may be part of the belt mispredictions
  below.
- **Belt prediction:** on the func_conveyor at (320, -2040), the client
  mispredicts 82 times in 4 s with the FL_BASEVELOCITY fix (b16adebd4) and 81
  with the old bit, and 0 standing beside it. The client does not replay
  the belt's push; stock's client does not either (prediction.cpp's
  CheckMovingGround conveyor arm is under `#if 0`).

**Owner:** the server lane (the trigger_push divergences); the client port
(belt prediction, a decision beyond stock). **Next:** the two trigger_push
divergences need a non-player base velocity and a wait-free touch; porting
the `#if 0` arm needs the ground entity's conveyor speed on the client, and
a ruling.

## Entity entry 264 sometimes undrawn after dm_lockdown's second map load: fixed 2026-10-20

Not a render bug, and not the reload's. Entry 264 is a weapon_shotgun pickup at
(-3722, 4082, 49.8), and the player had TAKEN it: the probe sessions teleport
the player to pose 1 (-4116, 4600) through `/player/teleport`, and the
standalone teleport (SourceSharp_EntityTeleport) moved through SetAbsOrigin,
whose funnel sweeps the trigger touch from the OLD origin (engine->SolidMoved
with a previous origin is a ray). From two of dm_lockdown's ten spawn points,
(-2739, 2563) and (-2932, 3218), the straight line to pose 1 passes within the
pickup's box (closest approach 30 and 29 units on an axis, against 32), so the
teleport collected the shotgun and its respawn hid it (EF_NODRAW for 20 s).
The second map load was only a second random spawn. Stock's TeleportEntity
moves by UTIL_SetOrigin with bFireTriggers false and touches nothing.

Measured at 4c808928c (debug, `bg-264c.steps`: map, pose 1, trace, map again,
pose 1, trace; 10 runs = 20 loads): entry 264 undrawn in 6 of 20 loads, every
one of the 6 after a spawn at one of those two points and none of the 14
others; the console said `#1 took weapon_shotgun` after the pose-1 teleport,
and the policy pass decided it with nodraw=True. Reproduced on demand by
teleporting to (-2932, 3218) and then to pose 1.

Fixed by CStandaloneEntity::TeleportTo (shell_standalone_base.cpp): the
teleport writes origin and angles once and tells the funnel not to touch
triggers; the entity's next move asks (a player's next command touches where it
stands). Facts: EntityBaseCluster.AStandaloneTeleportTouchesNoTriggerOnTheWay
(red on the pre-fix sources, green after). Live, after: the same crossing
teleport took nothing and pose 1's trace drew entity 264; the control,
a teleport onto the shotgun, still took it; live-gate pickup, move, damage,
projectile and spectate pass (2 passes).
Not carried: children of a teleported entity are moved by the hierarchy's own
setters and still sweep from their old origins (stock teleports them without
triggers too); no map here parents anything to a teleported entity.

**Owner:** the client port (C7 shadow and leaf). **Next:** as written.

## Stock A/B divergences: what stock hl2mp does that this mod does not (2026-10-25)

`tools/stock-ab run` builds stock hl2mp from upstream (plus
tools/stock-ab/patches' hooks) and runs it beside the test mod on
ss_sandbox; `--map dm_lockdown` takes the census of another map. Found at
the stock-ab branch's base 9074634e7 and still open after its fixes:

- **Useable ladders: ported (lane stock-ab-ladders, 2026-10-25).**
  dm_lockdown's census now matches (3 func_useableladder, 14
  info_ladder_dismount, none moved), and a +USE mount, climb and top
  dismount on ss_sandbox's ladders station ends at the same eye in both
  games. Left: CReservePlayerSpot (the server's `reserved_spot` holding the
  goal hull), the player's SOLID_NONE during the slide, the use-deny sound,
  the sv_ladder_useonly HUD hint and `ladderSurfaceProperties` on the ladder
  footstep (docs/divergences.md). CHL2GameMovement::CanAccelerate (always
  true, hl_gamemovement.cpp:1182) is ported with it. Owner: the server lane.

## The core has no mp_restartgame; its round restart is the mode switch (2026-10-25)

Added 2026-10-25 at tf2 ruling N2 (branch tf2-cleanup). Stock HL2MP calls
`CleanUpMap` from `CHL2MPRules::RestartGame` (hl2mp_gamerules.cpp:1000-1062),
which `CheckRestartGame` (:1179-1225) arms from `mp_restartgame`'s countdown
and `mp_readyrestart`; it then respawns every player (holster, RemoveAllItems,
respawn, Reset), zeroes both team scores and fires `round_start`. The core's
`GameRules` declares `mp_restartgame` and reads none of it: the core's restart
is `GameModes.SwitchTo` (`sv_mode`, `game_mode_switch`), which now cleans the
map through `IMapCleanup` with HL2MP's preserve list. TF2's round machine reads
`mp_restartgame` itself. **Owner:** core. **Next:** port `CheckRestartGame`
and `RestartGame` onto `GameRules`' NullMode arm, over `GameModes.CleanUpMap`
(the divergence row `Core round restart`).

Done: 9b999f84e (port + `RestartGameTests`, 2026-10-25; the corrected
divergence row `Core round restart, ported` names the old row for deletion).

## TF2: the minigun's wind-down leaves the sound list early (2026-11-02)

`TFMinigunLoop` holds the wind-down patch for the wave's length: at 5a3e0db8a a
per-frame trace had it created at t=37.283 and destroyed at t=40.664, 3.38 s
over 199 frames, against a 3.33 s wave. A native probe agreed: one start, no
stop or steal in between. Yet `snd_show 1` stops listing the channel within
about 0.2 s, while stock still lists it 60 frames after release.

Ruled out: the pacing (tag archive/tf2-winddown2-rejected made it shorter), and
the precache (waves load, with no not-precached errors; stock's weapon does
precache every script sound, basecombatweapon_shared.cpp:303-308, and ours
takes six kinds at Arsenal.PrecacheAll, which is still a difference worth
porting). Known difference: the script moves the patch from the requested
CHAN_STATIC to CHAN_WEAPON, on our standalone weapon's entity. Not known: whether
a player can hear it stop, which is the first thing to check by ear. Next: find
what ends the channel, starting from what else plays on that entity and channel.

## TF2: thirdperson's weapon redraw has no regression test (closed 2026-11-02)

f5ac6388a re-asks every shell when the third-person flag flips, in
`CStandaloneClients::SetRestingThirdPersonSeen`. The client-shell objects do not
compose into a gtest without the client's full include context, so the evidence
is live: the gate's `weapon` step holds it on the game's two boots. Its watch
arm records the listen game's own client frame and requires the watched
player's body under models/player/ and held weapon under models/weapons/ for
each class tried, re-settling the observer every attempt and keeping the best
frame (a round restart pulls the observer back to its spawn corner between
attempts; run 20261102-191731). Its flip arms key on the owner's OWN HELD
world weapon: the draw whose ent equals the index the srv handle chain
resolves for p1 (`own_weapon_ent`, e.g. hw=65951 -> w=415). First person draws
only the attach pair (the c_ gun/arms models share models/weapons/ but draw
under attachment ents), third person adds the carried gun at its own ent,
first person hides it again -- absent/present/absent over first/third/first,
with `own_third_wgun` naming the matched model. The old own-arm counted bodies
under models/player/, and counting bodies cannot fail this bug: the
seen-owner write keeps the body edge, so a reverted build passed it with
own_third_weapon=True while only the gun stayed out of the leaf. Mutation
proof on the new arm: reverting the resting-flag write to the seen-owner flag
(shell_client.cpp) leaves the third-person frame with attach draws only --
runs 20261102-193938 and 20261102-194225 read FAIL naming the missing ent.
Restored byte-identical (sha256 16720087...) and green three runs out of
three: runs 20261102-194631, -194920, -195217, rc 0 each, own_third_weapon=True
own_third_wgun=c_scattergun.mdl, first arms False. Pre-existing, reported not
fixed here: the classes heavy-speed arm under-reads on saturated boxes
(heavy_speed 176 vs the 218.5-241.5 band at load average ~45; passes at
228-233 when quieter).

## Rulings and divergences recorded only here (not open work)

Kept because nothing else records them. Each was ruled or measured as
stated; none asks for work unless a new ruling does.

- **Voice bans are saved immediately** (lane ui, C3; kept, user 2026-10-05). Stock `CVoiceStatus` wrote `voice_ban.dt` once, from its destructor at client shutdown (`m_BanMgr.SaveState`, voice_status.cpp:141), so a crash lost every mute made that session. `VoiceStatus.ToggleBlocked` writes the file on each toggle instead; the bytes are stock's (`VoiceBanList.Save`, held to the CVoiceBanMgr oracle). Recorded as a divergence to keep; revisit only if a write per click ever shows up in a profile.
- **The kill feed outlines the local player's lines** (lane ui, C3; kept, user 2026-10-05). Stock HL2MP's CHudDeathNotice did not mark them (TF2's feed does); `screens/KillFeed.cs` outlines a line the local player is in with the accent. A deliberate departure from stock, not a port gap.
- **The second camera's overview omits entities outside the player's PVS** — a known limitation, by user ruling 2026-10-11 (option 4 of the PVS question, plan_client_novalve C7.6): no PVS change at all, the server adds no camera origin, so `cs_cl_overview 2` shows only what the player's own PVS sends. Measured at 74d9ee19 + lane camproto: of 37 server entities in the overview's box, 20 were absent on the client (props in the next rooms). Not to be fixed without a new ruling.
- **The debug camera** (`cs_cl_overview`, lane camproto, user ruling 2026-10-11): a debug tool, not gameplay. Cheat convars, off without `sv_cheats 1`, HUD panel only while on; driven by `/client/{slot}/viewcam[?mode=0|1|2]` (`tools/debug-api client 1 'viewcam?mode=1'`) for screenshots and debugging. Plan C7.6 has the measurements; C7 keeps its render-target mechanism generic.
- **Studio models draw black at dm_lockdown's spawn: the map's own lighting, not a regression** (investigated 2026-10-11, lane camproto). The crowbar viewmodel and the debug camera's third-person body are black silhouettes at the spawn corridor (-2651 4225, eye z 192.8, yaw -90). The ENGINE's own model lighting there is near zero: `engine->ComputeLighting` (the light cache over the BSP's leaf ambient and world lights, which no client code feeds) answers 0.004 at the eye with all six ambient-cube faces under 0.01, and under 0.015 within 64 units, against 0.67-0.97 in the lit room at -3079.5 4656.5 where the crowbar draws lit (the pose of the 2026-10-05 UI screenshots, which draws the same today). Walking toward the corridor lamp, the crowbar brightens smoothly with distance to it (red 0.9 at y 4225 to 23.5 at y 4000), so the draw path takes the light the engine offers. Not a regression either: a pixel probe (crowbar luminance under mat_fullbright 0 over 1, same pose) reads 0.008 at 797a129b and 0.065 at fbd904ed, black at both. Open question, if anyone wants it closed: whether stock HL2DM shows the same there (no stock hl2mp binaries are installed to run the comparison; the half-life 2 deathmatch dir holds content only).
- **`mat_stub 1` crashes the game, in stock and in the port alike.** Added 2026-10-11 (lane c5-proxies, measured at its 7ef99f1b and ported to f56bc32c). `CMatStubHandler` (now in `shell_material_proxy_client.cpp`, the swap decided by the managed `MatStubConVar` through `IManagedMaterialProxyClient::MatStubEnabled`) carries out stock's swap exactly; setting it to 1 exits the game, and the stock build (cl_mat_stub.cpp restored at d835d05c, same steps) exits the same way. Stock's behaviour, carried, not fixed; the cause in the engine's stub material system is not yet found.
- **The old-style particle draw's wireframe pass reuses the first pass's
  quads** (C7 particles phase 2.3). Stock asked the sim to render twice under
  mat_wireframe; the managed sims' draws are pure, so the second pass draws
  the same quads with debug/debugparticlewireframe and hands its keys to a
  second sort, as stock did. The old effects' cl_particle_stats counts
  (StatsOldParticleEffectDrawn) are not kept; phase 4 (b1350d3c6) moved the
  stats commands to ParticleCommands.cs, empty as stock's are in this tree.

## Closed entries removed 2026-10-20 that code or docs still cite

These entries were closed and left this file on 2026-10-20. Their full text,
with the measurements and rulings nothing else holds, is in
`git show 4c808928c:docs/todo.md`. Each line names the heading, who cites it,
and where its record lives now.

- **Managed code calls the engine vtables directly: ShimSlots retired** (the
  "router retirement": tools/shim-areas, src/abi/AssemblyInfo.cs,
  ShimAreaTypedCallsTests, EngineApiAreasTests, convar_replicated_flag_test):
  closed 2026-10-07.
- **Capture native console output in process** (the "console capture item":
  console_display_forward.*, Console*Binding, ConsoleTail, DebugApiServer,
  sourcesharp_gamesystem.cpp, ServerModule, ClientModule, UiComposition, the
  CMakeLists comments and their tests): closed 2026-10-09.
- **Concurrent launches stall in start-up: the KWin rule** (tools/kwin-bg-rule,
  tools/local_launch.py, tools/concurrent-start, Launcher.cs): fixed 2026-10-05;
  the before/after table of 5 x 6 games is in the old text.
- **Re-measure test timings on a quiet machine** (tools/measure-timings): the
  figures are docs/measurements/timings-quiet-20261007.tsv.
- **A game sent SIGTERM exits with 139** (exit_watch.cpp, DebugApiServer.cs,
  DebugApiExitRecordTests, live-gate's sigterm-shutdown step): fixed 2026-10-06.
- **Entity fields set in OnSpawn are lost across a hot reload**
  (OnSpawnFieldReloadTests): fixed 2026-10-06.
- **tools/concurrent-start checks sockets, not joins** (tools/concurrent-start):
  fixed 2026-10-06.
- **Client port follow-ups, closed rows**: the scoreboard's max players
  (ScoreboardMaxPlayersTests, UiLoaderTests, UiHostKit, MenuSources.cs), the
  console window's engine prints (ConsoleUiEngineFeedTests, MenuSources.cs), the
  dead tempent pool (TempEntPoolRetirementTests), the serialised ABI cleanup
  (docs/abi-retirements.md, 2026-10-20), the PostRender stage (its op and walk
  went in that pass), the crossbow bolt's ragdoll pin (e9b0c2dee; divergence:
  of two bodies on one line the nearer is pinned), crossbow_bolt's BoltImpact, the
  snowfall tolerance and the client trace on props: closed 2026-10-08..19.
- **Live-gate step fixes**: impact-damage's fall origin (tools/live-gate:2947),
  hot-reload's door (tools/live-gate:5808), spectate's ragdoll lifetime
  (tools/live-gate:5235), prop-hurts-player's debris square: closed
  2026-10-12..18.
- **Lane C leftovers** (PhysicsFrameTests, PhysicsCollisionImpactsTests,
  EntityPhysicsMotionTests): closed 2026-10-18.
- **Physics paths never measured in release** (CostMeter.cs,
  PhysicsCostReport.cs): closed 2026-10-19 (cost meters d495fae85); the release
  figures are in the old text.
- **C7 particles: where the work stopped** (the phase 3 spike's threading
  measurement and phase 3's divergences: iparticlelib.h,
  shell_managed_particles.cpp, Fixtures/README-particlemgr-new-stock.md):
  phases 3 and 4 are d0ec3ec8e and b1350d3c6.
- **C_StandaloneEntity's six IGameEntity slots** (shell_standalone_client.cpp,
  docs/client-shell.md 2.2): closed 2026-10-19, e93170fa1; the measurements and
  the table of fork-declared signatures kept with IGameEntity are in the old
  text.
- **The native IGameResources (g_PR)** (docs/client_evictions.md): retired
  2026-10-11; the eviction row holds the reason.
- **UiAllocationTests' negative control** (UiAllocationTests.cs): done
  2026-10-19; the control formats from 1000 up.
- **Client flashlight: hot reload forgot the shadow handle**
  (LocalPlayerFlashlight.cs, ShadowManagerFactsTests): closed 2026-10-19,
  docs/plans/c7_shadow_manager.md.
- **The client save codec** (a4254ee42) and **the client temp entity tables**
  (5f1fe84b7): the divergences each kept are listed in the old text.
- **Client C9 tier0 and vstdlib** (fa6353435): the user's 2026-10-18 ruling that
  client.so's VPROF nodes run against its own never-enabled profile is in the
  old text.

- **A walking player's speed dips mid-hold, cause not known.** `tools/live-gate --steps move`
  at 1107dbfe1 (debug, dm_lockdown, from -3843 2894 0, `IEngineEntities.GetVelocity`) read
  (190.0, 6.7, 97.5), (190.0, 214.9, 190.0) and (190.0, 0.0, 266.9) u/s at 0.25 s steps of a
  +forward hold, while the player kept moving (250-350 units over the hold). A single read
  failed the step's old `> 100` check in 4 of 18 passes, on main without the client T6 lane
  too, so that check now takes the fastest of three. 0 and 266 from a 190 walk may be the
  map's steps at that spot or a real fault in the movement or in the velocity mirror
  PlayerCommandFinish writes. To settle it: sample origin and speed every tick along a flat
  walk, then the same walk on stock (`../ss-stock-hl2mp`).

- **`Hl2mpBotChatTests.ANewEndpointIsAskedAtOnce` is intermittent.** It failed once in `make check`'s
  ai leg at 6a145653e (`Expected: 2, Actual: 1` at line 357) and then passed 40 of 40 alone and 8 of
  8 in its whole assembly, on a box at load 20. The rig's worker thread is the likely race: the second
  `Settle()` can return before the new endpoint's ask lands. Not read closely yet.

- **`run-test-legs --self-test` "truncated: reports SHORT RUN" is intermittent.** One failure in `make
  check`'s runner leg at a5cd507c1, then 6 of 6 alone at load 9. Not read closely; likely a timing
  race under load in the fixture.

## TF2: small differences seen while checking the name tag (2026-11-03)

- The window in 2fort's red spawn: the shutter behind the glass reads 105.7 in stock and 69.6 in ours; inside the room with no glass they match at 1.00. 2fort has no `func_reflective_glass`, so that isn't the path. Something about the pane still differs.
- F38's quality prefix reaches the loadout screens, not yet the scoreboard or target ID.
- `TFConceptSpeech`'s scene arm counts a scene with no sounds as not spoken, which refuses a taunt whose scene is silent; stock plays any scene it finds. The three kill scenes all have sounds. Nothing has been measured for the others.
- The minigun's flash draws at the muzzle now; stock's core may read brighter than ours. It flickers, so compare several frames before calling it a difference.

## Performance: what the 2026-11-03 pass left (release, AMD, five bots fighting)

- JIT on first use: 4.5 ms in the worst frame seen. `GameLoadContext` is collectible, so game code gets no tiering or profile-guided optimisation; it is fully optimised at first JIT. Non-collectible contexts or ReadyToRun would change this, and were not tried.
- `UserCmdCodec.Md5PseudoRandom` goes through OpenSSL for 16 bytes: 0.04 ms per frame.
- `PulseHotplug` and `PulseMainloop` showed 12% and 9% of a core in one run with no other games running, against under 2% in another. Not looked into.
- Input latency was not measured. Worth trying under a loaded GPU: `mat_queue_mode 0`, and `d3d9.maxFrameLatency=1` in a DXVK config.

- HUD: batching took draws from 273 to 11 a frame without moving `HudPaint`'s CPU (about 0.2 ms), which is mostly `UiLayer.Frame` and text.
- `ai_budget` is off by default: trials did not show it helping (plan_hl2mp_ai 2.7.2). Settle it on a quiet box.
- Stock TF scales gravity by `TFGameRules()->GetGravityMultiplier()`; this port has no multiplier (found removing `CurrentGravity`).

## Performance: managed allocation left (2026-11-03)

The render buffers are pooled: main-thread allocation fell from 8.83 to 2.29 MB/s and GC pause total from 28.5 to 8.9 ms per 60 s (three alternating rounds, five bots, release, AMD card, `dotnet-trace` `Microsoft-Windows-DotNETRuntime:0x1:5`, which gives stacks). What remains, about 3.3 MB/s in all, was measured before the bot lane landed, so re-measure:

- The bots, about 1.5: `FlowField.Build` about 0.93 on the workers (`int[]`, `float[]`, `NavEdgeType[]`, `PriorityQueue` growth), `NavSight.Exposure`'s `BitArray` enumerator; on the main thread `VisionPass.RunItems`' closure 0.08, `ArsenalBotInventory.Held`'s LINQ, `PathSmoother`, `NavObstacleField.Sync`, `Hl2mpRoster.Reconcile`, `Arsenal.Holdings` 0.11.
- IK records `MstudioIkRule`, `MstudioIkLock`, `MstudioIkError`, about 0.2: classes with nullable reads at many stock-named sites.
- Small: `EntityDirectoryCore.OfClass`, `BoneBitList`, `IkChainResult`, `MstudioAttachment`, `TraceHitboxes`, `UiLoader.Stamp` (a file scan during paint). `TFPlayerPrediction` still uses the array overload of the state read.
- Each traced run shows one gen2, reason not found, and two of seven had a pause of 11-13 ms: the rare long pause is not proven gone.

## Reflection still on runtime paths (surveyed from the source 2026-11-03, nothing changed)

Standing ruling: reflection runs once at startup or is replaced by a generator; a cache filled on first use does not count. A release fight at 6b77c7616 showed 7 reflective samples of 19,359, so none of this is costing much in a fight, and the spawn, save and command rows run rarely or not at all in one. The path was read for the entries here except where marked.

Per frame or tick:
- `StandaloneNetStates.Of` (`GetField` + `GetValue`, uncached) via `PredictionJudge.DeclaredStart`, from `ClientArsenal.cs:560` and `TFPlayerPrediction.cs:263`. Its comment saying callers are off the per-frame path is wrong.
- `MaterialProxyHost.Entry.Describe`: `ProxyOpKind.ToString()` and a `StringBuilder` per op per bind. Keep raw ops and format only when a report asks.
- Lazy, in a frame on first use: `PredictionJudge.UncheckedFields`, `ClientPlayerPrediction.cs:403`, `TFPlayerPrediction.Unpredicted`.
- `TFAnimLayer.cs:737`: `Enum.IsDefined` per `TryPlayer` (callers not traced).

Per event:
- Entity spawn, including each rocket: `ConstructorInfo.Invoke` in `ScriptedEntity.Activate` and `ClientStandaloneRegistry.Activate`, with `ServiceActivator` plans built at the first spawn of a class. `NetStateBinding` and `ScriptedEntity` read and write fields reflectively per spawn.
- Entity I/O: `MethodInfo.Invoke` and `GetParameters` per input delivered (`ScriptedEntity.cs:3438`, `:3621`).
- Console: `ConCommandBinding` invokes `Execute` by reflection per command, and each `[Complete(From = ...)]` per suggestion. `DescribeClasses` reads attributes on every class for the entity-class completions (about 360 declarations), probably per keystroke (not traced).
- Save and load: `SaveField`, `SaveCustom`, `NetStateTransfer`, `SaveTiers`; on the client `SaveTiers.cs:75` and `:118` rebuild the catalog per entity.
- `ScriptedVars` and `NetEnums`: enum parsing per enum-typed map key, mostly at map load.

Not resolved: `ServiceContainer.Resolve` builds `Add<T>()` services on first ask (31 registrations, not traced); `UiForm.IsDirty`'s `EqualityComparer<T>.Default` on struct fields without `IEquatable`; reflection-based JSON in `TF2DescentRules` and `InventoryStore`.

Worth adding: the crash fix's material thread marks are proven only live, with no live-gate step (`MaterialConfigConVars`).

## AI nav: a wide hull on a step whose top is inside a voxel (2026-11-15) — done

`NavGraphFromNav3d` stands an extra hull (`NavNumbers.ExtraHulls`) on the highest step under its box, each rise within `StepHeight` (the coordinator's 2026-11-11 ruling), and since the user's ruling of 2026-11-15 asks the fit there of the first voxel at or above the feet (`INavSource.FitsAbove`, as `CrossedAbove` does), so a step whose top lies inside a voxel is stood on (`ExtraHullRevision` 3, branch `descent-sill`; `Revision` stays 5). Measured at map-tools 3551fa8: on `ctf_2fort` (.nav3d 7ee026d58b2a, TF2's numbers) a 49 by 83 hull went from 0 to 4 of the 4 spawn-to-flag ways (29,259 to 30,484 cells reached from a flag; the one-unit sill at the blue spawn's door, -1608 -1440, top 257, was the block); 86 by 145 stays at 0 of 4 (31 to 43 cells). The graphs with no extra hulls keep their hashes (ctf_2fort a1f2a50f0b6c2307, dm_lockdown 14e7fae89d549dfd). On Descent's committed depth 1 seed 1 fixture (rails solid) the x1.75 and x1.90 classes now reach 18 of 18 rooms (15 before); depth 8 seed 1 stays 37 of 37 for every class. The facts that refuse a hull its floor cannot carry moved to a level of their own (`CutFloorLevel`, a corridor narrower than a giant, every face on a voxel boundary); the depth 1 facts now state 18 of 18.

The rule's known false yes (`NavExtraHullStairTests.AHullIsStoodOnASillBesideAPostThatIsNoFloorWhenThePostTopsOutInsideTheVoxel`): a solid that is no floor (not walkable) and tops out inside the voxel over the feet, within the hull's box, is not asked. A sweep of the cells the new fit admits and the old one did not, looking for such a solid in the box (offline, same tip): ctf_2fort 7 of 1,073 such cells for 49 by 83 and 77 of 9,943 for 86 by 145 (45 to 94 for Descent's four hull sizes), overlaps of 0.2 to 10 units, mostly the slopes by the blue base (-3048 -3700); dm_lockdown 13 to 18 per hull size (e.g. -2920 1384, -4088 3176); none on Descent's levels (depth 1 to 5 seed 1 as built in the main checkout's pool, and the depth 1 fixture). Not fixed: a robot pressed against such a slope is what the movement steps over or slides off. **Owner:** the AI coordinator, if a bot is seen stuck at one.

Found on the way: a depth 9 seed 1 built at this tip has no pool room, so `HordeNavDataTests.Every_class_reaches_every_room_of_depth_9_seed_1_pools_included` fails its premise in a tree that builds it (it skips elsewhere); every class reaches its 37 rooms. `SpawnDirectorTests`' comment on `A_robot_is_never_posted_where_its_hulls_floor_does_not_join_the_arrivals` still says depth 1 cuts rooms 6, 16 and 17 off. **Owner:** the Descent lane.

Two more things follow from the fix. The game's own wide hull keeps the one-step rule, so a hull of the game's own size (48 by 82) is admitted in 160,775 cells on ctf_2fort, 9 more than the 160,766 the game stands in. Giving the body the same rule would change TF2's graph hashes and cache names: that needs a ruling. Descent's `DirectorSettings.FloorBoundSizes` (plan 4.7) was written for giants that cannot climb stairs, and the Descent lane should check whether it still holds.

## TF2 bots: stacked teammates at a later rally (2026-11-21)

Lane Groutes (landed `d28eb8f8a`): two bots standing within 12 u of each other
(one on the other's head, or pressed together in a doorway) do not count each
other at a rally after the round's opening, so a rally can wait for a bot that is
already there. Seen on cp_granary in the spread runs; not measured on its own.
Start from the rally's teammate count in `TFDecider.Rally.cs` and a fact with two
bots 8 u apart.

## TF2 bots on ctf_2fort: what P6 left (2026-11-11)

From lane p6e (main after `694f4f618`). Its runs and notes were in that lane's `.scratch`, and the numbers are in `docs/plans/plan_bots_teams_tf2.md` §8.1.

- **The host's client never loads the next map after `changelevel pl_badwater` with 12 bots.** In one of p6e's `bots-ctf` hand-runs, the server loaded the map but the listen host's client did not repaint within 180 s. The same changelevel with no bots repainted fine. That is one occurrence in three hand-runs. `bots-ctf` will go red on it if it recurs. Find out whether it is the bots' disconnect, the map's size or the client's load.
- **The flag rooms (±600 ∓3427):** live, bots stand next to the intel dais at (444 -3420 -176) reporting "OffGraph cell -1, next none", 15-22 reports per 6 runs. An offline probe at the same spot finds a cell and a 39 u crouch-jump, so it is not reproduced.
- **"Dropped flag trace started solid!":** the TF2 mod sometimes leaves a dropped flag in mid-air, and bots gather under it. Seen at (371.5 2339.5 224.6), (168.8 749.1 6.9), (266.1 -2918.9 -151.0), (150.4 -2206.0 -57.5), (-419.2 3401.3 -125.0), (179.7 1516.4 262.5) on ctf_2fort, and at (1055 424) on ss_ai_tf_jump. This is a TF2 game fault (src/tf2), not the AI's.

## Descent: make descent-install then any build is refused as stale (2026-11-11)

Found by the Descent horde spike (`docs/plans/tf2_descent/plan_descent_logic.md` 3.11). `make descent-install` links a linked level into the mod's `pool/maps`; the setup check that `make debug` and `make headless` run then calls those links stale and stops ("remove stale ..."). The spike copied the three files (`.bsp`, `.nav3d`, `.map2d`) into `bin/<config>/mods/tf2_descent/pool/maps/` instead. Either the install copies, or the setup check knows the pool. The map session owns both.

## gib-ragdoll's budget: the fan debris' friction crossings (2026-11-13)

At dbb6bb8fc (debug, full two-pass live gate) gib-ragdoll's checks all pass
and its crossing budget reads 29.056 and 25.500 per frame against a ceiling
of 28.728, recorded at 11.5-12.5 (tools/live-gate-budget.tsv row
gib-ragdoll). The excess is ServerPhysicsCollisionFriction, 1,433-1,647 per
step (about 14 per frame): IPhysicsCollisionEvent::Friction crosses into
managed once per report (PhysicsCollisionEventBinding.Friction). The
reports are the fan room's fan_debris: the trigger step drops the player
into dm_lockdown's fan room, the wind blows them into the pile at the
spinning fan, and five unbreakable debris (buckets, shoe, cinder block,
plank) wake there and rub, pressed by fan_wind, for the rest of the level;
every step after trigger pays for them. Night runs from 2026-11-03 read
30.5-37.5 (red). Not a ceiling to raise (CLAUDE.md: a blown budget is a
boundary-design task). **Owner:** the live gate / the physics boundary.
**Next:** check in stock whether those debris settle against the fan (the
A/B probe technique); if they rub there too, batch Friction natively into
the event ring rather than one crossing per report.

## TF2: the spawner's generic pipe is born unfaced and unspun (2026-11-24)

From the r2s4 review (lane r2s4, worktree ss-r2-s4). `ITFProjectileSpawner.Spawn` (`TFProjectileSpawner.cs`, the
pipe arm of its switch), the launch Descent's robots use, creates the pipe with `Born(className, origin)`: facing
(0, 0, 0) and with no spin. The weapons' own launch (`TFProjectileEffects`) was fixed in `ba5c8d873a` to stock's
`CreateNoSpawn( class, position, angEyes, owner )` and the doubled `AngularImpulse( 600, rand, 0 )` in the body's
own axes (`TFProjectileEffects.GrenadeSpin`); without them a pipe thrown along y flies broadside and takes about
1.6 times stock's air drag. Born it facing the request's velocity (or angles the request carries) and spin it
through `GrenadeSpin`, with a fact on the spawner's pipe.

## tools/stock-ab/build-stock: this repo's render tracer no longer compiles in stock's TF client (2026-11-24)

Found by lane r2s4 (stock A/B of the grenade arc). `build-stock` copies `shell_render_trace_client.cpp` and its
headers into the clone's gitignored `src/game/client/ss_ab/` on every build, and stock's client then fails:
`shell_client_engine_interfaces.h: No such file or directory` and `ss_ab_client.cpp:184: too few arguments to
function 'bool RenderTrace::Begin(const CClientEngineInterfaces&)'`. The lane built stock's server alone (a copy
of the script that runs `ninja ... server_tf` and skips the copy). A shim patch in `tools/stock-ab/patches` that
carries the new include and `Begin`'s argument, as patch 0007 did for `client_entity.h`, fixes it.

## TF2 bots: the Demoman's sentry aim costs 5.3 ms a search (2026-11-27)

From batch 12 (lane r3dem). The Demoman's sentry kill searches its sticky aim by flying stock's 16 u hull from the
muzzle through the level's columns (`TFDemomanSentryKill.Flown`, `src/ai/tf2/server/Classes/TFDemomanSentry.cs`;
the divergences row "A Demoman bot's sticky aim"). On cp_granary's columns (Debug, 300 random throws, Ryzen 9 9950X,
measured at `cb7c3bfeb7`) the full search takes 5.3 ms median and 43 ms at most per search on the AI pool, the
opportunistic look 0.9 ms and 7.5 ms; the 75 u prune (`0bb0f533b0`) already cut it to a sixth. It runs on
the pool, not the game thread, but a 43 ms search delays that bot's decide. Next: measure it in Release with a full
team of Demomen, then cut the grid (a coarse pass first, or stock's 100 random looks with the first that lands) if
the worst case still holds a decide back.
