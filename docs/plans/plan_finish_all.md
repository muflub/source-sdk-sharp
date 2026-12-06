# Plan: finish the outstanding work (one list, in order)

Status: written 2026-12-06 at main `88354dab85`; revised the same day at
`629fad8442`, after batch 24 landed and the docs pass ran. Steps 2 and 7 are
done, and steps 8 and 9 in part. Committed on the user's word; nothing else
in it is started.

## What this is

One ordered list of everything still open in this repo, replacing the need
to read the 147 files under `docs/plans/`, `docs/todo.md` (72 sections) and
the branch list to know what is left. It was built from a read-only survey
of every plan file, `docs/todo.md`, the 40 local branches, the 21 worktrees
and today's daily-gate report. Each step names where its detail lives; this
file does not restate the detail.

How to read a step: **what** (source) — done when. Sizes are S (a commit or
two), M (a lane), L (several lanes or a multi-phase plan). "Unverified"
means only a document says it is open: re-measure at the tip before
briefing a lane on it (section "Not verified").

## Where things stand

| Area | State |
|---|---|
| Core port (server, client, ABI, forwarders, shim areas, entity, bones, C7 render, particles lib, host SDK, dev API, UI, GameUI) | Done. About 45 plan files are finished or superseded; each now says so in a dated note under its title. |
| `EngineSide` removal (`plan_engineside_removal.md`) | PR 1 landed (`1f8f3e52d4`). PR 2 (Phase 4) and PR 3 (Phase 5, "No runtime side") are open: 156 `.cs` files still name `EngineSide`, 81 of them under `src/test`. |
| Stock A/B finish (`plan_stock_ab_finish.md`) | Not started, by the ruling "commit to finish but dont execute" (2026-10-28). |
| Physics stock parity (`physics_parity_resume.md`) | Paused by the user 2026-10-03 with items open. |
| `docs/todo.md` | 71 open sections, roughly 150 to 170 open sub-items: about 12 bugs, about 45 stock divergences, the rest follow-ups, measurements and tooling. |
| TF2 port (`plan_tf2_port.md`, `docs/plans/tf2/`) | Stages 0 to 3 done. Stage 4.3 (daily gate's TF2 leg) and 4.4 (human acceptance) open. `docs/plans/tf2/deferred.tsv` holds 110 rows: 29 unreachable (modes out of scope), about 81 real. |
| TF2 bots (`plan_bots_teams_tf2.md`, `docs/plans/tf2_ai/`) | P0 to P6 done; seven of nine classes Ready. Medic and Sniper are not. P8 (other modes) and P9 (tuning) not started. Batch 24 (Engineer review fixes, corner walk, enemy's-head ground) landed 2026-12-06 as `629fad8442`; the Medic lane is still committing. |
| Part G rooms, bot chat persona | Not started; each waits on the user. |
| Descent (`docs/plans/tf2_descent/`, `plan_descent_death.md`) | Logic plan 65 of 66 packages (CR2 ruled out). Death plan done except the k3s run and the 2x gate. Mine levels: Phase 7 and some gates open. Design questions unanswered. |
| Daily gate | NOT GREEN today, but it measured nothing: the game never opened its socket (run at `589781bc72`, 04:17). That tip had no display hold; main has it now (`tools/displays.py`, last changed at `d5e0441be6`). |
| Branches and worktrees | 12 branches and 14 worktrees after the 2026-12-06 cleanup (from 40 and 21). What is left is the bots coordinator's live set, the daily gate's tree and `../ss-fsc`. |

## Decisions needed first

These change what gets built. Each has a recommendation; a step that depends
on one names it. Nothing else in the plan waits on the user.

| # | Question | Recommendation |
|---|---|---|
| Q1 | Is `plan_stock_ab_finish.md` now cleared to run? | Yes: it is nine phases of stock divergences, and the standing rule is that divergences get fixed. |
| Q2 | Physics parity, paused 2026-10-03: resume E1b (world in the contact touch list), B4c (`m_bAwake` on the wire) and the live stages, or close them? | Resume E1b and the B4c check; rule the three recorded deferrals as divergences in `docs/divergences.md`. |
| Q3 | Map-load items parked 2026-10-03 (HDR hop re-measure, pink generated levels, the 1.6 s ServerInfo wait, depth-1 prefetch, the material keep set). | One re-measure at the tip, then drop whatever is under its gate. |
| Q4 | `plan_map_authoring.md` (a separate project; O1 to O3 unanswered). | Leave it out of this plan. |
| Q5 | TF2 Stage 4.4 is a human LAN play-through. Will you play it, or does the milestone close on `tools/tf2-gate` 3 of 3? | Yours to decide: it needs a person. |
| Q6 | The 29 "unreachable" rows in `deferred.tsv` (MvM, arena, RD/PD, passtime, runes, kart, tournament, holidays). | Move them to `docs/divergences.md` as one "modes out of scope" block and delete the rows. |
| Q7 | Rows that need Steam or the GC (scoreboard avatars and medals, main-menu party panels). | Record as divergences; the fake steamclient is test-only by your 2026-12-05 ruling. |
| Q8 | Part G rooms: go-ahead for stage A on the revised R.2 (`plan_bots_teams_tf2_part_g_rooms.md`). | Yours. |
| Q9 | Bot chat persona: answer its section 4.2, or drop the plan. | Yours. |
| Q10 | Sniper's human-aim core waits on your recorded Sniper sessions. Record them, or Sniper closes without it? | Yours. |
| Q11 | P8 (bots in Payload, KOTH, 5CP, A/D, PLR, Arena) and P9 (tuning): still in scope? | P8 for the modes that already have objective sources and gate steps (KOTH, 5CP, Payload); P9 last. |
| Q12 | Descent death: is the local-hosted P5 run enough, or must it still run on k3s with the gate 2x? | Yours: it needs the cluster. |
| Q13 | Host PR #8 (FaceSides guard) waits on your merge. | Merge it. |
| Q14 | Descent design: L26 leftovers (60 s respawn-blind ceiling, build gates 3a and 3c, key binds), Appendix D rows 2, 7 and 10 (quests, elixirs, named uniques), section 8.8 (early balance, Lost and Found fee, first reclaim, boss bands), `plan_tf2_rpg.md` section 17 (multi-host, tickets, app id, endgame), mine plan section 12 Q1 to Q5. | Yours; several want you to play first. |
| Q15 | Untracked files: `bone_cpp_removal.md`, `plan_bones_phase_bc.md` (both superseded), `plan_physics_bones_perf.md` and `descent_ui.md` (both done), `docs/reviews/` (two October notes). | Decided 2026-12-06 ("commit it all"): the five plans are committed, each with a review note. `docs/reviews/` stays untracked: delete it or keep it. |
| Q16 | Finished plans with stale status lines. | Done 2026-12-06: a dated note under each title; no file moved (CLAUDE.md and code comments cite the paths). |
| Q17 | The usercmd wire format (`docs/todo.md:1077`) and render debug views to Debug.Api (`:981`) were each put off to "a later stage". | Do both in Stage 9. |

## The steps

### Stage 1: land what is in flight, get the gate reading again

1. **Tonight's daily gate** (`tools/daily-gate --status`). Done when a run at
   a tip that holds `tools/displays.py` opens its socket and reports a
   verdict. If
   it says NO SOCKET again, diagnose before anything else lands on top
   (memory: kwin-dpms-hides-x11).
2. **Land `tf2ai-B24`.** Done 2026-12-06: main is `629fad8442`. It fixed the
   corner walk and the enemy's-head ground (`docs/todo.md:224`, `:228`; each
   keeps a small measurement) and closed the friendly-swing and sapped-gun
   rows.
3. **Land the Medic lane** (`tf2ai-R5-med`, batch 25) after its review fixes.
4. **fast2's equivalence rerun** (12 runs per arm; `docs/todo.md:58`). Done
   when `DEFAULT_FAST` is decided against a pass bound stated first.
5. **The trigger-step flake** (`tf2ai-R5-flaky4`; `docs/todo.md:300`): a
   plain setpos is put back about 1 pass in 8. A/B against stock first; fix
   with a fact that fails before.

### Stage 2: make the lists true (S each, one docs lane)

6. **Retire landed branches and worktrees.** Part done 2026-12-06: 27
   landed branches are tagged `archive/<name>` and deleted, and four idle
   worktrees are removed (`ss-tf2`, `ss-tf2ai-F265`, `ss-descent-finish`, an
   old agent tree), their scratch moved to `.scratch/worktree-archive/`.
   Left for the bots coordinator, which resumes its lanes in them:
   `ss-r5-{dem,fast,nav,pyr,sct,snp,sol,spy}` (every branch landed, by
   subject), `ss-r5-flaky`, `ss-r5-med` and `ss-tf2ai-G4b` (live). Also
   left, each the user's call: the 706 `farm-origin/*` remote-tracking refs
   (many tips have no tag, so pruning would let old commits expire), four
   stashes, and `../ss-fsc`. Main was rebuilt, so "merged" is judged by
   subject against main and the `archive/pre-pub*` tags, never by ancestry.
7. **Stale status lines.** Done 2026-12-06: 47 plans carry a dated review
   note under the title. Two stale passages remain inside plans and are
   named in their notes: `tf2_descent/plan_descent_logic.md` section 8.5
   and the mine plan's status table.
8. **Prune `docs/todo.md`.** Part done 2026-12-06: the index no longer
   lists entry 264 or descent-death P3 to P6, and `deferred.tsv` lost its six
   done rows. The three closed sections stay, because `c7_shadow_manager.md`,
   `tools/tf2-gate` and `plan_descent_logic.md` cite them. Left: the decided
   convar section (`docs/todo.md:776`), and Q6 and Q7.
9. **Untracked files** (Q15). The five plans are committed; `docs/reviews/`
   waits on the user.
   **Dead source references.** Done 2026-12-06 for files that moved (71
   repointed) and for five wrong stock paths in `docs/divergences.md`. The
   271 that remain name files that left: the eviction records (69, by
   design), finished plans (143), fixture READMEs saying where a port came
   from (28, of which the `_golden.regen` names are touch files), and old
   investigation notes (about 30). Two in `docs/divergences.md` are stale
   and want an owner: `tools/laneD-live-probe.py`, named as a live gate,
   and `game/shared/hl2/csdk_playeranimstate.cpp`, which the clone lacks.
10. **Shadow-manager leftovers** (`c7_shadow_manager.md:1049`): the C0
    snapshot still lists `cs_cl_renderable_report`;
    `mathlib_port_stock_test` still pins inlines no DLL calls.

### Stage 3: bugs (each lands with a fact that fails before the fix)

In order of what a player or a gate sees. Lanes split by file ownership.

11. Client prediction walks through box-solid entities
    (`docs/todo.md:232`; needs `m_hOwnerEntity` on the wire). M.
12. The host client never loads the next map after a changelevel with 12
    bots; a dropped flag left in mid-air; flag-room OffGraph (`:1557`). M.
13. Stacked teammates are not counted at a later rally (`:1548`). S.
14. The minigun's wind-down leaves the sound list early (`:1343`). S.
15. The particle dev read calls slots 1 to 3 released (`:348`). S.
16. `client.so` re-finds a loaded library every frame (`:357`). S.
17. Benchmark mode is lost on a managed reload (`:91`). S.
18. Gate faults: the racy gib-ragdoll assertion and the rope and overlay
    flake after knock-loose (`:246`); chat's second client exits during
    connect (`:1183`, take a rate first); the step log misses lines around a
    reload (`:314`); `buildcpptests` does not heal stale PCHs (`:326`);
    `SOURCESHARP_OWNER` on the remaining launchers (`:290`); the stock-ab
    render tracer no longer compiles in stock TF (`:1587`); the vtable
    trap's re-entry guard (`:825`). S each.

### Stage 4: `EngineSide` removal, PR 2 and PR 3

One serialised lane: it touches every side's composition and 81 test files.

19. **PR 2, Phase 4** (`plan_engineside_removal.md:123`): the eleven helper
    groups move to their callers, one commit per group. Done when
    `EngineSide.Server.cs` holds no entity helper.
20. **PR 3, Phase 5 and "No runtime side"** (`plan_engineside_removal.md:143` and `:154` there): delete
    `EngineSide` and its partials, move the tests to `TestSides` or
    `SideBindings.Of`, rewrite the CLAUDE.md rules and census lists that
    name it. Land in a declared quiet window; `make test-full` before the
    landing (memory: test-full before link landings).

### Stage 5: stock divergences in the core

21. **Stock A/B finish, phases 1 to 9** (Q1; `plan_stock_ab_finish.md:30`).
    Fresh worktree (its old one is retired); re-measure the queue at the tip
    first. L.
22. **Server-lane divergences** from `docs/todo.md`: ten constant
    player-movement controls (`:366`); Arsenal and the score store (`:392`);
    entity dissolve (`:414`); `env_microphone` and the precache line
    (`:459`); damage between commands (`:610` section); spectator, nine items
    (`:895`); two `trigger_push` items (`:1219`); five ladder items
    (`:1309`); `mp_restartgame` in the core (`:1326`);
    `CollisionRulesChanged` from the setters (`:267`). One lane per section;
    each reads the stock lines first. L in total.
23. **Client divergences**: captions and speaker gender (`:720`); other
    players' flashlights (`:1133`); the C7 render rows (fog volume flags,
    fog timing, monitor water, reflective glass; `:957`); C7 particles
    (`:1033`, `:1050`); the small client follow-ups (`:872`). L in total.
24. **Physics parity** (Q2; `physics_parity_resume.md:30`): E1b, the B4c
    check, then the live stages (freeze crush, clip-brush footprint,
    start-asleep). M.
25. **"What stayed native" follow-ups** of server v2 T4a to T5
    (`docs/todo.md:459` to `:670`, `plan_server_native_v2.md:826`):
    `physicsowner.h` relays, `dt_send.cpp`'s dead constructors,
    `shell_movement.cpp`'s server-dead arms, the client-only imports in
    shared TUs, `bitvec.h`'s two tables. S each; unverified row by row.

### Stage 6: the TF2 port

26. **TF divergences in `docs/todo.md`**: the gravity multiplier (`:1508`);
    the Pyro's air step-up (`:110`, needs a per-leaf slope from map-tools);
    spawn-room class re-evaluation (`:127`); the silent taunt scene and the
    quality prefix on the scoreboard and target ID (`:1492`); freeze-cam
    leftovers (`:895` section).
27. **`deferred.tsv`, the 81 real rows**, one lane per theme: material
    proxies (10), combat (9), conditions (6), weapons (6), rules (6), hud
    (5), ui (5), drops (4), and about 30 across smaller themes. Each lane
    reads the row's stock lines first (memory: deferred-row-premises) and
    deletes the row when it lands. L in total.
28. **Stage 4.3**: `tools/live-gate --mod tf2` running `tools/tf2-gate`'s
    steps, and the daily gate runs it (`tf2/stage4_milestone.md:73`). Keep
    the second map load. M.
29. **Stage 4.4** (Q5; `tf2/stage4_milestone.md:86`): the acceptance record
    `docs/plans/tf2/acceptance_<date>.md` and `milestone_results.md`. Closes
    the D4 milestone.

### Stage 7: TF2 bots

30. **Medic Ready** (`tf2_ai/classes/round2.md` section 8;
    `docs/todo.md:122`): Push, the Pocket's hold, jump and beam hysteresis;
    needs step 26's class re-evaluation. M.
31. **Sniper Ready** (Q10): kills, damage and first-on-objective under the
    control; the first-spot redraw (`:96` section) needs a measurement
    first. L.
32. **Batch 13 and nav rows left after B24**: the Direct Hit focus (`:96`),
    two jump edges on 2fort (`:137`, map-tools' floor height), the wall
    margin's drive cost soak (`:172`), round 2's Market Gardener, parachute
    and Thermal Thruster items. S to M each.
33. **P8, other modes** (Q11; `plan_bots_teams_tf2.md` section 6, row P8):
    Payload, KOTH, 5CP, each with its gate step. L.
34. **P9, tune and hand off.** After P8.
35. **Part G rooms stage A** (Q8) and **bot chat persona** (Q9): only on the
    user's word. HL2MP Phase 5b: confirm whether it closed.

### Stage 8: Descent

36. **Death plan** (Q12; `plan_descent_death.md:214`, `docs/todo.md:863`):
    the k3s run and the gate 2x, or a ruling that local-hosted closes it.
37. **Host**: merge PR #8 (Q13); a rename call so old hosted characters stop
    being `hero-<SteamID>`; rev the host SDK with the drop.
38. **Logic plan section 8 leftovers**
    (`tf2_descent/plan_descent_logic.md:1146`): summons follow-ups (ally
    flame and blast hits, lifetime scaling, walking to a dead foe's last
    spot, head scale and voice pitch readers); the pool of 64 measured with
    four clients and the boss's 64th body; the horde's smoothing cost
    (`docs/todo.md:212`); the motion worker's Windows fact (`:1596`). M.
39. **Mine levels** (`tf2_descent/plan_descent_mine_levels.md:1877`):
    Phase 7's whole-shaft gate, the per-class reach report (B5), the
    brightness gate for depths 5, 10 and 15 (B4), B3, A14, A2, the doorway
    camera. Re-check each against code first: the status table is stale.
40. **Design rulings** (Q14), then the Phase 13 soak in `plan_tf2_rpg.md`
    (four players with 60 robots, 20 instances, the economy simulation).

### Stage 9: the ABI pass, then the performance pass

By the rule "move first, measure after", these come once the ports above
have landed.

41. **One serialised ABI pass** (a named `--reorder`): retire the rumble
    slot and mailbox words (`docs/todo.md:448`), the dead client slots and
    `FindTempEntByID` (`:752`), `IManagedSoundEnt`'s insert slot; simplify
    the usercmd wire format (`:1077`, Q17). `AbiParityTests` after. Start by reconciling `docs/abi-retirements.md`
    (see "Not verified").
42. **One managed input system** (`:1008`); render debug views to Debug.Api
    (`:981`, Q17).
43. **Performance pass**, each cost recorded with its number: ViewEffects
    into the per-frame crossing (`:1104`); the 2026-11-03 leftovers
    (`:1499`); allocation hot spots (`:1510`); reflection on runtime paths
    (`:1519`); the shadow manager's batching; map-load re-measure (Q3).

### Stage 10: close

44. **Client C10 close** (`plan_client_novalve.md:1023`): the before/after
    table with commits, `make debug GC_SECTIONS=0`, a release build and
    release live gate.
45. **Windows**: drop bitmap, tier2 and tier3 from `sdk-links/windows.txt`
    (`docs/todo.md:1207`); the GameUI Windows arm confirmed by a CI run.
46. **`make check`**, `make test-full`, the daily gate green three nights
    running with the TF2 leg, zero warnings.
47. **Publish**: squash and push, only on the user's word.

## Blocked outside this repo

- map-tools: the per-leaf slope (step 26), the floor height at 2fort's
  bridge ends (step 32). Ask its owner.
- Steam: a listen game without the Steam client (`docs/todo.md:334`), a
  rename driven on a Steam client (`:941`), the wall-margin soak on a
  dedicated server (`:172`).
- The k3s cluster (step 36). Host PR #8 (step 37).

## Not verified

The survey read large plans by their status sections, not whole. Before
briefing a lane, re-measure these at the tip:

- `deferred.tsv`'s 81 rows (30 carry a 2026-11-08 audit note; the rest were
  read by title only).
- The mine plan's open phases and its section 11 G and H rows.
- Physics parity E1b and B4c (no commit and no code found by a shallow
  grep).
- Stock A/B phases 1, 3 to 6 and 8 (phases 2 and 7 were checked: no code).
- The server v2 T4 "what stayed native" rows, and whether C10's close was
  ever done formally.
- The nine class plans and the three review files under
  `tf2_ai/classes/` were not opened; their open items were taken from
  `round2.md` section 8 and `docs/todo.md`.
- P8's state per mode; HL2MP Phase 5b.
- `docs/abi-retirements.md` (945 lines) was read by its header only. The
  header names an ABI header and `Abi.cs` under `src/sourcesharp/`, a
  directory that no longer exists, and one `SS_RETIRED` marker is left
  under `src/`: step 41 starts by reconciling this file with the generated
  tables, or retiring it.
- Host PR #8's state comes from memory, not from GitHub.

## Decisions

- 2026-12-06, user: "review all outstanding plans and work and make a
  single plan to finish it off step by step". This document only; nothing
  is started.
- 2026-12-06, user: "Update all existing docs to show whats done and fix
  broken links then commit it all". The review notes, the `deferred.tsv` and
  `docs/todo.md` index fixes, the five uncommitted plans and this plan were
  committed on that word. Committing `plan_bots_teams_tf2_part_g_rooms.md`
  is not the go-ahead for its stage A (Q8).
- 2026-12-06, user: "clean up merged branches and worktrees and any thing
  left over that should be merged or dropped"; "I meant dead source file
  references". Steps 6 and 9 record what was done and what was left.
