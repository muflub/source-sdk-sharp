# bone cpp removal — the plan to zero

> **Reviewed 2026-12-06:** Superseded by
> `plan_physics_bones_native_zero.md`, which is done: no `bone_setup.cpp` is
> left under `src/` or `vendor/`. Committed as a record. The text below is
> as it was written.

Goal (user ruling 2026-10-08): **no bone C++ remains.** The managed port
of bone_setup.cpp's server arm landed at ead39a59 (src/shared/managed/Bones/,
docs/plans/bone_setup_port.tsv). This plan covers what stands between that
and deleting `src/shared/native/bone_setup.cpp`, and retiring the bone
leaf math in `bone_library.cpp` / `studio.cpp` to the same standard.

Baseline facts (this session, at ead39a59):

- `nm` of `farm/debug/build/src/client/native/CMakeFiles/
  client_sourcesharp.dir/__/__/shared/native/bone_setup.cpp.o` defines
  70 client-arm symbols beyond the server arm (`/tmp/client-arm.txt`,
  reproduced in the inventory's 54 CLIENT_DLL rows).
- The server arm is fully mirrored by the managed clusters; the native
  file stays only as their oracle + the engine-boundary thunks.

## Phase A — the client-compiled arm to managed

All rows `no (CLIENT_DLL ...)` in bone_setup_port.tsv that the client .o
actually defines. Same contract as N2: facts first (hand-derived from the
oracle at 22288b91), convals/statics as injected parameters (SS0001),
rents not pools.

A1. **CIKTarget full model + CIKContext client members** (rows 75-89,
    89-91, 94/95): the est/latched/ideal triple, SetOwner/UpdateOwner/
    SetNormal/SetPosWithNormalOffset/IKFailed/MoveReferenceFrame,
    UpdateTargets (oracle 3713-3942, the error/latch bookkeeping),
    AutoIKRelease (3949-4042), SolveDependencies (4046-4264),
    AddAllLocks/SolveAllLocks. CikContext.cs grows from the
    server-cutback target (its file header marks exactly this cut).
A2. **CBoneAdj + derivatives**: CalcBoneAdj (2462-2518),
    CalcBoneDerivatives (2521-2541), CalcBoneVelocityFromDerivative
    (2543-2557), SetupSingleBoneMatrix (571-611),
    Studio_CalcBoneToBoneTransform (1770-1777).
A3. **Controller/pose-param/sequence queries**: Studio_SetController,
    Studio_GetController, Studio_SetPoseParameter, Studio_GetPoseParameter,
    Studio_CalcDefaultPoseParameters (already ported? check hdr-read row
    106), Studio_MaxFrame, Studio_FPS, Studio_AnimPosition/Velocity/
    Movement, Studio_FindAnimDistance, Studio_SeqMovement/SeqVelocity/
    FindSeqDistance, Studio_GetKeyValueText (localization arrives as an
    injected string provider — decision-free rule),
    Studio_FindRandomAttachment (RandomInt arrives as a parameter),
    Studio_BoneIndexByName, Studio_GetMass (already), Studio_GetDefault-
    SurfaceProps (already), Studio_RunBoneFlexDrivers (5976-6048).
    Studio_PrefetchSequence is an engine I/O kick, not logic: it stays a
    native call (B1), or disappears with its caller.
A4. **Procedural bones**: DoAxisInterpBone (4586-4692), DoQuatInterpBone
    (4700-4770), DoAimAtBone (4785-4925), CalcProceduralBone (4932-4965),
    FindController (4975-4985). `CBoneAccessor` (bone_accessor.h) is
    pointer-wrapper state (array + dirty flags): managed as a class over
    BoneMatrix3x4[]; the aim_constraint gate reads a convar — injected.
A5. **CBoneCache + the cache API** (rows 132-134): CDataManager is static
    state — SS0001 forbids; port as an injected `BoneCacheStore` service
    (per-side DI), handle API over it. Consumers (client render path) get
    it from the container.

## Phase B — the boundary (engine-facing entries become thunks)

The engine asks through fixed layouts and vtables (plan_shim letters a/d):
IClientRenderable::SetupBones, CStandaloneEntity::EnsureBones, the
BoneLibrary_BuildBones call in bone_library.cpp, physics_shared's
Studio_GetDefaultSurfaceProps, ragdoll_shared's CalcBoneDerivatives /
Studio_CalcBoneToBoneTransform, the server hitbox trace asks.

B1. Managed-built interface row(s) in docs/managed-interfaces.tsv
    (bound-vtable pattern, `chain=` row in tools/vtable-layout) so native
    shells call the managed clusters once per batch; regenerate both sides
    together, validate slots by hash (no ABI version).
B2. One crossing per frame: the driver collects dirty skeletons and hands
    the managed side an entity batch (SetupBones answers write the engine
    bone arrays in place). Design-before-measure per N2's risk note.
B3. Cost gate: measure per-frame SetupBones cost managed vs native at the
    same build before deleting anything (numbers with instrument,
    configuration, commit — measurement-pitfalls rule). A blown budget is
    a boundary-design task, never a retreat to C++.

## Phase C — deletion gates

C1. bone_setup.cpp: evict from both CMakeLists (server+client), move the
    reason to cmake/ comments or docs/{server,client}_evictions.md. The
    file itself is OURS-OVERLAY (SS_REASON g) at a Valve path — deleting
    it is this repo's call, no fork edit. sdk-links/shared.txt line 24 is
    collisionutils.h, not bone_setup: nothing to shrink there; run
    `make sdk-census` to confirm list membership before/after.
C2. bone_library.cpp (ours, 651 lines): BoneLibrary_BuildBones' leaf math
    moves managed; the file keeps only what the engine layout forces
    (per-callback matrix3x4 writes). Measure, then shrink.
C3. studio.cpp's bone reads are already answered by StudioHdr.cs; check
    studio.cpp's remaining server/client-compiled body for bone leaf math
    vs engine boundary (survey: BoneFileSurvey).
C4. Regression: every A-cluster gets an oracle fact; the live gate's map
    reload rounds exercise SetupBones through the real render path. The
    GC_SECTIONS=0 relink + tools/nogc-relink after eviction (a symbol
    vanishing without a link error is the failure mode).
C5. `make check` green; daily gate confirms over its window.

## Order and lanes

A1..A5 by file ownership (CikContext.cs+BoneSetupIk.cs / new
BoneSetupAdj.cs / new BoneSetupQuery.cs / new BoneProcedural.cs /
BoneCacheStore.cs); serialise the StudioHdr.cs additions (one owner:
Main). Phase B is one agent (ABI tail serialised). C is integrator-only,
after B's cost gate reports.

## Open questions — RULED (user, 2026-10-08)

1. Studio_PrefetchSequence: RULED — managed logic with a vtable shim in
   managed code, like the other interfaces (a managed-built interface row
   in docs/managed-interfaces.tsv answers the prefetch; the engine I/O
   kick goes over the existing shim/vtable machinery, not a free native
   call). It is ported, not deleted.
2. CBoneCache: RULED — DROP the cache. The managed side answers SetupBones
   directly; the cache earns no ABI. A5's BoneCacheStore + facts still
   land (they pin the cached-bone contract the native file still carries),
   but phase B MUST NOT wire a consumer to it; if the B3 measurement
   confirms no consumer needs it, BoneCacheStore retires in a removal
   commit alongside C1 (its facts retire with it — they exist to prove the
   drop is safe, and the engine's ReadCachedBones consumers must be
   re-pointed at direct SetupBones answers in B2).
3. Pose-debugger (m_pPoseDebugger): RULED — moves to the debug_api web UI
   project (src/debug_api/), not this plan. C-phase gate: the
   pose-debugger hooks are answered by a shim/omission so bone_setup.cpp
   can leave; its debug surface lives with the web UI lane.

## Survey notes (2026-10-08, at 12153898)

C1 exact inventory: bone_setup.cpp is named in exactly three list
positions — `src/server/native/CMakeLists.txt:120` (server_sourcesharp
sources), `:315` (its classification row inside `server_novalve_sources`,
read by the novalve gate at `:574`), and
`src/client/native/CMakeLists.txt:292`. Eviction = three line deletions
plus the reason comment (docs/{server,client}_evictions.md or a cmake
comment). Nothing in `sdk-links/*.txt` names it (verified by grep; the
shared list's neighbouring entry is collisionutils.h).
`anim_layer_rule_test` (src/test/native/CMakeLists.txt) does not compile
the TU — it re-tests bone_setup bookkeeping natively and survives.

B0 boundary map (the callers that must be re-pointed at the managed
clusters once B1's interface lands):
- `src/shared/native/bone_library.cpp` — the only TU calling the
  CBoneSetup/CIKContext/Studio_BuildMatrices surface
  (BoneLibrary_AccumulatePose, BuildBones). C2 shrinks it after B1.
- `src/shared/native/ragdoll_shared.cpp` — CalcBoneDerivatives /
  Studio_CalcBoneToBoneTransform (the A2 cluster answers these).
- `src/shared/native/procedural_bone_rule.h`, `bone_cache_key.h` —
  read-side types of the A4/A5 clusters.
- server: `shell_standalone_hierarchy(.debug).cpp`, `shell_scripted.cpp`
  (via bone_library); client: `shell_standalone_client.cpp`;
  `src/abi` already carries the engine-facing
  `IShimModels::StandaloneBoneMatrices` slot — the precedent B1's
  managed-built interface row follows (docs/managed-interfaces.tsv +
  tools/vtable-layout `chain=`, slots hash-validated).
- C3 check: studio.cpp's bone surface is the layout plumbing
  studiohdr_t::Count/CopyAutoplaySequences (718/733) and the
  m_boneFlags/m_boneParent cache build (849) — already mirrored in
  StudioHdr.cs; expected verdict "engine-facing, nothing new to delete"
  (needs confirmation at C-time, not a guess).
