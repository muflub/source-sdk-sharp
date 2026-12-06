# Bones N2 Phase B/C: native shrink, wiring, ledger consolidation

> **Reviewed 2026-12-06:** Superseded by
> `plan_physics_bones_native_zero.md`, which is done. Committed as a record.
> The text below is as it was written.

Uncommitted draft (repo rule: plans in docs/plans/ wait for user review).
Base: bones-cpp @ 333a0437 (main @ ead39a59; `0843862a` and the pre-rewrite
lane lineage are gone — see "History event" below). Facts measured at this
tip: 180 managed [Fact]s across 8 Bones*Tests.cs (grep -c '\[Fact\]',
2026-10-08); lane branches add ~72 (A1 15 + batches, A3a/A3b ~35, A4 ~16).

## History event (2026-10-08, discovered mid-lane)

bones-cpp was rewound to 333a0437; the blend-facts (13f8b793..421f1d83),
dead-code purge (967d277a) and header-trim (f0a908d6) commits are unreachable
(git cat-file: MISSING; reflog ends at the A5 merge). Survivors (verified
tracked in-tree): all port files incl. BoneSetupBlend.cs; the purge's
dead-region content (3393-3404, 4899-4901, 5226-5234 still present, file
6212 lines); src/public/bone_setup.h trim was FORK-side (public/bone_setup.h
lives in the fork; status clean) — its loss means Phase B re-derives the trim
and routes it to the user. Re-tagged current tip `archive/bones-pre-rewrite`.
Phase C therefore RE-DERIVES: (P) the dead-region purge as its own commits,
(H) the client-only header trim as a fork change for the user, (T) TSV PORTED
marks for the clusters the rewrite orphaned.

## Phase B — native shrink + wiring (ordered; each step = commits, debug build green)

B1. Server purge of PORTED server-compiled rows only (NOT the client-only
    ones): CalcAnimation + CalcZeroframeData/CalcDecompressedAnimation/
    CalcVirtualAnimation (rows 8-11) — but ONLY once CalcProceduralBone's
    caller path is decided (see B3); they are called from BoneLibrary_BuildBones
    (bone_library.h:1018). First commit: confirm the caller graph again
    (`git grep` at tip; ScoutB verified BoneLibrary_BuildBones is the sole
    consumer).
B2. BoneCacheStore retires the three g_StudioBoneCache wrappers (rows 132-134,
    PORTED): Studio_GetBoneCache/CreateBoneCache/DestroyBoneCache bodies become
    ABI thunks into the managed BoneCacheStore via the store row in
    docs/managed-interfaces.tsv — EXCEPT the native memhandle_t identity the
    engine's modelcache stores: CBoneCache handles live in modelcache
    (bonecacheentry_t keys, Studio_GetBoneCache consumers). If the engine
    itself calls CreateBoneCache by name (nm the engine binaries for
    Studio_GetBoneCache per the CLAUDE.md rule before deciding) this row is
    KEEP and only our callers move. Decision gate; do not pre-suppose.
B3. Procedural cluster (rows 99-103): client-only; CalcProceduralBone's only
    caller is BoneLibrary_BuildBones (bone_library.h:1018, client). When B4's
    BuildBones flip lands, DoAxisInterpBone/DoQuatInterpBone/DoAimAtBone/
    CalcProceduralBone/FindController (client arm) leave; the server arm's
    FindController stays (server g_pStudioHdr path, physics_shared).
B4. Client CIKContext (rows ~100-121 client arm): BoneLibrary_BuildBones's
    CIKContext use flips to the managed CIKContext service (the build-enforced
    no-statics rule forbids a managed singleton — inject via a service,
    pattern: the existing IShim services registered in docs/vtable-layout).
    Requires: a new IManagedBonesClient area (rows in docs/engineapi-areas.tsv
    + tools/vtable-layout + AbiParityTests + hash validation), native validates
    slot hashes. Server arm (Init/AddDependencies/ClearTargets, 4371-4430)
    STAYS native until its callers (server CBaseAnimating::InitBoneCache /
    studio.cpp:387) move managed — separate decision, not this phase.
B5. Studio_PrefetchSequence (row 128): empty-body → delete the definition,
    keep any engine-name-requested registration after nm'ing the engine
    binaries (CLAUDE.md: search the engine binaries for the version string
    before deleting an exposed interface; Prefetch has no version string —
    verify nobody requests it).
B6. sdk-links: only when a file's lines ALL vanish. bone_setup.cpp appears in
    server/client/libs lists; it does NOT vanish in this phase (KEEP-g leaf
    math stays: Studio_BuildMatrices stays until the IClientRenderable/
    CStandaloneEntity::EnsureBones hand to the engine is rebuilt on managed
    data — that is the ABI surface, not a port decision).

## Phase C — ledgers, oracle, gates, docs

C1. Ledger consolidation (ScoutLedgers census 2026-10-08):
    - Merge NB-02≡NP-05≡NP-13 (pivot-arm premise), NB-03≡NP-06 (constraint
      dead-code premise) into NB rows with NP cross-refs; NB-01 is stale at
      this tip (no `#if 0` exists here — re-check after B1's re-purge).
    - Promote duplicated mirrors: NB-07≡NQ-09≡NP-11 AxisAngleQuaternion →
      BoneSetupMath (one row); NB-04≡NP-04≡NP-12 QuaternionMultiply →
      BoneSetupMath (one row, fix the NQ-08 mis-cite).
    - NA-09 (dead-code latched quirk) and NB-10: census found NO stock backing
      — re-derive against the relocated stock text at bone_setup.cpp:3535;
      if truly absent from stock, these are port-invented behaviours: DELETE
      them from the port and drop the rows, or justify with the stock line.
    - StrToLower: OURS (ss_string.h) — Phase B adds ZERO deletion; census
      corrects the earlier misclassification.
C2. Oracle parity: extend src/test/oracle native gtest — for each PORTED
    server-compiled symbol, compare managed output vs the pristine stock
    function over a fixed mdl fixture corpus (dm_lockdown models are the
    corpus precedent). Divergence rows pinned: shortest-arc slerp,
    weight[32] clamp (malformed-only), aimConstraint default, UB-hardened
    arms (never fire on well-formed data).
C3. Gates: make test full tier; live-gate manual run ONCE at Phase-B tip
    (dm_lockdown + second map load) — SetupBones/EnsureBones changes are
    exactly what single-load gates miss. tools/nogc-relink + GC_SECTIONS=0
    check after evictions (CLAUDE.md rule).
C4. Docs: census-test re-runs (`make sdk-census` guidance),
    docs/client_evictions.md rows for every evicted
    symbol with reason, ledger TSV PORTED marks re-derived for
    orphaned clusters, needs-*.md consolidated into one needs-bones.md.

## Risk register
- The 653-line CIKContext.cs on a stale base (29ffadd6): at merge, diff
  relocated server bodies (Init/AddDependencies/ClearTargets at
  bone_setup.cpp:4371-4430) between 29ffadd6 and 333a0437 — if identical,
  rebase and the merge is trivial; if drifted, A1's facts re-anchor first.
- Any lane committing while others merge: merges serialize through Main
  (bones-a1 → bones-a3 → bones-a4 order by commit age); lanes forbidden to
  touch bones-cpp (already instructed).
- B2's engine-name question is decided by `nm` on the engine binaries, not
  by assumption.
