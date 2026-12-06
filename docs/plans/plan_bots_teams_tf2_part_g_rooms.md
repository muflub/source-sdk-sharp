# TF2 bots, Part G: a jump map's navigation, a room at a time (proposal)

> **Reviewed 2026-12-06:** Not started: stage A waits on the user's go-ahead
> for the revised R.2 (question Q8 of `plan_finish_all.md`). Committed with
> the other plans on the user's "commit it all"; that is not the go-ahead.
> The text below is as it was written.

Status: **proposal, revised 2026-11-14 from the user's rulings of 2026-11-13
(R.6) and lane Gr's measurements (R.1a); stage A is not started and waits
for a go-ahead on the revised R.2.** Written 2026-11-11 from lane Groom's
measurements. The lane's three commits are on local main at
`681473095` (`make check` rc=0 there, 14 legs): a region source, the regions
of a hull navigation, and the tool that measured both. Nothing in the game
calls them.
It belongs to `plan_bots_teams_tf2_part_g.md` (G.7 and G.15) and answers the
question G.15 left: `jump_academy2_rc9a` does not load as one graph, so what
does it load as.

## R.0 The problem, in numbers

Derived whole, the map is 6.9 M cells and 55.7 M edges, 62 to 65 s of CPU and
11.9 GB at the peak, on the game's thread at level load (`tools/ai-replay
navsize`, release, `d30d0c343`). ctf_2fort, which loads fine, is 164,799
cells.

## R.1 What was measured

Instrument: `tools/ai-replay navrooms`, thread CPU time, at `4f3041e73`
(the lane's tip before its rebase, tag `archive/tf2ai-Groom-pre-land`). The
`.navhull` is 26.9 MB, 3.9 M boxes.

**A room is a region of connected free space**: boxes of the hull navigation
that touch, whether or not a body can stand in them (`NavHullRegions`, 0.36 s
for this map). The map has 369 of them. 28 hold a spawn, a teleport, a
destination, a cabinet or a capture area:

| kind | count | notes |
|---|---|---|
| the hub | 1 (r19) | the spawn, and 22 teleports into 19 other regions |
| courses | 20 | r62 holds `Basic_*`, r0 `pogo_1` to `pogo_24`, r17 `hs_1` to `hs_10`, r295 `bounce_*` |
| small teleport chambers | 6 | |
| a spawn closet | 1 | |

- **A region is a course of 4 to 15 jumps, not one jump.** Of the map's 264
  teleports, 188 land in their own region (a jump's reset), 66 in another (a
  course's end, to the hub or to the next course), and 10 are in no box.
  Falling never leaves a region. So a region is exactly "where a player is
  between two teleports that go somewhere else".
- **The hub is a menu, not the start of a row.** The courses chain: Basic →
  strafe_easy → easywalls → pogo, and two more chains of 8 and 7.
- **Control:** on ctf_2fort one region holds 256,549 of 304,317 leaves and
  all 30 spawns. A normal map is one room.

**What a room costs to derive** (release; the full table of 29 regions is in
`~/.local/share/sourcesharp/tf2ai-G-notes/groom/groom-all-release.tsv`):

| room | cells | derive | sight table | cache file | peak memory |
|---|---|---|---|---|---|
| r62 Basic (first course) | 3,155 | 0.09 s | 0.03 s | 0.5 MB | 0.74 GB |
| r5 strafe_easy (second) | 51,117 | 0.60 s | 0.26 s | 7.5 MB | 0.75 GB |
| r182 easywalls (third) | 51,612 | 0.70 s | 0.29 s | 8.0 MB | 0.74 GB |
| r166 (the median, by cells) | 103,196 | 1.00 s | 0.55 s | 15 MB | 0.81 GB |
| r19 the hub | 174,830 | 2.47 s | 1.93 s | 26 MB | 0.97 GB |
| r17 hard sync (largest by leaves) | 864,931 | 21.5 s | 9.1 s | 129 MB | 2.4 GB |
| r0 pogo (largest by cells) | 1,112,541 | 11.1 s | 7.1 s | 220 MB | 3.8 GB |

- About 0.70 to 0.75 GB of every peak is the process with the hull open, not
  the room: opening it and finding the regions is 2.1 to 3.4 s of CPU, once.
- The tier 1 courses and the hub are each at or below ctf_2fort's size.
- Five courses are over 400,000 cells; only pogo and hard sync are over
  500,000. Both are tier 2 or 3 in G.7.
- All 29 regions together: 6.0 M cells, 66.6 s of derive, 39.4 s of sight,
  0.97 GB of cache files: the same total as the whole map, paid a room at a
  time.
- **The derivation is not edited.** `NavRegionSource` shows one region of
  another `INavSource` (leaves renumbered, every answer about a leaf outside
  it left out) and `NavGraphFromNav3d.Derive` runs on it unchanged. Through
  it a cell costs about 35 % more than whole (8.6 µs against 6.3 µs on
  ctf_2fort, release).

Not measured: reading a room back from its cache file; any of this inside a
running game (the numbers are a tool's); why r17 costs 2.5 µs a cell more
than r0.

## R.1a What lane Gr measured (2026-11-14)

Asked by the user's Q-R1 and Q-R3 answers (R.6). Instruments:
`tools/ai-replay navsplit` and `navcells`, release unless marked, on a box
shared with other lanes; the lane's tip `0dacb3cc1` (tag
`archive/tf2ai-Gr-pre-land`). The code is tools and library only
(`NavHullSplit`, `NavRoomIndex`, `NavGraphReduce`, `BrushModelBoxes`);
nothing in the game calls it.

**A file per sealed space works, cut on our side.** The whole `.navhull`
(26.9 MB) is cut into 28 room files, 22.1 MB together, in 20 s. A room's own
file gives the same graph, bit for bit, as the same region of the whole
file. A whole-map `.nav3d` cannot be written (map-tools' record: 126 M
leaves, a 4.5 GB image against the format's 2 GB limit), so the files are
`.navhull`s; 17 of the 28 rooms are short enough to be ordinary `.nav3d`
files if that is ever wanted. No change to map-tools is needed.

| room | file | own file: wall, peak | region of the whole file: wall, peak |
|---|---|---|---|
| r62 Basic | 26 KB | 0.31 s, 131 MB | 5.3 s, 762 MB |
| r5 course 2 | 343 KB | 1.3 s, 250 MB | 8.6 s, 746 MB |
| r182 course 3 | 12 KB | 0.70 s, 243 MB | 3.1 s, 813 MB |
| r166 median | 465 KB | 1.9 s, 366 MB | 6.3 s, 800 MB |
| r19 hub | 1.6 MB | 2.9 s, 535 MB | 5.8 s, 994 MB |
| r0 pogo | 2.2 MB | 21.3 s, 3,261 MB | 22.7 s, 3,782 MB |
| r17 hard sync | 8.2 MB | 17.3 s, 2,049 MB | 23.4 s, 2,426 MB |

**The index** (`.navrooms`, 262 KB) answers "which room is this place in"
in 0.07 µs; all 200 teleport destinations and both spawns land in the right
room (3 places are in two rooms' spans and need the exact box). A JSON
beside it lists each room's spawns, destinations, cabinets, capture areas
and which teleports lead to which room.

**Where a big room's cells are.**

| | r0 pogo | r17 hard sync | all 28 rooms (debug) |
|---|---|---|---|
| cells | 1,112,541 | 864,931 | 5,694,152 |
| inside a teleport-back brush (a fail floor) | 3.9 % | 51.4 % | 28.8 % |
| flat floor (all eight neighbours the same) | 85.4 % | 41.8 % | 66.6 % |
| the sight table's share of derive plus sight | 49 % | 36 % | |

**What makes one smaller** (cells / derive s / peak MB / cache MB):

| | r0 pogo | r17 hard sync |
|---|---|---|
| as today, 16 u | 1,112,541 / 6.3 / 2,402 / 220 | 864,931 / 8.3 / 1,544 / 129 |
| fail-floor cells left out | 1,068,905 / 7.4 / 2,387 / 213 | 420,127 / 2.5 / 908 / 62 |
| and flat floor merged in 4 by 4 blocks | 235,535 / 7.7 / 2,282 / 34 | 230,437 / 3.6 / 1,130 / 31 |
| a 32 u voxel at build time | 286,208 / 1.9 / 778 / 56 | 233,202 / 2.3 / 606 / 35 |
| a 32 u voxel and both rules | 80,058 / 1.9 / 760 / 12 | 82,770 / 1.0 / 489 / 12 |

- Leaving out fail floors and merging flat floor brings both rooms under
  twice ctf_2fort's cells, and the first three courses to 1,392, 10,988 and
  15,136 cells. Every teleport destination and capture area keeps a cell;
  merging never changes the number of islands. **They do not lower the
  first visit's time or memory**: both run after the whole graph is derived.
- A 32 u voxel is the only candidate that lowers the derive itself, and the
  prebuilt map tool has it (`-voxel 32`; the whole map builds in 13 s). It
  snaps floors to 32 u; what that costs the jump simulator and the search
  for ledges is not measured.
- **Rejected:** leaving out what no way in reaches by one rocket. It loses
  the capture area of two of the first three courses (a straight
  up-across-down flight cannot turn a corner) and costs 70 to 150 s on hard
  sync.
- **Found on the way:** the sight table is not cached; it is rebuilt at
  every load. `MapEntities.Read` cannot read this map's compressed entity
  lump, so the derivation gets no hurt volumes or ladders here.
  `MapEntities.Hurt` takes a trigger's volume from its model's bounding box:
  over this map's teleports that is 6.3 times the brushes' volume, so a
  `trigger_hurt` of several brushes is overstated on any map today.
- **Not measured:** reading a room back from its cache; a merged cell's
  larger footprint against `NavFollower` and `JumpPlaces`; any of it in a
  running game.

## R.2 What is proposed

**Stage A: the level's graph is one room's, and it follows the bot.**

1. **When.** Only for a map whose whole navigation is over a size limit (a
   count of leaves, checked where `NavBuildJob.CheckLeaves` checks one
   today). Every other map loads as it does now.
2. **A file per sealed space** (revised 2026-11-14; the user's Q-R1). The
   navigation build cuts the map's `.navhull` into one file per room and a
   `.navrooms` index (`NavHullSplit`, `NavRoomIndex`; R.1a). The game never
   opens the whole map's file. At level load it reads the index, opens the
   file of the room that holds the spawn and derives it; `AiNav.Current` is
   that room's `LoadedNav`.
3. **Changing rooms.** A bot the index places in another room has been
   teleported. The game opens that room's file and derives it off its
   thread, on the `ai-navbuild` threads that `NavBuildJob` uses today, and
   installs it with `AiNav.Install`, which already raises `Version`. A room
   derived once is read from its cache file after that (Q-R2: when a bot
   first gets there).
4. **The cache.** A room's graph is cached under its own file's hash, as a
   map's is under its navigation file's today. `NavGraphCache.cs` is not
   edited.
4a. **A big room is made small** (revised 2026-11-14; the user's Q-R3). For
   a map in rooms, the cells inside a teleport-back brush are left out, as
   the cells of a hurt volume are today (the volume from the brushes, not
   the model's bounds), and flat floor is merged in 4 by 4 blocks, the
   single cells kept along every edge, wall and ledge (`NavGraphReduce`).
   Pogo goes from 1.11 M cells to 236,000 and hard sync from 865,000 to
   230,000; the cached graphs from 220 and 129 MB to 34 and 31 MB. Every
   other map's graph is as today. See Q-R5 for the first visit's time.
4b. **No sight table for a room nobody fights in.** It is a third to a half
   of a big room's load and is rebuilt at every load. In rooms mode it is
   made only when an enemy of a bot is in the room.
5. **What already reacts to a new graph:** `BotDriveLanes` drops a slot's
   follower when the graph reference changes (`BotDriveLanes.cs:350`);
   `TFJumps` closes its jump desk and reads the free space again
   (`TFJumps.cs:96`); `BotRoster` tries refused bots again on a new
   `NavVersion` (`BotRoster.cs:471`).
6. **What does not, and would be changed:**
   - `AiSenses.cs:143` makes `Session.World` (graph, sight table, chokes)
     once a level. It would make it again on a new `Version`.
   - `TFDecider` keeps the graph it was made with (`TFDecider.cs:52`,
     `:106`). It would be made again with the world.
   - What a bot remembers by cell (`Blackboard.LastKnownCell`, the
     predictors, `OpponentHabits`) is dropped at a room change. On a jump map
     that is no loss.
7. **Teleports.** `MapEntities` learns `trigger_teleport` and its
   destination (it reads none today, and does not unpack an LZMA entity
   lump: the tool read them through MapFormats' `BspFile`). Each room gets a
   short table: its resets (a teleport landing in the same room) and its
   exits (one landing in another, and which). G.7's Jump branch reads that
   table; this proposal only publishes it.
8. **The recording.** A recording holds one graph hash today
   (`AiRecordFormat.cs:51`) and a replay refuses another
   (`AiReplayer.cs:156`). A room change needs a record of its own, carrying
   the new room's hash. That is one more item for this part's format step,
   now 8 to 9 (another session took 8 on 2026-11-11), which is why this is
   asked before that step is done.
9. **Blast links.** A level's links are found for its graph on a worker and
   cached beside the graph's file (`JumpLinkWork`, `NavGraphCache.SidePathFor`;
   on main since `49a67813c`, followed by the Soldier since `35075b8db`). A
   room's links are found the same way when the room is installed, and
   cached under the room's name, with no further change: `TFJumps` starts
   the work again on a new graph (item 5).

**The limit of stage A:** bots in two rooms at once. Only the room in play
has navigation, so a bot elsewhere stands until the room comes to it. One
Soldier finishing the course, which is G.7's gate, is not affected. A team
on a jump map is.

**Stage B, not proposed now: a room per bot.** Everything that holds "the
level's graph" would hold one per bot: `MemoryWorld`, the deciders, the
followers, the sight table, the obstacle field (`NavObstacleField`), the
chokes, the chat's places. It is the general answer and several times the
work. Worth it only if bots are meant to play a jump map side by side.

## R.3 Files, and whose they were

The TF2 AI brain session has not run since 07:18 on 2026-11-11, so the files
it owned have no live owner; the edits below need the user's go-ahead in its
place.

| file | change | was |
|---|---|---|
| `src/ai/server/Nav/AiNav.cs` | the room in play, the room job, install | this plan's |
| `src/ai/server/Nav/NavBuildJob.cs` | a job that derives a room | this plan's |
| `src/ai/server/Senses/AiSenses.cs` | the world made again on a new version | this plan's |
| `src/ai/server/Nav/NavLoader.cs` | rooms mode over the size limit; a room's cache key | the TF2 AI session's |
| `src/ai/nav/Nav/MapEntities.cs` | teleports; LZMA lumps | shared |
| `src/ai/tf2/server/Trees/TFDecider.cs` | made again with the world | the TF2 AI session's |
| `src/ai/core/Record/AiRecordFormat.cs`, `AiReplayer.cs`, `AiReplayCursor.cs` | a room-change record | the TF2 AI session's |
| `NavGraphFromNav3d.cs`, `NavGraph.cs`, `NavFollower.cs`, `NavPathfinder.cs`, `NavGraphCache.cs` | none | |

## R.4 Order

1. **G5c-2 first: done** (`35075b8db`, 2026-11-11). Inside a course the
   platforms are joined only by a jump, so a room's walk graph is separate
   islands without jump links. A Soldier bot's route now takes a blast link
   and the bot flies it, proved on `ss_ai_tf_jump`. Two links in a row work
   since `cd030b14c` (2026-11-12), which a course needs. A course map of our
   own and a branch that finishes it landed at `9be3e5946`, and a second
   rocket in the air at `810defc31` (both 2026-11-12).
2. The recording format 8 → 9, with the room-change record in it.
3. Stage A, gated on: the hub and the first three courses load in a running
   game with no hitch on the game's thread over a stated number of
   milliseconds; a bot carried by a course-end teleport has a route again
   within a stated number of ticks; a second map load.
4. G.7's Jump branch and its gate arm on the tier 1 courses.

## R.5 Risks

- **A checkpoint teleport** (one whose destination is in the same room but
  further along) looks like a fail floor. Leaving its cells out would remove
  a place the bot must walk into: the build must tell the two apart (a
  teleport a course's route needs keeps its cells), and prove it on the
  courses that have one.
- **A merged cell is 64 u wide.** `NavFollower` and `JumpPlaces` were
  written for 16 u cells; edges and ledges keep single cells, but this is
  checked in a game before it is trusted.

- **Memory in the game.** The open hull is about 0.48 GB of managed memory
  for the level's life, and pogo's derive peaks 3 GB over that. Measured in
  a tool only.
- **The derive on a below-normal thread under a loaded game** may take
  several times the tool's CPU seconds of wall clock. A bot waits in the new
  room for that long the first time; the cache covers every later visit.
- **A map that is big but not in rooms** (one huge region) gets nothing from
  this and is refused at the size limit, as now.
- **Region numbers in cache names** go stale only with the `.navhull`, whose
  hash is in the name too.

## R.6 Decisions

### Rulings (user, 2026-11-13)

- **Q-R1:** "can we make a nav3d file per sealed space and load it on
  demand?" A counter-proposal to deriving a room out of one whole-map
  `.navhull`: each sealed space gets a navigation file of its own, and the
  game loads the file of the space a bot is in. Lane Gr measures it (who
  writes the files, what a room then costs to open and derive, what index
  says which space a place is in); R.2 is revised from its numbers. Stage A
  against stage B is not ruled in words; a file per space serves either,
  and stage A stays the proposal.
- **Q-R2:** "sure": a room is made ready when a bot first gets there, and
  cached.
- **Q-R3:** "we need to find a way to simplify the nav mesh for these
  sealed sections". The two big courses are not simply allowed at 11 s and
  21 s: lane Gr measures where a big room's cells are and what makes its
  navigation smaller, and R.2 gets the way its numbers support.
- **Q-R4:** "yes": this plan may edit the files in R.3 that were the TF2 AI
  session's, each edit named in its commit.

Nothing of stage A is built into the game until R.2 is revised and shown.
Revised 2026-11-14 (R.1a, R.2 items 2 to 4b).

### Rulings (user, 2026-11-16)

- **Q-R5: the smarter derivation.** Asked to choose between accepting the big
  rooms' first-visit wait, a 32 u voxel, and moving the two rules into the
  derivation, the user chose the derivation: the teleport-cell and flat-merge
  rules (R.2 items 4 and 4a) apply while a room is derived, so a big room is
  never made whole at 16 u first. 16 u stays (the jump simulator exact).
- **Stage A: "yes, start stage A".** One lane: the derivation rules first,
  then stage A, gated as R.4 says (the hub and the first three courses load
  in a running game).

### Open, from the revision (Q-R5 ruled 2026-11-16, above)

| | question | recommendation |
|---|---|---|
| Q-R5 | The two big rooms' first visit still derives the whole room before it is made small (pogo about 8 s and 2.3 GB, hard sync about 4 s and 1.1 GB, once per machine, off the game's thread). Accept that, or build this map at a 32 u voxel (under 2.5 s and 0.8 GB, but floors snap to 32 u, unmeasured against the jump simulator), or move the two rules into the derivation (both targets at 16 u, the most work)? | Accept it for now: the rooms are the last two tiers, the wait is once, and 16 u keeps the simulator exact. Measure 32 u against the simulator only if the wait matters in play |

The questions as they were put, each with its recommendation:

| | question | recommendation |
|---|---|---|
| Q-R1 | Stage A (one room in play) or stage B (a room per bot)? | A. It meets the gate, and it uses the swap reactions that exist |
| Q-R2 | Derive a room when a bot first gets there, or build every room's cache when the navigation is built? | When a bot gets there, with the cache. Building all 29 is 106 s and 0.97 GB of files for one map |
| Q-R3 | The two big courses (pogo 11 s / 3.8 GB, hard sync 21 s / 2.4 GB): allowed on demand? | Yes, off the game's thread; they are tier 2 and 3 and come last |
| Q-R4 | May this plan edit the files in R.3 that were the TF2 AI session's? | Yes, with each edit named in its commit |