# Physics and bones: the performance pass, and the port's small todos

> **Reviewed 2026-12-06:** Done: the Outcome section records lanes A, B and
> C. Committed as a record. The text below is as it was written.

Base: main 532c1a078 (2026-10-12). Owner: the physics-and-bones session.
User, 2026-10-12: "do the perf pass and the small todos". The port
(plan_physics_bones_native_zero.md) is done; its Phase 4 census lists the
measured costs this pass starts from.

## Rules for every lane
- **Measure first.** Each change has a baseline, measured before it, and an after, at the same build.
  - Use release where the number is a speed claim, quoting instrument, configuration and commit.
  - Debug-JIT numbers do not count as a speed result.
- **No retreat to C++.** The levers are batching, caching, allocation removal, [SuppressGCTransition], SIMD (System.Numerics) and avoiding repeated work. Stock behaviour must not change: the existing facts and the oracle legs hold it, and any changed numeric output needs a parity check against native or stock.
- **Budgets.** The live-gate rows raised under the 2026-10-11/12 rulings come back down once their crossings drop. Re-record those stages with `--record` into a scratch copy, carry only the stages whose crossings fell, and add a note per row. A rate ceiling only falls here.

## Lane A: bones (src/shared/managed/Bones, ClientSkeletons/ServerSkeletons, the client bone thunks)
Measured at the census, release, from cs_cl_bonecompare: managed is 2-2.5x native per skeleton. Male_01 (68 bones): 8.5-9.6 us native vs 23-30 us managed. The per-frame cost is dominated by a merged Male_01 follower that rebuilds itself and its source every frame.
- **A1.** The merge follower reuses its source's bones from the same frame instead of rebuilding them (stock CBoneMergeCache reads the parent's cached bones).
- **A2.** Per-frame batching (plan_bones B2): one crossing per frame for the skeletons the frame draws, with SetupBones answered from that batch.
- **A3.** The managed build's hot path: allocation-free (pooled arrays, Span), SIMD quaternion and matrix math, and no repeated StudioHdr reads.
- **Target:** per-skeleton managed time at or below native in release, or the remaining gap measured and explained.

## Lane B: physics (solver, motion, ragdolls, entity motion, the budget rows)
Measured at the census:
- solver ShouldCollide: about 451 vs 250 ns per ask;
- motion Simulate: about 2x native;
- client ragdolls: about 4 vs 2 us per ragdoll-frame;
- GetVelocity: about 190 vs 75 ns, from the GC transition on the vtable call.
The gate stages whose budgets were raised for the solver's crossings run ~31-41 per frame against ~11 without the solver ops.
- **B1.** Solver: an answer cache in managed, keyed by object pair plus a generation that collision-relevant state bumps, so a repeated ask is one lookup. Then find whether a crossing can be avoided at all. Stock asks synchronously, so if not, say so with evidence.
- **B2.** [SuppressGCTransition] where the callee cannot call back or block (vtable calls into vphysics getters).
- **B3.** Motion Simulate and the ragdoll step: allocation-free, with SIMD math.
- **B4.** Re-record the budget rows that fall.

## Lane C: the small todos (docs/todo.md)
- **C1.** The player's two m_oldOrigins become stock's one (CBasePlayer m_oldOrigin, player.cpp).
- **C2.** The last native decisions:
  - UpdatePhysics's asleep-pose skip and StandaloneEntity_Velocity's solver-or-member pick move to managed (batched);
  - StandaloneMoveType_Report reports VPHYSICS only for a moveable object, as stock does;
  - the player move-trace's touched-physics-object check is ported.
- **C3.** Model scale survives a hot reload.
- **C4.** The thruster's scale re-decomposition and the cannister thrust computed once, as stock does.
- **C5.** PhysicsCollisionResponse.Drain's dead counter goes.
- **C6.** phys_convert's static-object movetype note.
- **C7.** The hot-reload door probe flake: diagnose it, fix it if it is ours, and report numbers.

## Ownership and order
Lanes A, B and C run at once:
- **A:** Bones/ and the client bone thunks. Tell ea before touching shell_standalone_client.cpp.
- **B:** the solver, motion, ragdolls and entity motion.
- **C:** the player, shadow recovery, the entity physics shell, Entities/Physics and the gate's hot-reload step.
ABI commits are serialised: a lane rebases onto main before each ABI commit, and numbers crossing ops after main's highest. Lane B's budget re-record runs last, after A and C land, since their crossings move the same rows.

## Decisions (user)
- 2026-10-12: "do the perf pass and the small todos" (this plan).
- 2026-10-12: lane B's static-prop finding goes to lane C (C8).
- 2026-10-12: no further physics perf pass queued; the three paths never
  measured in release are noted in docs/todo.md instead.

## Outcome (2026-10-12, main c6b66fc26; every landing make check 13/13)
- **Lane B (90f3b4296)**: no ShouldCollide cache (0.9% same-tick repeats, so
  at most about 1 us a frame; native writes collision state managed cannot
  see). ShouldCollide's average real ask 168 -> ~75 ns (native was ~250);
  medium Simulate 594-646 -> 85 ns; getters 6.3 -> 4.1 ns
  ([SuppressGCTransition] on 24); the ragdoll step allocates nothing. Solver
  crossings are vphysics-driven, so they were made cheaper, not fewer.
- **Lane A (20450cce0)**: bones instructions per frame 1,381,000 -> 348,900
  (release harness), allocation 664 KB -> 7 KB per frame, bit-identical.
  Male_01 14 -> 8 us per rebuild (census native 8.5-9.6); merged followers
  12 -> 0.3 us; client SetupBones crossings 26 -> 1 a frame. No SIMD: it
  would break bit parity with stock.
- **Lane C (2c29c2af3)**: C1-C8 done. The door flake went 4/18 -> 0/18 (a
  blocked wait -1 door reversed forever where stock's does not); static
  props are world-owned (unowned asks 10,444/15,827 -> 0/21,645).
- **Budget (c6b66fc26)**: render 42.1 -> 30.1, skinned-model 91.0 -> 19.3,
  viewmodel-merge 93.9 -> 20.2 a frame, lowered. The solver-raised rows
  stay, since vphysics decides how often it asks.
- **Leftovers** are in docs/todo.md: the batch caveats, lane C's two notes,
  and the unmeasured physics paths.

