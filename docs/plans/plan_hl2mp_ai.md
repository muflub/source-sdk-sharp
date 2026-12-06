# Plan: HL2MP AI — a player-equivalent, event-fed, off-thread AI (generic core + HL2MP binding)

> **Reviewed 2026-12-06:** Phases 0 to 6 and 5c landed 2026-11-02, and later
> work (the recording tap, the roster, chat, aim) landed after. Whether
> Phase 5b closed was not confirmed in this review. The text below is as it
> was written.

Status: DRAFT, written 2026-11-01 at main `6ba2676f4`; amended the same day
(tip `ad7e68a59`) with the user's rulings and six further features (§12.1).
APPROVED by the user 2026-11-01 ("Plan is good, commit then start
implementing"); committed at main `5c3f6bada`. Paths and numbers in §1 are
true at `6ba2676f4`; each phase re-measures at its own base.

## 0. Goal and shape

Bots for the HL2MP mod (mod id `test`: `bin/debug/mods.yaml` `default_mod:
test`, content `game/mod_test`, server assemblies `[SourceSharp.Server]`; HL2MP
is the core itself) on the architecture of Appendix B of
`~/git/sharp-fresh/docs/plans/plan_tf2_rpg.md` (restated in
`docs/plans/tf2/stage5_bots.md` §5.0; ruling D3 in `plan_tf2_port.md` §0).
HL2MP first because it needs no 3D nav mesh and no class system; TF2 reuses
the core and writes its own binding (§1.3).

The hard constraints, each a build fact or a test, not a convention:

1. **A bot acts only as a client can.** Its single output is a user command
   (`src/abi/UserCmd.cs`: `ForwardMove/SideMove/UpMove`, `Buttons`, `Impulse`,
   `WeaponSelect`, `Pitch/Yaw/Roll`), queued into the same
   `PlayerCommandQueue` (`src/server/interop/PlayerCommandQueue.cs`) and run by
   the same movement loop and weapon frame as a human's packet. No teleport,
   no entity write, no server-only shortcut (§3).
2. **A bot perceives only what a client at its eyes would be sent.** Sight is
   cone + PVS + trace from the bot's eyes; hearing is membership in the
   sound's recipient filter; the rest is its own HUD. Enforced by assembly
   references (the AI core cannot name the engine, the entity directory or
   the ABI) and by negative facts (§4). That includes an opponent's ammo: a
   bot counts the shots and reloads it heard or saw, never the real clip
   (§4.5, §5.3).
3. **It remembers and predicts.** Per-opponent memory with decaying
   confidence, learned route priors over the nav graph, ammo and reload
   estimates, and predictors for "where are they now" and "what will they do
   next" that the decision layer reads (§5). Deterministic under
   record/replay (§2.6).
4. **It moves and shoots like a human** (ruling 2026-11-01): a motion model
   with reaction delay, ballistic flicks, pursuit lag, drift and recoil error,
   human shooting cadence and human-looking movement, **measured** against
   recorded human sessions and gated by distribution distance, with a
   spin-bot detector (§3.4, §8.2, §9 Phase 5b).
5. **100 % managed** (ruling 2026-11-01): perception, nav sampling, memory,
   brains, the inspector and the bot-setup UI are C#; zero hand-written
   C++. The one thing managed cannot do — ask the engine for a client slot
   — is a generated forwarder row over an existing engine function, marked
   for the user's ruling in §3.1.

AI work runs on a **pool of one or more worker threads, never on the main
game thread** (ruling 2026-11-01; §2.7); the main thread never waits on it;
a brain step is a pure function of `(seed, decide tick, that tick's
snapshot, the events since its last step)`, so intents are identical at any
thread count (§2.6).

Two UI features ride on it (ruling 2026-11-01): a **per-bot inspector**
in the web UI only (memory, skill allocation, what it is doing and
planning; §7.2) and **bot
setup when creating a server** (an Easy/Medium/Hard slider and a custom bot
built from a point pool, with save/load and history; §3.5).

Navigation comes from the **`.nav3d` file the map-tools repo writes when a
map is compiled** (ruling 2026-11-01; §6), loaded through its managed
reader; a missing or mismatched file is a refusal. Purpose-built **`ss_ai_*`
test maps** (ruling 2026-11-01; §6.6) are the first nav inputs and each
feature's scripted scenario.

## 1. Ground truth at `6ba2676f4` (every path below was read this session)

### 1.1 What exists

| Need | What the repo has | Where |
|---|---|---|
| Usercmd intake | Native `CServerGameClients::ProcessUsercmds` hands the packet to managed in one crossing (`IManagedPlayerCommands.PlayerDecodeCommands`, `docs/managed-interfaces.tsv:80`); managed decodes, plans and queues per player; native counts pending (`CStandalonePlayer::QueuedUsercmds`, `shell_gameclients.cpp:356`, `shell_standalone_player.cpp:283`) | `src/server/native/shell_gameclients.cpp:314`, `src/server/interop/PlayerCommandQueue.cs` (`Queue` :161, `DecodeAndQueue` :263, `MaxMoveMagnitude` :239) |
| Usercmd run — **the loop is managed** | Each frame `CServerFrame::StandalonePlayerCommands` → `RunAllQueuedCommands` (gated by `m_nPendingCmds` and `m_nSimulationTick`, saves/restores `curtime`/`frametime`) → one crossing `PlayerRunCommands(hPlayer, n)` (`managed-interfaces.tsv:79`) → `PlayerCommandsBinding.PlayerRunCommands` (`src/server/interop/PlayerCommandsBinding.cs:85`: `ServerPlayerCommands.AdjustTickBase`, then `PlayerCommandQueue.Run`) → `Run` (`PlayerCommandQueue.cs:417`) calls the managed stages (`ServerPlayerCommands.Stage`, `src/server/interop/ServerPlayerCommands.cs:158,183`) which reach the engine only through the existing shim rows `PlayerCommandBegin/View/Finish` (`docs/engineapi-areas.tsv:50-52`; native reads facts and applies the result, `shell_standalone_player.cpp:399,424`), and the module's phases (`ServerModule.OnStandalonePlayerCommand` :2215, `OnPlayerRunCommand` :4010) | `src/server/native/shell_frame.cpp:72`, `shell_standalone_player.cpp:289-330` |
| Player entity | `SsPlayer` (sealed, `src/server/managed/Entities/Players/SsPlayer.cs`), created on the engine's `ClientPutInServer` → `ServerModule.OnClientPutInServer(entIndex, name)` (:3592) → `IManagedStandaloneClient.OnStandaloneCreate` | `docs/managed-interfaces.tsv:59,98` |
| Fake-client tolerance | `RegisterClientMessage`: "A bot has no channel" (null `GetPlayerNetInfo` is handled) | `src/server/native/shell_gameclients.cpp:119` |
| Traces | `ITraceQueries.Line/Hull(start, end, [mins, maxs], mask, pass)` | `src/server/interop/TraceQueries.cs:23` |
| PVS | `IEnginePlayers.BoxInPvs(player, mins, maxs)` from the player's eyes (engine `GetClusterForOrigin/GetPVSForCluster/CheckBoxInPVS` FORWARD slots) | `src/server/interop/EngineServer.cs:197`, `src/server/managed/PvsCheckClient.cs` |
| Sounds | `IWeaponSounds.Emit(owner, soundName)` → `ServerSounds.EmitPredicted` (PAS by the sound's level, owner excluded by prediction rules; `src/server/managed/ServerSounds.cs:140-153`); `PlayStepSound` from the movement loop (`Movement.cs:2562,2710` → `MovementBridge.cs:292`); `IEngineSound` (`src/shared/interface/EngineAreas.World.cs:168`); recipient rules `SoundRecipients` (`SoundLevelToAttenuation` `RecipientFilter.cs:170`, `PasAttenuation` :219-228) / `ISoundListeners.TryEars` | `src/server/managed/IWeaponSounds.cs`, `RecipientFilter.cs:137` |
| Reload sounds | Weapon-specific, as stock: shotgun, SMG1, RPG and pistol play `Arms.Sound(ReloadSound)` on both sides (`src/shared/managed/Hl2mpWeaponBehaviours.cs:190,454,971,1046`); the generic `DefaultReload` path plays `ClientSound` only — the owning client's, nothing on the server (`WeaponLogic.cs:766-768`, `Hl2mpWeaponBehaviours.cs:642-644`; `IWeaponArms.ClientSound` default is empty, `WeaponLogic.cs:30-37`), which is stock's `#ifdef CLIENT_DLL` around `WeaponSound(RELOAD)` (`…valve/src/game/shared/basecombatweapon_shared.cpp:2042-2045`) | |
| Reload animation | `PlayerAnimEvent.Reload/ReloadLoop/ReloadEnd` (`src/shared/managed/Anim/PlayerAnimEvent.cs:30-32`) drive the networked player animation state a watching client renders (`MultiplayerAnimState.cs:1328-1343`) | |
| Weapon definitions | `WeaponType.ClipSize`, `ReloadSound` from `scripts/<weapon>.txt` via `WeaponScriptDatabase` (`src/shared/managed/WeaponScript.cs:68,299`); fire cadence and reload length are the behaviours' constants and animation durations (`Hl2mpWeaponBehaviours.cs:191,231,1002`) | |
| Damage | `SsPlayer.OnDamagedAt(attacker, damage, type, position, force, hitGroup)` (:424); `IDamageRule`/`DamageContext` (`GameRulesDamage.cs:30,71`); `IPlayerDeathHook`/`PlayerDeath` (`PlayerDeaths.cs:12,21`); `IRespawnGate` | `src/server/managed/` |
| Hooks and DI | `IGameLifecycle` (`OnLevelInitPreEntity/PostEntity`, shutdown; `GameLifecycle.cs:64`), `IFrameLifecycle` (`OnPreThink/OnThink/OnPostThink/OnPreClientUpdate`; `FrameLifecycle.cs:57`), `IHooks<T>` (`CoreServices.cs:364`), `[SideService]`, `ISideServiceRegistrar`, `ISideServiceRegistry.AddHooks<T>` (`src/shared/managed/SideServices.cs`), `IEngineFrame.TickCount()` (`EngineAreas.Frame.cs:38`) | |
| Random | `IUniformRandom.RandomFloat/RandomInt` | `src/shared/interop/UniformRandomStream.cs:24` |
| Game events | `PlayerDeathArgs`, `PlayerConnectClientArgs(... IsBot)` | `src/shared/managed/GameEvents.cs` |
| Movement constants | `sv_stepsize` 18 (`MoveVars.cs:250`), `StockJumpHeight` 21 (`Movement.cs:504`), hulls `MoveConstantDefaults.Stock` (`SsPlayer.ShadowHulls` :193), tick 0.015 s (`Movement.cs:3566`), `MaskPlayerSolid` (`Movement.cs:585`), ladders `MovementUseableLadders.cs` | `src/shared/interop/` |
| Analyzers | mods: SS0010–SS0013 (`ModCoreAccessAnalyzer.cs`: no static fields, no events, no `Engine`/`EngineServices`/process statics) for the `SourceSharpModGated` list (`Directory.Build.props:72`); SS0001 statics; SS0030 interface shape | `src/analyzers/` |
| Reference facts | `LoadedAssemblyTests.EveryScannedAssemblyReferencesTheAbi` (`src/test/server/LoadedAssemblyTests.cs:80`) is the `GetReferencedAssemblies` precedent | |
| Native census | `tools/native-symbols` compares the build with `docs/native-symbols.tsv` (4,406 rows; module, source, function) and is a routine check (`tools/checks.tsv:37`) | |
| Dev API + web UI | `DebugApiServer` routes (`/map/geometry`, `/entities`, `/events`, `/counters`, `/player/aim`, …; `src/debug_api/DebugApiServer.cs:1069,1335`), `IDebugServerHooks` (log, build, catalog, status, world, counter groups; `src/debug_api/interfaces/IDebugServerHooks.cs`), web UI map tab with a hand-written WebGL wireframe renderer (`src/webui/src/map/viewport/renderer.ts`), graph pane, inspector; `tools/debug-api` subcommands | |
| Client UI toolkit | `UiScreen` screens in `src/client/ui/screens/` built by DI from data interfaces (`src/client/interface/Ui/UiSources.cs`; a mod's interfaces live in its UI assembly, its adapters in its client assembly — `src/tf2_descent/interface/DescentUiSources.cs`, `IDescentSheetActions.Stage/Apply/Reset` :214-218 is the point-spend precedent, with golden `charsheet-mid-spend-l18` in `src/test/client/Ui/UiGoldenTests.cs:41`); parts: `ui.Dialog`, `ui.FormGrid`, `ui.Tabs`, `ui.VirtualList`, `ui.Meter`, `ui.Button`, forms with `ui.Slider(key, value, min, max, step)` (`src/client/ui/toolkit/Forms/UiFormWidgets.cs:17`), `ui.Choice`, `ui.EditText`; menus open by name (`cs_ui_open scoreboard|teammenu|motd|console|serverbrowser|mouseoptions|keybindings`, `src/client/managed/Ui/UiRuntimeContract.cs:108`); the loop and goldens in `docs/ui/authoring.md` §2 and `.claude/skills/ui-screen` | |
| Client → engine commands | `InputHost.ClientCmdUnrestricted(string)` (`src/client/interface/Input/InputHost.cs:35`); the server browser's Connect button is the model (`src/client/ui/screens/ServerBrowser.cs:82`) | |
| Server → client data | networked entity state (`[NetState]`, `StandaloneNetStates.Discover`, `ServerModule.cs:232`; client classes via `IClientStandalones`, e.g. `ScoreboardUi` `src/client/managed/Ui/MenuSources.cs:14`); string tables (the MOTD's `InfoPanel`, `MenuSources.cs:204`); user messages (`[UserMessage]`, `src/shared/managed/UserMessages.cs`, `IUserMessageOutbox`/`IUserMessageDispatch`; stock ones are a few bytes, `Size = 13` at most) | |
| Client files | `EngineBaseFileSystem` (shared interop, both sides): `FileExists`, `ReadAll`, `Open(name, options, pathId)`, `Write`, `Close` (`src/shared/interop/EngineBaseFileSystem.cs:147-223`; the `BaseFileSystemVtbl` row carries `Write`, `tools/engine-forwarders:183`) | |
| Client input is managed | `ClientInputService.CreateMove` builds the usercmd in C# (`src/client/managed/Input/ClientInputService.cs:86`) | |
| In-game overlay | `IFwdDebugOverlay` (`src/shared/interop/EngineDebugOverlay.cs`, e.g. `TextAtPosition`) | |
| Offline PNG | `src/tools/UiPreview` renders with SkiaSharp (`SkiaBackend.cs`); `src/tools/StockAb` compares shots | |
| Test legs | `MANAGED_TEST_LEGS` (`Makefile:867`): managed, managed-server, managed-client, tf2_descent, tf2; each a `dotnet test` of a built DLL with `tools/leg-floor`; `TF2.Tests.csproj` is the mod-leg model (`OutputPath bin/$(Config)/tf2-tests`) | |
| Test support | `src/test/support/TestSides.cs` (`TestSides.Create`), `server/TestEngines.cs`, `DefaultForwarders.cs`, `ShimAreaDefaults.g.cs`, `src/test/common/FakeShimRoot.cs`, `IlCallCensus.cs` | |
| Threads precedent | `src/tf2_descent/server/SdkThread.cs:26`, `src/debug_api/HttpSocketServer.cs:135` (`new Thread`, background, named) | |
| BSP readers (C#) | `src/debug_api/BspFile.cs` (entities, vertexes, faces, edges, surfedges, models), `src/mapgen/BspBrushContents.cs` (nodes, leafs, models, leafbrushes, brushes) | |
| Map tools (`../source-sdk-map-tools`, tip `83bbf57`, read-only) | `ssmap link <level.yaml>` writes `<map>.nav3d` beside the linked bsp (`docs/nav3d-format.md:59`, README:997-999; `-no-nav`/`-require-nav`, README:486): a 3D clearance grid (16 u voxels in 256 u cells) answering any agent box, per clip class, with floors, water/ladder flags, costs, **jump links up to `jumpHeight` 56 (a crouch jump) and 100 u reach** (format §9.2), dynamic obstacles (doors, movers, toggles, breakables, physics, props; format §10), points of interest, and a level id bound to worldspawn `ss_level_id` (format §12). Reader `Nav3dReader` in `src/SourceSharp.MapFormats/Nav/` (`Open`, `MatchesMap`, `FindLeaf`, `Neighbours`, `Standable`, `StepUp`, `Jumps`, `Component`, obstacle leaves; allocation-free after `Open`; format §14 is the mod-side sample). Builders in `src/SourceSharp.MapTools/Nav/`: `NavClearanceBuilder.Build(NavGeometry, region, settings)` (:67,77) over `NavGeometry.FromBsp(BspData, modelBounds)` (`NavGeometry.cs:114-117`, brushes from the bsp via `NavBrush.FromBspIndexed`, `src/SourceSharp.MapFormats/Nav/NavBrush.cs:289`, obstacles and ladders from the entity lump) — **the builder already takes a compiled bsp's brushes**. `ssmap nav <map.nav3d \| level.yaml> [--obj] [--floor] [--agent]` prints and exports a navigation (`NavCommand.cs:32-33`). | |
| `ss_sandbox` | a generated VMF (`make sandbox` → `src/mapgen` → `game/mod_test/maps/ss_sandbox.vmf`, `Makefile:563-564`) compiled per tree by `make map MAP=ss_sandbox` through `ssmap all` (`Makefile:640-652`; `MAPTOOLS_DIR` beside this repo, :526-540); bsp only, never copied between trees | |
| Live gate | `tools/live-gate` `STEPS` (:9352): join, move, jump, shoot, damage, pickup, …, second-client, map-reload, map-change | |

### 1.2 What is missing (each is "new" below)

- **Bot creation.** `IVEngineServer::CreateFakeClient` and `CreateFakeClientEx`
  are stubbed in the vendor header (`vendor/shared/public/eiface.h:211,385`
  `unused_…`; also `unused_SetFakeClientConVarValue` :295) by
  `tools/vendor-strip --stub`. No FORWARD row (`grep FakeClient
  src/server/interop/ServerForwarders.g.cs src/abi/SharedForwarders.g.cs`:
  0 hits), no shim row, nothing on `IEnginePlayers`
  (`src/shared/interface/EngineAreas.Players.cs`). Stage 5's "check
  `IEnginePlayers` for a bot-add call" finds none. The live gate's
  second-client step and `make join` use a second game process. §3.1.
- **Running a bot's commands needs no native change** (corrected from the
  first draft, which planned a shim row): the run loop is managed
  (`PlayerCommandQueue.Run`, §1.1); only its entry from the frame is native.
  A managed caller can run a bot's queue itself (§3.2).
- **Nav data for the maps we have.** No Valve `.nav` anywhere
  (`hl2mp_pak_dir.vpk` of Source SDK Base 2013 Multiplayer has 0 `.nav`
  entries; the HL2DM install here has no `maps/` on disk; `dm_lockdown.bsp`'s
  pakfile has none), and nothing managed reads one; the stock 2025 HL2MP
  bots need `TheNavMesh` (`hl2mp_bot_manager.cpp:196`). The nav source is
  map-tools' `.nav3d` (ruling 2026-11-01), but **no map in this repo has one
  today**: `ssmap link` is the only writer (README:997; `MapCompiler.cs`,
  the `vbsp`/`all` path, has no nav output — `grep -i nav3d` is empty), and
  `ssmap nav` takes a `.nav3d` or a `level.yaml`, not a bsp
  (`NavCommand.cs:32-33`). dm_lockdown is a stock Valve-compiled bsp with no
  VMF anywhere on this machine and no `.nav3d`; `ss_sandbox` is a VMF compiled
  through `ssmap all`, so it has none either. The builder already reads a
  compiled bsp's brushes (`NavGeometry.FromBsp`), so the gap is one
  command and one binding field: §6.4 lists the map-tools items, approved
  by the user on 2026-11-01.
- **The map-tools reader is not referenced here.** Nothing in this repo or
  its branches references `SourceSharp.MapFormats` or `Nav3dReader`
  (`git log --all -S"SourceSharp.MapFormats"` finds only this plan's
  commit and the repo's first); the `host-maptools*` worktrees are
  map-tools clones. The README (:141, format §14) says "the mod references
  this assembly" and the assembly has no dependencies, but names no package
  or path. §6.1 plans the reference.
- **A dev-API route hook for a mod.** `IDebugServerHooks` is a fixed set of
  core providers; a mod cannot add routes today. §7.4.
- **A create-server screen.** None on main: the managed menus are the seven
  `cs_ui_open` names above; "Create Server" is still the engine's GameUI
  dialog (`src/client/ui/host/UiRuntime.cs:276`: "GameUI's windows and the
  HUD are not the viewport's"), and `plan_client_ui.md:399` lists "C4's
  GameUI dialogs (options, create server, player list)" as forms to come.
  The TF2 lane (`../ss-tf2`, off main) has class/build/disguise menus and
  no create-server screen either. §3.5 plans the smallest one that fits.
- **A map list.** Enumerating `maps/*.bsp` needs `IBaseFileSystem`
  `FindFirst/FindNext`, which are not forwarded; §3.5 takes a typed map name
  checked with `FileExists` instead, and leaves the list for later.
- **Appendix B's "no `SourceSharp.Abi` reference" has a consequence here:**
  `Vector`, `EntityHandle` and `UserCmd` live in `SourceSharp.Abi`
  (`src/abi/Entity.cs:40,154`, `src/abi/UserCmd.cs`). The core therefore
  defines its own primitives (§1.3), and the binding translates.
- **No MapForge, no room graph, no cell visibility table** (B.3 assumes them).
  PVS and traces replace the visibility table; recipient filters replace
  path-distance hearing (§4.2, a deliberate change: it is what a client gets).
- **No human reference recordings.** Nothing records a human's usercmd
  stream today; §3.4 adds a core hook and the recorder captures it.

### 1.3 Assemblies (all new)

| Project | Path | References | Role |
|---|---|---|---|
| `SourceSharp.Ai` | `src/ai/core/` | BCL only. **No `SourceSharp.Abi`, no `SourceSharp.Server`, no `Debug.Api.*`.** | The generic core: data types (`AiVector`, `ActorId`, `CellId`, events, snapshot, `PerceivedView`, `IntentCommand`), memory, predictors (position, intent, ammo), nav graph + flow fields + A*, behaviour-tree runtime, skills (`SkillProfile`, `SkillPool`, curves), the human motion model (§3.4), the brain, the worker pool and inline transport, recorder/replayer, `EditHistory` (§3.5). Pure, allocation-free in steady state. Referenced by both sides (it is BCL-only), so the client's editor and the server's `ai_bot_add` validate a profile with one class. |
| `SourceSharp.Ai.Hl2mp` | `src/ai/hl2mp/server/` | `SourceSharp.Ai`, `SourceSharp.Abi`, `SourceSharp.Server`, `Debug.Api.Server.Interfaces`, **`SourceSharp.MapFormats`** (map-tools' reader package, §6.1) | The HL2MP server binding: bot players, sense taps, perception builder, command applier, the `.nav3d` loader and graph derivation, skill presets, dev-API routes, the `ai_bot_*` commands. A mod assembly in `SourceSharpModGated` (SS0010–13 apply) and `SourceSharpStaticStateGated`. |
| `SourceSharp.Ai.Hl2mp.Client` | `src/ai/hl2mp/client/` | `SourceSharp.Ai`, `SourceSharp.Abi`, `SourceSharp.Client`, `SourceSharp.Ai.Hl2mp.Ui` | The client binding: `[SideService(Side.Client)]` adapters that feed the UI's data interfaces (profile store over `IFwdBaseFileSystem`, the create-server actions over `ClientCmdUnrestricted`). Mod-gated. |
| `SourceSharp.Ai.Hl2mp.Ui` | `src/ai/hl2mp/ui/` | `SourceSharp.Client.Ui.Toolkit` (as `TF2.Descent.Client.Ui`) | The screens (`CreateServer`, `BotEditor`; no in-game inspector, §7.2) and their data interfaces (`AiUiSources.cs`), samples and goldens. Listed in `mods.yaml` `assemblies.client_ui` (`src/mods/ModsConfig.cs:51`). |
| `SourceSharp.Ai.Tests` | `src/ai/tests/` | all above + `SourceSharp.TestSupport.Server` + `.Client` (aliased, as `TF2.Tests.csproj` does) | Its own leg `ai` (§8.1). |
| `SourceSharp.Ai.Replay` | `src/tools/AiReplay/` | `SourceSharp.Ai`, SkiaSharp (as `UiPreview`) | Offline: replay a recording, render PNG frames, compute the human-vs-bot distributions (§3.4.4), assert golden images (§7). |

No `SourceSharp.Ai.Interface` project: the core's public types are already
data-only and behaviour-free by construction, and nothing reloads across a
context boundary here. UI types live in the UI assembly, never in a
`*.Interface` assembly (CLAUDE.md).

Wiring: `bin/debug/mods.yaml` `mods.test.assemblies` becomes `server:
[SourceSharp.Server, SourceSharp.Ai.Hl2mp]`, `client: [SourceSharp.Client,
SourceSharp.Ai.Hl2mp.Client]`, `client_ui: [SourceSharp.Ai.Hl2mp.Ui]` (a mod
restates each list). Listing is the registration: `[SideService]` classes are
scanned; hook interfaces the binding defines are registered by an
`ISideServiceRegistrar` with `AddHooks<T>`. TF2 later lists its own binding
assemblies; the core is untouched by that (gate in §9 Phase 1: the core has
no string, type or constant naming HL2MP).

Generic vs HL2MP-specific, drawn now so TF2 needs no rework:

| Generic (core) | HL2MP-specific (bindings) |
|---|---|
| Event, snapshot and command types; `PerceivedView`; memory, decay, predictors (position, intent, ammo); nav graph, flow fields, clearance classes; BT runtime and node library; skills, pool, profiles, history, curves; human motion model; worker pool, inline transport; recorder/replay; distribution metrics | Which entities are opponents, items, hazards; the weapon table (clip, cadence, reload length, ranges, projectile speeds); the HL2MP behaviour trees; the `.nav3d` loader and the player-hull graph derived from it (stand/crouch boxes, jump vs crouch-jump by HL2MP's movement numbers); sense taps on HL2MP's sound/damage/animation paths; `UserCmd` encoding of an intent; presets; which map entities seed the graph; the three screens |

## 2. Architecture (Appendix B, mapped onto this repo)

### 2.1 One tick

```
 main thread, tick N (IFrameLifecycle)                       worker pool (1..n threads)
 ─────────────────────────────────────────────────────       ──────────────────────────────
 OnPreThink   APPLY: read intent slots + one-shot queue   ◀── slots (latest per bot) + ring
              validate (ActorId serial, seq, expiry,
              alive, not observer) → motion model →
              one UserCmd per bot → PlayerCommandQueue
              .Queue → IPlayerCommandRunner.RunQueued
              (the managed loop, §3.2: the bot's command
              runs exactly as a client's)
 OnPostThink  SENSE: taps already pushed sound/damage/
              gameplay events this tick; vision pass
              (cone → PVS → trace budget) → sight events
              PUBLISH snapshot N into the ring (latest   ───▶ a BrainStep(bot, N) job for each
              wins for readers; ring keeps 8) + events        bot whose decide tick is N:
              enqueue jobs; never wait                         remember → predict → decide →
                                                               path → steer → write intent
                                                               "from N" into the bot's slot
```

Steady state a bot acts on N+1 on what was true at N: 15 ms, below any
reaction time in §10.

### 2.2 Inputs

**Events** (SPSC ring per worker fan-in, never dropped; on overflow the
producer increments a counter the gate reads, and does not overwrite). Core
types, HL2MP values:

| family | event | produced by (binding) |
|---|---|---|
| sound | `SoundHeard { bot, kind: Gunfire/Reload/Explosion/Footstep/Pain/Death/Pickup/Door/Physics, pos, loudness, sourceActor?, weaponKind?, tick }` | the tap on `IWeaponSounds.Emit` (fire and the both-sides reload sounds), the step-sound bridge, the explosion/pickup/door emits — **only for bots in the sound's recipient set** (§4.2) |
| sight | `SightGained { bot, target, pos, vel, visibleFraction, tick }`, `SightLost { bot, target, lastPos, lastVel, tick }`, `SeenFire { bot, shooter, weaponKind, tick }`, `SeenReload { bot, actor, phase: Start/Loop/End, tick }` (only while the actor is sighted, §4.5) | the main-thread vision pass (§4.1) and the animation-event tap |
| hurt | `Damaged { bot, attacker?, amount, dirFromBot, type, tick }`, `Killed { bot, attacker?, tick }`, `AttackerSeenKill { bot, victim, attacker }` (only if the bot saw it) | `OnDamagedAt` tap, `IPlayerDeathHook` |
| self | `Spawned { bot, seed, skill }`, `Removed`, `Respawnable`, `Landed`, `Stuck`, `ClipEmpty`, `WeaponChanged`, `PickedUp { item }`, `CommandRejected { seq, why }` | the bot player, the applier |
| gameplay (HUD) | `ScoreboardChanged { rows: (actor, frags, deaths) }`, `MatchState` | `PlayerResource` (`src/server/managed/Entities/PlayerResource.cs`) |

**Snapshot** (a ring of the last 8 ticks; readers take the one for their
decide tick): per bot — origin, velocity, eye angles, health, armour,
clip/reserve per weapon, active weapon, grounded, ducking, on-ladder,
in-water; per *other* actor — origin, velocity, weapon model, animation
activity (what a client renders: reloading, crouched, firing), and only
readable while the bot holds sight (§4.3); **never health, clip or
reserve**. Per item spawn — position, kind, visible "available" flag only
when seen.

### 2.3 Memory (§5), decide/path/steer

Decide at 10 Hz per bot, at ticks where `(tick + slot) % 6 == 0`; every
threshold read from the skill parameters (§10), never a constant. Path: one
Dijkstra flow field per (objective cell, clearance class) over the nav graph,
rebuilt when the objective moves cells, owned by the requesting bot (no
shared mutable cache, §2.7); A* with funnel smoothing for the odd trip,
time-sliced ≤ 0.5 ms per bot per decide. Steer every snapshot: follow
smoothed corners, separation from other bots, strafe/range-keep per weapon
family, with everything expressed as an intent (§2.4), never a velocity.

### 2.4 Output: intents with a lifetime

```
IntentCommand { bot: ActorId, fromTick, seq, expiresTick (fromTick + 16 ≈ 240 ms),
  move  : Hold | Follow(corners[≤4], speed: Walk|Run|Sprint) | Strafe(dir) | Retreat(corners) | Jump | CrouchJump | Crouch(bool) | Pause(ticks),
  look  : Path | Point(p) | Actor(id, aimPoint: Body|Head, leadSeconds) | Glance(p, ticks) | CornerCheck(p),
  action: None | Fire(style: Tap|Burst|Spray) | AltFire | Reload | SelectWeapon(slot) | Use | (oneShotSeq),
  reason: DecisionReason { nodeId, utility, scoreboardTerm, ammoTerm, ... } }
```

The applier (binding, main thread) turns one intent into one `UserCmd` per
tick through the **motion model** (§3.4): it resolves `look: Actor(id)`
against the target's *current* snapshot only if the bot still has sight of
it this tick (else against the last intent-resolved point), runs the aim
state machine (reaction delay, flick or pursuit, drift, recoil error),
converts the corner into `ForwardMove/SideMove` in the bot's view frame,
sets `Buttons` (`IN_ATTACK/IN_ATTACK2/IN_JUMP/IN_DUCK/IN_USE/IN_RELOAD/IN_SPEED/IN_WALK`),
`WeaponSelect` (an entity index: the binding maps slot → the bot's own
inventory entry via `IEnginePlayers.GetWeaponEntity(player, slot)`, which is
the bot's own HUD knowledge), `Impulse` (flashlight only), `TickCount`,
`CommandNumber` monotonic per bot, `RandomSeed` from the bot's seeded stream.
Two channels: a latest-wins slot per bot (move/look) and a sequenced one-shot
queue (`Fire(Tap)` on a semi-auto weapon, `SelectWeapon`), each applied
exactly once. The applier trusts nothing: `ActorId` serial, newer `seq`, not
expired, player alive and not observer; refusals go back as
`CommandRejected` and a counter. `reason` is for the inspector only; the
applier ignores it.

### 2.5 Failure modes

Late pool: intents expire; bots finish their corners and hold; counted. A
step whose snapshot has left the ring is skipped and counted
(`ai.steps.skipped`), never run on a newer snapshot (§2.6). Bot died between
publish and apply: dropped, counted. GC: a brain step allocates nothing in
steady state (fact with `GC.GetAllocatedBytesForCurrentThread()` over 1,000
steps; pooled arrays sized at spawn). Lifecycle: the pool starts in
`OnLevelInitPostEntity` with the immutable nav graph, is drained, stopped and
**joined** in the `IGameLifecycle` stage that precedes entity teardown (read
`GameLifecycle.cs` before coding) before the graph is released; the gate
loads two maps and checks `/proc/<pid>/task` count returns to baseline.

### 2.6 Determinism, transports, recordings

`IAiTransport` has `PooledTransport` (§2.7) and `InlineTransport` (steps run
on the caller inside `OnPostThink`; convar `ai_sync 1`). A brain step is
`Brain.Step(botSeed, tick, snapshot[tick], events(sinceLastStep..tick)) →
intent`; the transport is only the hand-off, and the inputs of a step are
fixed by its decide tick, not by when a thread got to it. So the intent for
(bot, tick) is the same at 1 or 16 threads; only its arrival time varies.

`AiRecorder` writes the input streams (snapshots + events + seeds + skill
parameters + nav graph hash) and, per player, the **usercmd stream** (view
angles, moves, buttons, weapon select per tick: bots' and **humans'**, §3.4.4)
to `bin/<config>/mods/test/ai-recordings/<map>-<utc>.airec`; `AiReplayer`
feeds a recording to fresh brains and demands a byte-identical intent stream
(fact), inline and pooled, and **at 1, 2 and 4 worker threads** (fact). The
recording carries the skill parameters so a retune does not invalidate old
fixtures silently: a mismatch names the parameter hash.

### 2.7 The worker pool (ruling 2026-11-01: one or more threads, never the main game thread)

`AiWorkerPool(threads)`, `ai_threads` default `min(4, ProcessorCount − 1)`,
minimum 1; one pool per server process. Jobs:

| job | runs on | reads | writes |
|---|---|---|---|
| `BrainStep(bot, tick)` | a worker | the tick's snapshot (immutable), the bot's event range, the bot's own blackboard, the immutable `NavGraph`/`MapKnowledge`, the bot's own flow-field cache | the bot's blackboard, the bot's intent slot, the bot's trace ring |
| `FlowFieldBuild(bot, objective, class)` | a worker, before the step that needs it, or inside it | `NavGraph` | the bot's own cache (ring of 16) |
| `DriveStep(bot, tick)` (ruling 2026-11-03: "Bot logic should be on the ai thread pool not main thread") | a worker, in the bot's own lane (`BotDriveLanes`), one at a time | the bot's facts as main read them, the brain's newest intent, its lane's copy of the obstacles, the immutable graph | the lane's `BrainDriver` and followers (their fields included), and a result taken back as a value |
| `NavLoad` + `GraphDerive` | the `.nav3d` read on the main thread at `OnLevelInitPostEntity` (a file read, no engine); the graph derivation (§6.2) as a pool job, after which the pool's brains start | the file bytes, `MapKnowledge` | the immutable `NavGraph` |
| `NavValidate` (debug/test only, §6.3) | **the main thread**: it spot-checks the loaded nav against the live world with engine hull traces, which are allowed only there | engine | a report |
| `Vision`, `SnapshotBuild`, `Apply` | the main thread (engine reads and the command queue), under the budget below | engine | events, snapshots, `UserCmd`s |

Rules that make the count irrelevant to the result: a bot's steps are
serialised (step N+1 cannot start before N completes); no mutable state is
shared between brains (each has its own blackboard, RNG stream seeded
`hash(matchSeed, botSlot)`, scratch arrays and flow-field cache; the shared
graph and map knowledge are immutable; SS0001 already forbids statics);
intents are merged into the slot array in **bot-slot order** by the
applier's read, never by completion order; the trace ring is per bot. HL2MP
has no team board; TF2's will be a per-step delta merged in slot order
between steps, not a shared structure.

#### 2.7.1 The drive step (ruling 2026-11-03)

A tick on the main thread: take each bot's newest finished drive step and submit
its command; run every bot's command as a player; read each bot's own facts, now
that its command has moved it, and hand its next step to its lane. So a step has
the rest of the frame, and the added latency of a movement decision is at most a
tick. `ai_sync 1` runs the same steps in the same order on the caller.

A lane is single-flight. A step not finished when a command is due leaves the bot
its last intent: a new usercmd, with its own number and tick (stock has a bot send
one a tick), steered afresh from where it stands, its press keys held as they were
(`BotCommandApplier.PressKeys`), so no jump, use, shot or reload comes of a repeat
and no one-shot goes. `Seq` numbers intents and is stamped when one is submitted; a
repeat submits nothing, so an intent still expires at its own tick (§2.4).

A breakable's line stays a main-thread trace: a step names the cell it wants a line
to, main traces it before the next step. Nothing reads a driver from the main thread:
results come back in the step's value, and a debug route reads a brain's route off
its follower only with no step on its way, otherwise a copy its step published.

#### 2.7.2 The main-thread budget (ruling 2026-11-03: "cap bot logic runtime on main thread, only burst into unused frame time")

What stays on the main thread (a bot's command run as a player, the senses' reads,
the hand-over) shares `MainThreadBudget`: a floor each frame (`ai_budget_floor_us`,
1000), plus the frame's unused time, charged in the thread's CPU time, since a thread
descheduled in a bot's turn has not spent the bots' budget. `ai_budget 0` and
`ai_sync 1` have no cap, and still measure.

**Off by default (`ai_budget 0`), 2026-11-03.** Trials did not show it improving frames.
16 bots, fps_max 250, floor 1000, frame p99 off and on: 15.1/12.8, 4.1/26.5, 8.3/26.3 ms,
at unequal load on a shared box. 5 bots, fps_max 250, floor 60, equal load: 4.3/15.6 ms,
unexplained, and bots moved in 4-tick bursts. No command is dropped, so a sustained load
cannot go below the cap: waiting only moves commands. Settle it on a quiet box before
turning it on.

**Unused time** is the frame target less a recent estimate of the frame's other work,
measured as the thread's CPU time from one frame's first tick to the next, less what
the bots charged, less the engine's idle spin. On a listen server the client's frame
runs on the same thread out of the server's sight, and this needs no hook into it: the
engine's sleep is off the CPU, and the 1.5 ms it spins on `pause` for the last of its
wait is taken off when the thread slept. A frame that did not sleep may have spun up to
2.5 ms that cannot be told from work; it is left in, against the bots. A frame that ran
past the target had nothing unused whatever its CPU time said, and the bots get the floor
alone for 30 frames after one, because a present blocked on the GPU reads as idle until
then. `fps_max 0` has no idle time: the floor. **A dedicated server** has no render to
protect: its target is the tick interval, and a bot waits only if the tick would not fit.

**A bot that does not fit waits, as a client whose packet came late.** Its command is
built on its tick and queued; the next run takes the batch, oldest first, each command
with its own number, tick and keys. `RunQueued` places the tick base for the count
(`AdjustPlayerTimeBase`, whose window is ±60 ms), so each command runs on the clock it
would have had, and `m_nSimulationTick`'s gate is taken only by the tick that runs. Lag
compensation does not rewind for a bot's shots (`IsBot`), and a bot as a target is
recorded by its simulation time, as a human whose packet came late is. A waiting bot is
not read: it has not moved. The bots go as a wheel, each tick starting from the first one
put off; a turn that has waited `ai_budget_wait_ticks` (3) runs regardless, over the cap,
counted (`ai.budget.forced`). No command is dropped, so a sustained load over the allowance
cannot be held under it: waiting moves a command to a frame with room, and saves a waiting
bot's reads and looks, but the commands of every tick still run.

**The senses share it, and what a bot perceives keeps §4.1's rule.** Actor reads run
every tick. A bot's look (its view, the cone, the PVS, its pairs' lines) rotates, within
the bound, and until then its pairs keep their last answer, which is exactly §4.1's rule
for a pair the trace budget did not serve. A look not made gives no sight: a pair never
traced is never clear, and recognition starts only from a real line (`VisionPassTests`).
Staleness: at most `ai_budget_wait_ticks` ticks between looks (45 ms at 3), and lines no
fewer than serve every pair within that many of its looks: the worst case, every pair
waiting and the frame full, is (B+1)² ticks, 240 ms at 3, where unbudgeted 16 bots already
wait 37 ticks on `ai_vision_traces_per_tick`. A held answer can only delay a sight or hold
one that long past a wall, both under `LostSightSeconds` (500 ms), which already shows a
bot a hidden target's true place while it is losing sight. No new information reaches a
brain, and `PerceivedView`'s census is unchanged.

A brain reads a view at its decide tick and no other, so a bot's HUD and holdings are read
then, unless a recording or `ai_think_log` wants every tick: a saving at any budget.

## 3. The action boundary: a bot is a client

### 3.1 Creating a bot player: generated forwarder rows (ruling 2026-11-01: "can expose native methods to managed code to make bots work")

Stock: `NextBotCreatePlayerBot<T>` (`…valve/src/game/server/NextBot/Player/NextBotPlayer.h:36`)
calls `engine->CreateFakeClientEx(name, bReportFakeClient)` (:51); the engine
allocates the client slot, sets `FL_FAKECLIENT` (`vendor/shared/public/const.h:86`)
and calls `ClientPutInServer`, which is how the player entity is made;
`hl2mp_bot.cpp:223` and `hl2mp_bot_manager.cpp:302` use it.

**Search for a managed route (ruling 2026-11-01, "100 % managed").**
Nothing managed can allocate an engine client slot: `IEnginePlayers`
(`src/shared/interface/EngineAreas.Players.cs`) has no add; the generated
forwarders have no `FakeClient` slot (§1.2); the live gate's second-client
step and `make join` (`Makefile:502`) start a second game process; the engine
owns the slot table. A player that is not an engine client is not a player
(no slot, no scoreboard row, no kill feed, no netcode), which breaks
constraint 1 of §0.

**The native surface, ruled accepted** (hand-written C++: **none**; every
row generated by `tools/engine-forwarders` from the header, append-only at
the END of the `EngineServerVtbl` row (`tools/engine-forwarders:234`, side
`server`), `--write` from the farm, `tools/native-symbols --write` in the
same commit; never a hand-written shim, never a free `SourceSharp_*`
function). Each row, with its use on the bot path:

| row (all `FORWARD`, `EngineServerVtbl`) | vendor declaration | use |
|---|---|---|
| `CreateFakeClientEx(const char *netname, bool bReportFakeClient)` → `edict_t*` | restored from `unused_CreateFakeClientEx` at `vendor/shared/public/eiface.h:385` (same slot, layout unchanged — `tools/vendor-layout` proves it; `"CreateFakeClientEx"` added to `KEEP` in `tools/vendor-strip:59`; memory `vendor-headers-editable`) | the engine's only client-slot allocator; it sets `FL_FAKECLIENT` and calls `ClientPutInServer` itself (stock `NextBotPlayer.h:47-51`) |
| `IndexOfEdict(const edict_t*)` → `int` | already declared (`eiface.h:116`), not yet forwarded | the returned edict's entity index, so the pending-name claim (step 2 below) is by index, not by scanning `PEntityOfEntIndex` |
| `SetFakeClientConVarValue(edict_t*, const char *cvar, const char *value)` | restored from `unused_SetFakeClientConVarValue` at `eiface.h:295`; `KEEP` row | a fake client has no client convars; stock HL2MP bots set `cl_playermodel` and `name` this way (`hl2mp_bot.cpp:256-257`, `hl2mp_bot_manager.cpp:336-337`), and our server reads `cl_playermodel` through the forwarded `GetClientConVarValue` (`src/server/managed/PlayerNames.cs:24`; `cl_defaultweapon`, `SpawnWeapon.cs:40`) — without the row every bot has an empty model and no default weapon |

Re-checked and **not** needed: the put-in-server path (the engine calls
`ClientPutInServer`; `OnClientPutInServer` is already a managed table row,
`managed-interfaces.tsv:59`); kick (`ServerCommand`, forwarded);
`GetClientConVarValue` (forwarded); `LockNetworkStringTables`
(`eiface.h:208`, stubbed) — stock's `CreateFakeClient` callers do not lock
(`tf_bot_temp.cpp:337`, `NextBotPlayer.h:51`), so neither do we; if a live
run shows a string-table refusal on bot add, that row joins the list the
same way, generated, in its own commit. The headless-client alternative of
the first draft is dropped (§12.4).

After the rows exist, everything is managed:After the slot exists, everything is managed:

1. **Wrapper:** `EngineServer.CreateFakeClient(string name) → int entIndex`
   in `Server.Interop`, exposed to the binding as a new generic core service
   `IBotPlayers.Add(name) → EntityHandle` in `SourceSharp.Server` (mods reach
   the core only by injection; the core gets the service first, with its own
   fact).
2. **Join flow:** the engine's `ClientPutInServer` reaches
   `ServerModule.OnClientPutInServer` and `OnStandaloneCreate("player")` as
   for a human; `IBotPlayers` records the pending name and claims the handle
   on put-in-server (NextBot's `s_PlayerEdict` trick, in managed).
   `PlayerConnectClientArgs.IsBot` already exists. A fact proves the bot
   player carries `FL_FAKECLIENT` through the existing entity flag read, and
   that `RegisterClientMessage` tolerates it (`shell_gameclients.cpp:119`).
3. **Convars for the fake client:** `IBotPlayers.Add` sets `name`,
   `cl_playermodel` (from the profile's model choice or the HL2MP default
   list) and `cl_defaultweapon` through `SetFakeClientConVarValue` right
   after the slot exists, as stock does; a fact reads them back through
   `GetClientConVarValue`.
4. **Console:** `[ConCommand] ai_bot_add <name> [easy|medium|hard|expert |
   profile=<name> | skills=a,b,c,d,e,f,g,h,i,j]`, `ai_bot_kick <name>`,
   `ai_bot_count`, `ai_bot_roster` (§3.5). Managed console commands are
   allowed (memory `managed-console-commands-allowed`). `-hushsteam +sv_lan 1`
   launches need no Steam identity for a fake client. Kick: the engine's
   `ServerCommand("kickid …")` is already a FORWARD slot.

### 3.2 Running a bot's command: the managed loop, no native change

The engine never calls `ProcessUsercmds` for a fake client, so native's
`m_nPendingCmds` stays 0 and `RunQueuedCommands` does nothing for a bot
(`shell_standalone_player.cpp:306-330`: it checks `m_nSimulationTick`,
saves `curtime`/`frametime`, crosses to `PlayerRunCommands`, restores them).
That gate is only the native entry into a loop that is already managed
(`PlayerCommandQueue.Run`, `PlayerCommandQueue.cs:417`; its stages reach the
engine through the existing rows `PlayerCommandBegin/View/Finish`), so a
bot skips it:

1. New generic core service `IPlayerCommandRunner` in `SourceSharp.Server`
   (own fact): `RunQueued(EntityHandle player)` = what
   `PlayerCommandsBinding.PlayerRunCommands` does
   (`PlayerCommandsBinding.cs:85-93`: `ServerPlayerCommands.AdjustTickBase`
   then `PlayerCommandQueue.Run` with the module sink), with the managed
   queue's own count as `nativeCount`, and the frame's `curtime`/`frametime`
   restored afterwards as the native batch restored them (a fact reads them
   before and after through `IEngineFrame`).
2. The applier queues the bot's one `DecodedUserCmd` (`WeaponSubtype` 0,
   `RandomSeed` from the bot's stream) through `PlayerCommandQueue.Queue`
   and calls `RunQueued` from the binding's `IFrameLifecycle.OnPreThink`,
   at the frame position where native runs humans' queues (`shell_frame.cpp:72`
   is called from the frame's standalone stage; the fact in step 3 pins
   that a bot's command and a human's run in the same frame stage order).
3. Everything downstream is the human path: movement (`Movement.cs`,
   including `MaxMoveMagnitude` clamping and the usercmd move-magnitude
   convar), `PlayerUse`, `Arsenal.OnPlayerCommand` (fire/reload/select),
   impulses, step sounds. A fact proves it by running the same recorded
   human command through `RunQueued` for a bot and through
   `PlayerRunCommands` for a human and diffing `PlayerCommandQueue.Counters()`
   and the movement result.

### 3.3 What is forbidden, and how it is held

- The applier writes only `UserCmd` fields. It never calls
  `IEnginePlayers.PlaceAtSpawn`, `PlayerSnapEyeAngles`, any `ScriptedEntity`
  setter, `/player/teleport`, or `ent_fire`. Fact: an IL census over
  `SourceSharp.Ai.Hl2mp` (`src/test/common/IlCallCensus.cs` is the precedent)
  allows exactly the listed calls into `SourceSharp.Server` and the rows
  named in this plan; any other callee is red.
- **Zero hand-written native code** (ruling 2026-11-01; exposure only by
  generated rows). Fact: `git diff --stat <plan base>..HEAD --
  src/server/native src/client/native src/shared/native src/fwd/native`
  is empty for every AI commit except the generated-rows commit of §3.1,
  whose diff is exactly the files `tools/engine-forwarders --write`
  regenerates; and the `docs/native-symbols.tsv` diff over the lane is
  **exactly** the generated forwarder symbols of the three §3.1 rows
  (`CreateFakeClientEx`, `IndexOfEdict`, `SetFakeClientConVarValue`, as the
  tool names them), listed in the fact as an allow-list, and nothing else.
  Mutant: any other native symbol added (a one-line function in a server
  `.cpp`, or a fourth row) turns `tools/native-symbols`
  (`tools/checks.tsv:37`) and this fact red.
- View angles move as a human's do (ruling 2026-11-01: "as fast as a human
  would, ± by skill"; expanded into the motion model of §3.4): a flick has
  a peak angular speed, an acceleration and deceleration, and an
  overshoot/settle, not a constant-rate turn. The parameters come from the
  skill curves (§10) inside a human envelope: peak 300–900°/s, easy to
  expert, the cap enforced by the applier whatever the curve says. Facts:
  from a `look: Point` 180° away, no tick's yaw delta exceeds
  `peak × 0.015`; the time to settle within 2° rises monotonically as skill
  falls; a curve outside the envelope is clamped (mutant: remove the clamp
  → red).
- Aim is resolved on the main thread **only against targets the bot has sight
  of this tick** (§4.3); a `look: Actor` for an unseen actor resolves to the
  memory's predicted point from the intent, not the truth.

### 3.4 The human motion model (ruling 2026-11-01: "feel human, no spin bots, no always-quick snapping")

Lives in the core (`HumanMotion`, pure, per bot, seeded), driven by the
applier each tick; every number below is a skill-curve parameter (§10) and
every rule has a fact (§8.2). Speed and acceleration of the body come from
the real movement code (it is a usercmd): no extra rules there.

**3.4.1 Aim.**

- *Reaction delay* `reactionMs` (skill) before any aim starts on a new
  target or a new stimulus; no shot on the first tick of recognition.
- *Flick* (new target): a ballistic move whose duration follows Fitts' law,
  `t = a + b·log2(1 + D/W)` with `D` the angular distance and `W` the
  target's angular size, so peak speed scales with distance; an
  undershoot/overshoot of `flickOvershootPct` (skill, signed, random per
  flick), then a slower corrective phase at ≤ 1/3 of the flick's peak; the
  per-tick delta never exceeds `turnPeakDegPerSec × 0.015`, and
  `turnPeakDegPerSec` is capped by the envelope whatever the curve says.
- *Pursuit* (tracking a sighted moving target): a smooth follow with lag
  `trackingLagMs` and an error proportional to the target's angular speed
  (`pursuitGainErr`), so a fast strafer is harder to hold.
- *Drift and noise*: a low-frequency wander (`driftAmpDeg`, 0.3–1.5 Hz) and
  per-tick noise (`aimNoiseDeg`); the crosshair is never perfectly still nor
  perfectly on target.
- *Recoil*: the bot compensates a fraction `recoilControl` of the weapon's
  view punch, with lag; the rest stays.
- *Crosshair placement*: while moving with nobody in sight, the look target
  is head height toward where an enemy is expected — the next corner on the
  path, a door, the arg-max cell of a prediction (§5.3) — so a good bot
  needs small corrections, not snaps; `placementSkill` scales how well.
- *A height it settles on* (ruling 2026-11-03: "Bots default aim should be around shoulders thus
  crouching requires re aiming"). A gun aims at `AimPoint.Shoulder`, a world height the crosshair is
  kept at (`AimHeightHold`, core, pure), not the model's centre tracked exactly. Stairs and slopes it
  follows (within 14 u, 0.1 s). A body that leaves that height, by a crouch, a stand or a jump, is a
  stimulus: the height stays put for seeing it and reacting to it (`recognizeSeconds + reactionMs`,
  a streak's own, at least 0.25 s; a body back within 7 u by then asks for nothing), then a Fitts-long
  minimum-jerk move, past or short by `flickOvershootPct`, and it settles. Only the height: across
  the body the pursuit goes on, and the hands go on firing, so the shots between go over a crouched
  head. A new engagement starts at a standing person's shoulders whatever it sees, so someone found
  crouched costs a re-aim too. The body's rise is no lead. The heights are data per stance
  (`Hl2mpAimHeights`, from `cs_sv_model_heights`, idle, on Combine Super Soldier, Police, male_07 and
  female_06 in both stances and five bots' models standing): shoulder 50 standing and 32 crouched (the upper arms' joints run 50 to 57 and 36.1 to 36.8: the low end, since at
  the joints' 54 half a crosshair's wander passed over a shoulder and beside the head, §12.3), chest 48 and 24, head 61 and 41. `aimRise` (Accuracy, level) lifts a gun's point a little for a good hand: 0 at Medium's level, 2 u at Hard's; Hard's `aimErrorDeg` stays. A bot sees the crouch by what other
  clients are sent, FL_DUCKING (`IPlayerStances`), on which their animation turns; the eye it read before
  leads that by up to 0.2 s on the way down. **What a higher point does:** a head's hitbox runs about 54 to 68 u
  standing and 33 to 48 u crouched, so the point is just under it, and a head is 3 times the
  damage (`sk_player_head`): §12.3 reads damage as well as hit rate. A rocket, a frag and a SLAM stay at
  the chest, where a miss still lands by the body, and a swing at the chest as ever. Lead is across
  the body, and its time of flight moves by nothing a height changes. The Sniper's head shot
  (TF2) is `AimPoint.Head` and a binding's own heights: nothing here stands in its way. Prefire,
  pre-aim and a chase's look are at a standing shoulder's height (`PlaceHeight`): they remember no
  stance, so someone crouched there can be missed.
- *Only perceived targets*: aim resolves only against sighted actors or the
  memory's predicted point; the type makes anything else unreachable (§4.3).
- *Turns*: no 180° snap unless reacting to damage from behind (`Damaged`
  with `dirFromBot` behind), and then still a flick with the envelope; a
  sound behind produces a glance, not a snap.

**3.4.2 Shooting.**

- Style by weapon and range: `Tap` (pistol, 357, crossbow, RPG; and SMG1/AR2
  past `tapBeyond` units), `Burst` (SMG1/AR2 mid, `burstLength` rounds,
  pauses of `burstPauseMs`), `Spray` (SMG1/AR2/shotgun close). The
  cadence respects the weapon's own refire (the usercmd's buttons; the
  weapon code enforces the rest).
- Fire-control: no fire before recognition + reaction; `fireRangeGate`
  (Discipline) refuses shots beyond effective range at low skill less
  often.
- Lost target: firing stops after an overrun of `overrunShots` (1–3) at the
  last seen point, then the bot aims where it predicts the target went.
- Mistakes, scaled by skill: firing at where the target *was* while it
  moved (`staleAimPct`), missing while moving (`movingAimPenalty` added to
  the error while `ForwardMove|SideMove` ≠ 0), reloading in the open at low
  Cover.

**3.4.3 Movement.**

- The look is not locked to the path: `look: Path` holds the next corner at
  head height, with `Glance` intents at sounds and `CornerCheck` intents at
  the corners the path passes (frequency and duration by Alertness).
- Paths are smoothed: funnel over the cell corridor, then a Catmull-Rom
  pass at 0.5 cells, never a grid zigzag (fact: heading changes along a
  straight corridor are ≤ 5°).
- Strafing is not periodic: a Poisson-timed direction change with mean
  `strafeMeanMs`, jittered ±40 %, and no change while mid-air.
- Hesitation: `Pause(ticks)` intents at doors and before peeking a corner
  (`hesitationPct`, lower with skill); `Walk` speed (`IN_WALK`) when
  sneaking (an ambush, a search near a predicted enemy).
- Jumps and crouch-jumps only on nav edges typed `Jump`/`CrouchJump`
  (§6.2), never for show.

**3.4.4 Measured against humans.**

A phase step (§9 Phase 5b) records **human reference sessions**: the user
plays dm_lockdown with `ai_record start`; the recorder captures every
player's usercmd stream (a new generic core hook `IPlayerCommandObserver.
OnCommand(player, in UserCmd, tick)` called from the module sink inside
`PlayerCommandQueue.Run`, so humans and bots are recorded by the same tap),
plus sight events for the human computed by the same vision pass (so
"time to acquire" has a reference stimulus). Storage: local only,
`bin/<config>/mods/test/ai-recordings/human/<utc>.airec`, outside git;
anonymised at write time (no names, no Steam ids, no chat: a per-session
random actor id). Reference sets are committed under
`src/ai/tests/recordings/human/` only when the user says so, and are the
user's own sessions on this box.

From human and bot recordings `SourceSharp.Ai.Replay metrics` computes, per
session and per actor, the distributions of:

| metric | definition |
|---|---|
| angular velocity | yaw/pitch speed per tick, and the peak per flick (a flick = a turn > 15° completed within 400 ms) |
| time to acquire | from `SightGained` (or the first `Damaged`) to the crosshair within 2° of the target |
| overshoot ratio | flick's extremum beyond the target over the flick's length |
| flick vs tracking share | ticks in flicks / ticks in pursuit while a target is sighted |
| turn-direction reversals | yaw sign changes per minute |
| view-vs-move divergence | angle between view yaw and velocity heading while moving |
| strafe interval | time between `SideMove` sign changes |
| shots per engagement | `IN_ATTACK` presses between `SightGained` and `SightLost` |
| reaction time | `SightGained` to the first `IN_ATTACK` or first aim movement toward the target |
| hit rate (ruling 2026-11-02) | hits over shots, overall, per weapon, and per range band (under 300, 300 to 800, over 800 u), with counts. A shot is one trigger pull (`IPlayerWeaponEventHook`'s `Fired`), a shotgun's pellets one shot; a hit is one victim hurt by the actor in one tick (`IPlayerHurtHook`), self-harm excluded, by the weapon in its hands, at the range then. A shot's band is the distance to the sighted actor nearest its crosshair within 30°; with none it is untargeted: overall and per weapon only. A hit by a weapon that fired no shot (a crowbar's swing is no `Fired`) stays on its line and out of the rates |

Gates: for each metric, the two-sample Kolmogorov–Smirnov statistic between
the bot's distribution (at the preset matching the human's apparent skill,
and at every preset for the envelope metrics) and the human reference is
below a threshold recorded in §12.3 (plan ceiling `D ≤ 0.25` until measured;
the reference must hold ≥ 500 flicks and ≥ 50 engagements, or the gate
refuses to run rather than pass). A **spin-bot detector** fact: no tick's
delta above the envelope; no sustained same-direction rotation > 360° within
1 s; snaps over 90° per minute ≤ the human ceiling (plan ceiling 6/min until
measured; §12.3). Mutants that must turn these red: remove the flick model
(aim snaps instantly); remove the reaction delay; lock the look to the path
direction.

**3.4.5 The jank score (ruling 2026-11-02).**

What makes a bot look wrong, as numbers, so a regression shows up and a fix
proves itself. `tools/ai-replay jank <recording.airec>...` (`AiJank`, core,
pure) prints per actor and in total, people by the same definitions where they
apply (a person has no leaves, so no flips):

| part | definition |
|---|---|
| stuck | s per alive minute: a 1 s window (66 ticks) whose every tick holds a move key, under 32 u net between its ends and under 96 u walked. Not a window in which `SideMove` changed sign with an opponent in sight (a fight's dodge) |
| turn backs | the same window with 96 u or more walked: the body went somewhere and came back. A U-turn at a run nets nothing over a second, and read as stuck until 2026-11-02; the two have different cures |
| wall bump | s per alive minute: a move key held at under 20 u/s for over 0.5 s (34 ticks), the whole run. Any move key, not only forward: a bot's wish is in its view's frame, so one backing into a wall holds no forward |
| decision flips | per alive minute, branch and leaf apart: A to B and back to A with B lasting at most 1 s, each return one flip; a death ends the sequence |
| in-sight not firing | ticks of no shot over ticks with an opponent seen in the held weapon's reach (`Hl2mpWeaponRanges`), by leaf, split at 400 u (the ruling: close-range firing comes first). A shot is a `ShotFired` or a press of attack and lasts the weapon's cadence. A person's weapon is the one they last fired |
| strafe interval, yaw reversals | §3.4.4's, from `AiMetrics.For`, not a copy |
| idle | s per alive minute: at least 1 s with no move key, no shot and the view within 2° of where the run began, the whole run (a bot's drift is no look) |

Speeds and progress come from the frames' origins: it is where the body went
that looks wrong. Each part names its ten worst places (a 128 u cell: mean
position, seconds or flips, the actors).

The headline is `sum(weight x part / full)`, `full` being what reads as plainly
wrong, not clamped: stuck 25/6 s/min, wall bump 10/6 s/min, branch flips 10/10
per min, leaf flips 10/20 per min, no shot under 400 u 20/0.5, no shot from
400 u 5/0.8, idle 10/12 s/min, yaw reversals over 120 per min 5/120, a median
strafe interval short of 300 ms 5/1 as a share of it, turn backs 10/6 s/min. The
parts are what matter. Goal jumps (the brain's walking goal moving 256 u or more
between decides) are reported and carry no weight. The per-leaf table adds the
stuck, turn-back, wall and idle seconds that fell under each leaf.

A recording names its leaves by the tree it carries (format 4's `DecisionTree`
record: an intent holds only a node's id, and ids move when a tree changes); one
that carries none uses this build's and says so.

The standard run is `make ai-jank [MINUTES=5]` (`tools/ai-scenario jank`):
dm_lockdown, four bots of one preset each (expert, hard, normal, easy) and a
scripted client (the listen client on seeded random keys), recorded and scored,
writing `bin/<config>/ai-jank/<utc>-<sha>.airec` and its report. The gate's step
is `ai-jank` (`tools/live-gate`, run by `tools/daily-gate`): two minutes, the
gate's bots, failing above `AI_JANK_BUDGET`, 60: half as much again as the worst
of 24.9, 38.8 and 25.3 at `cac6a9552`, since two minutes moves a lot pass to pass.

**Recoil** (2026-11-02, §12.1). Main's weapons kick the view: a bullet goes where the eye plus
the punch points, and a held SMG or AR2 climbs. A bot's shots kick as anyone's do, since they run
the same command path. A bot reads its own punch as its crosshair (`IEnginePlayers.GetPunch`) and
its hands deal with it as a person's do, at the applier, where the view and buttons are made:

- *Bursts.* `FireStyle.Burst` was a held key until now. Now the trigger stays down for
  `burstSeconds` (Discipline, a style curve, ±30 % from the hands' own stream, twice that inside
  close range, where a body is wide), then lets go for at least 0.1 s, until the crosshair is back
  within `recoilSettleDeg` (Discipline, a style curve) or 0.6 s have gone.
- *A semi-automatic waits.* The next press waits for the same settle, and for 0.05 s for each
  degree the kick went past it: a .357's 10° at a careful 1.5° is about 0.4 s more. A pistol's half a
  degree asks nothing.
- *Pulling down.* Through a burst the view's target moves against the punch by
  `recoilControl` (Accuracy, a level curve, 0.85 at the top, and at most 0.9 whatever a curve
  says): the rest of the climb stays. The pull goes through the view's own lag and turn limit. A
  single shot's kick is not pulled against: it comes back by itself and is waited for.

### 3.5 Adding bots: the create-server screen, presets, custom profiles (ruling 2026-11-01)

**Where bots are added.** On the server, always: `ai_bot_add` (§3.1.3) or
the roster convar at map start. The client's screen only produces commands.

**The screen.** None exists on main (§1.2), so the smallest one that fits:
`CreateServer`, a menu screen opened by `cs_ui_open createserver`
(and a `#SS_UI_CreateServer` entry wherever the core's menu list is
composed, `src/client/ui/host/UiComposition.cs`), built on `ui.Dialog` +
`ui.FormGrid` like `MouseOptions`:

- *Map*: an `EditText` defaulting to `dm_lockdown`, validated live by
  `IFwdBaseFileSystem.FileExists("maps/<name>.bsp", "GAME")` (a list waits on
  `FindFirst` rows, §1.2).
- *Max players*: `ui.Slider` 2–16, step 1.
- *Bots*: a count `ui.Slider` 0–15 (bounded by max players − 1) and the
  **difficulty slider** with three stops `#SS_UI_Bots_Easy / Medium / Hard`
  (`ui.Slider` with `step` 1 over 0..2, labelled by stop) mapping onto the
  presets `easy / normal / hard` of §10. **Expert** is not a stop: it is
  reachable only as a custom bot (load the built-in read-only "Expert"
  profile as a starting point; coordinator's suggestion, adopted).
- *Custom bots*: a list of named profiles (`ui.VirtualList`) with Add /
  Edit (opens `BotEditor`) / Remove, each row showing its spent points and
  style name.
- *Start* (primary): issues, through `InputHost.ClientCmdUnrestricted`
  (`src/client/interface/Input/InputHost.cs:35`), `maxplayers <n>`, then
  `ai_bot_roster "<spec>"`, then `map <name>`.

**The roster.** `ai_bot_roster` is a server `[ConVar]` (string) the binding
reads in `OnLevelInitPostEntity` and clears after use; its spec is a
semicolon list of `easy|normal|hard|expert` or `name=<n>:skills=a,b,…`. On
a listen server the client sets it before `map` (same process, same
console). A dedicated server sets it in `server.cfg` and names profiles
that are on **its** disk (`profile=<name>` → `cfg/ai/bots/<name>.json` in
the server's game dir); a client cannot upload a profile to a dedicated
server in v1, but an inline `skills=` spec works everywhere, including
rcon. A spec that overspends or exceeds a cap is **refused by the server**
with a console line naming the skill, whatever the UI did (fact).

**The custom editor** (`BotEditor`, a dialog page under `CreateServer`,
`UiPageStack`): ten rows (one per skill, §10) each with the skill's name, a
`ui.Meter` of its level, `−`/`+` buttons (shift-click ±5, as the Descent
sheet), the derived parameters beside it (aim error, reaction, …, from the
curves: the same numbers the inspector shows), a points-left plate (pool −
spent), the style name (top two skills), **Undo/Redo**, **Save**, **Save
as**, **Load**, **Revisions**. The action interface
(`IBotEditorActions.Stage/Undo/Redo/Save/Load/Restore`) follows
`IDescentSheetActions`; the model is the core's `SkillProfile` +
`EditHistory` (both pure; validation is one class on both sides).

**History** (interpretation stated, as asked): (1) **undo/redo** of point
edits while editing — a ring of 64 edits in `EditHistory`, pure, with
facts; (2) a **revision list per saved profile** — every Save appends a
revision (time, allocation, note), capped at 32 (oldest dropped), and
Restore makes the chosen revision current and records a new revision
"restored #n", so nothing is lost by restoring. No other reading fitted
"history + save and load" better; a global edit log across profiles is not
planned.

**Storage.** Client side, in the mod's game dir through
`IFwdBaseFileSystem.Open(path, "wb", "MOD")` + `Write` + `Close`
(`EngineBaseFileSystem.cs:204-223`; the forwarder row has `Write`; memory
`d6-and-file-handles-rulings` lifted the no-handles rule; the client
interop acquires the same shared `EngineBaseFileSystem`):
`cfg/ai/bots/<name>.json`, one file per profile, `<name>` restricted to
`[A-Za-z0-9_-]{1,32}` (refused otherwise, never path-joined). Format,
versioned:

```json
{ "format": 1, "name": "Deadeye", "pool": 60,
  "skills": { "accuracy": 8, "alertness": 7, "aggression": 6, "cover": 6, "tenacity": 6,
              "cunning": 6, "discipline": 7, "agility": 5, "nerve": 5, "headhunter": 4 },
  "revisions": [ { "at": "2026-11-01T10:00:00Z", "note": "first", "skills": { … } } ] }
```

`format` other than 1 is refused with the file named; an unknown skill
key, a level outside 0–10, or a sum above `pool` is refused on load (the
file is a hand-editable input and may be wrong); a `pool` other than the
current one is accepted only if the sum fits the current pool (a profile
from a smaller pool loads; one from a larger pool is refused). The
built-in presets are read-only profiles the store answers without a file.
`System.Text.Json` as `src/tf2_descent/rules/TF2DescentRules.cs` uses.

#### 3.5.1 A bot's name and its skill on the scoreboard (rulings 2026-11-01, §12.1)

**The label.** `IScoreboardTags` (core, `SourceSharp.Server`) gives any
player a short public label; the player resource networks it as twelve bytes
a row (`PlayerResourceNetState.Tag`, which moved `player_manager` from the
512-byte to the 1,024-byte declaration tier, 1,300 bytes with the engine
block); the scoreboard source carries it as `ScoreboardPlayer.Tag` and the
team table draws it beside the name, secondary (`Text.Label`, muted), with
a bot's ping column reading BOT as stock's does
(`hl2mpclientscoreboard.cpp:535`). The HL2MP binding sets it when it adds a
bot: "(Easy)", "(Medium)" for `normal`, "(Hard)", "(Expert)", or "(Custom N)".

**The name.** `BotNamer` (core, pure) over `BotNamePools` (data:
`game/mod_test/scripts/ai/hl2mp_bot_names.json`, read through
`IEngineFiles`): the trait is the skill whose level is furthest from the
pool's even spread (spent / skills), high when above it and low when below;
the bot's seed picks the first name and the entry; a name another bot holds
is re-drawn, and a numeral is the last resort; the name is cut to the
engine's `MAX_PLAYER_NAME_LENGTH` (32 with its NUL), the first name first.
A first name in use on the roster, benched bots included, or by a person, is passed over
while the pool of 41 has another. A name given to `ai_bot_add`, or taken since, gets a numeral
of ours ("Alyx 2"): nothing reaches the engine for it to make "(1)Alyx". `medium` is a
preset's word as `normal` is, any case.

#### 3.5.2 The roster: the server's wanted bots (rulings 2026-11-02, §12.1)

`Hl2mpRoster`, in the server process's memory, never on disk. Every bot of
`ai_bot_add` and `ai_bot_roster` joins it (the create-server window sets the
roster: its page runs `ai_bot_kick all` and `ai_bot_roster "<spec>"` before
the map); `ai_bot_kick <name|all>` takes a bot out of the game and off the
roster. An entry holds its name, its kind (preset, named custom or saved,
unnamed custom), its shape and current allocation, and its seed.

- **Map change.** The engine ends its fake clients with the level
  (`InactivateClients`). On the new level (`LevelStarted`), every entry comes
  back with its name, skills and seed; its opponent memory is new. A spec in
  `ai_bot_roster` is the roster from then on, so a server.cfg that sets the same
  spec each level holds the same bots: the Phase 5c path is this one, no second
  copy.
- **Free slots.** Bots in the game ≤ `maxplayers − humans − ai_bot_reserve_slots`
  (default 1, so a person can always connect: a full server refuses before game
  code sees it). A person is any engine client with a network channel (a bot has
  none), from its connect (`IClientInfo.Address`: the user id comes only with the
  player entity, found live), and a listen server counts its host before it
  connects. Over that, the **newest active** bot (highest place in the order
  added) is kicked at once, with a console line. Under it, the **oldest benched**
  comes back (first benched first; the order added breaks a tie; bots active
  when the level changed come first of all), not before **5 s (336 ticks) after
  the last bench**: the hysteresis, so a quick connect and drop costs one kick
  and one return. A person's count is read every 8 ticks.
- **Refusals.** A level with no nav refuses bots: they stay wanted, say so once
  and come back on the next level. A bot kicked from the console by another route
  (`kick`) is still wanted, so it comes back.
- **What it shows.** `ai_bot_count` prints every entry, active or benched with
  its reason, with the drawn levels; `/ai/bots` answers the same rows (slot -1
  benched); the web inspector's list disables a benched bot and titles each with
  its tag, style and levels.

### 3.6 Bot chat from a local model (user request 2026-11-02, off by default)

An optional local model writes short chat lines from what a bot knows and its
traits, and answers players. It runs outside the game process and the game
never waits for it. `ai_chat 0` is the default; while it is off no thread, no
connection and no work exists. Managed only, in the AI's assemblies; hand-written
native stays zero.

**Where the model runs.** A private ollama (`tools/ai-chat-model`: port 11435,
its own model directory) on the second GPU, the AMD, through Vulkan, with CUDA
hidden and Vulkan pinned to that device, so it cannot take frames from the game
on the NVIDIA card (ruling 2026-11-02, §12.1). With no AMD device it runs on the
CPU, never on the NVIDIA. Default model `llama3.2:3b`, chosen by reading 200
lines of each of 14 models (§12.3). `ai_chat_url` accepts loopback only: a
player's text goes in the prompt, and the prompt leaves this machine for nowhere.

**The shape.**

```
main thread                                    ai-chat thread (one, joined at level end)
 IDeathNoticeHook ┐                             IBotChatWriter.Write (HTTP, under a timeout)
 IPlayerChatHook  ├─> ChatDirector ──TryPost──>        │
 scoreboard, HUD  ┘     limits, memory                 ChatOutputFilter (every line)
                        │  <──────TryTake─────  result queue
                        └─ typing delay ─> HostSay.Say (the bot's own entity)
```

- `src/ai/core/Chat/` (BCL only, like the rest of the core): `ChatDirector`,
  `ChatPromptBuilder`, `ChatOutputFilter`, `ChatWorker`, the `IBotChatWriter`
  and `IChatWorld` seams, `ChatWords` (the data file).
- `src/ai/hl2mp/server/Chat/`: `Hl2mpBotChat` (the hooks and the world),
  `OllamaChatWriter` (a blocking `HttpClient.Send` on the worker, JSON through
  `Utf8JsonWriter`/`JsonDocument`, never the serializer), the convars.
- `game/mod_test/scripts/ai/hl2mp_chat.json`: the prompts' wording, each trait's
  tone, weapons' spoken names, and the filter's lists.

**What a bot writes from.** `ChatFacts`: its name and the tone of its most
distinctive trait (the skill its name comes from, §3.5.1), its row of the
scoreboard and who leads, and its own last few events as words. The type has no
position, no health and no other player's state: it cannot carry what the bot
does not know. The binding reads the kill feed (`IDeathNoticeHook`, which also
names the weapon), the scoreboard, the bot's own holdings and when it last gave
or took a hit (`IBotFightClock`, from `CombatTap`). `ChatCensusTests` holds
that as an allow-list over IL, and `PerceptionCensusTests` goes red if chat ever
reads an actor's state.

**Triggers.** A kill, a death, a suicide, revenge (killing whoever last killed
it), a streak (every third kill in a life), taking the lead (at 3 kills or more,
once each time), a pickup worth having (`braggable`). Each has a chance; a
wish that the limits do not let through within 3 s is forgotten: the moment has
passed.

A bot that goes cold says so, as one that goes hot does. **Idle:** 25 s with no line
from any bot and one out of a fight says a few words, so a small game is not silent.

**Limits (ruling 2026-11-03, "the rate of chat is too low").** One unprompted line
per interval over the server, `ai_chat_interval` (10) times 0.7 + 0.03 a bot, at most
1.3: 7.6 s with 2 bots, 10.6 s with 12, 13 s from 20. A bot's own silence is long
enough for most of the others to have a turn, at most `ai_chat_cooldown` (30), never
under the interval: 9 s with 2 bots, 30 s from 7.
A kill or a death moves a bot at 40 %, doubling to 80 % as the bots fall from 6 to 3.
In a fight (a hit within 4 s) only a short reaction goes, and a kill or a death is
one, asked for in 5 words. A line that is refused spends none of this: the next
moment may have it a second later. A line waits for its typing, reaction plus
characters at 8 a second, counted from the moment it is about; past 15 s it makes no
sense and is dropped. A reply to a player has its own limit, one per 3 s over the
server, and holds the other chatter back for half an interval; a reply to a bot also
needs the bot's cooldown to have run. **The floor:** a player's own line holds the
chatter back 4 s, and stays on the screen 12 s (`hud_saytext_time`), so about one bot
line stands beside it and it is not buried.

**Replying.** A bot hears only what a player in its place would be sent:
`HostSay.CanHear`, the relay's own rule, now its one copy. A line names a bot by
its first name or any word of its trait name, whole words, any case, less the
file's `notNames` ("Never", "Open"...). A line naming bots is answered by those
bots, two at most. A player's line naming nobody is answered with
`ai_chat_reply_chance` (50 %) by one bot, a bot's line with a fifth of that. A bot's
reply to a bot ends the exchange: nobody answers it. What a bot and a player said is
kept per pair, 6 lines, in memory, gone with the bot and at a map change.

**Answering questions (ruling 2026-11-03, "answer questions from the player about
things on the map or how to play").** A tiny model invents (first measure: the RPG "in
the central plaza, about 5 meters south of the clock tower"), so the answer cannot come
from it. `ChatAnswerBook` reads a line: it is a question if it ends in `?`, opens
with a question word, says "where", or names a bot, and its words name a topic.
Small talk ("how are you?") stays talk. With a `?` and no topic it is the shrug.
It goes to one bot, whichever is free longest and out of a fight; one it names answers
even in a fight, in a few words from the plain line; with all of them in a fight, after
2.5 s the one that has fought least lately does the same. An answer bypasses the server's
interval and the bot's cooldown, and nothing else does; one per 2 s to one asker, so a
flood is no way round the rate. It takes at most 3 s of typing, and draws no reply.

What it may say comes from code. **The map:** what is on it, how many, what the map is,
how long a thing takes to come back, from `MapKnowledge` (§5.0). **Where:** there are
no place names, so `ChatPlaces` builds what it honestly can: the end of the map's
long axis (north is up on the minimap), the side across it, the floor (bands of nav floor
area by height, reachable from a spawn, ramps too small to count), what stands within
220 u (never a good weapon, so a landmark does not give one away), a ladder, a spawn.
On dm_lockdown that reads "22 health kits around, one is at the south end on the east
side, on the middle floor", which a person with a north-up minimap can use; it has 3
floors as the nav has them, the highest a roof, and `tools/ai-replay chat-places` prints
every item's words. **A bot that can see the asker** also says how far and which way;
one that cannot says nothing of them. **How to play:** `hl2mp_help.json`, hand-written and
short, every key, number and menu held to the tree by `ChatHelpTests`. **The board,
and the bot's own last killer.** **Never where a person is:** "where is ravi", "where are
you", "where's everyone" are a shrug with no model, and `ChatAsked` has no field for
another player. `ChatAskerEyes` is chat's one reader of a sense, named by the
perception census: whether this bot sees the asker, and where the asker stands, which
picks the nearest item for the asker's own marker and goes in no line unless this
bot can see them. A line in general chat is public, so a bot that can see you does say
how far you are from something to anyone reading.

**The model's part:** it is given the fact and told to say it in the bot's voice.
`ChatAnswerCheck` holds what comes back: every word must be a word of the fact, in the
fact's order, or plain filler (no item, number, place or negation in the filler list:
a fact holds that); what the answer turns on must be there; a "no" stays a "no" with no
"yeah" beside it; and it keeps a third of the fact's words. Anything else is refused and
the plain line goes out, through the same output filter. A model that is down or slow
(1.5 s) is the plain line too: **with no model, every answer but the bots' chatter
still works.** A shrug is never asked of a model.

**A good weapon stays vague (ruling 2026-11-03, "bots should be more vague with finding
better weapons").** Rank 6 and up on `Hl2mpWeaponRanges`, what bots themselves rate a
weapon by: the RPG, the crossbow, the AR2, the .357 and the shotgun. (`WeaponKnowledge`
has no value of its own; the ranks are the numbers.) The answer names a floor and a
side or an end, no landmark, no number and nothing "of you", and it is true: the same
geometry as a place. Whether the map has one and how many stay plain facts.

**The marker (ruling 2026-11-03, "add a map indicator or visual cue").** A "where"
answer marks the place for the one who asked, when the line appears:
`IPlayerMarkers.Show(player, position, label, kind, radius, seconds)`, generic, a
reliable user message to that one slot; slot 0 is refused, never a broadcast, and no
spectator or other player has it. It only ever points at what `MapKnowledge` or the nav
holds, and no model is involved, so it is right even when the sentence is odd. On the
client: a dot in a pulsing ring on the minimap, and a dot with the name and distance
over the world, through walls, holding to the screen's edge when off it (HUD element
`hud.markers`); gone after 10 s, fading over the last third, one per place, 4 at most.
A good weapon's marker is a soft circle of 500 u radius on the minimap alone, its centre
175 to 375 u off the weapon by a seeded draw, the same for the same seed.

**Untrusted input, and the real protection.** Player text and player names go
through `ChatPromptBuilder.Untrusted`: control and format characters out, `<`,
`>`, `{` and `}` out, capped (100 and 24), and player text only between
`<chat>` tags the system text calls data. A tiny model may follow it anyway, so
`ChatOutputFilter` stands on every line, reply or not: one line under 100
characters (the say path's limit is 127); refused if it opens with `/ ! @ # \
~ + -`, or holds a slash word, a `;`, a cvar name or a console word, or a
leading "name:" or `[Server]`, or a URL, or a colour or format code (a hashtag
with them), or non-Latin letters, or a word on the list (leetspeak, stretched and
spaced out included), or model chatter, or five words in a row from its own
prompt. A refused line is dropped and counted by reason, never retried.

**No effect on play.** Nothing the model returns reaches a brain, a decision or
a command: `ChatCensusTests` holds that chat calls none of them, and that
nothing outside chat calls chat but the route that shows it. The director has
its own random stream. Chat is not in `.airec`. At a level's end the request in
flight is cancelled and the thread joined, so the server's load context
unloads (`ChatUnloadTests`, with a request left in flight).

**A server that is missing or refuses** prints one console line, and the bots
stay quiet (no canned pool: a canned line reads canned, and quiet is what a
player does); they ask again every 30 s, and an answer ends the outage.

**Visible.** `/ai/counters` carries `ai.chat.*` (requests, answered, said,
replies, latency, timeouts, server down, refused, rate limited, stale, the main
thread's µs a tick). `/ai/chat` carries the endpoint and model, each bot's last
lines, the refusals by reason and the last refused lines as the model wrote them. The web inspector has no panel for it yet: an
agent is on that page, and the route is what it would read.

## 4. The perception boundary: a bot is a client

### 4.1 Sight (main-thread vision pass, in `OnPostThink`)

For each bot and each candidate (other players; items and hazards in the
item list; projectiles), in order and stopping at the first failure:

1. **Range:** ≤ `sightRange` (skill; stock HL2MP bot 6,000 u
   `hl2mp_bot_vision.cpp:151`; NextBot default 2,000 u
   `NextBotVisionInterface.h:215`).
2. **Cone:** angle between the bot's eye forward and the target centre ≤
   `fovDeg / 2` (stock default 90° `NextBotVisionInterface.h:142`; our cap is
   the client's `default_fov` 90 so a bot never sees wider than a player's
   screen; skill may narrow it).
3. **PVS:** `IEnginePlayers.BoxInPvs(bot, target mins, maxs)` — the engine's
   own answer to "would this client be sent this entity".
4. **Trace budget:** `ITraceQueries.Line(eye, point, mask, pass: bot)` to
   sample points on the target (head, chest, pelvis, and the two shoulders
   for players; centre and top for items). The mask is stock's
   `MASK_BLOCKLOS_AND_NPCS|CONTENTS_IGNORE_NODRAW_OPAQUE`
   (`NextBotVisionInterface.cpp:704`; `MASK_BLOCKLOS` =
   `SOLID|MOVEABLE|BLOCKLOS`, `bspflags.h:118`), a new `TraceMask` value
   beside `TraceMask.BlockLos` (`src/shared/interop/TraceMasks.cs:41`).
   **What blocks sight** (ruling 2026-11-01: "consider things that block
   line of sight of other things") is everything that blocks a player's
   view: world brushes, closed doors and `func_brush`/`func_wall`, physics
   and dynamic props (`CONTENTS_MOVEABLE`), `CONTENTS_BLOCKLOS` brushes,
   and **other players' bodies**. Stock NextBot ignores actors
   (`NextBotTraceFilterIgnoreActors`, `:726`); we do not: a player standing
   in front of another hides them, as on a screen. What does not block
   sight: windows and grates (`CONTENTS_WINDOW`/`GRATE` are not in the
   mask), the target itself, the bot itself. Partial occlusion is real:
   the share of sample points that are clear is the target's
   `visibleFraction`, and recognition (5) and aim (§3.3) use it; a target
   whose clear points are only a shoulder is seen as a shoulder. A fixed budget of `ai_vision_traces_per_tick` (default 32) served
   round-robin over pairs that passed 1–3; a pair not served this tick keeps
   its last answer (so a bot's sight has at most `pairs/32` ticks of lag,
   which the recognition delay in §10 already exceeds).
5. **Recognition:** sight becomes `SightGained` only after
   `recognizeSeconds` of continuous clear traces (stock 1.0/0.5/0.3/0.2 s by
   difficulty, `hl2mp_bot_vision.cpp:128-131`); `SightLost` after
   `lostSightSeconds` of failures.

Lighting: not modelled (ruling 2026-11-01: skip lighting). The occluders
above are modelled instead.

**Moving occluders.** Doors open and close, props get knocked about, and
players move, so perception never reads a precomputed visibility answer.
The static LOS bitsets of §6.2 are world-only, used only for planning
(cover/vantage scores), and are refreshed for cells next to a door or a
moved prop when that entity's state changes (a `DoorMoved`/`PropMoved`
gameplay event).

**Spectators** (ruling 2026-11-02, §12.1). Someone watching is not there to a bot: team
spectator, or in an observer mode while not dead (`Spectators.Is`). Someone dead and waiting
to respawn is in an observer mode too and stays in the game: the kill feed and the board go on
having them. A spectator is no actor (`ActorDirectory.Living`), so no read of their camera, no
trace budget, no place on `GiveWay`'s list; the obstacle field's rosters never held players.
Nothing they emit is heard (`SoundTap.Hushed`). The board's ranks are of those in the game
(`CombatTap.RowsInTheGame`), so a spectator atop it is nobody's leader. `CombatTap` tells every
bot when someone goes or returns (`AiEventKind.ActorSpectating`, recorded); going, they are
forgotten as no dead player is, position, belief, sounds to look into, and nothing more is
learnt of them; a grudge goes dormant, fading as ever, awake on their return, when they are
otherwise new. The slots still count them (`CountHumans` reads client channels). Chat's board
leaves them out (no rival, no leader), but **a bot still answers what a spectator says**, if
`HostSay.CanHear` lets it hear: a person in the server is talking, and no opponent is implied.

**Negative facts (one each)** also cover the occluders: an opponent behind
a closed door, behind a stack of `prop_physics` crates, and behind another
player is never in `PerceivedView`; an opponent behind a window is; an
opponent half behind a crate has `visibleFraction` < 1 and > 0. And: an
opponent behind a wall (PVS says yes, trace
says no) is never in `PerceivedView`; an opponent outside the cone is not,
even at 10 u; one outside PVS is not even when the trace would be clear (a
`FakeShimRoot` whose PVS slot answers false); the trace budget starved for
100 ticks never produces a sight the budget did not serve; a target seen for
less than `recognizeSeconds` yields no event.

### 4.2 Hearing (taps on the main thread; no engine call)

A client hears a sound when it is in the emit's recipient filter
(`SoundRecipients`, `RecipientFilter.cs`: PAS from the sound origin, then
soundlevel attenuation) — so a bot hears exactly when its player index is in
that set. The tap sits where the filter is final: a new generic core hook
`ISoundEmitHook.OnEmitted(in EmittedSound { origin, soundLevel, soundName,
owner, recipients })` called by the server's sound emit path
(`SoundEmitterSystem`/the engine-sound binding, `ServerSounds.EmitPredicted`)
and by `PlayStepSound`'s bridge (`MovementBridge.cs:292`) and
`IWeaponSounds.Emit`. The binding classifies by sound name/script into
`SoundHeard.kind` (gunfire, reload, footstep, explosion, pain, pickup, door,
physics) and `weaponKind` (from the script name, `Weapon_SMG1.Single` →
SMG1), hands position with a positional error that scales with distance and
`hearingAccuracy` (skill), and a loudness from soundlevel and distance.
Hearing range is the engine's attenuation; `hearingMultiplier` (skill) can
only *shrink* it. This replaces Appendix B's room-graph path distance: PAS
already occludes through solid world, and the result is by construction
what a client would be sent.

Fact: a gunshot whose recipient set excludes the bot produces no event; one
that includes it produces one with the right kind; a bot's own footsteps are
never heard (owner excluded, like a predicting client).

### 4.3 Self and HUD, and the `PerceivedView` type

A bot always knows (its HUD): own health, armour, ammo per weapon, active
weapon, position, velocity, view angles, ducking, on-ladder, in-water, the
scoreboard rows (`PlayerResource`), time, and its own death/respawn state.
It knows about other actors **only through events and the sighted subset of
the snapshot**: `PerceivedView` is built per bot on the main thread and is
the only argument a brain's senses receive. Its `TryActor(id, out
ActorFacts)` answers false unless `SightGained` is held for `id` this tick,
and `ActorFacts` has **no health, clip or reserve fields** (the type cannot
express them). The raw snapshot type is `internal` to the transport and
never reaches a brain (compile-time), and a fact tries reflection-free: it
constructs a `PerceivedView` with one sighted and one unsighted actor and
asserts the unsighted one is unreadable.

### 4.4 Structural enforcement (build facts)

- `SourceSharp.Ai.csproj` has no `ProjectReference` to `SourceSharp.Abi`,
  `SourceSharp.Server`, `*.Interop`, `Debug.Api.*`: a fact over
  `GetReferencedAssemblies()` (precedent `LoadedAssemblyTests.cs:80`),
  mutation-verified by adding one in a cp-snapshot harness.
- `SourceSharp.Ai.Hl2mp` never references `IEntityDirectory`
  (`src/server/managed/IEntityDirectory.cs`), `ScriptedEntity` readers for
  other players, `Arsenal`'s per-player weapon state (clip/reserve of
  another player), or `IEngineEntities` position reads of other actors
  except inside the two classes `VisionPass` and `SnapshotBuilder` — an IL
  census fact names the two and fails any other type in the assembly that
  calls them; and `SnapshotBuilder` itself never reads another player's
  clip or reserve (a second IL fact over its methods' callees).
- The worker pool touches nothing of the engine: the core cannot (no
  reference); the pool's job entry is `Brain.Step` only, and a fact runs
  the pooled transport with a `FakeShimRoot` that refuses every slot and
  asserts no slot was called from any worker thread (thread-id tagging on
  the fake).

### 4.5 Shots and reloads, perceived as a player would (ruling 2026-11-01)

A bot may count an opponent's shots and reloads only from what reached it:

| what | counts when | event |
|---|---|---|
| a shot | the gunfire sound reached the bot (§4.2: the bot is in the `IWeaponSounds.Emit` recipient set, `ServerSounds.cs:152`), **or** the shooter is sighted at the fire tick (a client sees the muzzle flash/tracer, sent by PVS: `EffectsOverTempEnts.cs:212-213,355-358`; we use "sighted shooter + fire this tick" from the fire tap, not the temp entity) | `SoundHeard{Gunfire, weaponKind}` / `SeenFire{shooter, weaponKind}` |
| a reload | the reload sound reached the bot — only shotgun, SMG1, RPG and pistol emit one on the server (`Hl2mpWeaponBehaviours.cs:190,454,971,1046`); the generic path is the owner's client alone (`WeaponLogic.cs:766-768`, stock `basecombatweapon_shared.cpp:2042-2045`), so a 357, AR2 or crossbow reload is **never heard** — **or** the reloader is sighted while its animation state is in `PlayerAnimEvent.Reload/ReloadLoop/ReloadEnd` (`PlayerAnimEvent.cs:30-32`; the client renders that gesture, `MultiplayerAnimState.cs:1328-1343`) | `SoundHeard{Reload, weaponKind}` / `SeenReload{actor, phase}` |
| a weapon switch | the opponent is sighted and its weapon model changes | `SightGained`'s `weaponSeen` update |

Anything not perceived stays unknown: the estimate widens (§5.3.4), it
never snaps to the truth. Facts: a shot fired outside the bot's recipient
set by an unsighted shooter changes no estimate; a 357 reload out of sight
changes nothing; a sighted SMG1 reload resets the estimate; the shots the
bot heard reduce it by the number heard.

## 5. Memory and prediction

### 5.0 What a bot knows before it plays

Ruling 2026-11-01: a bot has learnt the map before playing. On spawn its
blackboard starts with the map's static knowledge, read once per map from
the entity lump and the nav graph and handed to the core as a `MapKnowledge`
record (immutable, shared by all bots):

- the nav graph itself (layout, routes, ladders, doors, hazards, §6);
- every static item spawn: `weapon_*`, `item_ammo_*`, `item_box_*`,
  `item_healthkit`, `item_battery`, `item_suitcharger`/`item_healthcharger`,
  with position, kind and value (dm_lockdown: 22 healthkits, 5 batteries,
  18 weapons, read this session from the entity lump);
- the player spawn points (`info_player_deathmatch`, 9 on dm_lockdown);
- the static cover/vantage tables (§6.2).

And the **game's weapon knowledge** (ruling 2026-11-01, like the respawn
times): per weapon kind, clip size (`WeaponType.ClipSize`, from
`scripts/<weapon>.txt` through `WeaponScriptDatabase`, `WeaponScript.cs:299`),
fire cadence (the behaviour's refire: `FastestRefire` 0.1 s pistol
`Hl2mpWeaponBehaviours.cs:1002`, the primary animation's duration :231),
reload length (the reload animation's duration, `Send(attack,
WeaponAnim.Reload)` :191, shell-by-shell for the shotgun :174-197), whether
its reload is audible (§4.5), projectile speed, effective range. The binding
builds a `WeaponKnowledge` table once per map from the same classes the
weapons run on (no second copy of the numbers; a fact diffs the table
against the scripts), and the core reads it as data.

What it does not know in advance is anything dynamic: whether an item is
there now, where anyone is, what anyone has in the clip. Those come only
through perception (§4). Items a player drops or that spawn mid-round are
not map knowledge; a bot learns them by seeing them. Fact: the
`MapKnowledge` built for dm_lockdown lists exactly the item spawns in the
entity lump (count and positions diffed against `BspFile.Read`), and
contains no entity that is not in the lump.

### 5.1 Per-bot blackboard (fixed size, no allocation after spawn)

| store | contents | bound |
|---|---|---|
| **known actors** (per opponent) | `lastSeenPos/Vel/Tick`, `lastHeardPos/Tick/kind`, `confidence ∈ [0,1]` (decays with half-life `memoryHalfLifeS`), `healthEstimate` (full on sight at spawn-time ping; minus damage the bot *saw* dealt — its own hits via `Damaged`-to-them events it caused, deaths), `weaponSeen` (from the weapon model), `lastKnownCell`, `timesEngaged`, `damageTakenFrom` (threat), `scoreboardRank` (from the HUD rows) | max players (`ss::kMaxPlayers`) |
| **ammo estimate** (per opponent; ruling 2026-11-01) | `weaponSeen`; `clipLeft` as a **range** `[min, max]` plus a small histogram over 0..clipSize: starts at `[0, clipSize]` on first sight (unknown), narrows to `[clipSize − shotsPerceived, clipSize − shotsPerceived]` after a perceived reload or weapon switch, each perceived shot shifts it down by one, and every second of *not* perceiving the opponent while it is plausibly fighting (heard gunfire of its kind elsewhere, or out of sight) widens the range by the weapon's cadence × gap (uncertainty grows with gaps); `reloadInProgress` with `reloadEndTick` = perceived start + the weapon's reload length (shotgun: per shell, open-ended until `ReloadEnd` seen or heard); `lastShotTick`, `shotsSinceReload` | max players |
| **habits** (per opponent, learned) | **route prior**: visit counts over nav cells, decayed; **camp spots**: cells where the opponent was seen stationary ≥ 3 s, with counts; **favourite pickups**: which item spawns they were seen at; **engagement range** histogram (4 bins); **retreat tendency**: ratio of `SightLost` events that followed the opponent taking damage; **aggression**: ratio of approaches vs retreats on contact; **reload style** (ruling 2026-11-01): mean `shotsSinceReload / clipSize` at perceived reloads (reloads early vs runs dry) and a histogram of what it did while reloading (retreated out of sight / held / kept closing), from the sight events in the reload window | per opponent: cells × 1 byte saturating counters; 8 camp spots; 8 pickups; fixed bins |
| **investigations** | unexplained sounds ranked by loudness × recency | 8 |
| **items** | **known before playing** (§5.0): every static item spawn's position and kind; **observed**: present/absent per spawn and the tick it was seen; respawn interval per kind seeded from the game's rules (`sv_hl2mp_item_respawn_time` 30 s, `sv_hl2mp_weapon_respawn_time` 20 s, `src/server/managed/PlacedObjects.cs:13,17`), refined from observed reappearances | item count on the map |
| **self** | current intent, seq, last feedback, stuck counter, last damage dir, own reload state (from the HUD: clip, reserve, `InReload`) | 1 |

Decay: confidence `c ← c · 2^(−Δt / halfLife)`; a counter decays by halving
every `habitHalfLifeS`. Everything is integer or float with fixed update
order, so replay is bit-exact.

### 5.2 Persistence tiers

| tier | what | lifetime |
|---|---|---|
| life | investigations, current intent, sight set, the ammo estimates (an opponent met again after the bot's death starts unknown) | reset on death |
| round/map | known actors (position/velocity decays to zero confidence; health estimate reset on their respawn, which the bot learns from the kill feed/scoreboard; ammo estimate reset to unknown on their respawn) | reset on map change |
| opponent (across lives and map loads) | habits keyed by opponent identity (user id / name), route priors keyed by `(map content hash, opponent)`, reload style | in memory for the server process only (ruling 2026-11-01); nothing is written to disk; lost when the server exits. Bounded: route priors LRU over 64 maps |

### 5.3 Predictors (core, pure; each a fact with numbers)

1. **Where is an unseen opponent now?** A particle filter would be
   overkill; v1 is a *cell-probability map* per opponent over the nav graph:
   at `SightLost` the mass sits at `lastKnownCell` with velocity bias along
   `lastVel`; each decide tick the mass diffuses along nav edges with the
   opponent's movement speed, weighted by the route prior (habits) and by
   "where a player would go": towards the nearest health/weapon pickup when
   `healthEstimate` is low, towards the bot's last known position when the
   opponent was aggressive, away from it when retreating. Hearing collapses
   the mass to the heard cell's neighbourhood; a clear sight of an empty cell
   zeroes it (negative evidence: the bot *looked* and nobody was there).
   Output: the arg-max cell and the entropy (how sure).
2. **What will they do next?** A small intent classifier over habits and
   the last 2 s of observation: `{Approach, Retreat, Camp, GoForPickup(kind),
   Flank, Reloading}` with scores from the habit ratios, health estimate,
   distance and the ammo estimate; the top intent and its score feed the
   tree.
3. **Aim lead:** `leadSeconds × lastSeenVel` for projectile weapons (RPG,
   crossbow, grenade), clamped by `leadQuality` (skill); hitscan uses none.
4. **Ammo and reload window** (ruling 2026-11-01): from the ammo estimate,
   `P(empty)` = the histogram mass at 0, `P(reloading now)` =
   `reloadInProgress && tick < reloadEndTick` (or, when a reload was not
   perceived but the opponent is probably empty and has gone quiet for ≥
   the weapon's reload length, a prior from its reload style), and the
   **window**: `[now, reloadEndTick]`. The push test: nav distance to the
   opponent's predicted cell ÷ the bot's run speed ≤ `reloadEndTick − now`
   (minus a margin by skill).

Facts with numbers (recorded synthetic streams): a predictor fed an opponent
who always walks corridor A then B puts ≥ 70 % of mass on B's cells 2 s after
losing sight at A's end (vs ≤ 35 % with a flat prior: before ≠ after); a
heard shot moves the arg-max within one decide; negative evidence from an
empty seen cell drops that cell to 0; retreat tendency 0.8 vs 0.2 flips
`Retreat` over `Approach` at equal health; lead on a 300 u/s crossing target
at 100 u/s bolt speed lands within 8 u of the analytic intercept. Ammo: after
hearing 17 of an SMG1's 45 rounds the range's max is 28; a 4 s gap at SMG1
cadence widens it back toward unknown; a sighted reload sets it to full at
`reloadEndTick`; `P(empty)` after 45 heard shots and no reload is ≥ 0.9.
**Accuracy against a baseline** (over scenario recordings whose truth the
test reads and the brain cannot): the estimate's range contains the true
clip ≥ 80 % of ticks while the opponent is within hearing, and its width is
≤ half the clip ≥ 60 % of those ticks; the baseline that ignores ammo (range
always `[0, clip]`) is correct by construction but never narrower, so the
second number is the evidence; the push decision fires inside the true
reload window ≥ 70 % of the times it fires, vs ≤ 35 % for a baseline that
pushes on health alone.

### 5.4 How predictions reach decisions

The tree's conditions and utilities read only the blackboard and predictor
outputs: `Hunt` goes to the arg-max cell when entropy is low and the bot is
healthy; `Ambush` picks a cell on the opponent's most-used route with a
vantage over it (cover score: cells from which the predicted path is visible
by nav-graph line-of-sight precomputed at build, see §6.3) when `Cunning` is
high; `Search` sweeps the highest-mass cells when entropy is high; `Deny`
goes to the pickup the opponent is predicted to want (`GoForPickup`) when
reachable sooner; `Retreat` when `healthEstimate(self)` is below
`retreatHealthPct` and the opponent is predicted `Approach`; aim leads by
§5.3.3.

**Push / hold / retreat on ammo** (ruling 2026-11-01). Engaged with an
opponent: `Push` when `P(empty) + P(reloading) ≥ pushTrust` and the push
test of §5.3.4 passes (the bot arrives before the reload ends, by nav
distance and its own speed), weighted up by the opponent's reload style
("runs dry" and "holds while reloading" favour a push; "retreats to cover"
favours a flank instead); `Hold` (keep cover, keep range) when the opponent
probably has a full clip and the bot is low or worse-armed; `Retreat` when
both are true and the opponent is predicted `Approach`. **Discipline** is
the skill that drives `pushTrust` and the margin: how much the bot trusts
and uses the estimate (at 0 it ignores ammo; at 10 it pushes on a 0.6
probability with a 0.2 s margin). The bot's own reloads: reload in cover
when the clip is below `reloadBelowPct` (Cover) and nobody is sighted;
never mid-fight unless empty, or unless the opponent is predicted reloading
too. The decision's `reason` carries `ammoTerm`, the window, and the
nav-time comparison for the inspector.

**Headhunter** (ruling 2026-11-01; the trait, §10): target priority gains
`headhunter/10 × rankBonus(opponent)` where `rankBonus` is from the
scoreboard rows only (HUD knowledge; rank 1 = 1.0, falling linearly to 0 at
the bottom); with nobody in sight, `Hunt` targets the **leader's** predicted
cell (its own §5.3.1 map) rather than the nearest or most likely opponent;
the path-length cap and the "easier target nearer" discount are both
weighted down by the trait, so a Headhunter walks further and passes up
easy kills. The `reason` carries `scoreboardTerm`.

**Prefire** (user request 2026-11-02, §12.1). A bot fires at the place it believes
someone is, before seeing them: the corner someone just went behind, the doorway
footsteps came from, the spot a habit says someone camps. `Hl2mpDecider.Prefire`, after
the tree, and its rules are these.

- *From what it knows only.* The target's belief: lost from sight at most 2.5 s ago, or
  heard at most 1.5 s ago, each with confidence at least 0.5; or the corner a pre-aimed
  approach is looking at (§5.5), with confidence at least 0.25. A bot with no belief does
  nothing, whatever anyone answers it.
- *Only down a line it has looked along.* The place is the believed cell or, with the map's
  sight table, the nearest cell to it along the graph that the bot's cell can see (up to
  512 cells): someone gone round a corner is behind that opening. The brain asks
  (`DoingRecord.LineAsk`, `LineAt`), the main thread answers next tick
  (`VisionPass.AnswerLine`, `ITraceQueries.Line` from the bot's own eye, 4 a tick apart
  from the sight budget) and an `AiEventKind.LineAnswer` comes back, recorded, so a
  replay decides alike. **The mask is the sight mask less bodies**: the world and the
  props, which anyone can see; who stands behind them it cannot say. Refused, it tries the
  place it last saw them, once, then gives up. No answer is no line; an answer about
  another place, or from over 48 u back, is no line; it asks again every decide. The
  fire itself goes down the view, so the applier's "hands wait for the eye" rule holds it
  too (`LookKind.CornerCheck`).
- *When.* In a fight-like leaf (hunt, chase, ambush, or a fight just out of sight) with
  nobody at all in sight; the place within the gun's reach times `fireRangeGate`, over 96 u
  away, and within 60° of where it looks (a human turn: about 0.2 s of a flick).
- *How much.* A chance of `prefireChance × prefireThrift` (§10) at most every 2 s, drawn once the place is in reach; a
  burst of `prefireBurstSeconds` (0.3 to 0.9 s), then 2 s before another chance: a person
  sprays a corner for under a second, then checks.
- *Ammo sense.* A pistol, 357, SMG, AR2 or shotgun with at least 25 % of its clip left: no crossbow, RPG, grenade or melee, no last rounds, nothing mid-reload.
  It reloads afterwards by the same rule as anyone.
- *What ends it.* Anyone seen, at the next decide, whatever the burst had left; the aim
  goes to them. The commitment's interrupt list is unchanged.

The inspector shows it: `prefire` ("", "aiming" or "firing") and `prefireAt` in
`/ai/bot/<id>/trace` and in `/ai/world`'s going, a star and a line in the 3D map's Remembers
layer, the Beliefs group.

**The second trigger** (ruling 2026-11-03, §12.1: "Bots should use alt fire"). `Hl2mpDecider.AltFire`,
after the prefire, through `IN_ATTACK2` in the usercmd. What each is comes from its weapon's row and
classes (`WeaponFacts.Alt`, `WeaponKnowledgeBuilder.AltOf`), when it is worth it from `Hl2mpAltFire`, pure.

| weapon | what its second trigger does here | a bot presses it |
|---|---|---|
| SMG1 | `grenade_ar2`: 1000 u/s on an arc under gravity 400, goes off on what it first touches, blast 100 over 250 u, the shooter too | at a group (another inside 150 u of the target), a camper (under 30 u/s for 1.5 s), someone showing 40 % or less, or a corner a prefire has a clear line to; up to 1,000 u; never landing inside 1.15 of its blast of the bot, allowing for someone running in over the flight; never with a friend near (a rule free-for-all never meets: `FriendNear`, for a team game) |
| AR2 | the ball: a 0.5 s charge, then 1000 u/s, flat, 1000 to what it touches, flies on, ends on its 4 s clock or the sky, no blast, and its shooter is safe from it (`EnergyBall.OnTouch`) | as a direct hit: someone crossing under 90 u/s, 400 to 1,500 u, so coming or going down a line; a corridor makes that so. Half the chance of anything else (`BallChanceShare`). It does not look for a bounce |
| shotgun | both barrels: 12 pellets for 2 from the clip, on the primary's clock | within 192 u with 2 in the clip |
| frag | second trigger: underhand when let go, a lob standing, a roll ducked | below: frags have a plan of their own |
| crossbow | zooms: nothing else reads it | no |
| RPG | nothing: the laser comes on by itself, and "the alt-fire is the base's, which does nothing" (`RpgBehaviour`) | no |
| .357, pistol, crowbar, stunstick | nothing (the pistol's only holds its primary back) | no |
| gravity gun | pulls; its punt is the primary, 1 point and a shove to a person. Throwing a prop would need props in a bot's view, and the decider puts this gun away in a fight | no |

*The chance:* with a reason, at most every 2 s, `altFireChance` (Cunning, §10) from its own stream. *The
hands:* the gun stops, the view goes to the arc or the lead through its own lag and limits, and after
0.25 s the second trigger is held; the applier presses only with the view within 3° of its point
(both barrels: within a body's width). A grenade first asks the game of the line (`LineAsk`, as a
prefire does): refused, it does not go. Given up after 1.2 s (a frag's pin 3 s); 8 s between those that
went. *Never:* reloading, or with nothing to pay with (the HUD's `SelfState.AltAmmo`, or the clip).
A watcher learns nothing of a clip from one. The hit rate stays the aim's: a blast's or a ball's
damage is `alt_damage`, in `dps` and `ai-replay threat` but in no hit rate, and a bot's own blast is
`self_blast`.

**Frags** (ruling 2026-11-03, §12.1: "also bots dont use grenades at all"). `Hl2mpDecider.FragPlan`, on the normal
weapon switch, a person's hands: the kit is stock's and a person's (`GameRules.Loadout`, `StartingAmmo`; `GiveDefaultItems`): one frag, and no
SMG grenade. *The fuse:* stock's `GRENADE_TIMER`, 2.5 s from the throw whatever the hold: there is no cooking to do (`FragBehaviour`,
`weapon_frag.cpp:27`). *Why* (`Hl2mpAltFire.FragReasonFor`): someone just behind a corner (the prefire's belief, at the opening it can see), a
habit's spot out of sight, a group, someone standing who shows 60 % or less, someone 96 u above or below showing as little, or leaving a fight. *Why not:* within
1.15 of its blast of the bot (leaving, from 150 u: it will be 475 u off when it goes), past 900 u, a friend near (`FriendNear`, a team game's), and above all a
gunfight: at someone in plain sight with a clear shot a bot keeps its gun. *How much:* `fragChance` (Aggression, reading its height: a favourite shows at any
difficulty) times `fragKnack` (Cunning's level: the difficulty's say in it), at most every 2 s, 10 s between throws. *How:* the view on the place and the line asked of (a refused line ends it: a rail would send it back); the
weapon selected; nothing pressed until the HUD shows it in hand; the arc and the pin, tapped so it goes when released: overhand past 450 u, nearer a roll on its own floor
with the duck held, or underhand to another. `fragAimDeg` (Cunning, one draw a throw) is how far it goes wrong. Then the gun it had. A low spend may not look first
(`fragCareless`, by Cunning, none from Hard's 50 points up), so one can come back: a person's mistake. *Ammo:* a frag with none in the list, or for the gun in its
hands the grenade or ball it is out of, within 512 u, is an `Arm` goal worth 0.35: less than a hunt or a dry gun's ammo.

**Crouching in a fight** (ruling 2026-11-02, §12.1). In the fight's holding leaf, with someone
in sight past close range (400 u) and its feet on the ground, a bot holds IN_DUCK some of the
time while it fires: `crouchShare` of the fight (Cover, a style curve, about 2.5 % at Medium's
height, 30 % at the top). A third of them are a quick dip of 0.35 to 0.6 s, the rest a stretch of
0.6 to 2.5 s; a gap of at least 0.6 s follows, drawn to make the holds that share of the time.
A sidestep goes on ducked; a walk closing a long range stops for the crouch and goes on after it.
Chasing, retreating, close, on a ladder or in the air it stays up. Holds and gaps run by the
clock from their own stream. Its aim comes from its eye, which a crouch lowers. Seeing someone
ducked (FL_DUCKING, what other clients are sent) moves their shoulders 18 u below the aim, a re-aim (§3.4.1).

### 5.5 Feel: commitment and personality (ruling 2026-11-02)

The jank score (§3.4.5) measures, then this fixes; both start from main once the
aim and ladder lanes have landed, because they change the same decider.

- **Decision commitment.** A minimum commitment per behaviour once chosen, and a
  margin a new choice must beat to replace the current one (hysteresis on the
  utility scores), the numbers per branch stated in §5.4 when they are set. Some
  things interrupt at once whatever the timer: an opponent seen close, taking
  damage, an empty clip, a goal gone, being stuck. A commitment must not hide a
  window: a reload window that closes still ends a push.
- **Personality you can notice.** All of it from what that bot knows, in memory
  only (§12.1: no opponent memory on disk), no knowledge unearned and no aim it
  has not got. *Grudges*: who killed it most, leaned towards when it has a
  choice, fading. *Habits you can see*: where an opponent tends to be, used
  visibly (another door, a pre-aimed corner, a grenade), scaled by Cunning.
  *Traits you can feel*: a high-Cover or high-Cunning bot holds angles and
  ambushes, a high-Aggression one pushes and chases, with observables to hold it
  (distance travelled, time in cover, kills from ambush, engagement range).
  Grudge and habit moments are a small generic event a chat lane can use. The
  web AI tab shows them.

**The commitment numbers (stage 2, 2026-11-02).** `BtCommit` on a root branch:
for its minimum nothing replaces it, and after that a rival must beat its score
by the margin.

| branch | minimum | margin |
|---|---|---|
| Survive | 3 s | 0.1 |
| Fight | 1.5 s | 0.1 |
| Hunt | 2.5 s | 0.1 |
| Search | 2 s | 0.1 |
| Ambush | 4 s | 0.1 |
| Deny | 2 s | 0.1 |
| Arm | 3 s | 0.1 |
| Roam | 1 s | 0.05 |

What ends it at once (`Hl2mpDecider.NoteInterrupts`, named in `LastInterrupt`):
an opponent seen within 400 u (the ruling), an opponent newly seen at any range,
damage since the last decide, an empty clip with rounds to load, a goal gone (the
pickup known taken, the opponent read dead), and no progress (under 32 u for 1.5 s
with a goal not reached). A branch's own score falling to 0, or its failing, ends
it too. Newly seen at any range is beyond the brief's list: a bot walking to a kit
did not shoot someone in plain sight for its minimum. Leaves inside a branch are not
held, so a reload window that closes ends a push the same decide.

A leaf's walking goal holds for 3 s against a new one; one within 32 u is the same
place, and one on an opponent in sight follows them. The opponent the bot is about
holds with priority x1.25. Losing sight, a fight goes on as it was for 0.75 s, fire
held and the view on where they were, before it becomes a chase.

The driver answers what the tree cannot see (§2.3): a body under 8 u in 0.6 s on a
plain floor reports stuck at once (a door, ladder or jump on the way keeps its own
wait); stopped again within 48 u it is wedged, and tries a different way each half
second, turning 135 deg a try, with a jump every other try.

**The personality numbers (stage 3, 2026-11-02).** All in memory, none on disk.

*Grudges.* `KnownActor.GrudgeAt`: one for each time it killed the bot, fading by
half in 180 s; killing them back halves it and is a `revenge` moment. It adds
`grudgeWeight` (Tenacity: 0 to 0.5, §10) times its share of 2 kills to that
opponent's priority, and 0.3 of that to Hunt's utility. It changes the choice and
not the information: someone under 5 % confidence is no target, however hated.

*Habits.* Camps within 128 u are one place, killing someone where it was just seen
counts as finding it there, and 1.8 visits (two, faded) make it a habit. An approach
to someone with a habit draws once: chance `ambushWeight x 1.25` (Cunning) of
pre-aiming that corner from within 1,024 u, and `routeAltWeight x 2` of another way
in. Finding them within 256 u of it on a pre-aimed approach is a `spot` moment, at
most once in 20 s. A grenade at the corner is not built: the two above already
show it, and a thrown frag needs its own aim model.

*Traits.* A high Cunning or Cover, or a low Aggression, holds a place: `camp =
max(ambushWeight, 0.8 x coverWeight, 0.8 x max(0, 1 - 2 x chaseSeconds/8))`, and from 0.48
a bot with no habit to go on holds a place (below), up to 8 s walking (longer if the way is) and `12 + 45 x camp` s holding, its
view swaying 20 deg either side over 5 s; planned it is worth `0.1 + 0.85 x camp`, held `0.35
+ 0.5 x camp`, and the planned worth stands for a bot of Cover or patience who also knows someone's corner. Aggression goes looking: Hunt is worth `0.4 + 0.3 x chaseSeconds/8` before
the scoreboard and any grudge. These read the style levels of §10.

*Observables* (`ai-replay jank`, no part of the score): walked u/min, the share of a
life nobody held sight of it, kills and those from ambush (it had walked under 64 u
in the 3 s before it saw its victim), mean hit range.

**Where a camper goes (user request 2026-11-02, §12.1).** The camp is where people have to
come. Candidates are what a bot knows before playing (§5.0): the map's pickups, and its
choke points.

*Choke points* (`ChokeMap`, core, pure). Route betweenness between the places people go,
the map's spawns and pickups: from each of them (at most 96 sources) every cheapest route
to each other is counted once, ties shared equally (Brandes' accumulation on the directed
graph, every door open). Routes alone rate the open floor where a big room's routes
converge before its door, so a place's routes are divided by `1 + clearance / 48 u`, its
clearance the walk to the nearest cell with a wall beside it. Smoothed over a cell's walking
neighbours, normalised to the busiest; `Top` is up to 16, at least 384 u apart and at least
5 % of the busiest. It runs on a worker (`Hl2mpNav.StartChokes`), with its result cached
beside the graph (`<navgraph>.chokes<Revision>`, whose header names the graph's hash and
`ChokeMap.Revision`). It may finish at any tick, so a brain reads it only after its
`AiEventKind.ChokesKnown` (recorded): the tick is in the recording and a replay decides
alike. `/ai/nav`'s `chokes`, a column of bright points on the map tab and the 3D map under
"Nav cells", and `tools/ai-replay chokes <map>` (the list, and a PNG with them ringed).

*The choice* (`Hl2mpDecider.PlanCamp`, once a second). A pickup's worth: health 0.8 plus
0.8 of its hurt, a charger 0.7 plus the same, armour 0.6, ammo 0.25, a gun its rank / 8,
times 1.5 if the bot's best gun ranks under 5. A choke's: its score times
`0.3 + Cunning's share` (`ambushWeight / 0.8`). Divided by `1 + distance / 256 u`, times
`1 + 0.6 × whim`, a number from the bot's seed, the place and the time (it turns over every
90 s). Passed over: beyond 1,536 u, one of the last 3 it watched, in another joined-up
part of the map, or where someone was seen in the last 15 s within 192 u.

*Two campers.* A place falls to one slot of 3 at a time, by `(place + epoch) % 3`, the epoch
turning over every 30 s; with 3 or fewer places on the map this is off. (6 slots left so few places near a bot that a camper's next one was a long run off.) No bot knows what
another means to do (they are opponents): a rule both follow keeps two that cannot see
each other off one spot, and being seen does the rest.

*Where it stands* (`CampSpot`). Not on the item: a breadth-first walk back from the place
along the edges into it, so it can walk there; a standing cell, no ladder or water, at least
96 u off, with a clear line by the sight table. Best is nearest `preferred range × 1.25`
(192 to 512 u), plus `0.5 × coverWeight × (1 − exposure)`, the exposure being the share of
places in range that see it, less a little for being out of its way, and less its own choke score (not in the doorway it watches, nor in anyone else's way). No such cell, and it is
no place to hold. It looks at what it holds, swaying (§5.5's numbers above), and runs there,
walking the last 256 u, with time enough for the way.

The commitment numbers and "someone seen close comes first" are unchanged. How often a bot
camps is §10's.

*Moments.* `DoingRecord.MomentSeq/Kind/Other`, read on the main thread by
`Hl2mpBots`: a console line, `TakeMoments()` for chat (`spot` becomes
`ChatDirector.CaughtAtSpot`; chat tells its own revenge from the kill feed), and the
AI tab shows grudges, the habit and the last moment.

**Streaks** (ruling 2026-11-02, §12.1). A bot sometimes runs hot: its own levels lift for 8 to
20 s, by `3 (1 - level/10)²` and to no more than 6.5 (Expert's Accuracy is 8, its Alertness 7),
so Easy's Accuracy 2 reads about 3.9, a decent Medium's aim, Medium's 4 reads 5.1, Hard's 6
reads 6.5, and Expert's does not move, so an Expert runs none. Only the aim's error and lead,
the reaction and the recognition change (`StreakParams`): a turn's limits stay a person's. A
good bot that died twice in 20 s can go cold, the same way, smaller (`1.2 (level/10)²` down, 6 to
12 s, and only if it costs at least a tenth more aim error, so an Easy bot never does). It is mostly earned: a kill starts one at 25 %, two kills within 8 s at 60 %; from nothing
one starts at about 0.1 a minute. A death ends a hot one; 45 s of rest follow any. The brain
holds it, from its own stream, told `ai_bot_streaks` (default 1) as an event as it is told
anything, off until then so a recording from before them replays as it was. The aim and lead
are the brain's; the reaction and recognition the record carries to the main thread, where
they run. It shows as `streak` in `/ai/bot/<id>/trace` and the AI tab, a console line at each
end, and a word in chat if chat is on. `ai_bot_streak <name> hot|cold` starts one by hand, for
the aim range.

## 6. Navigation from the map tools' `.nav3d` (ruling 2026-11-01)

The nav source is the `.nav3d` file `../source-sdk-map-tools` writes when a
map is compiled (§1.1, "Map tools"). The HL2MP binding loads it, managed
only, through map-tools' own reader, derives the AI's graph for the player
hull from the clearance grid, and caches the derived graph by the bsp and
`.nav3d` hashes. A missing or mismatched file is a refusal naming the map
and the expected file, never a fallback (§6.3). The first draft's runtime
hull-trace sampler is **dropped** as a nav source; a small trace-based
validator stays as evidence only (§6.3).

**No stock nav-mesh logic** (ruling 2026-11-01: "map tools does write
nav3d, which must be used for nav mesh; do not use stock's nav mesh
logic"). The `.nav3d` is the only nav input, and everything built over it
is ours: the player-hull graph derivation, A*, the flow fields, path
smoothing, cover and vantage. Nothing is ported, translated or modelled on
stock nav code: no `.nav` files or loader, no `CNavMesh`/`CNavArea`/
`TheNavMesh` (`src/game/server/nav_*.cpp`), no `nav_generate`, no NextBot
path code (`NextBotPath*`, `PathFollower`, `ChasePath`), and no stock
nav-area concepts (hiding spots, encounter spots, sniper spots, place
names), where these come from the `.nav3d`'s own data or our derivation
instead. Today `.nav3d` is written by `ssmap link` (`LevelNavFromPack.cs:114`
in map-tools calls `Nav3dWriter.Write`), so the `ss_ai_*` maps built through
`link` (§6.6) have nav from the start; M1 extends the same writer to
`ssmap vbsp`/`all` for the recompiled dm_lockdown (§6.4). A fact holds the
rule: no file under `src/ai/` has a `docs/valve-header-new.tsv` row citing a
stock nav or NextBot path source (`nav_*.cpp`, `nav_*.h`, `NextBotPath*`),
and `SourceSharp.Ai*`'s IL names no type with `NavMesh`/`NavArea` in its
name (mutant: add one → red).

### 6.1 Getting the reader into this repo

`Nav3dReader` lives in `src/SourceSharp.MapFormats/Nav/` of the map-tools
repo, an assembly with no dependencies (format §14: "the mod references
`SourceSharp.MapFormats`"). Nothing names how (§1.2). The house pattern for
a sibling repo's assembly is a **package from a local feed with a pinned
version**: `TF2.Descent.Rules.csproj` restores `SourceSharp.Host.Contracts`
`$(HostContractsVersion)` from `$(HOST_ROOT)/bin/nupkg` (`Makefile:296`).
So: a `MapFormatsVersion` property in `Directory.Build.props`, a
`PackageReference` in `SourceSharp.Ai.Hl2mp.csproj` and in
`SourceSharp.Ai.Tests.csproj`, restored from `$(MAPTOOLS_DIR)/bin/nupkg`
(the Makefile already knows `MAPTOOLS_DIR`, :526-540), and a map-tools item
to pack it (§6.4 item M0). A project reference across repos is rejected:
CI and a fresh worktree have no sibling checkout, and a version pin is what
makes "the nav I built matches the reader I run" checkable (the package
version is written into the derived graph's cache header). Memory
`host-sdk-rev-every-drop` applies: each map-tools drop gets a new version.

### 6.2 What the file gives, what the binding derives

**Given by the file** (format `docs/nav3d-format.md`, version 2, §1, §9,
§10, §11): free-space leaves per voxel column (16 u voxels in 256 u cells)
with a clearance record per clip class answering any agent box; per leaf
the floor height and whether it is walkable, water and ladder flags, a cost
multiplier; `stepHeight` and `jumpHeight` (56 = a crouch jump) in the
header; **jump links** between walkable floors up to 56 u apart and 100 u
away, bidirectional (up by jumping, down by dropping; format §9.2);
dynamic obstacles (`func_door`, `func_door_rotating`, movers, `func_brush`
toggles, breakables, `prop_physics*`, `prop_dynamic*`) as open space tagged
with the entity's name, with `ObstacleLeaves(o)` naming the leaves a change
affects (format §10); points of interest; the level id. Neighbours and
components are derived at `Open` by the reader itself (format §8).

**Derived by the binding at load** (`NavGraphFromNav3d`, a pool job, pure
over the reader's answers; cached):

| derived | how |
|---|---|
| the two clearance classes | `Standable(leaf, z, 32, 72, Player, shut)` for `Stand`, `(32, 36)` for `Crouch` (the HL2MP hulls, `MoveConstantDefaults.Stock`); a leaf standable only crouched is a `Crouch`-only cell |
| one AI cell per standable leaf column | the AI's 2D graph node; its floor point is the leaf's floor |
| `Walk` edges | reader `Neighbours` with `StepUp ≤ stepHeight` (the file's 18 matches `sv_stepsize`; a fact diffs them) |
| `Jump` vs `CrouchJump` edges | the file's jump links split by rise against HL2MP's numbers: rise ≤ `StockJumpHeight` 21 + step 18 → `Jump`, else (≤ 56) → `CrouchJump`; the thresholds are pinned by a fact against the managed movement code — the file does not know which agent clears which arc (format §9.2: "its own clearance's answer at run time") |
| `Drop` edges | the down direction of a jump link, and any down-neighbour whose fall is within the safe-fall height (from the movement constants, quoted in the fact) |
| `Ladder` edges | leaves with the ladder flag, joined bottom to top |
| `Door` edges and the obstacle table | each `DYNO` door becomes a passable edge with cost + wait and a `blocking[o]` flag the binding keeps current from the door entity's state (a `DoorMoved` event; the entity found by the obstacle's name, format §10); props and breakables likewise (`PropMoved`) |
| water, hazards | the water flag → cost 2 (the file's) ; `trigger_hurt` volumes from the entity lump → forbidden (the file does not mark them) |
| static LOS bitsets for cover/vantage (`cover(cell, from)`, `vantage(cell, path)`, read by §5.4) | a voxel ray through the file's solid/free columns between cell pairs within 1,024 u — **no engine traces**: the grid is the world at 16 u, good enough for planning (perception never reads it, §4.1) |
| `MapKnowledge` items and spawns | from the entity lump as before (§5.0); the file's points of interest, where the map's author set them, add hints |

**Breakables** (ruling 2026-11-02, §12.1). `NavObstacleField` marks the cells of something a gun can break `NavCellBlocks.Breakable`: a `prop_physics*`, `func_physbox*`, `func_breakable` or `func_breakable_surf` with 1 to 150 hit points, not trigger-only, and not an explosive drum (dm_lockdown has 21; its 34 wood crates are what this is about). A step into one costs 100 u over the edge: a crate across a corridor, four or five cells, is worth about 500 u of walking round, so a short way round is still taken. `BrainDriver.Break` carries it out as it does a door: within 16 route steps and 256 u, down a shot's clear line (`EngineBreakableAim`), with no one in its view (its look is not on an actor) and no one-shot to press, the bot looks at the middle of it and taps fire, walking on until 72 u off, then standing, near enough for a crowbar. After 5 s without it going, it gives up on it and asks the follower to route round. Unbreakable bodies are as they were. The hit points are read once, when the body is enrolled; a person can tell a crate from a safe. What is in the bot's way is its own knowledge (§6.2's views). Gun, not melee: the weapon in hand, so a swap is not needed; a bot with a crowbar in hand walks up and swings.

Cache: `bin/<config>/mods/test/ai-nav/<map>-<sha256(bsp)[:16]>-<sha256(nav3d)[:16]>-v<MapFormatsVersion>.navgraph`,
rebuilt on any hash or version mismatch; a fact mutates one byte of the
`.nav3d` and sees a rebuild. The derivation's cost is measured in Phase 2
(§12.3); the first draft's sampler numbers are gone.

### 6.3 Refusal, binding and the validator

Loading: `maps/<map>.nav3d` beside the bsp, read through `IFwdBaseFileSystem`
(`ReadAll`, pathId `GAME`). **Missing → refusal**: `[SourceSharp/Ai] no
navigation for dm_lockdown: expected maps/dm_lockdown.nav3d` on the console,
no bot is added (`ai_bot_add` answers the same line), and the live gate's
bots step fails. **Mismatched → refusal**: the file's level id must match
the bsp's worldspawn `ss_level_id` (reader `MatchesMap`, format §12); for a
stock bsp that carries no such key the file must instead name the bsp's
checksum (`BspMapChecksum`, the binding map-tools already uses for `.map2d`;
§6.4 item M2 adds it to the nav header), and a file naming another bsp is
refused by name. No silent fallback of any kind (CLAUDE.md: a missing input
is a failure).

**Validator** (kept, small, evidence only): `ai_nav_validate [n]` (debug
command) and a slow-tier fact run through the live scenario harness: for `n`
(default 200) seeded random standable cells, an engine `Hull` trace of the
standing box at the cell's floor must be clear, and for `n` random solid
voxels adjacent to a cell a trace must hit; both from the main thread. It
reports mismatches as a count and a list, and the fact fails above 0.5 %.
**Ruled 2026-11-02 (the coordinator): three arms, each reported and gated
on its own**, because the solid arm cannot meet 0.5 % for a bsp-built file
(map-tools over-estimates solids by design, format §17.6):

| arm | asks | ceiling |
|---|---|---|
| **standing** | the nav stands a player, the world blocks one | ≤ 0.5 % |
| **floor** | the nav stands a player, the world has no ground within the step height + 1 voxel below (a phantom floor: the case that routes a bot over air) | ≤ 0.5 % |
| **solid** | the nav is solid, the world is open | ≤ 3 %, drift evidence only |

The 32 u floor-shift mutant still turns the gate red; each arm has its own
mutant (`tools/ai-mutations validator-standing|validator-floor|validator-solid`).
A red floor arm on a map whose nav waits on a map-tools fix may be tolerated
only through a named waiver row the coordinator removes at the lock bump
(none is needed: dm_lockdown's floor arm is green, §12.3).
Its purpose is to catch a `.nav3d` built from geometry that drifted from the
shipped bsp (a stale build, a wrong tool version) — §6.4 — not to build anything.

### 6.4 Map-tools items (approved 2026-11-01: "can update map tools repo to make nav3d from bsp files"; still a plan, no writes there yet)

Verified read-only at map-tools tip `83bbf57`. One real item (M1) plus two
thin ones it needs (M0, M2); the earlier decompile route is gone (§12.1).

| id | item | what exists | what is new (files in `../source-sdk-map-tools`) |
|---|---|---|---|
| M0 | **Package `SourceSharp.MapFormats`** into `bin/nupkg` with a version | the project, no dependencies | a pack target (the host's pattern) and the version bump rule; `src/SourceSharp.MapFormats/SourceSharp.MapFormats.csproj` (package metadata), a `Makefile`/script target |
| M1 | **`ssmap nav3d <map.bsp> [-out <map.nav3d>] [-game <dir>] [-nav-codec <codec>]`: build the navigation straight from a compiled bsp** (named like `ssmap map2d <map.bsp>`, README:496, which builds the other per-map file from a bsp) | `NavGeometry.FromBsp(BspData, modelBounds)` (`src/SourceSharp.MapTools/Nav/NavGeometry.cs:114-117`: brushes via `NavBrush.FromBspIndexed`, `src/SourceSharp.MapFormats/Nav/NavBrush.cs:289`; obstacles, `info_ladder`/`func_useableladder` ladders and `prop_*` hulls from the entity lump, a prop's hull from `modelBounds`); `NavClearanceBuilder.Build(geometry, region, settings)` (`NavClearanceBuilder.cs:67,77`); `Nav3dWriter.Write`; `LevelNavFromPack.Plan` (`LevelNavFromPack.cs`) is the rooms-only plan type; `Assets/` reads studio models and `.phy` (README:141) for `modelBounds` | `src/SourceSharp.MapTools/Nav/LevelNavFromBsp.cs`: a plan type for a **non-rooms map** — a cell grid (256 u cells) laid over worldspawn's model bounds, every cell "placed", one `NavClearanceBuilder` region per cell (or one region and a split), `NavSettings` from the command line with the link's defaults (`stepHeight` 18, `jumpHeight` 56, 100 u reach, voxel 16), `modelBounds` answered from the game dir's models through `Assets/` so **static props' hulls** are solid, **displacements** read from the bsp's disp lumps into `NavGeometry` (check how `FromBsp` treats them today and add them if it does not — the only open point inside M1), **playerclip** brushes as the player clip class (`CONTENTS_PLAYERCLIP` from the brush lump, format §5.5); `src/SourceSharp.MapCompile/Nav3dCommand.cs` (the command, `Program.cs` table entry, README section); **tests** in `src/SourceSharp.Tests/MapCompile/`: a small bsp compiled in the test from a tiny VMF (a room with a step, a ledge, a ladder, a door, a prop, a clip brush) → `ssmap nav3d` → leaves, floors, jump links, obstacles and ladders equal the expected set; obstacle names and ladder count equal the entity lump's; and the **determinism fact: the same bsp twice → byte-identical `.nav3d`** (sha256), as map-tools' own fact |
| M1' | **`ssmap all` (and `vbsp`) write `.nav3d` through the same path** | `MapCompiler.cs` has no nav output today | after vrad, `MapCompiler` calls `LevelNavFromBsp` on the bsp it just wrote; `-no-nav` / `-require-nav` as `link` has (README:486); a thin call, no second builder |
| M2 | **Bind a `.nav3d` to a bsp by checksum** (a stock bsp has no worldspawn `ss_level_id`, format §12) | `BspMapChecksum` (`Bsp/`, README:141) is the checksum `.map2d` binds to | a `bspChecksum` header field (format version bump, `docs/nav3d-format.md` §3.2/§12/§16, `Nav3dFormat.cs`, `Nav3dWriter.cs`, `Nav3dReader.cs`: `MatchesBsp(checksum)` beside `MatchesMap`), written by M1 for every bsp-built nav (and by `link`, harmlessly); the format's `levelId` stays for linked maps |
| M3 | Player-hull movement links | jump links up to 56 u / 100 u are in the file (format §9.2); which agent clears them is run-time | nothing in map-tools: the binding splits links by HL2MP's numbers (§6.2) |

M1 is the only sizeable item; the user's go-ahead covers it. It also
serves any other stock bsp later with one command.

#### 6.4.1 `make` builds dm_lockdown's `.nav3d` per tree (the commit-policy choice)

**Per tree, not committed**, the way `ss_sandbox.bsp` is built: `make map`
gains a `nav` arm (`Makefile:640-652`) and a `NAV_MAPS := dm_lockdown` list
beside `GENERATED_MAPS` (:579) and the `LINKED_MAPS` of §6.6; `make debug`
runs `ssmap nav3d game/mod_test/maps/dm_lockdown.bsp -game game/mod_test`
through the pinned ssmap (`$(SSMAP)`, `Makefile:539-540`) once per tree,
writing `game/mod_test/maps/dm_lockdown.nav3d` (gitignored, like the
compiled sandbox, never copied between trees — CLAUDE.md) with a stamp
`dm_lockdown.nav3d.stamp` (bsp sha256, map-tools commit, `MapFormatsVersion`)
so a rebuild is a no-op until the bsp or the tools change. Why not commit
it: the input (the stock bsp) is already committed and the output is a pure
function of it and the pinned tools, so a committed copy would only drift;
and the clean-tree daily gate already runs `make setup` + `make debug`,
which already compiles the generated maps, so one nav build per tree is the
same shape of cost (measured in Phase 2, §12.3; if it exceeds 2 minutes on
dm_lockdown the choice is revisited to a committed file with provenance,
and the plan says so rather than hiding the number). **Pinning:** map-tools
gets a lock like `valve-sdk.lock` — `maptools.lock` (a commit sha) that
`make setup` checks `MAPTOOLS_DIR` against and refuses on a mismatch, so
"the nav I built matches the reader I run" is a checked fact, not a hope;
`MapFormatsVersion` (§6.1) is bumped in the same commit as the lock.
**Refusal stays:** a missing or stale `.nav3d` (checksum mismatch, M2) is
refused at level load naming the map and the expected file (§6.3); `make`
is what produces it, `source#` never builds one.

**Nothing here blocks the bot work**: the core and the replay harness run
on hand-built graphs (Phase 1–2), and the `ss_ai_*` maps (§6.6) come out of
the rooms pipeline, which writes `.nav3d` today, so Phases 3–5 have real
nav before M1/M2 land. `ss_sandbox` gets a `.nav3d` once M1' lands.

### 6.5 Target maps and their nav, in order

| map | source | nav today | nav route | when |
|---|---|---|---|---|
| `ss_ai_*` (§6.6) | room library VMF + `level.yaml`, committed | — | `ssmap link` (writes `.nav3d` today) | Phase 2 onwards |
| `dm_lockdown` | stock bsp, no VMF | none | `ssmap nav3d` (M1) run by `make` per tree, bound to the bsp's checksum (M2) | Phase 2 (as soon as M1 lands), live bot work on it from Phase 3 |
| `ss_sandbox` | generated VMF, `ssmap all` | none | M1' (`ssmap all` writes it) | after M1'; not needed by the bots |

### 6.6 Purpose-built test maps (ruling 2026-11-01: "can also make new maps to test bot features")

Made through the **rooms pipeline** (`ssmap link`, the one path that writes
`.nav3d` today): each map is a small room library VMF plus a `level.yaml`
under `game/mod_test/maps/src/ai/` (committed sources; the authoring plan's
`src/mapgen` generator can emit the library VMF the way it emits
`ss_sandbox.vmf`, so brushes are code, not hand-drawn — memory
`map-authoring-plan`), compiled **per tree** like `ss_sandbox` (never
copied between trees, CLAUDE.md) by `make map MAP=ss_ai_sight`, which gains
a `link` arm beside the `all` arm (`Makefile:640-652`) and a `LINKED_MAPS`
list; `make debug` builds them the way `GENERATED_MAPS` are built. Our own
fixtures, so `ss_` names (memory `stock-classnames-ruling`); the entities
inside use stock classnames.

| map | exercises | scripted scenario (`tools/ai-scenario <map>`: headless game, `ai_sync 1`, fixed seed, bots + a scripted "human" driven by the same command path) | gate that can fail |
|---|---|---|---|
| `ss_ai_sight` | walls, a `func_door` that opens and closes, a `prop_physics` crate stack, a window, a grate, a second player as an occluder, half cover | the target walks a fixed route past each occluder; the bot stands at a fixed post | the sight event stream equals the expected per-occluder answers (seen / not seen / `visibleFraction` band); any deviation is red |
| `ss_ai_hearing` | rooms at distances behind walls | footsteps, each weapon's fire and both-sides reloads at scripted distances | heard / not heard per sound equals the recipient-filter truth; a 357 reload is never heard |
| `ss_ai_nav` | steps, a ledge at jump reach, one at crouch-jump reach, a drop, a `func_useableladder`, a crouch-only crawlspace, a door, water, a `trigger_hurt`; `item_healthkit`/`weapon_*` spawns with respawns (items and map knowledge, merged here) | the bot is sent to each pickup in turn | every objective reached within its time budget, the edge types used match the expected list, no `Stuck`, the items table shows the respawns at the expected ticks |
| `ss_ai_duel` | a small arena with two covers | the scripted opponent fires N rounds then reloads at fixed times | the push fires inside the true reload window and never outside; hold/retreat verdicts at scripted health/arming |
| `ss_ai_routes` | three routes between two bases, a camping balcony, a flank | the scripted opponent repeats a route, then switches; a second scripted opponent leads the scoreboard | route-prior mass and search cells match the expected sequence; a Headhunter passes the near opponent for the leader |
| `ss_ai_range` | a firing range: targets appearing at varied angles and distances | the targets' appearance schedule | the human-feel metrics of §3.4.4 computed on this map against the human reference recorded **on this map** (the user plays the same schedule once), so flick/tracking compare like with like |

Merged from the suggested set: "items and map knowledge" into `ss_ai_nav`
(the pickups are on the way to the nav objectives, and respawns need only
time); nothing dropped. Six maps.

Wiring: `tools/ai-scenario` runs one map's scenario and writes its
recording; the **scenario facts** of §8.2 replay those recordings (fast,
deterministic, in the `ai` leg); the live runs happen in the lane whenever
the feature changes, and three of them (`ss_ai_sight`, `ss_ai_nav`,
`ss_ai_duel`) join the **daily live gate** as steps after `bots`. A map
whose compile fails fails `make debug`, so a scenario never runs on a stale
map.

## 7. Visualisations and the per-bot inspector

### 7.1 Views

| view | content | live | offline |
|---|---|---|---|
| **Nav graph** | the derived cells coloured by clearance, edges by type (walk/jump/crouch-jump/drop/ladder/door), obstacle state, item cells; a selected objective's flow-field arrows; the underlying `.nav3d` leaves as a faint layer | web UI map tab layer from `GET /ai/nav?map=` (and `/ai/flow?cell=&class=`), drawn by `renderer.ts` beside the wireframe | `tools/ai-replay nav <map>` PNG via Skia; map-tools' own `ssmap nav <map.nav3d> --obj` (free leaves or floors as OBJ, `NavCommand.cs:32`) is the source-of-truth view of the file and is reused as is, not duplicated |
| **Perception** | each bot's eye cone (fov, range), lines to sighted actors (green) and to candidates refused at each stage (grey: range, yellow: cone, orange: PVS, red: trace), last heard positions as rings, perceived shots/reloads as ticks on a timeline | `GET /ai/bot/<id>/perception` polled per tick; in-game `IFwdDebugOverlay` lines/text behind `ai_debug_draw 1` | scrubber frame |
| **Belief map** | per opponent the cell-probability heatmap, arg-max marker, entropy, habit overlays (camp spots, route-prior heat) | `GET /ai/bot/<id>/memory` | scrubber frame; `ai-replay heat` writes PNG per N ticks |
| **Behaviour-tree trace** | the tree with the last decide's visited nodes, condition values, utilities, the chosen intent and its seq/expiry, the `reason` terms; `CommandRejected` reasons | `GET /ai/bot/<id>/trace` (ring of the last 64 decides) | scrubber panel |
| **Aim trace** (§3.4) | view-angle path (yaw/pitch over time) against the target's angular position, flicks and pursuit segments coloured, reaction delay marked, the envelope drawn as a band | `GET /ai/bot/<id>/aim` (ring of the last 600 ticks) | scrubber panel; `ai-replay aim` PNG |
| **Human-vs-bot distributions** (§3.4.4) | one histogram per metric, human reference over bot, with the KS statistic | — | `ai-replay metrics <human.airec> <bot.airec>` PNG set + JSON |
| **Live 3D map** (ruling 2026-11-02) | every player over the map's wireframe in the `Ai` tab (§7.4): each bot's body and name, aim, view cone, a line to each opponent by outcome, its follower's route, goal and target, the sounds it heard fading with age, where it last saw those out of sight | `GET /ai/world`, about 5 Hz while the tab shows | — |
| **Record/replay scrubber** | step a recording tick by tick (or decide by decide), all of the above at that tick, intent diff live-vs-replay highlighted | `ai_record start/stop` convars; live scrubbing = `ai_sync 1` + `ai_step` | the whole point: the web UI loads a `.airec` through `POST /ai/replay/load` served by the dev API (file read, no game needed beyond the API process) |

### 7.2 The per-bot inspector (ruling 2026-11-01): web UI only

One inspector per bot with three parts:

- **Memory:** known actors with confidence, last seen/heard (where, when),
  health estimate, the **ammo estimate** (range, histogram sparkline,
  reload-in-progress and its end tick, as uncertainty: a wide bar for a
  wide range), the learned habits (route-prior heat, camp spots, favourite
  pickups, engagement-range histogram, retreat/aggression, reload style),
  the items table (known / seen present / seen absent / expected respawn),
  investigations, and the current predictions per opponent (arg-max cell +
  entropy, next intent + score, `P(empty)`, reload window).
- **Skill allocation:** the ten skills (§10) with points spent on each
  (`ui.Meter` + number), the pool and the remainder, the preset or profile
  name, and the derived parameters (aim error, reaction, tracking lag,
  turn peak, hearing, memory half-life, push trust, …).
- **Doing and planning:** the active behaviour-tree path with each chosen
  node's utility and why (the `reason` terms: `ammoTerm`, `scoreboardTerm`,
  cover, distance), the current intent and its expiry, the goal (cell,
  actor or item), the path corners and the flow-field target, the
  push/hold/retreat verdict and its window arithmetic, and a scrolling list
  of the last 64 decisions.

**Where it lives: the web UI only** (ruling 2026-11-01: "bot inspector
needs no in game ui"). The **web UI** (`src/webui`, an `Ai` tab with a bot
list and the three parts, over `/ai/bot/<id>` which merges
`memory|skills|trace|aim`) is the inspector: it needs no second window on
the game machine, it draws heatmaps and the aim trace, and it works
**offline** from a recording (the scrubber of §7.1 shows the same three
parts at any tick). It reads the `BotInspectRecord` the core builds per
decide, served by the server binding's dev-API routes, so nothing about a
bot's mind is networked to clients: no carrier entity, no user message, no
client-side reader, no in-game screen.

Facts (§8.2): `/ai/bot/<id>` returns the record's three parts with the
values a scripted brain step produced (live through the dev API, offline
through `POST /ai/replay/load`, the same values at the same tick); the ammo
uncertainty bar width equals the range; the decision list shows the
`scoreboardTerm` and `ammoTerm` of the chosen node; web UI tests for the
`Ai` tab over a recorded sample (a full memory, an empty one) in the web
UI's own test harness.

### 7.3 The web UI and replay tool

Plumbing (all new): a generic core hook `IDebugRouteProvider` in
`Debug.Api.Server.Interfaces` (data-only: `IReadOnlyList<DebugRoute
{ method, path, description }>` + a `Handle(request) → HttpReply`
implementation interface in `Debug.Api.Server`) that `DebugApiServer`
consults after its own switch; the binding registers one. `tools/debug-api`
gains `ai-bots`, `ai-bot <id> [memory|skills|trace|aim|perception]`,
`ai-nav`. The web UI (`src/webui`, Vitest tests beside `__tests__`) gets an
`Ai` tab (bot list, the inspector's three parts, the scrubber) and nav,
cone, heatmap and aim layers on the map tab, with golden JSON facts as
`DebugApiGolden*` do. `SourceSharp.Ai.Replay` (SkiaSharp, like `UiPreview`)
renders frames, computes the §3.4.4 metrics and is the oracle for golden
PNGs in the `ai` leg.

### 7.4 The live 3D map (ruling 2026-11-02)

A panel at the top of the `Ai` tab (`src/webui/src/ai/AiWorldPanel.tsx`, its
layers built by the pure `ai/aiWorld.ts`), over `renderer.ts`'s `View` and the
map tab's wireframe; the camera controls moved to `map/viewport/cameraControls.ts`
and are shared. It polls `GET /ai/world` through the page's `usePoll` every
200 ms, one call at a time, only while the tab shows and the browser tab is in
front. The selected bot is the tab's own slot, so its buttons and a click on a
marker or a label are one choice; it draws bright, the other bots dim (40 %).

| group | layer | what it draws | source |
|---|---|---|---|
| truth | Bots | a box and a marker at each living player, its name projected through `View.project` (humans in another colour, not selectable) | vision pass reads |
| truth | Aiming | a line from the eye along yaw and pitch, cyan, with a star at what a bullet would hit, or 2,048 u out if nothing is within 8,192 u | the engine's eye angles; a `MASK_SHOT` trace on the server |
| truth | Sees | the view cone (round, as the vision pass judges it, tilted with the pitch, drawn to 400 u), and a line to each opponent: seen, partly seen, recognising, or the §7.1 colour of the stage that refused it | `VisionPass` |
| plan | Going | the follower's own path, a diamond at its goal, a dashed line to the target where it truly stands | `NavFollower.Route`, the tree's `DoingRecord` |
| beliefs | Heard | at each place the bot believes it heard a sound in the last 5 s a ring as wide as the sound was loud, a line back to the listener, by kind, fading with age | `HeardLog` |
| beliefs | Remembers | a star where it last saw each opponent out of sight now, fading with confidence | the blackboard |

Also: Other bots (their lines off, their bodies on), Nav cells (off by default:
35,373 points on dm_lockdown, the links left to the map tab), Follow selected,
Fit players, a legend, a readout (tick, `live` or `STALE n s` past 1 s without a
new tick, the route's cost, the draw's), and a statement instead of a scene when
the route is not served, nothing answers, there is no map, or no bots.

**The route.** `/ai/world` answers every player in one call: `tick`, `tickSeconds`,
`map`, `navRefusal`, `costUs`; `actors[]` (slot, name, isBot, alive, at); `bots[]`,
each with `truth` (eye, yaw, pitch, fov, range, aimDistance, candidates: null
while dead), `going` (branch, leaf, goal, targetSlot), `route` (source `brain` or
`goto`, target, points), `stepping`, and `beliefs` (heard, remembered). Truth and
beliefs are apart in the answer because they differ: a bot's heard place carries
the hearing's error (§4.2). A brain stepping on a worker is not waited for: that
bot answers `stepping: true` without `going` and `remembered`, and the panel keeps
what it last said. Written through `AiJson`.

**The perception boundary holds.** A route is outside the bots' view:
`PerceptionCensusTests.NoBrainReadsTheWorldRouteOrTheHeardLog` holds that only the
route provider calls `AiWorldRoutes` and only the tap and the route touch
`HeardLog`, and `AiWorldRoutes` is a named reader in the census.

## 8. Tests

### 8.1 Leg and shape

`src/ai/tests/SourceSharp.Ai.Tests.csproj`, output `bin/$(Config)/ai-tests/`,
leg `'ai:tools/leg-floor ai && $(AI_LEG)'` in `MANAGED_TEST_LEGS`
(`Makefile:867`), `tools/leg-floor` derivation added (count of `[Fact]`s in
`src/ai/tests`), `SourceSharpTestGated` in `Directory.Build.props`. Slow
facts (≥ 2 s) go into `tools/test-tiers.tsv` via `tools/test-tiers measure
--write`. xUnit `[Fact]` only, one behaviour per fact; never the
`Run(Action<string,bool>)` shape. UI screens take the client UI tests'
loop too: `UiSourceUseTests`, `UiAllocationTests`, `UiNarrowTests`, lint,
and goldens (`UI_GOLDEN_WRITE=1 make managed-test
FILTER='FullyQualifiedName~UiGoldenTests'`, `docs/ui/authoring.md` §2).

### 8.2 Kinds (every one can fail; the negative arm is named)

- **Pure core facts:** memory rules (decay numbers, forget, negative evidence), predictors (§5.3 numbers, ammo included), flow fields (§6.3), BT runtime (a leaf runs once per decide; a failed child aborts a sequence; utilities pick the max; ties are seed-stable), skill curves and the pool (§10), steering (separation keeps ≥ 40 u between bots on a flat 10×10 graph; path heading changes ≤ 5° along a straight corridor).
- **Boundary facts:** §4.1 negatives, §4.2 recipient facts, §4.3 `PerceivedView` (no health/clip fields: a fact over the type's members), §4.4 reference/IL censuses with cp-snapshot mutants, §4.5 unperceived shots/reloads change nothing, §3.3 applier allow-list, envelope and the zero-native diff fact with its added-symbol mutant.
- **Ammo facts (§4.5, §5.3.4):** shots heard reduce the estimate by the number heard; shots not perceived do not; a perceived reload resets it; the push fires inside the reload window and not outside it; the bot never reads the truth (the `SnapshotBuilder` IL fact and the `ActorFacts` type fact); the accuracy numbers against the ignore-ammo baseline.
- **Headhunter facts (§5.4):** with the trait at 10 a bot picks the scoreboard leader over a closer low scorer; at 0 it picks the closer one; with nobody in sight the Hunt target is the leader's arg-max cell (a fixture where the nearest opponent's cell differs); the ranking reads only the scoreboard snapshot (the §4 no-truth IL fact covers the ranking code); the inspector record carries the `scoreboardTerm` of the chosen node.
- **Human-motion facts (§3.4):** no shot on the recognition tick; reaction delay ≥ `reactionMs` before aim moves; a flick's duration grows with distance (Fitts); overshoot occurs with the configured sign distribution; pursuit error grows with target angular speed; the look leaves the path direction at a corner (`CornerCheck`); strafe intervals are not periodic (autocorrelation at the mean interval < 0.3); fire stops within `overrunShots` of `SightLost`; a 180° reaction to damage from behind is a flick inside the envelope. Mutants: instant snap, no delay, path-locked look → red. **The spin-bot detector** fact over every scenario recording and the live recording.
- **Human-vs-bot metrics:** over the committed human reference set (if absent the fact **fails** — a missing reference is not a pass), every §3.4.4 metric's KS statistic is below the §12.3 threshold for the matched preset; the instant-snap mutant turns the angular-velocity gate red.
- **Thread-count determinism (§2.6):** one recording replayed at `ai_threads` 1, 2 and 4 gives byte-identical intents and traces; a mutant that lets two brains share a scratch array turns it red (the 4-thread arm diverges).
- **Hand-off facts:** events in = events processed across an induced 1 s stall (pooled transport with a sleeping brain); main-thread `OnPostThink` time unchanged during the stall (measured, not asserted zero); intents expire and bots hold; a step whose snapshot left the ring is skipped and counted, never run on a newer one; one-shot applied exactly once under slot re-application; a command for a bot killed that tick is dropped and counted; the pool is joined at shutdown (thread count before = after).
- **Scenario facts on recorded streams:** fixtures in `src/ai/tests/recordings/*.airec` (small, synthetic, committed) and the `ss_ai_*` scenario recordings of §6.6 (written by `tools/ai-scenario`, committed per map with the map source's hash in the header, so a changed map fails the fact rather than replaying stale geometry) — "bot hears a shot behind it, glances and investigates", "bot loses sight at a corner and searches the predicted side", "bot at 20 HP with an approaching opponent retreats to the nearest health", "bot hears an SMG1 run dry and pushes", "Headhunter passes a low scorer to hunt the leader". Each asserts the intent stream's shape (which move/look/action within N decides), not pixel positions.
- **Determinism:** a recorded live session (Phase 6 produces the first; kept under `recordings/live/`) replays byte-identical, inline and pooled; a mutant that reads `DateTime.UtcNow` in the brain turns it red.
- **Prediction accuracy with numbers:** over the committed scenario recordings, the position predictor's arg-max is within 2 cells of the truth ≥ 60 % of decides while unseen for ≤ 3 s (truth is in the recording's snapshot; the test reads it, the brain cannot); the baseline flat prior scores ≤ 40 % on the same recordings (so the number is evidence, not a tautology). Ammo: §5.3's numbers.
- **Nav facts (§6):** the derivation over a hand-written `.nav3d` (written with map-tools' `Nav3dWriter` in the test, a flat floor with a 18 u step, a 30 u ledge, a 50 u ledge, a 100 u pit, a 40 u ceiling, a door obstacle) yields exactly the expected cells and edge types (`Walk`, `Jump`, `CrouchJump`, `Drop`, `Door`, `Crouch`-only); the stand/crouch classes come from the reader's `Standable` with the HL2MP boxes; a missing file is a refusal naming the map and the expected path and `ai_bot_add` adds nothing; a file whose level id (or bsp checksum, once M2 lands) names another map is refused by name; cache hash refusal and a one-byte `.nav3d` mutation rebuilds; the reader package version is in the cache header; the validator fact (§6.3, slow tier) over `ss_ai_nav` and dm_lockdown reports ≤ 0.5 % mismatches and a mutant that shifts every floor by 32 u reports > 0.5 %; the nav's obstacle names and ladder leaves correspond one-to-one to the bsp entity lump's `func_door*`/`prop_physics*`/`func_useableladder` entities (count and names, `BspFile.Read`); `make map MAP=dm_lockdown` rebuilds the `.nav3d` when the bsp's hash changes and is a no-op when it does not (stamp facts, differential); a `maptools.lock` mismatch is a `make setup` refusal (its self-test).
- **Bot-setup facts (§3.5):** the pool: overspend refused, per-skill cap refused, exact spend accepted — in `SkillPool` (core) and again by `ai_bot_add`/`ai_bot_roster` on the server (a fact runs the command with an overspent `skills=` and sees the refusal line and no bot); save/load round trip of a profile with revisions (bytes → object → bytes identical); undo/redo (a sequence of 10 edits, 3 undos, 2 redos lands on the expected allocation; redo after a new edit is cleared); restore of revision n makes it current and appends "restored #n"; a `format: 2` file, an unknown skill, a level 11, a name with `/` are each refused by name; the three slider stops produce exactly the §10 preset allocations (and Expert is not reachable from the slider: a fact over the screen's stop list); the roster spec the Start button issues for "2 easy + 1 custom" is the expected string; UI goldens for `createserver` (default, with custom bots) and `boteditor` (mid-edit with points left, full spend, revisions open) at the preview sizes.
- **Inspector facts (§7.2):** live and offline routes agree at a tick; uncertainty bar = range; reasons shown; web UI tests for the `Ai` tab.
- **Mutation proofs** for every rule the plan quotes a number for: flatten the skill curve, drop the PVS stage, drop the recipient check, zero the route prior, read the true clip, ignore the scoreboard, instant snap — each named mutant must turn its fact red, run from a cp snapshot with fresh mtimes (CLAUDE.md "Mutation harnesses"); snapshot copies carrying a Valve header are deleted before the final `make test` (memory `mutation-snapshots-trip-checks`).
- **Live (gate, later):** a `bots` step after `second-client` in `tools/live-gate` `STEPS`: `ai_bot_add` ×4 on dm_lockdown, 60 s, assert ≥ 1 bot kill and ≥ 1 bot death from the kill feed, zero `CommandRejected` of kind `handle`, main-thread AI cost counters within budget (§9), the spin-bot detector over the step's recording, then `map-change` keeps the second load and the thread-count check. Listen server only (ruling 2026-11-01). Daily only (memory `live-gate-cadence`).

## 9. Phases, commit-sized steps, gates

Each phase ends with `make test` green (the `ai` leg included from Phase 1),
one reviewable commit per step, ported-logic files with
`tools/valve-header.txt` and a `docs/valve-header-new.tsv` row (the BT
vocabulary and vision rules port NextBot's; the rest is original and gets no
header). Before merging to main: `make check`. Lanes delegate by file
ownership; the generated-rows commit of §3.1 is serialised. Every AI commit
passes the zero-native diff fact (§3.3) except that one.

### Phase 0 — measure before building (no code lands except counters)

1. Measure the main-thread cost of 16 `BoxInPvs` + 32 `ITraceQueries.Line`
   per tick on dm_lockdown with one human (`make headless`, a temporary
   counter group on `/counters?group=ai-probe`), 300 ticks. Record the
   numbers in §12.3 with commit and config.
2. Measure the validator's trace rate (§6.3): 2,000 `Hull` traces in a loop
   at level load, wall time. Record. (The first draft's sampler is gone.)
3. Decide the per-tick budgets from the numbers (§9 budgets below are the
   *plan's* ceilings; the measured ones replace them in §12.3).

Gate: the two numbers are in this file with their instrument and commit.

### Phase 1 — core skeleton, inline transport, replay harness, the build facts

1. `src/ai/core` project, primitives (`AiVector`, `ActorId` with serial,
   `CellId`, `Tick`), event/snapshot/`PerceivedView`/`IntentCommand` types as
   `readonly record struct`s; `Brain.Step` that outputs `Hold`; the snapshot
   ring; the decide-tick rule (§2.3).
2. `InlineTransport`, `AiRecorder`/`AiReplayer`, the `.airec` format
   (versioned, length-prefixed records; memory `length-prefixed-buffers`),
   including the per-player usercmd record (§3.4.4).
3. `src/ai/tests` project, leg, leg-floor row, test-gated list; the reference
   fact (no Abi) with its mutant harness; the `PerceivedView` facts; the
   zero-native diff fact with its mutant.
4. `src/ai/hl2mp/server` project in `SourceSharpModGated`, mods.yaml listing,
   an empty `[SideService]` that logs on `OnLevelInitPostEntity`; boot live
   once (`make headless`) to prove the mod composes (memory
   `tf2-carrier-pitfalls`: `make test` cannot see a mod that fails to
   compose).
5. `SkillProfile`, `SkillPool`, the ten skills and the pool numbers (§10),
   `EditHistory` (undo/redo, revisions) in the core with their facts — so
   every later step reads parameters, never constants.

Gate: `make test` green with the new leg counted; the no-Abi and
zero-native mutants are red; a replay of an empty recording yields an empty
intent stream, and of a one-event recording the `Hold` intent with the
right `fromTick`; the pool facts green (overspend refused).

### Phase 2 — nav: the reader, the derived graph, flow fields, the first test maps

1. `NavGraph` + `FlowField` + A*/funnel + Catmull-Rom smoothing in the core,
   with the flow-field facts (§6.2: a `Stand` field never routes through a
   `Crouch`-only cell, a door costs, costs strictly decrease) and the heading facts on
   hand-built graphs (no map-tools dependency yet).
2. **Map-tools M0** (needs the user's go-ahead in that repo): pack
   `SourceSharp.MapFormats`; `MapFormatsVersion` + `PackageReference` here;
   a fact that `Nav3dReader.Open` reads a `Nav3dWriter`-written fixture.
3. `NavGraphFromNav3d` in the binding (§6.2): the derivation over the
   reader's answers, the `.nav3d` fixture facts (§8.2), the door/prop
   obstacle flags from entity state, the voxel-ray LOS bitsets; the refusal
   paths (missing, mismatched) with their facts; the cache with its hash
   facts; the validator command and its slow-tier fact.
4. **First test maps** (§6.6): `ss_ai_nav` and `ss_ai_sight` as room
   libraries + `level.yaml` under `game/mod_test/maps/src/ai/`, the
   `make map` `link` arm and `LINKED_MAPS`, built by `make debug`; measure
   the derivation time on `ss_ai_nav` (record in §12.3).
5. **Map-tools M1 + M2** (approved; a lane in `../source-sdk-map-tools`,
   in parallel with steps 1–4): `ssmap nav3d`, the checksum binding, the
   small-bsp tests and the determinism fact there; then here
   `maptools.lock`, `MapFormatsVersion` bump, the `make map` `nav` arm and
   `NAV_MAPS := dm_lockdown` (§6.4.1); dm_lockdown's `.nav3d` built per
   tree; its build time measured (§12.3); the validator run on it at
   `n = 2000` and the obstacle/ladder-vs-lump fact.
6. `IDebugRouteProvider` in the core (own facts), `/ai/nav`, `/ai/flow`; map
   tab layers; `tools/ai-replay nav` PNG + golden.

Gate: `ss_ai_nav`'s derived graph joins its spawn to every pickup by the
expected edge types, and dm_lockdown's joins every
`info_player_deathmatch` to every weapon spawn by a `Stand` route (facts
over the per-tree graphs, which skip only if the per-tree map or nav is
absent — the one allowed skip); the refusal facts green; the validator
count on dm_lockdown ≤ 0.5 %; the PNG golden matches; derivation and nav
build times recorded. Step 5 may land after step 6; Phase 3's live walk
then runs on dm_lockdown, else on `ss_ai_nav`.

### Phase 3 — the bot is a player: creation + command path (the generated-rows commit)

1. Vendor declarations restored + KEEP + the three `EngineServerVtbl` rows
   (`CreateFakeClientEx`, `IndexOfEdict`, `SetFakeClientConVarValue`);
   `tools/engine-forwarders --write`, `tools/native-symbols --write` (one
   commit, its message quoting the generated rows; no other native diff;
   ruled 2026-11-01, no wait).
2. `IBotPlayers` core service with facts (pending-name claim, `IsBot`,
   `FL_FAKECLIENT`, the fake client's `name`/`cl_playermodel`/
   `cl_defaultweapon` read back).
3. `IPlayerCommandRunner` core service (§3.2) with the clock-restore fact
   and the "same command, same outcome" fact; `IPlayerCommandObserver`
   core hook (§3.4.4) with a fact that a human's and a bot's commands both
   reach it.
4. `BotCommandApplier` over a first `HumanMotion` (reaction delay, envelope,
   flick/pursuit skeleton; the rest in Phase 5b), buttons, move frame,
   weapon select by slot, seeds; `ai_bot_add/kick/count` with the `skills=`
   and preset forms and the server-side pool refusal fact.
5. Live, on dm_lockdown (or `ss_ai_nav` if Phase 2 step 5 is still in
   flight): a bot that holds `Follow` along a flow field to a weapon spawn
   walks there (`make headless`, screenshot via `tools/debug-api`), picks
   it up (`PickedUp` event), and a human can kill it.

Gate: the facts of steps 2–4; the applier IL allow-list fact; the
zero-native fact over every commit but step 1; live walk observed and
logged (`[SourceSharp/Ai] bot 1 arrived cell …`).

### Phase 4 — senses on the main thread, memory, prediction, inspector data

1. `VisionPass` (range → cone → PVS → budgeted traces → recognition) with the
   §4.1 negatives; `SnapshotBuilder` + `PerceivedView` filter; IL census
   naming the two classes and the no-clip fact.
2. `ISoundEmitHook` in the core (own fact: the hook sees the final recipient
   set) + the taps (fire, both-sides reloads, steps, explosions, pickups,
   doors); `SoundHeard` classification with `weaponKind`; §4.2 facts.
3. `SeenFire`/`SeenReload` from the fire tap and the animation-event tap
   (§4.5), with the unperceived-changes-nothing facts.
4. Damage/death taps; HUD/scoreboard events with ranks.
5. `WeaponKnowledge` table (§5.0) diffed against the scripts; blackboard
   stores (§5.1, ammo estimate and reload-style habits included) with decay
   facts; habits; investigations.
6. Predictors (§5.3, including ammo/reload window) with the numbered facts
   and both baselines (flat prior; ignore-ammo).
7. `BotInspectRecord` in the core (the three parts as data), `/ai/bot/<id>`
   routes (`memory|skills|perception`), the web `Ai` tab's memory and
   skills parts, map-tab cone and heatmap layers, `ai-replay heat`.
8. **Maps:** `ss_ai_hearing` (§6.6) with its scenario; the `ss_ai_sight`
   scenario (map from Phase 2) now that the vision pass exists;
   `tools/ai-scenario` itself (headless game, `ai_sync 1`, seed, the
   scripted opponent driven through the same command path) and the two
   scenario recordings committed with their facts.

Gate: all §4 negatives and §5.3 numbers green; mutants (drop PVS stage, zero
route prior, read the true clip) red; per-tick main-thread cost of the
vision pass for 4 bots × 3 others ≤ budget from Phase 0 (counter
`ai.sense.us`, 300-tick mean, a fact on the inline transport in a scenario,
and the live counter).

### Phase 5 — deciding: BT runtime, skills, the HL2MP trees, the inspector

1. BT runtime (sequence, selector, utility-selector, condition, action,
   decorator: cooldown/once/timeout) with per-node trace ring and `reason`
   terms; facts.
2. Skill curves (§10): JSON `game/mod_test/scripts/ai/hl2mp_skills.json`
   (read via `IBaseFileSystem` on the main thread, handed to the core as
   data); the four presets as read-only profiles; per-parameter "knob
   moves" facts; Headhunter's `rankBonus` curve.
3. HL2MP trees: `Survive` (retreat/heal/armour), `Fight` (engage by weapon
   family; **Push/Hold/Retreat on ammo**, own-reload management, §5.4),
   `Hunt` (Headhunter-aware), `Search`, `Ambush`, `Deny`, `Arm` (collect
   weapons/ammo by value), `Idle roam`, each reading predictions as §5.4;
   the stock HL2MP bot behaviours (`hl2mp/bot/behavior/`: attack,
   melee_attack, get_ammo, get_health, get_prop, move_to_vantage_point,
   retreat_to_cover, seek_and_destroy) are the vocabulary reference, ported
   as tree shapes, not code.
4. Steering (separation, smoothed corners with clearance, non-periodic
   strafe/range per weapon, glances and corner checks) with facts.
5. Scenario recordings (§8.2, the ammo and Headhunter ones included) and
   their facts; `/ai/bot/<id>/trace`; the web inspector's "doing and
   planning" part and the BT trace panel.
6. **Maps:** `ss_ai_duel` (reload windows, push/hold/retreat) and
   `ss_ai_routes` (memory, prediction, Headhunter) with their scenarios and
   recordings; the `ss_ai_nav` scenario (every pickup in turn) now that
   trees exist.

Gate: each §10 monotonicity fact green with its flattened-curve mutant red;
scenario facts green; Headhunter and ammo facts green; zero allocated bytes
over 1,000 steady-state brain steps (fact); AI cost per bot per decide
≤ 2 ms (plan ceiling; measured value recorded); the web inspector's tests
green over the recorded samples.

### Phase 5b — human motion: the model, the reference sessions, the metric gates

1. `HumanMotion` complete (§3.4.1–3.4.3): Fitts flicks with overshoot and
   correction, pursuit lag/error, drift/noise, recoil fraction, crosshair
   placement, fire styles and overrun, mistakes, glances, pauses, walking;
   facts for each; `/ai/bot/<id>/aim` and the aim-trace views.
2. `ai-replay metrics` (§3.4.4) over any two recordings; the metric
   definitions have facts on synthetic streams (a known flick yields the
   known peak; a known reaction yields the known delay).
3. **`ss_ai_range`** (§6.6) with its target schedule, then the **human
   reference sessions**: the user plays `ss_ai_range`'s schedule once and
   dm_lockdown freely with `ai_record start` (several sessions, ≥ 500
   flicks and ≥ 50 engagements in total); anonymised recordings land
   locally; the ones the user approves are committed under
   `src/ai/tests/recordings/human/`.
4. Bot sessions at each preset against the same map (`make headless`, 4
   bots, 5 min each) recorded; the KS statistics computed and the
   thresholds set from the numbers (§12.3); the metric gates and the
   spin-bot detector facts land with their mutants.
5. Tune curves until the gates pass at every preset; each retune is a
   commit with the metric table in its message.

Gate: every §3.4.4 metric within its recorded threshold for every preset
whose reference exists; the spin-bot detector green on every recording;
the instant-snap, no-delay and path-locked mutants red; a missing human
reference fails the leg rather than skipping.

### Phase 5c — bot setup when creating a server (the screens)

1. `SourceSharp.Ai.Hl2mp.Client` + `.Ui` projects, mods.yaml `client` and
   `client_ui` lists, `AiUiSources.cs` interfaces; boot live to prove the
   client composes.
2. Profile store over `IFwdBaseFileSystem` (`cfg/ai/bots/<name>.json`,
   §3.5): save/load round trip, refusal facts, name validation.
3. `ai_bot_roster` server convar + `OnLevelInitPostEntity` spawn, with the
   server-side refusal fact and the dedicated `profile=` arm.
4. `CreateServer` screen (map, max players, bots count, difficulty slider
   with three stops, custom list, Start) + samples + lint + goldens; the
   issued-commands fact.
5. `BotEditor` page (ten rows, meters, ±, derived parameters, points left,
   style name, undo/redo, save/save as/load, revisions/restore) + samples +
   goldens; the history facts.
6. Live: from the screen, start dm_lockdown with 2 easy + 1 custom bot;
   the three appear in the scoreboard with the expected skills (web inspector).

Gate: all §8.2 bot-setup facts green; goldens committed with the PNG paths
looked at; `make ui-lint` 0 findings; live start observed.

### Phase 6 — the worker pool, stall/teardown, record/replay live, gate

1. `AiWorkerPool` + `PooledTransport` (§2.7: per-bot serialisation,
   slot-order merge, per-bot seeds, flow-field jobs), `ai_threads`; the
   hand-off facts (§8.2) and the 1/2/4-thread determinism fact with its
   shared-scratch mutant.
2. `ai_sync`, `ai_record`, `ai_step`; first live recording committed under
   `recordings/live/`; determinism fact inline vs pooled vs recording.
3. Replay scrubber in the web UI (`/ai/replay/*`) with a golden JSON fact.
4. dm_lockdown's nav is already per-tree build output (Phase 2 step 5);
   here the gate's clean-tree run proves `make setup` + `make debug` build
   it (a gate step that fails on a missing or stale `.nav3d`, the §6.3
   refusal line being the evidence).
5. Live-gate `bots` step (§8.2), run by hand once (`tools/live-gate --steps
   bots,map-change --passes 3`) and reported; then daily; the three
   `ss_ai_*` steps (§6.6) added beside it.

Gate: the determinism facts over the live recording at 1, 2 and 4 threads;
the stall fact; two map loads with thread count back to baseline (gate
step); the live counters within the §12.3 budgets over 3 passes.

### Phase 7 — tuning pass and the TF2 hand-off (not in this plan's scope to execute)

1. Perf pass with numbers (CLAUDE.md: after the port): batching the vision
   traces into one crossing if `ai.sense.us` dominates; `[SuppressGCTransition]`
   only where the audit in memory `suppressgctransition-reentry-crash` allows.
2. Write `docs/plans/tf2/stage5_bots_plan.md` as a binding-only plan over this
   core: class/role trees, TF2's `.nav3d` (never stock `.nav`, §6) loader, TF2 taps, Soloness back
   as a team trait. The core must need no change for it; if it does, that
   change lands here first.

### Budgets (plan ceilings, replaced by Phase 0/2/4/5/5b measurements in §12.3)

| what | instrument | ceiling |
|---|---|---|
| main thread, sense + publish + apply, 8 bots, 66 tick | `ai.main.us` counter group on `/counters`, 300-tick mean | ≤ 1,000 µs/tick (6.6 % of 15 ms) |
| of which vision traces | `ai.sense.traces` count, `ai.sense.us` | ≤ 32 traces, ≤ 400 µs |
| worker pool per bot per decide (10 Hz), any thread count | `ai.brain.us` per bot | ≤ 2,000 µs |
| worker pool, 8 bots, total CPU | `ai.pool.us` per second | ≤ 25 % of one core |
| `.nav3d` read + graph derivation, `ss_ai_nav` then dm_lockdown, debug | log line `[SourceSharp/Ai] nav derived N cells from M leaves in T ms` | unmeasured; the derivation is a pool job, so only the read blocks the load |
| nav cache load | same line | ≤ 100 ms |
| validator, 2,000 traces | `ai_nav_validate` report | unmeasured (Phase 0 step 2) |
| steady-state brain allocation | `GC.GetAllocatedBytesForCurrentThread` over 1,000 steps | 0 bytes |
| human-vs-bot distance | KS statistic per §3.4.4 metric | ≤ 0.25 until measured |
| snaps > 90° per minute | spin-bot detector | ≤ 6 until measured |

## 10. Skill and difficulty: ten skills, one point pool (rulings 2026-11-01)

**The ten skills.** Appendix B's ten, with **Soloness replaced by
Headhunter** (ruling 2026-11-01): in free-for-all HL2MP Soloness drove only
`avoidBotsWeight`, a knob nobody would spend points on; Headhunter is a real
trade-off a player recognises, and keeping ten keeps the pool arithmetic,
the editor's rows and the inspector's meters at ten. TF2's binding restores
Soloness as its team trait beside these (its pool then has eleven rows; the
core's `SkillProfile` is a named vector, not a fixed ten). Each skill is a
level 0–10 and maps through a JSON curve to the parameters the brain reads:

| skill | parameters it drives | observable (fact: monotonic in level, mutant: flat curve) |
|---|---|---|
| Accuracy | `aimErrorDeg`, `aimNoiseDeg`, `trackingLagMs`, `pursuitGainErr`, `flickOvershootPct`, `recoilControl`, `leadQuality`, `staleAimPct` — **flick accuracy and tracking lag, never raw turn speed** | mean angular error ↓, time-to-acquire ↓ (inside the envelope at every level) |
| Alertness | `fovDeg` (≤ 90), `sightRange`, `hearingAccuracy`, `recognizeSeconds`, `reactionMs`, `glanceRate`, `placementSkill` | detection delay ↓ |
| Aggression | `preferredRange` per weapon family, `chaseSeconds`, `hesitationPct` ↓ | mean engagement distance ↓ |
| Cover | `coverWeight`, `reloadRetreat`, `reloadBelowPct`, `peekSeconds` | share of time in cells unseen by the target ↑ |
| Tenacity | `memoryHalfLifeS`, `searchSeconds`, **`grudgeWeight`** (§5.4) | search time ↑ |
| Cunning | `routeAltWeight`, `ambushWeight`, `predictionDepthS` | share of non-shortest approaches ↑ |
| Discipline | `fireRangeGate`, `burstLength`, `burstPauseMs`, `targetPriority`, **`pushTrust`**, **`pushMarginS`** (how far the ammo estimate is trusted, §5.4) | shots beyond effective range ↓; pushes inside the true reload window ↑ |
| Agility | `strafeWeight`, `strafeMeanMs`, `dodgeWeight`, `jumpUse` | projectiles dodged ↑ |
| Nerve | `retreatHealthPct`, `fleeOnDeathNearby` | retreats ↓ |
| **Headhunter** | `rankBonus` weight, `pathCapMultiplier`, `easyTargetDiscount` ↓ (§5.4) | share of engagements against the scoreboard leader ↑; mean path length to target ↑ |

**The pool (ruling 2026-11-01: a point pool replaces "no budget").** Pool
**60** points, per-skill cap **10**, ten skills (100 possible), so even a
full pool leaves 40 on the table: nobody is good at everything. Presets
and custom bots sit on one scale: a preset is a profile that spends part of
the pool; a custom bot may spend up to all of it; Expert spends it all,
which is why Expert is not a slider stop (§3.5).

| preset | spend | Acc | Ale | Agg | Cov | Ten | Cun | Dis | Agi | Ner | Head | stock recognition it matches |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Easy (slider) | 20 | 2 | 2 | 3 | 1 | 2 | 1 | 2 | 2 | 3 | 2 | 1.0 s (`hl2mp_bot_vision.cpp:128`) |
| Medium = `normal` (slider) | 35 | 4 | 4 | 4 | 3 | 3 | 3 | 4 | 3 | 4 | 3 | 0.5 s |
| Hard (slider) | 50 | 6 | 6 | 5 | 5 | 5 | 5 | 6 | 4 | 5 | 3 | 0.3 s |
| Expert (custom only) | 60 | 8 | 7 | 6 | 6 | 6 | 6 | 7 | 5 | 5 | 4 | 0.2 s |

**The spread** (ruling 2026-11-02, `SkillSpread`, pure; facts `SkillSpreadTests`).
A preset's levels are the mean of its bots, not their levels: each preset bot
draws its own from its seed. Two favourites are drawn; a walk of `(total + 2)
/ 5` moves (Easy 4, Medium 7, Hard 10, Expert 12) moves one point at a time,
first lifting the first favourite to two above the even spread, then to the
first favourite one move in 4, the second one in 4, any skill the rest, each
from a random skill that is no favourite while one has a point to give. Exact
total, cap 10, floor 1 (0 only for a total under 10). Over 500 seeds (`seed =
SeedFor(0x5EED0001, i)`, measured at this commit by a throwaway fact):

| preset | moves | best skill, mean (max) | lowest skill, mean | distinct of 32 | best traits of 32 | three draws |
|---|---|---|---|---|---|---|
| Easy 20 | 4 | 4.66 (7) | 1.00 | 32 | 9 | `3,1,2,1,3,1,1,2,4,2` `2,3,1,1,5,1,1,2,2,2` `2,2,3,1,3,1,1,1,1,5` |
| Medium 35 | 7 | 7.38 (10) | 1.26 | 32 | 8 | `2,5,3,4,3,2,3,3,7,3` `4,5,4,1,6,3,4,1,3,4` `7,4,2,3,2,3,2,2,4,6` |
| Hard 50 | 10 | 9.29 (10) | 1.78 | 32 | 9 | `3,7,5,6,4,4,5,4,10,2` `6,7,1,7,9,2,6,3,5,4` `9,7,2,5,2,5,4,3,5,8` |
| Expert 60 | 12 | 9.91 (10) | 2.29 | 32 | 10 | `4,9,8,6,6,4,7,3,10,3` `8,9,1,8,10,3,7,4,4,6` `10,6,5,6,2,5,7,4,5,10` |

The tag stays the difficulty ("(Medium)"); the name comes from the drawn
allocation. A recording replays because its BotAdded holds the drawn levels and
the seed. §10's monotonic facts and the presets' own facts read the fixed
allocations (`SkillPresets`, the means, and explicit levels) and are untouched;
the committed recordings hold their levels and replay unchanged; the scenario
harness's and the gate's placed bots spend their old preset's levels as named
custom bots (`skills=`) so their numbers still mean what they did.
The table above is each preset's mean: a bot's own Alertness, and so its recognition, varies with its draw.

**Style reads a height, competence a level** (ruling 2026-11-02, §12.1). A curve that says
`"reads": "style"` in the skills file is read at

    styleLevel = clamp(3.5 + 2.5 × (level − mean) / max(1, spread), 0, 10)

between its levels, `mean` and `spread` being the mean and standard deviation of the bot's
own ten levels (`SkillCurves.StyleLevel`). How far a skill sits above that bot's own mean, in
its own spread: Easy's favourite is about 2.7 levels up and Hard's about 4.3, and each stands
about two of its own spreads clear. 3.5 is Medium's mean, so a nearly even bot reads as about
a Medium one does. A curve without `reads` reads its level, and a recording's own curves
text keeps the reading it was made with.

| reads | curves |
|---|---|
| **style** | `preferredRangeScale`, `chaseSeconds` (Aggression); `coverWeight`, `reloadBelowPct` (Cover); `searchSeconds`, `grudgeWeight`, `giveUpHealth` (Tenacity); `ambushWeight`, `routeAltWeight`, `prefireChance` (Cunning); `prefireThrift`, `prefireBurstSeconds` (Discipline); `retreatHealthPct` (Nerve); `rankBonus`, `pathCapMultiplier`, `easyTargetDiscount` (Headhunter) |
| **level** | `aimErrorDeg`, `leadQuality`, `trackingLagMs`, `flickOvershootPct` (Accuracy); `glanceRate`, `reactionMs`, and recognition, sight and memory, which were never curves here (Alertness); `fireRangeGate`, `pushTrust`, `pushMarginSeconds` (Discipline: fire control and how far the estimate is trusted); `strafeWeight`, `strafeMeanSeconds` (Agility: a body's skill, and a bot's own strafing moves its hit rate, which the Medium calibration must not), turn speed |

New curve, 2026-11-03: `altFireChance` (Cunning, reading its level, §5.4): knowing when a grenade or a ball
pays is a tactic, and Discipline stays fire control. It is where the ruling's limit on Hard is set (§12.3). `fragChance` (Aggression, style), `fragKnack`, `fragAimDeg` and `fragCareless` (Cunning, level), §5.4; `aimRise` (Accuracy, level), §3.4.1.

New curves, 2026-11-02: `prefireChance` (Cunning, 0 to 1), `prefireThrift` (Discipline, 1 to
0.2) and `prefireBurstSeconds` (Discipline, 0.9 to 0.3 s), §5.4; `giveUpHealth` (Tenacity, 0.6, 0.3 and then 0): below it, with someone on it, a bot leaves the fight whatever its nerve,
which is what "Runs Away", "Quitter" and "Bails Out" say.

(Sums checked: 2+2+3+1+2+1+2+2+3+2 = 20; 4+4+4+3+3+3+4+3+4+3 = 35;
6+6+5+5+5+5+6+4+5+3 = 50; 8+7+6+6+6+6+7+5+5+4 = 60.) The Alertness curve
passes through stock's four recognition times at levels 2/4/6/7, so a
preset bot recognises as its stock namesake did. Headhunter sits at 2–4 in
the presets: a visible preference for the leader without a Hard bot
ignoring a kill in front of it.

**Facts:** every preset's sum equals its spend and fits the pool; a custom
vector above 60 or with a level above 10 is refused by `SkillPool` and by
the server; the style name is the top two skills (ties by table order); each
skill's observable is monotonic in its level with everything else held at
the Medium vector (the inline simulation of §8.2), and flattening that
skill's curve turns the fact red; `turnPeakDegPerSec` at Accuracy 10 is
still inside the envelope.

**Aim and reaction, tuned (2026-11-02; Medium per the ruling in §12.1).** The curves
are `aimErrorDeg`, `leadQuality`, `reactionMs`, `trackingLagMs` and
`flickOvershootPct` in `hl2mp_skills.json`, and the recognition table in
`VisionCurves`. Medium's `aimErrorDeg` comes from the user's own recording by
`tools/ai-aim-calibrate <recording>`, one command to re-run when another is made;
Easy, Hard and Expert follow it as `hitRateRatios` (0.48, 1, 1.2, 1.35) of its hit
rate, so they move when Medium does. The first targets (first shot 900 / 600 / 400 /
280 ms, hit rate 12 / 25 / 40 / 55 % strafing at 500 u) were interim: first shots land on
them (892 / 540 / 360 / 270 ms); hit rates are now the user's measure, not those.

| at the presets' Accuracy and Alertness | Easy (2, 2) | Medium (4, 4) | Hard (6, 6) | Expert (8, 7) |
|---|---|---|---|---|
| `aimErrorDeg`, was | 7.8, 7.4 | 1.55, 5.8 | 0.8, 4.2 | 0.2, 2.6 |
| `recognize_s`, stock | 0.5, 1.0 | 0.25, 0.5 | 0.12, 0.3 | 0.06, 0.2 |
| `reactionMs`, was | 160, 1000 | 100, 500 | 100, 300 | 100, 200 |
| `leadQuality`, `trackingLagMs` | 0.36, 212 | 0.52, 174 | 0.74, 125 | 0.95, 75 |

`aimErrorDeg` is now the standard deviation of a wander (0.7 s memory, smoothed
once more), 2.5 times wider at first sight and settling in about 0.6 s, not a new
draw at each decide. **Recognition is about half stock's** (ruled to stay,
2026-11-02): here a reaction, the decide's latency (half of 90 ms) and a flick
all follow it, stock's times being its bot's whole delay, and at stock's the first
shot could not come near a person's: by arithmetic Medium would be about 790 ms against its measured 540. So a
preset no longer recognises as its stock namesake did; the table above replaces the
"stock recognition it matches" column.

Turning (§3.3, §3.4) is a skill-driven curve inside a human envelope:
Accuracy sets `flickOvershootPct`, `trackingLagMs` and the correction
phase; `turnPeakDegPerSec` (300 easy → 900 expert) follows the preset's
overall level and the applier clamps any curve to the envelope. Reaction
time is applied in the brain as a delay on acting on a new `SightGained`,
not by delaying the event (the recording stays truthful).

## 11. File layout (new)

```
src/ai/core/          SourceSharp.Ai.csproj  Primitives/ Events/ Snapshot/ Memory/ (Blackboard, AmmoEstimate, Habits) Predict/ (Position, Intent, Ammo) Nav/ Bt/ Skills/ (SkillProfile, SkillPool, Curves, EditHistory, Presets) Motion/ (HumanMotion, Flick, Pursuit) Brain/ Transport/ (AiWorkerPool, PooledTransport, InlineTransport) Record/ (AiRecorder, AiReplayer, Metrics) Inspect/ (BotInspectRecord)
src/ai/hl2mp/server/  SourceSharp.Ai.Hl2mp.csproj  BotPlayers/ Senses/ (VisionPass, SnapshotBuilder, SoundTap, FireTap, ReloadTap, DamageTap) Apply/ (BotCommandApplier) Nav/ (Nav3dLoader, NavGraphFromNav3d, NavCache, NavValidator) Knowledge/ (MapKnowledge, WeaponKnowledge) Trees/ Skills/ (Presets, CurveFile) DevApi/ Commands/ (ai_bot_add, ai_bot_roster, ai_record, ai_sync)
src/ai/hl2mp/client/  SourceSharp.Ai.Hl2mp.Client.csproj  Profiles/ (ProfileStore over IFwdBaseFileSystem) Setup/ (CreateServerActions over ClientCmdUnrestricted)
src/ai/hl2mp/ui/      SourceSharp.Ai.Hl2mp.Ui.csproj  AiUiSources.cs  CreateServer.cs (+Samples) BotEditor.cs (+Samples) resource/ (tokens)
src/ai/tests/         SourceSharp.Ai.Tests.csproj  Core/ Boundary/ Handoff/ Scenario/ Motion/ Setup/ Inspect/ recordings/ (synthetic, live/, human/)
src/tools/AiReplay/   SourceSharp.Ai.Replay.csproj  (nav, heat, aim, metrics)
game/mod_test/scripts/ai/hl2mp_skills.json
game/mod_test/maps/src/ai/   ss_ai_{sight,hearing,nav,duel,routes,range}.vmf (room libraries) + .level.yaml (committed sources; bsp + .nav3d are per-tree build output)
tools/ai-scenario     runs one ss_ai_* scenario headless and writes its recording
maptools.lock         the map-tools commit make setup checks MAPTOOLS_DIR against (like valve-sdk.lock)
game/mod_test/maps/dm_lockdown.nav3d (+ .stamp)   per-tree build output of `make map MAP=dm_lockdown` (ssmap nav3d), gitignored
docs/ai/              format of .airec and .navgraph, the dev-API routes, the profile JSON, the test maps' scenarios (written in Phase 1/2/5c, not before)
Makefile              LINKED_MAPS + NAV_MAPS, the `link` and `nav` arms of `make map`; MapFormatsVersion restore from $(MAPTOOLS_DIR)/bin/nupkg
```

Core changes this plan asks of `SourceSharp.Server`/`Debug.Api` (each a
generic service with its own fact, landed before the binding uses it):
`IBotPlayers`, `IPlayerCommandRunner`, `IPlayerCommandObserver`,
`ISoundEmitHook`, `IDebugRouteProvider`, and the three generated forwarder
rows of §3.1 (ruled). Hand-written native code: none.

## 12. Decisions

### 12.1 User rulings (2026-11-01)

- Build the TF2 AI plan, **starting with HL2MP** (simpler: no 3D nav mesh).
- The AI may **only do what a player can do** and **see what a player can
  see**.
- It has **memory**, and **predicts** what a player has done before and what
  they might do now, and uses that in its choices.
- **Own assembly, own tests, own visualisations.**
- **Full plan before execution** (this document; nothing is implemented).
- **Turning:** as fast as a human would, ± by skill (§3.3, §10).
- **Opponent memory is in memory only**, never on disk (§5.2).
- **Lighting is skipped**, but everything that blocks a player's line of
  sight blocks the bot's: doors, props, other players (§4.1).
- **Crouch-jump edges are in v1** (§6.2: the file's jump links split by HL2MP's reach).
- **The live gate's bots step is listen-server only**; no dedicated-server
  step (§8.2).
- **Bots know the map before playing:** static item spawns, spawn points and
  the layout are known up front; anything dynamic is perceived (§5.0).
- **Per-bot debug UI** showing what it remembers, its skill allocation, and
  what it is doing/planning (§7.2): the web inspector (live and offline),
  over one record. **No in-game inspector UI** (ruling 2026-11-01: "bot
  inspector needs no in game ui"): nothing about a bot's mind is networked.
- **Bot setup when creating a server:** an Easy/Medium/Hard slider and a
  custom bot whose skill points the user spends, with history and
  save/load (§3.5, §10). Interpretations chosen: the three stops map to
  stock's easy/normal/hard presets and **Expert is reachable only as a
  custom bot** (the coordinator's suggestion); **history = undo/redo while
  editing plus a saved revision list per profile with restore**; profiles
  are stored client-side under the mod's game dir through
  `IFwdBaseFileSystem`; on a listen server the choices reach the server as
  console commands (`ai_bot_roster`, `ai_bot_add`), on a dedicated server
  by profile name on its disk or an inline `skills=` spec; the server
  validates the pool itself.
- **AI work may use more than one worker thread, never the main game
  thread** (§2.7): a pool, split by bot (brains are independent), flow
  fields as jobs, the nav graph derived off-thread from the `.nav3d`
  (only the trace validator stays on the main thread); determinism by decide-tick-keyed inputs, per-bot seeds,
  no shared mutable state and slot-order merge; a 1/2/4-thread replay fact.
- **The bot is 100 % managed code** (§3): perception, nav, memory, brains,
  inspector and setup UI are C#; hand-written C++ is zero. The command loop
  needed no native change after all.
- **Native methods may be exposed to managed code to make bots work**
  (§3.1, later the same day): the generated `FORWARD` rows
  `CreateFakeClientEx`, `IndexOfEdict` and `SetFakeClientConVarValue` are
  accepted, per CLAUDE.md's forwarder rules (append-only, `--write`, vendor
  declarations restored and kept); exposure is by generated rows only,
  never a hand-written shim or a free `SourceSharp_*` function; the
  native-symbols fact allows exactly those rows' symbols (§3.3); Phase 3
  waits on nothing.
- **Track enemies' shots and reloads to know when to push, hold or
  retreat** (§4.5, §5.1, §5.3.4, §5.4): perceived only as a player could
  (heard through the recipient filter or seen while sighted; some reloads
  are inaudible by stock's own rules), weapon clip/cadence/reload lengths
  known up front, estimates kept as ranges with uncertainty, reload-style
  habits learned, Discipline drives how much the estimate is trusted; the
  inspector shows the estimate and the verdict.
- **A trait that hunts the top of the leaderboard** — **Headhunter**,
  replacing Soloness in HL2MP's ten (§5.4, §10): scoreboard-only ranking,
  Hunt toward the leader's predicted cell, longer paths and passed-up easy
  targets by weight, preset values 2–4.
- **No stock nav-mesh logic; the map-tools `.nav3d` is the nav mesh**
  (§6): no `.nav`, no `CNavMesh`/`CNavArea`, no NextBot path code, no stock
  nav-area concepts; the graph, pathing and flow fields over `.nav3d` are
  ours, held by a header-row and IL fact.
- **The nav mesh is built from the nav data the map-tools repo produces
  when compiling a map** (§6): the `.nav3d` file, read through map-tools'
  `Nav3dReader` (packaged, pinned), the player-hull graph derived at load,
  cached by bsp + nav3d hashes; a missing or mismatched file is a refusal;
  the runtime hull-trace sampler is dropped as a source and kept only as a
  spot-check validator. Map-tools work: §6.4 (M0 package, M1 `ssmap nav3d`
  from a bsp, M1' the same from `vbsp`/`all`, M2 checksum binding, M3 none).
- **Map-tools may be updated to build `.nav3d` from bsp files instead of
  decompiling them** (§6.4, M1; the user's go-ahead for that repo's work).
  This **supersedes** two earlier rulings of the same day, kept for
  history: "can recompile dm_lockdown" and "decompile maps with BSPSource
  (`https://github.com/ata4/bspsrc`)" — superseded 2026-11-01 because the
  builder already reads a compiled bsp's brushes, so no decompile, no
  third-party tool, no Java and no Valve-derived VMF are needed; the stock
  bsp stays in the game. Commit policy: dm_lockdown's `.nav3d` is
  **per-tree build output of `make`** through the pinned ssmap
  (`maptools.lock`), never committed (§6.4.1); a missing or stale file is
  still a refusal.
- **New maps may be made to test bot features** (§6.6): six `ss_ai_*`
  room-library maps compiled per tree through `ssmap link` (which writes
  `.nav3d` today), each with a scripted scenario and a gate that can fail;
  three join the daily live gate; they unblock the bot work before
  dm_lockdown's nav lands.
- **Bots feel human: move and shoot like humans, no spin bots, no
  always-quick snapping** (§3.4): a motion model (reaction delay, Fitts
  flicks with overshoot and correction, pursuit lag, drift and noise,
  recoil error, crosshair placement, human fire styles and overrun,
  mistakes, free look, smoothed paths, aperiodic strafing, hesitation,
  walking, jumps only where a player would), **measured** against recorded
  human sessions (the recorder captures humans' usercmds too; local,
  anonymised; committed only with the user's say-so) with KS-distance
  gates and a spin-bot detector; skills map to flick accuracy and tracking
  lag, never raw turn speed, and every preset stays inside the human
  envelope.

- **The scoreboard shows a bot's skill, next to its name** (2026-11-01,
  through the coordinator): "The leaderboard should show bot skill", then
  "Next to their name": a preset bot's preset ("(Easy)", "(Medium)",
  "(Hard)", "(Expert)"), a custom bot's "(Custom N)" (N the points spent),
  blank for humans, styled as a secondary tag beside the name in the name
  column, not a column of its own; bots keep stock's "BOT" in the ping
  column. Only the short label is networked, through a generic per-player
  tag the core names no AI type for (§3.5.1).
- **Bots are named from pools by their most distinctive trait** (2026-11-01,
  through the coordinator): "The bot names should have a pool of words
  describing their best trait like 'Bobby Sniper (Hard)'", widened by "Or
  'Tommy Camps Alot (Easy)'": a first name from a pool of ours plus a word
  or short phrase from the pool of the skill furthest from the even spread
  of the bot's points, high or low (each skill a high pool and a low pool);
  ties stable (skill order, then the bot's seed); the seed picks the entry;
  no two bots share a name (re-pick, a numeral last); the name fits the
  engine's limit (the first name is cut first); the pools are a data file,
  read through the file seam; a profile's own name wins; `ai_bot_add`
  without a name generates one. The skill label stays a separate tag (§3.5.1).
- **Bots stay across map changes and give way to people** (2026-11-02,
  through the coordinator): "Bots should stay on map change, also on player
  join, bots should leave if not enough free slots and add back on player
  leave". The server keeps a roster of wanted bots (§3.5.2): a level change
  brings every one back, the bots in the game are at most `maxplayers −
  humans − 1`, and a person's joining benches the newest bot, its leaving
  brings the oldest benched back.
- **A cvar re-rolls the bots on map load** (2026-11-02, through the
  coordinator): "Also add an cvar to randomise the bots on map load with new
  traits and names". `ai_bot_reroll_on_map` (0/1, default 0, archived): at 1
  each new level gives every roster bot, benched ones too, a new seed from
  the match seed and the level, a new spread and a new name from its new
  traits. A preset keeps its difficulty, total and tag. **A custom bot with
  a name or a saved profile stays as built; an unnamed custom allocation
  keeps its total and is spread anew; a name given to a preset bot stays**
  (the choices asked of this plan).
- **Preset bots vary** (2026-11-02, through the coordinator): "seems all the
  bot skills are exactly the same for med bots, not variance". A preset is
  now a point budget and a shape: each preset bot draws its own levels from
  its seed when it joins the roster, always, by the same function the re-roll
  uses (§10's spread).
- **A human's hit rate is what Medium is tuned to** (2026-11-02, through the
  coordinator): "After my recording set med bot to match my hit rate". A
  recording holds each actor's shots and the hits they cause (§3.4.4), and
  `ai-replay metrics` prints the rate, overall, per weapon and per range band,
  for both kinds of actor. `tools/ai-aim-calibrate` takes a recording's measured
  hit rate and reports the `aimErrorDeg` values that make a Medium bot match it
  on the aim range. Easy, Hard and Expert stay defined relative to Medium, as
  ratios of its hit rate (`hitRateRatios` in the skills file), so they follow
  when Medium moves.
- **A hit rate counts only shots at someone** (2026-11-02, through the
  coordinator): "make sure to only count when i was shooting at bots, not
  things in the world". A shot is aimed at someone only if a sighted opponent's
  body was within its angular half-width plus 3° of the crosshair
  (`AimCone`); a shot at a crate with a bot 25° away counts in neither hits nor
  shots. The rates, the bands and the calibration use this, a person's and a
  bot's alike; "no target" stays a separate count; `ai-replay metrics` also
  prints the rate at +3°, +6°, +10° and +30°, so the choice can be seen.
- **Bots fire first at close range** (2026-11-02, through the coordinator): "bots
  should also fire if close to the player instead of trying to do other things".
  Someone seen within `Hl2mpDecider.CloseRange` (400 u, one distance for every gun:
  none reaches less, the shotgun's effective range being 400 at the lowest gate)
  comes before everything else a bot is about, the nearest first, whatever the
  scoreboard says; it may still move, strafe and retreat, firing. The exceptions are
  physical: an empty clip reloads, a dry gun gives way to a loaded one, a melee
  weapon or the gravity gun gives way to a gun. Close, the hands do not wait for a
  flick's end once the view is within 48 u of the point.
- **A live 3D map in the AI tab** (2026-11-02): "can a 3d map be added to the AI
  tab that shows the bots, where they are aiming, what they see, what they hear,
  where they are going". §7.4. It is a debug view of the truth, so it may show
  more than a bot knows; what a bot only believes is labelled apart.

- **Less janky, worth playing with** (2026-11-02): asked how to make the AI feel
  less janky and make people want to play with the bots, then "Yes do those two
  things and personality": a repeatable jank score (§3.4.5), decision commitment
  and personality you can notice (§5.5).
- **Bots chat from a small local model, and answer players** (2026-11-02,
  through the coordinator): "Try the chat idea, would like it to respond to
  players as well". An optional local model writes short lines from what a bot
  knows and its traits, outside the game process, and the game never waits on
  it; a player who names a bot gets an answer. Off by default (§3.6).
- **The chat model runs on the second GPU** (2026-11-02, through the
  coordinator): "Use the second gpu for this". The AMD RX 9070 XT, through
  Vulkan, in a private ollama instance (`tools/ai-chat-model`), so the model
  takes no frames from the game on the NVIDIA card; this replaces the brief's
  CPU rule (`num_gpu: 0`, `num_thread: 4`). If Vulkan on the AMD does not work,
  it falls back to the CPU, never to the NVIDIA, and says so. Under about 4 GB
  of VRAM; the service on 11434 and its models are not touched.
- **A hot reload restarts the bots in their slots** (2026-11-02, through the
  coordinator): "a hot reload should restart the bots based on player slots that
  are bots". The new code walks the player slots, and each one holding a fake
  client plays on under the AI, the same slot and entity, not kicked and added
  again; its memory and brain start empty. `Hl2mpRoster` carries its record through
  `ReloadSave`, so name, skills, tag and seed are unchanged and the bot stays on the
  roster; one with no record plays as `normal`, with new skills, and a warning says
  so. `ai_bot_kick all` clears them.

- **"the nav should know about static props and entites the client would know
  about"** (user, 2026-11-02). Static props are the file's, from each model's `.phy` under
  `-game`. A client's knowledge is the limit for a bot's: the entity lump's layout from the
  start, and a thing that moved once its place is in the bot's PVS. `NavObstacleField`
  (§12.3 has its numbers) turns solid entities into per-bot routing cells on the main
  thread and hands them to the workers as data; a small shovable prop takes none, a big
  one costs and does not block.

- **Bots prefire, and camp where people come** (2026-11-02, through the coordinator): "Make
  bots prefire spots it thinks players are at, camping should prefer item pickups like health
  good weapons or choke points". §5.4's prefire, §5.5's places. Only from what a bot knows, and
  only down a line clear of solid world.
- **A bot's strongest trait shows at any difficulty** (2026-11-02, through the coordinator):
  "Can fix bot strongest trait to show at lower difficulty". Style reads how far a skill sits
  above the bot's own mean; competence stays absolute, so difficulty still means skill and the
  Medium calibration does not move. §10.

- **"bots should not spawn with same name"** (2026-11-02, the user, live). `medium` is a preset; first names do not repeat while the pool lasts; a name taken gets our numeral. §3.5.1.
- **"bots still have same skin"** (2026-11-02, the user, live). A bot's `cl_playermodel` is set while the engine puts it in the server, before its first spawn. §3.1.
- **"bots should shoot creates if blocking path"** (2026-11-02, the user, live). §6.2.
- **Bots ignore spectators** (2026-11-02, through the coordinator): "bots should ignore
  spectators as well". §4.1.
- **Handle recoil like a person** (2026-11-02, through the coordinator): bursts on the SMG and
  AR2, pulling down against a climb as far as skill allows, a pause after a .357 shot; no perfect
  compensation; turn limits stay human; "Hard is pretty hard right now, leave it", so it aims to
  bring Hard back to about where it was. §3.4.1.
- **"bots should crouch as well when shooting to make it hard to hit"** (2026-11-02, the user,
  through the coordinator). §5.4.
- **"some times bad bots become great for a very short stint"** (2026-11-02, the user, through
  the coordinator). Streaks, mostly earned; only aim, lead, reaction and recognition; a weak
  bot the most, never to Expert. §5.5.
- **"Bots default aim should be around shoulders thus crouching requires re aiming"** (2026-11-03,
  the user, through the coordinator). A world height the bot settles on, as a person's crosshair;
  a change of stance is a stimulus with the normal reaction and settling. §3.4.1.
- **"Bots should use alt fire"** (2026-11-03, the user, through the coordinator). As a player does,
  through `IN_ATTACK2` in the usercmd, by what each weapon's secondary really does. §5.4.
- **"Hard bots are already hard for me thus dont want to make them even harder"** (2026-11-03, the
  user, through the coordinator). A binding limit on the two above: Hard's measured threat, hit rate
  and damage or kills a minute, is no higher than before them; alt fire's rate comes down first,
  never Hard's aim. §12.3.
- **"also bots dont use grenades at all"** (2026-11-03, the user, through the coordinator): frags as a player
  uses them, through usercmds and the normal weapon switch, inside the same limit. §5.4.
- **"med and hard felt good though hard seemed a little easy now"** (2026-11-03, the user, after playing
  `22ff50a04`, through the coordinator; it loosens the limit above). Medium stays where it is: its
  threat moves by no more than noise. Hard may rise a little: about 10 to 15 % more damage a minute on
  the scripted client than its baseline, from shoulder aim and alt fire, and no further; Hard's
  `aimErrorDeg` does not change for it. §12.3.

- **More chat, and bots answer questions** (2026-11-03, through the coordinator): "for
  19 mins the rate of chat is too low, i would love if the bots could answer questions
  from the player about things on the map or how to play the game". §3.6.
- **A marker for where** (2026-11-03, through the coordinator): "you could add a map
  indicator or visual cue when a bot answers where something is to the player". §3.6.
- **Vague about good weapons** (2026-11-03, through the coordinator): "bots should be more
  vague with finding better weapons"; asked which meaning, "1 chat answers". §3.6.

### 12.2 Open questions

None. The §3.1 exposure and the map-tools nav work were ruled on
2026-11-01 (§12.1); the one open point inside M1 (whether
`NavGeometry.FromBsp` already takes displacements) is settled by reading
that code when M1 starts, and changes nothing here.

### 12.3 Measurements (filled in by Phase 0/2/4/5/5b; empty = not measured)

| what | value | instrument | commit/config |
|---|---|---|---|
| 16 BoxInPvs + 32 Line per tick, main thread | mean 165.3 / 122.0 / 120.4 µs, p50 136.2 / 116.3 / 119.2 µs, p95 321.0 / 175.5 / 160.0 µs, max 600.2 / 476.9 / 486.2 µs (three runs of 300 ticks, one human, listen server) | a temporary `ai_probe` console command (`Stopwatch` around each tick's batch, one batch per frame through `IFrameScheduler.Delay(0)`): 16 `IEnginePlayers.BoxInPvs(player 1, 32×32×72 box)` at seeded random points ±2,000 u, then 32 `ITraceQueries.Line` from `GetShootOrigin` to seeded points 1,500 u away (mask `MASK_BLOCKLOS`+`CONTENTS_MONSTER`, pass = the player); 4,800 PVS asks answered true 754 times, 9,600 lines hit 9,304 times; removed after measuring, never committed | base `1ca008249` + the probe, debug, `make headless` dm_lockdown, 2026-11-01 |
| 2,000 Hull traces (validator) at load | 1.88 / 1.67 / 1.30 ms wall (0.94 / 0.83 / 0.65 µs per trace) | the same probe after its 300 ticks: 2,000 `ITraceQueries.Hull` of the standing box (±16, ±16, 0–72) swept 1 u up from seeded points ±1,500 u around the player, 64 u below its eyes, mask `MASK_PLAYERSOLID`; 1,547 of 2,000 clear. Run from a console command after the load, not inside it: the trace cost does not depend on when it is asked | as above |
| Phase 0 budget decision | vision: keep `ai_vision_traces_per_tick` 32 and the 400 µs `ai.sense.us` ceiling (measured 16 PVS + 32 lines ≈ 120–165 µs mean, ≤ 600 µs worst tick, debug); validator: `n = 2,000` costs ≈ 2 ms, so it may run at level load on the main thread in debug builds | §9 Budgets | from the two rows above |
| `ssmap nav3d` dm_lockdown per tree | 3.3 s and 4.4 s inside ssmap (two builds), 6.5 s wall through `make map MAP=dm_lockdown` (`dotnet run` of the built ssmap); 598,892 bytes, 143,399 leaves, sha256 `34c786c9…`, the bytes map-tools' agent reported; a second `make map` is a no-op by the stamp | `tools/ai-nav-build` (its own timer, written to the stamp) and ssmap's own line | map-tools `af063fa` (maptools.lock), MapFormats 1.0.1, `-game bin/debug/mods/test`, 2026-11-01 |
| `.nav3d` load + derivation, ss_ai_nav / ss_ai_sight / dm_lockdown, offline | ss_ai_nav (2,104 cells): load+derive 14–50 ms, derive 11–23 ms; ss_ai_sight (1,412 cells): 11 ms, derive 8–9 ms; dm_lockdown (35,471 cells): 254–488 ms, derive 157–294 ms (three runs each, the first cold) | `NavLoader.Load` under a `Stopwatch` in a scratch fact (removed), `LoadedNav.DeriveMs` | `hl2mp-ai` Phase 2 step 4 tree, debug, 2026-11-01 |
| `make ai-maps` (ss_ai_nav + ss_ai_sight: generate, `ssmap room`, `ssmap link`) | 15.4 s for both; ss_ai_nav alone: room 5.2 s, link 3.0 s | `time make ai-maps`; `time ssmap ...` | map-tools `af063fa` |
| `.nav3d` derivation, dm_lockdown | derived 207 / 220 / 231 / 305 ms (35,471 cells, 222,171 edges, 215 obstacles, from 143,399 leaves); read from the `.navgraph` cache 61 ms; sight table 1,048 nodes, 139,496 pairs, 357–503 ms | `Hl2mpNav.Load`'s `Stopwatch` around derive-or-cache (after the file reads and `Nav3dReader.Open`) and around `NavSight.Build`, logged at level start | `hl2mp-ai` at `84f4201b`+ (Phase 2 step 3 tree), debug, `make headless` dm_lockdown, 2026-11-01 |
| `.nav3d` validator, dm_lockdown, n = 2,000 | seeds 1 / 2 / 3: 29 / 30 / 23 of ~3,990 mismatched (0.73 / 0.75 / 0.58 %): standing arm 1 / 2 / 0 of ~1,990 (≤ 0.1 %; 5–10 more had a weapon, charger or player on them), solid arm 28 / 28 / 23 of 2,000 (1.15–1.4 %); 6–14 ms per run | `ai_nav_validate 2000 <seed>` (`NavValidator` + `EngineWorldProbe`, `MASK_PLAYERSOLID` hull traces, standing box 31 wide above the 18 u step band) | as above |
| validator, three arms (ruled 2026-11-02), n = 2,000 | dm_lockdown seeds 1 / 2 / 3: standing 1/1994, 2/1990, 0/1993 (≤ 0.10 %); floor 4, 1, 4 of 2,000 (0.20 / 0.05 / 0.20 %); solid 31, 25, 27 of 2,000 (1.55 / 1.25 / 1.35 %); all PASS, 9–19 ms. ss_ai_nav seeds 1 / 2 / 3: 0 on every arm (standing 0/1924, 0/1931, 0/1921; floor 0/1995; solid 0/1995), PASS | `ai_nav_validate 2000 <seed>` (the floor arm sweeps a 31-wide slab from 1 u above the cell's floor to 34 u below it) | `hl2mp-ai` at `97bf58581` + the split, debug, `make headless` dm_lockdown then `changelevel ss_ai_nav`, 2026-11-02 |
| after the map-tools bump (lock `8f4be03`, MapFormats 1.0.2), dm_lockdown | nav 733,923 bytes, sha256 `84740bf8…` (16.0 s per tree); graph 35,373 cells, 268,893 edges (was 35,471 / 222,171), 215 obstacles, **215 matched** (was 206); validator n = 2,000 seeds 1 / 2 / 3: standing 3/1993, 1/1992, 4/1992 (≤ 0.20 %), floor 4, 1, 3 of 2,000 before the floor arm's centre ray, **0, 0, 0** with it; solid 1, 1, 3 of 2,000 (0.05–0.15 %, was 1.25–1.55 %); all PASS | `ai_nav_validate 2000 <seed>`, the level-start line | `hl2mp-ai` at the bump, debug, `make headless` dm_lockdown, 2026-11-02 |
| after the bump, ss_ai_nav | 2,104 cells, 15,244 edges (was 14,352), 1 obstacle matched; validator seeds 1 / 2 / 3: 0 on every arm | as above | `changelevel ss_ai_nav` in the same run |
| vision pass 4 bots (`ai.sense.us`) | live, dm_lockdown, 4 bots and one human (4 × 4 others): 71.9 µs mean, 155.7 worst over 300 ticks, before the belief cap; after it 81.1 / 494.8 and, bots walking, 114.8 / 1,504.1; within the 400 µs ceiling (mean). Offline, `SenseCostTests` (4 bots × 3 others, fake engine, inline session) holds ≤ 400 µs. Scenarios (recording on): ss_ai_sight 3 bots 79.8 / 189.4, ss_ai_hearing 2 bots 137.2 / 3,259.8 | `/ai/counters` (`ai.sense.us`: the vision pass, the item pass and the views, 300-tick mean and worst), `tools/ai-scenario` | `hl2mp-ai` Phase 4 gate tree, debug, `make headless` dm_lockdown, 2026-11-02 |
| inline brains' publish (`ai.publish.us`) | dm_lockdown 4 bots: 13,114 µs mean before the belief cap (16 beliefs spreading over the map), 1,615 after it, 1,128 with the bots walking; ss_ai_sight 2,894 and ss_ai_hearing 4,514 with the recording on | `/ai/counters` | as above |

| brain decide per bot (`ai.brain.us`) | live, dm_lockdown, 4 bots (hard, normal, easy, a Headhunter 10 / Discipline 10 custom) and one idle human, 2 minutes: **2,251 µs mean** per decide over 5,330 decides, worst 36,865 µs (wall time, main thread, inline). Offline `BrainCostTests` (64 × 64 graph, one opponent in sight, three lost and spreading): within 2,000 µs (thread CPU, least of five 300-decide means). **Red live against §9's 2,000 µs ceiling, in debug**; the publish (below) barely moved since Phase 4 (1,128–1,615 µs then, memory only), so the memory's belief spreading, not the trees, is the cost to cut (Phase 6 moves it off the main thread) | `/ai/counters` `ai.brain.us`, `ai_sense_cost` | `hl2mp-ai` at `314b5d6f7`, debug, `make headless`, 2026-11-02 |
| inline publish with the trees (`ai.publish.us`) | dm_lockdown 4 bots + human: 1,198 µs mean (300 ticks; 1,247 in the console's read); `ai.sense.us` 245 µs mean, 3,408 worst; follower field builds 591 in 2 min. Scenarios (recording on): ss_ai_duel 2 bots 383, ss_ai_routes 4 bots 632, ss_ai_nav 1 bot 428 | `/ai/counters`, `tools/ai-scenario` | as above |
| brain decide per bot after the predictor's cut (Phase 6 leftover 5) | **profile** (offline, dm_lockdown's per-tree graph, the hard preset, three opponents lost 8 s apart from saturating at 2,048 cells each, wall µs per decide over 200 decides, debug): memory 7,358 of 7,574 µs, of which the position predictor's hops 7,350 µs; events 21, view 3, decay 2, the trees ≈ 200. **Cut**: the hop's two dictionaries became a dense per-bot scratch (stamped, never cleared) with the active cells in arrays; the 2,048-cell floor is a selection, not a sort of a new array; `Normalise` no longer copies the keys; each edge's unit direction is computed once (it was twice) and cells are read by reference — same sums in the same order, so every belief is bit-identical (the predictor and accuracy facts unchanged). Offline after: 2,689–3,454 µs (three runs, the box shared). **Live** dm_lockdown, the Phase 5 four (hard, normal, easy, Headhunter 10 / Discipline 10) and an idle human, 2 minutes: **1,529.5 µs mean** per decide over 5,838 decides (was 2,251), worst 17,022 (was 36,865); `ai.publish.us` 303.6, `ai.sense.us` 110.9 | the scratch `Stopwatch` split in `BotMemory.Step` (removed), `/ai/counters` | `hl2mp-ai` Phase 6 tree, debug, `make headless`, 2026-11-02 |
| follower's field, dm_lockdown, offline | whole graph 16–19 ms a build; from the bot's cell with the 1.5× + 512 stop 3.5 ms (10 goals, 4,856 cells settled); A* 4–6 ms | a scratch fact over the per-tree nav (removed) | `hl2mp-ai` Phase 5 step 3 tree, debug |
| the pool live (Phase 6 step 1), dm_lockdown, the Phase 5 four + an idle human, 4 workers, 2 minutes | main thread: `ai.sense.us` 185.9, `ai.publish.us` **90.2** (was 303.6–1,198 with the brains inline), `ai.apply.us` 769.9 (the followers, the motion model and the bots' commands run), `ai.main.us` 1,046.0 (300-tick means, µs); workers: `ai.brain.us` 1,292.1 wall / **1,067.8 CPU** per decide over 5,338 decides, `ai.pool.us` 105,172 µs a second (10.5 % of one core); field builds 630 on the workers, 4 on the main thread (a stuck re-route); `ai.steps.skipped` 0; `process.threads` 75 before and after two `changelevel dm_lockdown` (the pool stopped, joined and started again) | `/ai/counters` | `hl2mp-ai` Phase 6 step 1 tree, debug, `make headless`, 2026-11-02 |
| the live gate's `bots` step, three passes (Phase 6 step 5) | dm_lockdown, three bots (the gate's four slots less its human) on 4 workers, the counters' 300-tick means at the step's end, passes 1 / 2 / 3: `ai.sense.us` 90.7 / 107.8 / 97.7; `ai.main.us` 290.6 / 257.3 / 299.6 (ceiling 1,000); `ai.brain.cpu.us` 683.9 / 603.6 / 616.3 per decide (ceiling 2,000); `ai.pool.us` 43,205 / 17,960 / 49,806 µs a second (ceiling 250,000); `ai.run.us` 344.6 / 534.7 / 333.4 (the bots' commands as players, not the AI's); `ai.steps.skipped` 0; the recordings (8,039 / 2,045 / 6,046 intents) replayed identical inline and at 1, 2 and 4 threads; the AI's worker threads 4 after every pair of map loads | `tools/live-gate --steps ai-nav,bots,ss-ai-nav,ss-ai-sight,ss-ai-hearing,map-change --passes 3` | `hl2mp-ai` at `7875092dc`, debug, 2026-11-02 |
| pool CPU, 8 bots, 4 threads | — | | |
| aim before any fix: Medium's crosshair against a target it was firing at, 500 u, SMG1 | **strafing: hit 3.2 % of 253 shots, error 23.0° ± 13.4, on the body 6 % of in-sight ticks, first shot 540 ms, firing 84 % of in-sight ticks**; standing: 8.2 % of 255, 13.9° ± 10.7, 16 %. Against a person's client the same (strafing 3.4 % of 235, 19.1° ± 12.8). Easy 10.8 %, Hard 3.0 %, Expert 3.4 % strafing: no skill shows, the differences are chance. Time to first shot equals recognition plus a tick or two at every preset (1,028 / 540 / 360 / 232 ms): the bots fire at once, where they happen to look | `tools/ai-aim-range run`, the game's `/ai/aim` (6 reps × 4 s, shooter ±20° off, target held at full health) on `ss_ai_range`, weapon_smg1 | `2faa6b2b1`, debug, box load 130-170 on 32 cores, 2026-11-02 |
| a whole game before the fixes | 4.8 min, dm_lockdown, Easy + Medium + Hard + Expert and a client running about at random: 70.4 shots a minute at the client, 2.7 % hit; 424.1 a minute at bots, 3.6 % hit; 6.40 and 4.83 shots per in-sight second, so no preference between a person and a bot; bots killed the client 2 times, each other 6 times; views over 40° of pitch 22 of 832 (13 `Fight/chase`, 6 `Fight/hold range`) | `tools/ai-aim-range live` | as above |
| aim before any fix: Medium's crosshair against a target it was firing at, 500 u, SMG1 | **strafing: hit 3.2 % of 253 shots, error 23.0° ± 13.4, on the body 6 % of in-sight ticks, first shot 540 ms, firing 84 %**; standing: 8.2 % of 255, 13.9° ± 10.7, 16 %. Against the game's client the same (strafing 3.4 % of 235, 19.1° ± 12.8). Easy 10.8 %, Hard 3.0 %, Expert 3.4 %: no skill shows. Time to first shot was recognition plus a tick or two at every preset (1,028 / 540 / 360 / 232 ms): the bots fired at once, where they happened to look. All shots counted, the old rule | `tools/ai-aim-range run`, the game's `/ai/aim` (6 reps × 4 s, shooter ±20° off, target held at full health), `ss_ai_range`, weapon_smg1 | `2faa6b2b1`, debug, box load 130-170 on 32 cores, 2026-11-02 |
| aim after the fixes and the tuning, strafing scripted target, SMG1 | **hit of aimed shots at 200 / 500 / 1,000 u: Easy 25.5 / 29.0 / 17.8 %, Medium 67.5 / 54.1 / 43.3 %, Hard 79.0 / 67.7 / 44.9 %, Expert 86.4 / 73.1 / 59.4 %. First shot at 500 u 892 / 540 / 360 / 270 ms; crosshair error 10.3 / 3.6 / 1.8 / 1.2° (mean, flicks included).** Medium's other targets at 500 u: standing 53.6 %, across 44.8 %. Shots at no target at 500 u, of all fired: Easy 60 %, Medium 9 %, Hard 1 %, Expert 0.3 %. Spread caps it: Accuracy 10 with no own strafe made 74 % at 500 u, measured before the velocity fix and on all shots. Noise: ±5 points a run at 300 aimed shots | `tools/ai-aim-range run` (8 reps × 3.5 s), `/ai/aim`, aimed shots per `AimCone` | hl2mp-ai-aim, debug, load 90-140, 2026-11-02 |
| other weapons, Medium, strafing, hit of aimed shots at 200 / 500 / 1,000 u | shotgun 100 / 95 / 82 % (15-20 shots; pellets are one shot, and it runs in at 1,000 u), pistol 51 / 43 / 20 %, 357 100 / 40 / 36 % (25), crossbow 89 / 44 / 60 % (10) | as above, 6 reps | as above |
| a person's client as the target, against the scripted bot | Medium at 500 u strafing 44.8 % vs 54.1 %, standing 50.2 vs 53.6; Expert strafing 70.3 vs 73.1. Same first shot within noise (570 vs 540 ms). Shots per in-sight second at the client vs at bots, live: 5.70 vs 3.71 after, 1.98 vs 5.00 before (on 36 shots at the client): no preference for or against a person found. The client ran at 240.7 u/s in the gate's move step; the scripted bot about 200 | as above; `tools/live-gate --steps move` | as above |
| a whole game before and after, 4 bots (a draw of each preset) and a scripted client hunting the nearest bot | **before: 7.4 shots a minute at the client, 0 of 36 hit, the client killed 0 times, bots killed by bots 9 (4.8 min). After: 42.9 a minute, 60 hits of 213 aimed (28.2 %), the client killed 3 times, bots by bots 21 (5.0 min).** The client's own fire killed nothing in either, so this is no kill ratio like the user's 38 : 7. Yaw reversals 152 a minute, side move's median 105 ms | `tools/ai-aim-range live --seed 5`; the before at `2faa6b2b1`'s build, whose meter counts every shot | as above |
| the side move's jitter | the recording agent's 75 ms median (60 s live) is mostly the follower: live, 525 of about 700 flips of a Medium bot fell in `hunt`, with the next corner alternating (-2984, -3176 at ticks 591-597, 260 corner changes in 2,744 ticks). Not `StrafeMeanSeconds`, not the applier. A sliver of a sidestep under 15 % is dropped. With the follower untouched the median is 60-180 ms by run | `/ai/aim`'s `side_flips_by_leaf`, a temporary per-tick log | handed to the ladder lane |
| firing within 400 u, by leaf (share of ticks with someone seen that close holding fire; a tap weapon presses every second tick, so 50 % is its most) | **before: hold range 48-73 %; hunt 216 ticks at Expert 0 %; go heal 42-87 % (Medium, Hard, Expert); back off reloading 0 % (1,790 ticks).** **After: hold range 55-79 %, hunt 63 at Expert 0 %, go heal 34-65 %, back off reloading 0-6 %, reload empty 0 %.** The hunt, chase and search ticks left (at most 63 a bot in 5 min) are thought to be the decide's latency, not measured | `tools/ai-aim-range live` `close` table; the before with the ruling's arms applied | as above |
| a bot at low health going for a kit, a client in view at 150 and 300 u | `go heal` throughout; holding fire 72-87 % before and 74-79 % after: go heal already fired at its target. Hit 91-98 % at 150 u | `tools/ai-aim-range run --map ss_ai_duel --target human --shooter-health 20` | as above |
| the user's recording `20261102T144141Z`, 11.1 min, one person, 4 old-build bots (not committed) | **63.6 % of 379 aimed shots: under 300 u 78.2 % of 179, 300-800 u 49.7 % of 191, over 800 u 6 of 9; 429 shots at no target.** At +6° 54.3 %, +10° 50.5 %, +30° 46.3 %. By the old 30° rule 50.9 %. Weapons: SMG1 70.9 % of 134, pistol 55.8 % of 154, AR2 62.9 % of 70. Reaction, median 240 ms (it read 30 ms) | `tools/ai-replay metrics` | as above |
| calibration on that recording | Probing aimErrorDeg against a bot on its own brains with an SMG1: Medium 1.55 (Easy 7.8, Hard 0.8, Expert 0.2). **The assumption: the rate is matched against bots moving as today's bots move, the target the user shot.** The user's were old-build bots, which moved worse, so this flatters the user less than matching against them would, and it cannot be run: they are gone. Medium at 1.55: bot target 53.4 % (300-800) and 47.7 % (under 300), the person 49.7 and 78.2; strafing script 41.2 and 80.5; standing 39.4 and 72.3. Under 300 is short of the person against a bot target, at 65 aimed shots. Medium, Hard and Expert are marked not reached, on that band. A second whole run, on the curve so set: Medium 1.43 (Hard 0.61, Expert 0.28, Easy 14.3 not reached); Medium's rates against a bot 34.6 % of 26 and 55.1 % of 69, strafing script 40.8 and 60.9, standing 46.9 and 82.0. The curve stays at the first run's: the two agree within their noise for Medium, Hard and Expert, and against a bot on its own brains a band often has under 100 aimed shots, so it is the weakest number here | `tools/ai-aim-calibrate <recording>` | as above |
| human reference: flicks / engagements recorded | — | | |
| KS threshold per §3.4.4 metric (9 rows) | — | | |
| human snaps > 90°/min ceiling | — | | |
| `/ai/world`, the 3D view's route (§7.4), 4 bots + 1 human | game thread's CPU per answer, the JSON included, four runs: **p50 470 / 447 / 294 / 452 µs, mean 620 / 530 / 330 / 524, p95 2,095 / 1,390 / 470 / 947, max 4,366 / 2,564 / 2,562 / 2,185** (169–181 answers in 40 s of play, the page polling too): about 0.2 % of one core at 5 Hz, and the tick an answer lands on pays about one more tick's `ai.main.us` (394–1,936 µs in the same runs). In wall time, before the field moved to thread CPU: p50 448, p95 4,327, max 50,986 (box load 130–200) | the answer's own `costUs` (`ThreadCpuClock` around `Build` + `AiJson`), read by `curl` over the socket | `hl2mp-ai-3d`, debug, `make headless` dm_lockdown, `ai_bot_add` ×4, 2026-11-02 |
| `/ai/world` payload, 4 bots + 1 human | depends on the shooting: **mean 16,874 / 18,481 / 18,957 bytes (max 20,268) through firefights, 6,907 (max 8,868) with little**: up to about 100 kB/s at 5 Hz over loopback. Most of it is heard sounds, each bot's log capped at 48 (three bots at 48 each: 14,096 bytes, of which actors and truth about 1,500) | `curl` body length, the same answers | as above |
| the AI tab's page, 4 bots + 1 human | `view.draw` + labels 1.07–3.00 ms mean, 14.1 worst at 5 Hz. `requestAnimationFrame` gaps, four runs: orbiting p50 16.4 / 137.5 / 27.1 / 16.6 ms, p95 88.9 / 616.2 / 475.8 / 24.6; idle p50 16.8 / 16.7 / 18.7 / 16.7, p95 148.1 / 27.4 / 788.4 / 42.0. **Not a GPU number:** headless Chrome on SwiftShader (the CPU draws all 32,288 lines of dm_lockdown's wireframe) at box load 95–205. The fourth run, the box at its quietest, held 60 fps orbiting; the worse ones are read as the box's load, which was not varied on purpose. On a real GPU it is unmeasured | the panel's readout; a scratch rAF loop over CDP, Chrome `--headless=new --use-angle=swiftshader` | as above |
| jank score, the user's session (older bots, the "before") | **bots 139.6** over 41.9 bot-minutes (stuck 21.83 s/min, wall bump 12.57 s/min, flips 4.7 branch / 6.9 leaf per min, no shot 27 % under 400 u / 33 % from 400 u, strafe 75 ms, yaw reversals 66/min, idle 3.53 s/min); **the person 28.5** over 10.7 min (stuck 0.66, wall bump 0.08, no shot 46 % / 72 %, strafe 1,230 ms, reversals 58/min, idle 3.30). Worst stuck: (-2779 3165 128) 104.8 s, (-3160 4096 128) 87.5 s, (-3097 4442 128) 76.8 s. Wall-bump seconds per bot agree to two decimals with a second reader written in Python over the raw records | `tools/ai-replay jank 20261102T144141Z.airec` (read only, not committed); leaves by this build's tree (`Build()` unchanged since before the session: no tree line in `git show a6eb342c5 31d7fc8b1`) | tool at `b92167c08`, debug |
| jank score, the gate's `ai-jank` step, two minutes, the gate's bots | **98.6 and 64.7** in two passes, 6.6 and 6.8 bot-minutes: a two-minute score moves by half between passes, so a budget must allow for it or take more passes | `tools/live-gate --steps ai-jank --passes 2 --record --budget <scratch copy>` | `b92167c08`, debug |
| jank score, the standard run (the baseline stages 2 and 3 are compared with) | **bots 230.5** over 20.2 bot-minutes (stuck 36.79 s/min, wall bump 26.87 s/min, flips 2.3 branch / 6.9 leaf per min, no shot 44 % under 400 u / 38 % from 400 u, strafe 45 ms, yaw reversals 48/min, idle 2.91 s/min). Per bot 97.6, 308.0, 294.2, 185.5. Worst stuck: (-2865 3418 135) 251.9 s one bot, (-3180 4437 128) 226.6 s one bot, (-2865 3418 61) 131.5 s one bot: three bots held in place for most of the run, so this is one run's luck on the map as much as a rate, and it wants a re-run before a budget is read from it. Biggest no-shot leaves: hold range 3,066/8,661 under 400 u, chase 1,352/1,704, back off reloading 1,163/1,590 | `make ai-jank` (`bin/debug/ai-jank/20261102T172637Z-b92167c08.airec`) | `hl2mp-ai-feel` `b92167c08`, debug, box shared (load over 100) |
| jank score, before and after commitment, three standard runs each, one tool (`ffe36e3fd`'s definitions) | **before 52.5, 45.6, 51.0 (mean 49.0)**: stuck 6.57, 4.73, 5.37; turn backs 3.80, 2.25, 2.53; wall 3.71, 2.20, 3.43; flips branch 1.4, 2.3, 3.0 and leaf 4.0, 5.3, 4.6; goal jumps 49.7, 31.0, 29.3. **Commitment alone** (`9fa61c831`) 58.6, 46.5, 46.0: goal jumps halved, stuck unmoved. **After 38.0: 39.1, 37.6, 37.3**: stuck 3.82, 3.83, 4.12; turn backs 1.98, 2.14, 1.83; wall 1.84, 1.58, 1.37; flips branch 1.9, 1.3, 1.2 and leaf 2.5, 3.0, 3.3; goal jumps 16.2, 19.7, 17.6. No shot unchanged (under 400 u 25, 19, 19 %; from 400 u 41, 43, 43 %). The user's session by the same tool: bots 130.6, the person 28.0 (stuck 0.43, turn backs 0.32) | `make ai-jank`, `tools/ai-replay jank` | before `82cc931c6`; after `692fbba6e`; debug, box shared |
| what a stuck second was, at `9fa61c831` | 47 % a body blocked by something the nav does not know, 30 % a U-turn on a change of leaf, 8 % on a change of goal, 7-12 % at a door, 3-6 % a player. Of leaf flips, 70-85 % were hold range and chase. The top blocked spots stand beside physics props (`prison_heater001a` at (-3812 5335) and (-2656 4050), `controlroom_filecabinet` at (-3232 4440), `wood_crate` at (-3140 2040) and (-3415 3619)) | a scratch reader over three recordings' frames and intents; the entity lump | the classes are of episodes by path and net, a door within 128 u, a player within 64 u |

- **The obstacle field** (2026-11-02, `NavObstacleField`, debug, dm_lockdown, four bots of mixed
  presets, a scripted client, `tools/ai-scenario jank`, 5 minutes, base 874d021f8 against the
  field on the same main). Bots' stuck s/min 3.85, 3.56, 5.17 (mean 4.19) -> 3.20, 2.77,
  2.55 (mean 2.84); wall bump 0.97, 0.94, 2.41 (mean 1.44) -> 1.99, 1.37, 1.20 (mean 1.52,
  no change within its spread); score 37.0, 35.6, 47.6 -> 34.1, 32.5, 31.7. The wedge on two file
  cabinets (-3170 4437 134), 22.4 s of one before run, is off both top-ten lists after.
  The main thread: `ai.obstacles.us` 30-34 µs a tick mean over six 20 s windows; `ai.main.us`,
  which does not count it, 360-1014 with the field and 286-1108 on the base, the same box and
  the same spread. Per-bot views did not need to give way to a shared field: 209 solid
  entities, 533 cells blocked and about 1,550 costly of 35,373; 44-50 had moved after two minutes, 135 publishes
  (35 KB each) in the first 6,800 ticks. First measured at 124-147 µs: the solver's angles
  against the map's read as every prop moved (the wrap, fixed), and each bot asked after all of
  them every 4 ticks (now a bot every 4 ticks, and a slice of the bodies over 16).
  Live: a frozen crate placed in sight on a bot's straight route was known within 8 s (a new entity
  is enrolled by roster, one class every 33 ticks; a move within 16), and 10 of 10 runs went round
  it at x -3556 of the straight -3620, 0 stuck lines; one placed in a room out of the bot's PVS
  read `knows 0, truly 2` after 10 s and `knows 2` once the bot stood there. In a 96-wide doorway the
  same crate leaves no way, and the route went 3,289 round. `tools/ai-mutations`, 10 field arms and 2
  ladder arms, each red (one first green: its fact could not fail, fixed).
  Static props: the file has them. `ai_nav_validate 5000 7 31`: 1 of 4,975 standing cells refused by
  the world's hull trace. `ai_nav_probe` over 81 points round each of the feel lane's five top
  cells and the gate: every Stand cell the world refused was refused by an entity (prop_physics,
  prop_physics_respawnable, func_brush); no static prop missed. The cabinets, heaters, crates
  and sinks at those cells are prop_physics, which the file's obstacle only held at their
  map position with a centre-only fit.
| jank score after personality, three standard runs | **26.7, 26.6, 29.6 (mean 27.6)**, against main `daeda3863`'s 32.8 as the coordinator measured it: stuck 1.81, 1.51, 2.00; turn backs 1.18, 1.91, 2.09; wall 1.13, 0.71, 0.89; flips branch 1.7, 2.7, 1.9 and leaf 2.2, 3.3, 1.9; goal jumps 17.6, 20.1, 19.9; no shot under 400 u 21, 21, 26 %; from 400 u 36, 43, 41 %; idle 2.18, 0.81, 0.82 | `make ai-jank` | `d13ccce3b`, debug, box shared |
| how opposite spreads play, of one point total (50), two campers and two chasers, two 5-minute runs | walked u/min: campers 3,842, 6,232, 4,374, 293; chasers 9,383, 10,455, 9,984, 10,120. Kills from ambush: campers 43, 31, 20, 0 %; chasers 8, 0, 0, 10 %. Mean hit range: campers 355, 398, 347, 275; chasers 286, 264, 344, 330. Unseen share does not separate them: campers 80, 62, 82, 99 %; chasers 85, 72, 67, 76 %. Kills: campers 7, 13, 10, 1; chasers 12, 15, 10, 10 | `tools/ai-scenario traits` | `d13ccce3b` |
| a habit, live: the listen client stood at (-3411 3606 1), put back when it dies, among three bots of Cunning 10 | sampled from each inspector over 5 minutes, first half and second: no bot knew the habit in the first half of either run (0 of about 690 samples each). In the second half, of about 230 samples a bot: run 1, 40 (19 of them pre-aiming) and 18; run 2, 34 (2 pre-aiming). Moments `spot on slot 1` at ticks 14367 and 14987, and 15135 and 17590, none before tick 10,000. One bot of three in run 1 and two in run 2 never learnt it: the habit is earned by each, and a 5-minute run does not always get there | `tools/ai-scenario habit` | `d13ccce3b`; samples at about 2 a second |
| the presets' spread and these traits | over 500 draws, the share that would hold a place with nothing to hunt, then over a hunt: Easy 2 %, 0 %; Medium 25 %, 0 %; Hard 70 %, 5 %; Expert 93 %, 6 %. Aggression 7 or more: Easy 0 %, Medium 6 %, Hard 16 %, Expert 32 % | a throwaway probe over `SkillSpread.Draw`, not committed | `d13ccce3b`. So a "Camps Alot" of Easy or Medium does not really camp: see §12.4 |
| `ANewEndpointIsAskedAtOnce`, 8 parallel loops of the chat rig's facts | **16 of 120 runs failed; 0 of 480 after.** The Settle fix alone: 15, 11, 12, 16 of 120, so it was not the cause: the fact raced the worker's warm-up | `dotnet test` on the built assembly, load 25-60 | `a3a258482`, then `4ffaec376` |
| choke points of dm_lockdown, `tools/ai-replay chokes` | **route betweenness between the map's 54 spawns and pickups over 35,373 cells, 259,494 edges: 288-497 ms on 4 worker threads (debug), then cached.** Top 10: (-2744 3512 128) 1.00, (-2760 2888 128) 0.70, (-3096 5832 2) 0.69, (-3192 4264 0) 0.55, (-3640 5304 0) 0.53, (-3464 3272 0) 0.52, (-2968 3800 0) 0.51, (-2904 5096 0) 0.49, (-3736 5832 2) 0.47, (-3720 4600 0) 0.42. By the PNG all ten and in-game screenshots of the top six: 1 a narrow walkway at a ladder on the upper floor, 2 an upper corridor, 3 a doorway, 4 a gap between bars and a wall, 6 a tiled passage: real; 5 a room's mouth, open floor, the weakest. Before the routes ran between places and the openness divisor, the top two were an open yard's floor before its door | the tool's PNG (opened), four views each at the top six (opened) | this lane, 2026-11-02 |
| who holds a place, by difficulty, over 500 drawn bots | the share that holds with nothing to hunt, then over a hunt. **Named for it** (name from a high Cover or Cunning or a low Aggression; n 81, 81, 88, 74): Easy 100, 96 %; Medium 100, 93 %; Hard 99, 90 %; Expert 97, 77 %. **The rest:** 5, 0 %; 16, 4 %; 29, 9 %; 37, 14 %. **Everyone**, against §12.3's earlier row: Easy 20, 16 % (was 2, 0); Medium 30, 18 % (25, 0); Hard 41, 23 % (70, 5); Expert 46, 23 % (93, 6). `tools/ai-replay style` also lists each name's skill against everyone, on its curve, per difficulty: for instance Medium, Cover high 0.97 and low 0.03 against 0.40 ("Stands In Open"), Tenacity low gives up at 0.45 against 0.05 ("Runs Away"), Easy, Cover high 0.96 against 0.33 | `tools/ai-replay style`, committed; `StyleTests` holds it | this lane, 2026-11-02 |
| opposite spreads at each total, walked u/min, kills, from ambush, mean hit range. Two campers, two chasers, 5 minutes | **50 points, 3 runs.** Before: campers walked 234, 3,573, 3,383, 511, 1,058, 72, kills 0, 5, 8, 0, 2, 1; chasers 7,606-9,894, kills 10-17. After: campers 7,320, 5,639, 6,041, 4,764, 4,586, 5,045, kills 13, 13, 5, 9, 12, 7, from ambush 15, 8, 0, 67, 33, 0 %, range 371-461; chasers 9,120-10,163, kills 8-17, from ambush 0-15 %, range 278-439. **35 points, 2 runs.** Before: campers 4,858, 2,735, 236, 430, kills 10, 5, 0, 0; chasers 8,845-9,817. After: campers 6,434, 7,535, 5,952, 6,696, kills 13, 11, 8, 6, from ambush 46, 27, 25, 17 %, range 300-452; chasers 8,398-9,762, kills 11-16, from ambush 0-18 %, range 189-355. **20 points, 2 runs.** Before: campers 771, 2,959, 6,969, 3,435, kills 0, 3, 3, 4; chasers 2,287-8,903. After: campers 3,463, 1,482, 5,370, 5,716, kills 5, 3, 3, 3, from ambush 60, 67, 0, 0 %; chasers 8,594-9,261, kills 3-7, from ambush 0 %. So the same direction at each total and clear on kills from ambush and range. **On distance it is narrower than before at 50 and 35: a camper now plays**, where before it sat at one or two places with few kills or none | `tools/ai-scenario traits --points N`, `ai-replay jank`'s observables | before `6dc0e4029`, after this lane; debug, 3 games at once on a shared box |
| camps, high Cunning and Cover at 50 points, 3 runs, 2 campers each | hold seconds (still under the ambush leaf) 294, 158, 157, 280, 258, 296 -> 52, 110, 103, 127, 130, 132; **mean distance while holding to a good pickup 321 -> 258 u (bots 274-390 -> 115-349), to a choke 488 -> 326 u (241-1,095 -> 195-494)**; places held (192 u squares) 2-12 -> 18-31; campers' kills 16 -> 59, of them while holding or just after 5 -> 43. Everyone killed at a pickup's spawn 21 of 99 (21 %) -> 39 of 139 (28 %), by someone holding 1 -> 11. Two holders within 96 u of each other: 0.0 s in all 3 runs and in a 4-camper run | `tools/ai-replay tactics dm_lockdown`, over the same recordings as the row above | as above |
| prefire, scripted | ss_ai_sight, a god-mode client seen 1 s then gone behind a wall, 30 trials: Cunning 10 Discipline 0 drew a burst after 10 and 13 of 30 (the rest: its clip spent or reloading after a second's fire, or looking elsewhere), 4.1 and 7.2 bursts/min, first burst 0.09 s to 3.4 s after the teleport, mean 1.0 s, 49 and 52 rounds of 260; the same bot at Cunning 0, **0 of 30**. Back in sight mid-burst: over within 0.07 s worst (one decide) in free play | `tools/ai-scenario prefire`, `ai-replay tactics` | this lane, debug |
| prefire, free play | the jank run's four mixed bots, 3 runs: 0.51 bursts/min (0 to 1.76 by bot), 59 rounds of 4,669 (1.3 %), **0 hits, 0 kills**. It does not get kills here: it is a thing you see. No-target shots per kill 14.7 -> 17.8 (these are chiefly shots at a target's last point after losing it, and vary run to run: 12.3 in the round before) | `ai-replay tactics`, `ai-replay metrics` | before `6dc0e4029`, after this lane |
| jank score, three standard runs | **before 28.7, 26.7, 30.4 (mean 28.6), stuck 1.35, 1.49, 1.92, no shot under 400 u 23, 20, 27 %, idle 1.91, 1.34, 1.12. After 26.1, 21.1, 23.7 (mean 23.6), stuck 1.15, 1.15, 1.06, no shot 22, 19, 19 %, idle 1.07, 1.00, 1.21.** Not raised; the fall's parts were not measured apart. A search that gets nowhere giving up on its noise is the likeliest | `make ai-jank`'s run, 5 minutes each | as above |
| the Medium calibration, hit of aimed shots, SMG1, strafing target, 200 / 500 / 1,000 u, 8 reps | base two runs 69.4, 48.1, 31.2 and 67.8, 51.2, 35.1; this lane two runs 67.1, 44.7, 33.0 and 71.5, 53.8, 39.4: **means 68.6, 49.7, 33.2 against 69.3, 49.3, 36.2: within the ±5 of a run. `aimErrorDeg` at the Medium preset is the curve's own value (`StyleTests`), not moved.** Two things did move and are not aim: first shot at 500 u about 562 -> 480 ms and the crosshair's mean error 3.9 -> 1.7 deg, because a view waits where someone was last seen, not where they got to (the lost-sight fix below), so it often has no flick to make. Prefire shots count as no target under `AimCone`, in no rate, so `tools/ai-aim-calibrate` reads the same rates and its "shots at no target" line is where they show | `tools/ai-aim-range run --presets normal --ranges 200,500,1000 --patterns strafe,stand --reps 8 --seconds 3.5`, `6dc0e4029` in a worktree of its own against this lane; debug; two seeds each | 2026-11-02 |
| spectators, live | a client played, went to spectate (`spectate`), and was flown through three Hard bots for 40 s on dm_lockdown: **of 279 bot samples none listed it in `/ai/bot/<id>/memory` and none was about it; back with `jointeam 2` a bot took it up and all 3 listed it**. The same script at `6dc0e4029`: **231 of 261 listed it, 24 were about it** | `tools/ai-scenario spectator` | 2026-11-02 |
| crates, live, jank runs at `e2e0b243e` (debug, dm_lockdown, 5 min, 4 bots and a scripted client) | gun-breakable bodies on the map 107 at the start, 94, 96, 87 at the end (and 96, 93, 98 with streaks off); **shots at a blocking crate begun 21, 21, 20 (14, 21, 18), given up 0 of all 115**. Explosive drums are left alone (a fact) |
| jank score at the second batch's tip `e2e0b243e`, three standard runs | **27.9, 30.0, 26.9 (mean 28.3), stuck 1.52, 1.39, 1.22, no shot under 400 u 25, 30, 26 %.** Batch one's tip read 26.1, 21.1, 23.7 (23.6) and the base before it 28.7, 26.7, 30.4 (28.6): the crates, crouch, streaks and recoil hands together give back most of what batch one won. With streaks off, same tip: 26.3, 32.5, 45.1, the last one Easy Kleiner stuck 66 s at (-3893 1414 9) (docs/todo.md). Runs spread by more than the difference between any two of these, so this says no worse than the base, and not better than it. Not attributed by part: three runs each would be needed per change |
| ducking while shooting, `ai-replay metrics` | **the user's two sessions: 4.2 % of 6,068 shooting ticks, 5 holds, median 840 ms; 0.5 % of 7,177, 1 hold, 1,065 ms (pooled 2.2 %).** Medium bot at `e2e0b243e`: 2.4, 3.3, 6.1 % (median holds 135 to 675 ms). Bots with no crouch feature already read 0 to 10 % (mean about 4 %): route crouches. Of the ducked firing ticks of three runs at `6dc0e4029`, 678 of 1,325 were in a crouch-only cell, 145 next to one, 458 elsewhere (within the 4-cell lookahead, or crossed) and 44 off the graph; 919 of the map's 35,373 cells are crouch-only |
| is a crouching target harder, for a bot? `tools/ai-aim-range --target human --patterns stand,crouch`, SMG1, 500 u, 8 reps | Medium 48.3 % standing, 55.0 % crouched (338 shots); Hard 57.7 %, 58.9 %. **No: a bot sees it, and aims at the lower chest.** What it is worth against a person was not measured |
| recoil, do bots get it? `/ai/counters` `ai.punch.peak_cdeg`, aim range | **yes**: largest kick shown, hands off: SMG1 0.82°, AR2 9.46°, .357 10.83°; with the kick patched off 0.00°. With hands: SMG1 0.52 to 0.63°, AR2 1.34 to 1.67°, .357 10.8° (waited for) |
| recoil and aim, SMG1 and AR2 at 200 / 500 / 1,000 u, strafing target, 8 reps; .357 at 500. A: this tip's code with the kick and hands patched off (2 runs). B: the kick, hands off (1 run). C: the kick and hands (2 runs) | hit %, then dps. **Hard SMG1: A 71.9, 46.0, 40.7 (36.2, 27.7, 23.1); B 72.2, 35.7, 29.1 (36.2, 22.3, 17.9); C 65.6, 46.8, 38.8 (34.8, 27.2, 23.7). Hard AR2: A 73.2, 56.0, 52.6 (56.6, 44.4, 41.3); B 48.0, 29.1, 14.4 (45.3, 33.7, 17.5); C 69.2, 59.2, 38.7 (55.4, 47.7, 33.7).** Medium SMG1: A 62.4, 36.4, 26.7 (31.8, 24.0, 18.8); B 62.2, 40.8, 34.9; C 66.3, 47.4, 38.8 (33.6, 31.1, 23.6). Medium AR2: A 62.1, 36.2, 26.0 (56.9, 29.0, 22.2); B 33.2, 13.6, 10.6 (27.8, 14.9, 12.0); C 62.9, 36.4, 34.4 (53.6, 35.2, 30.4). So uncompensated the AR2 is lost and the SMG1 at range hurts; with hands Hard is back within a run's noise but for the AR2 at 1,000 u. Medium's SMG1 C reads this plan's earlier 69.3, 49.3, 36.2 and A sits under it, unexplained: Hard to Medium at 500 u reads 1.0 in C against the 1.2 of §10. .357, one long run, no pull: Hard 58.3 % (120 shots), Medium 46.8 % (111), against A's 70 % (174) and 57 % (152): about 10 lower, and a pull against the kick read 79 % (158) and 41 % (145), so a run of this is noisy |
| streaks by hand, aim range, SMG1, 500 u, strafing, 8 reps | **Easy on its own: error 8.1° ± 4.9, hit 5.0 % of 40 shots, first shot 1,522 ms, dps 6.6. Easy hot: 2.5° ± 2.7, hit 50.0 % of 254, 788 ms, dps 23.4** (Medium, C above: 47 %). Hard cold: hit 38.2 %, dps 21.8, against 46.8, 27.2 |
| streaks in free play, jank runs at `e2e0b243e`, on and off, 3 runs each | begun, in 20 bot-minutes: hot 6, 2, 2, cold 4, 7, 8 (cold then gated off Easy). **Hit rate pooled, on then off: Medium 30.7 % (1,183 shots), 29.0 % (1,005); Hard 31.8 % (1,516), 31.7 % (1,035): neither moved.** Easy 18.3 % (333), 21.0 % (271). Expert 51.3 % (1,725), 65.9 % (900), the difference not explained: off, it also fired half as much, and no hot streak touches it; cold could cost some of it. Log, a run: `streak 2554 Barney: hot, aim error 1.17 deg, reaction 100 ms, recognition 0.09 s`, `streak 3574 Barney: over`, `streak 7918 Barney: cold, aim error 2.15 deg` |
| bot chat's rate, old defaults (30 s, 60 s), 12 bots, dm_lockdown, 300 s, `/ai/counters`, `7195c0f78` | **2.6 lines a minute** (13, 10 of them the interval's 10 slots, 3 replies) of 316 moments: 166 passed over by chance, 139 forgotten waiting for the interval, 0 for a cooldown, 0 refused, 0 timeouts, latency 136 ms. The interval was the whole limit; the game of 2026-11-03 was the same, 44 lines in 19 min with 38 slots. |
| bot chat's rate, new defaults (10 s, 30 s, scaled), 12 bots, 300 s, `a21b0549e` | **6.0 lines a minute, one per 10 s** (30), 353 moments: 182 chance, 134 interval, 4 cooldown, 5 refused, 0 timeouts, 15 us a tick mean on the main thread on a busy box. 1.2 of the setting was first tried: 4.6 a minute, one per 13 s, so it came down. |
| the same, 3 bots, 240 s, at 0.75 of the setting (7.5 s), before the retune to 7.9 s | **5.0 lines a minute, one per 12 s** (20), 49 moments: 8 chance, 21 interval, 1 cooldown, 2 refused. The moments, not the limits, are what is short in a small game; the idle line has room to speak. |
| "nice" as a line's first word, real logs: the game of 2026-11-03, then new runs | 15 of 44 lines; **3 of 30** (12 bots), **2 of 20** (3 bots). Eval, the same 100 cases, `chat-eval`: 24 of 99 on the bare prompt, 10 of 88 with the ring in the prompt and the rules on (refused: 4 repeats, 3 wrong side, 3 wrong person, 2 unfriendly). |
| lines confused about who, real logs by reading: kill or death reaction naming a third party, the fight the wrong way round, self-address | the game of 2026-11-03, 44 lines: 3 + 3 + 1. New: 3 bots, 20 lines: 0 + 0 + 0; 12 bots, 30 lines: 0 + 0 + 0 (two named someone they were replying to). |
| questions, `tools/ai-replay chat-truth`, 100 (50 map, 50 how to play), `llama3.2:3b`, dm_lockdown, graded by regex against the lump, then read by eye | **0 wrong went out, of 100**, 0 refused by the filter, every topic read. Of the model's own lines 35 were wrong by the grader (map 20, how to play 15), among them on the first run a church, a lake, Best Buy, "a central plaza, about 5 meters south of the clock tower"; 80 were refused by the check, for which the plain line went out; 20 went out in the model's words (map 10, how to play 10). Not committed: the report holds what the model wrote. An earlier run let "yeah there is no pistol at spawn" through, so the check now keeps the fact's order and refuses a yes on a no. | |
| questions, live on dm_lockdown, 6 bots, 32 typed by the client, `a21b0549e` | 32 answered, all true by reading (the replies quoted in the lane's report); 8 in the model's words, 19 plain after the check refused the model's, 4 shrugs, 8 markers; each within the 8 s the driver waited (by design 0.6 to 1.6 s of reaction and at most 3 s of typing, not timed live). Earlier the same run gave 0 in the model's words of 27: the worker's echo check read the fact in the prompt. Fixed, and the eval now checks as the game does. |
| with no model (`ai_chat_url 127.0.0.1:1`), live | every answer tried went out, plain, and the bots' chatter stopped: "man 5 batteries around, one is in the middle, on the middle floor, by the box of smg ammo". |
| the marker, live on dm_lockdown, a client asking "where is the health?" from 6 m, screenshot opened | a dot on the crate-room floor beside the kit, "Health kit 6 m" under it, a ping on the minimap; 0.9 s of +forward later "2 m" with the kit in plain sight. Behind the player it holds to the edge. "where is the rpg?": a soft circle on the minimap, no world marker, gone 10 s later (screenshot). |

**Shoulder aim, alt fire and frags (2026-11-03, debug, a loaded box).** Baselines at `a207acb6e`, which differs from the `22ff50a04` the user played only in the AR2's look and the .357's jolt; after with the point at 50 and 32, on the rebuilt main. SMG1, scripted client as target, 6 reps of 4 s, 3 runs; hit % / dps, mean; before -> after (the after hit's lowest and highest). The final Hard has `aimRise` 2 u on top: this table was read before it, and one run at 51 u read Hard's dps 10 to 25 % up at 200 u, standing.

| preset, range | stand | strafe | crouch |
|---|---|---|---|
| Easy 200 | 40/23 -> 25 (21-27)/11 | 29/9 -> 31 (27-33)/10 | 49/18 -> 49 (38-61)/17 |
| Easy 500 | 19/5 -> 23 (17-31)/6 | 23/5 -> 18 (13-21)/3 | 19/6 -> 16 (4-24)/3 |
| Easy 1000 | 28/6 -> 19 (14-23)/5 | 18/4 -> 29 (16-38)/6 | 13/4 -> 17 (14-19)/4 |
| Medium 200 | 68/41 -> 70 (66-75)/46 | 53/30 -> 51 (47-56)/33 | 73/42 -> 60 (57-62)/42 |
| Medium 500 | 49/30 -> 53 (48-58)/35 | 42/29 -> 38 (37-38)/25 | 54/32 -> 47 (43-51)/34 |
| Medium 1000 | 35/22 -> 33 (30-34)/21 | 31/20 -> 31 (27-36)/20 | 43/26 -> 38 (35-41)/25 |
| Hard 200 | 81/49 -> 79 (75-84)/56 | 71/46 -> 69 (67-73)/47 | 83/46 -> 68 (66-70)/46 |
| Hard 500 | 57/37 -> 53 (48-59)/38 | 53/34 -> 51 (49-51)/34 | 61/35 -> 48 (38-55)/36 |
| Hard 1000 | 44/29 -> 45 (43-47)/31 | 42/28 -> 43 (40-44)/30 | 50/28 -> 46 (42-52)/32 |
| Expert 200 | 82/50 -> 81 (79-85)/52 | 87/55 -> 80 (79-81)/56 | 83/45 -> 68 (67-69)/42 |
| Expert 500 | 60/40 -> 61 (60-62)/44 | 64/40 -> 60 (57-65)/42 | 70/37 -> 57 (56-58)/38 |
| Expert 1000 | 53/34 -> 50 (48-51)/38 | 52/32 -> 45 (43-47)/30 | 59/34 -> 48 (45-51)/32 |

Crouched was above standing before at every Medium, Hard and Expert cell; now below at 200 and 500 u, except Hard at 1,000 u and Medium at 1,000 u, where the crouch reads as high or higher (the wander is wider than the height). **At Easy it is not shown:** crouched 49, 16, 17 against standing 25, 23, 19, in a spread as wide as the difference. `dip` at 500 u (6 s reps): Easy 17 -> 23, Medium 47 -> 41, Hard 52 -> 44, Expert 62 -> 55, dps within a run. At the joints' own 54 and 36, one run, hit rates fell 10 to 15 points and damage a hit rose from about 6 to about 7.5: why the point is 50 and 32.

**Threat, four bots of one preset and the scripted client, 5 minutes a run** (`tools/ai-scenario jank --preset`, `tools/ai-replay threat`), per run, all four bots together. Baseline 6 runs; final curves 3 runs (the second set was stopped: the user asked for the wrap-up); the row before them, 6 runs, differs for Medium only in a lower `altFireChance`, for Hard also in no `aimRise` and less `fragKnack`.

| | damage a minute at the client | damage a minute, all | client kills a minute | kills a minute, all | frags a minute | second triggers a minute |
|---|---|---|---|---|---|---|
| Medium before, 6 runs | 103 (60..224) | 743 (485..1052) | 0.93 (0.6..1.8) | 6.05 (4.2..8.3) | 0 | 0 |
| Medium, a lower alt chance, 6 runs | 91 (62..186) | 826 (377..1125) | 0.83 (0.6..1.6) | 6.77 (3.0..8.9) | 1.09 (0.6..1.6) | 0.73 (0.2..1.2) |
| Medium final, 3 runs | 143 (65..192) | 937 (834..1081) | 1.26 (0.6..1.6) | 7.67 (6.9..8.7) | 1.06 (0.8..1.4) | 1.13 (0.8..1.6) |
| Hard before, 6 runs | 118 (79..154) | 808 (449..1131) | 1.06 (0.8..1.4) | 6.72 (3.6..9.1) | 0 | 0 |
| Hard, no rise, 6 runs | 99 (83..133) | 851 (625..1043) | 0.83 (0.6..1.2) | 6.99 (4.8..8.7) | 0.92 (0.4..2.0) | 0.79 (0.2..1.4) |
| Hard final, 3 runs | 135 (94..166) | 1006 (774..1197) | 1.13 (0.8..1.4) | 7.98 (5.9..9.3) | 1.78 (1.4..2.0) | 1.52 (1.2..1.8) |

**Where they landed, honestly:** Hard's mean at the client is +15 % on its baseline, the top of the 10 to 15 % asked for, in spreads far wider than that; everyone's damage +25 %. Medium's two sets at the client read -12 % and +39 %, with only an alt chance between them that fires too rarely to explain it, 108 pooled against 103 (+5 %), and its damage to everyone +11 % and +26 %: **not shown to have moved at the client, and likely up some on the bots**; it reads as the shots a minute, which swing by what each run's bots pick up. Five-minute runs cannot resolve 10 %. Live hit rate, which they can, did not move: Medium 26.6 -> 26.8 %, Hard 38 -> 37 % (`ai-replay metrics`, the round before the rise). Curves left as they are, by the user's "dont thrash".

**A bot's walk for a grenade armed it:** worth 0.3 to 0.45 and going on to any gun, .357 kills at Medium went from 29 to 67 over 6 runs each and everything rose: 512 u, 0.35 and the grenade alone took Medium's client damage from 127 to 91.

**Alt fire and frags live**, final curves, 3 runs of four bots, 5 minutes each. Medium: frags 1.06 a minute (0.27 a bot), second triggers 13 frag rolls or lobs and 4 both barrels; 5 of 296 kills by frag. Hard: frags 1.78 a minute (0.45 a bot), 19 and 4; 17 of 305 by frag. Easy and Expert in the mixed standard run, before `fragKnack` rose: 0 and 0.79 frags a bot a minute. **SMG grenades and balls are rare**: pickups only, 1 SMG grenade in the 18 Medium minutes before these and none in these. `tools/ai-aim-range --alt-ammo 20`, Medium: one grenade and one ball went in 24 and 11 s in sight; the ball killed the client through `ai_aim_tough`, which ended that run. No bot's own blast there (`self_blast` 0); free play does not record one apart.

**Jank.** The standard run: before 24.0, 27.9, 30.4 (27.4); after 32.4, 33.4, 35.1 (33.6), on the point at 50, before `aimRise`. Stuck 1.84 -> 2.87 s/min, turn backs 1.2 -> 1.5, the rest within a run. Not attributed, by the user's request. A box under load 25 to 70, later rather than earlier, could be some of it. One preset run of six read 78.4, one bot stuck 160 s in an ambush walk, as `docs/todo.md`'s others.

### 12.4 Choices made in this plan (small, stated)

- The aim brief's premises, against what was found (2026-11-02): `ss_ai_duel`'s room
  has no 1,000 u line, so `ss_ai_range` was added; its spawns are all at the far end,
  since a bot with nothing to do walks to one. Bots now draw their levels from a
  preset (`SkillSpread`), so the range measures a preset's mean levels as a custom
  vector, and a real game's draws differ from it. "A person's reaction of 30 ms" was
  the metric's, not the person's.
- `IEngineEntities.GetVelocity` and `SetVelocity` of a player are its movement record's
  (2026-11-02; the native read of the aim work is gone). The freeze that held the write
  back, three of four bots at (-4116 4600), was not the write: bots stacked on a spawn
  stand there for minutes with or without it. Live, 3 min, 4 bots, dm_lockdown: every
  spawn forced to that spot, write on 4 of 4 frozen and write off 4 of 4; the old 16-entity
  spawn check with no forcing, write on 0 of 4 and write off 0 of 4; the check as it is now,
  write on, 0 of 4. So it was d5003108e's bug seen once on each side of the change. The
  aim lane's patch is gone, so that it did nothing else is inferred, not read.
  What changed with it: func_rotating's throw and func_tracktrain's shove and rider's lift
  reach a player; a zeroing teleport and a spawn stop them (gamerules.cpp:195); setpos's
  zeroing takes effect, a rule of this family's where stock's setpos keeps the velocity
  (`SetPosCommand`'s note). `PhysicsDamageQueue`'s restore is the physics object's in stock, so
  it now leaves a player alone: live it threw one at (49 19 -200). A player's move now
  touches what it ran into, for the classes that hear every touch (ProcessImpacts'
  PhysicsImpact): nothing reported a solid brush's contact, so no hurting brush had ever
  thrown anyone, and `SsPlayer.TakesDamage` answers m_takedamage, which the kind's default
  had as no for every brush that asks.
- The barred gate at (-3644 4664) of `docs/todo.md` was a false premise (2026-11-02). It is
  `models/props_wasteland/prison_gate001c.mdl`, a static prop at (-3616 4698 62), solid 6, and
  the file has it right: its `.phy`'s 11 pieces are a top bar at z 109-114, posts and bars
  either side, and between the posts (x -3664 to -3568) a doorway with nothing in it, and
  no door entity (`showers_gate1_light_closed` is a sprite with no gate). The red lamp and
  the bars read as shut. The bars' columns have no leaf at y 4696; no jump link crosses
  them. `ai_bot_drive` through at x -3640, -3620 and -3600 went from y 4640 to 5081, and
  140 `ai_bot_goto`s (7 approaches of 20: diagonals, past each post, flank to flank round
  by the doorway), expert, arrived with 0 stuck lines. Three logs of three lanes hold
  4 stuck lines within 80 u of it, all at the post, none reproduced. No fix, a fact
  (`TheGatesDoorwayIsAWayAndItsBarsAreNot`).
- The ladder at (-4148 4188) (2026-11-02): each column's centre beside it is held off by a
  floor's lip between z 96 and z 128 (its body would overlap the walkway), though the file
  flags those leaves ladder. The movement holds a climber to the func_useableladder's
  line, not a column's centre, so the derivation bridges such a gap when the ladder's
  point0-point1 runs on through it (`LadderClimb`, graph revision 4). This side, no
  map-tools change. Live, `ai_bot_goto` from its foot to the walkway: 12 of 12 expert, 12 of
  12 normal, median 1.2 s and 1.4 s, 2.0 s worst, 0 stuck lines; the old way was 3,000 u.
- A bot whose back is turned does not see someone walking up on it (its field is the
  client's 90°): the close-range ruling starts at sight.
- Hearing = recipient-filter membership + soundlevel, not room-graph path
  distance (§4.2): it is literally what a client gets, and we have no room
  graph.
- The AI's graph is derived from the `.nav3d` leaves (one cell per
  standable column, two clearance classes, six edge types), with jump vs
  crouch-jump split by HL2MP's numbers because the file leaves that to the
  agent (§6.2); LOS bitsets by voxel ray through the file, not by traces.
- The reader arrives as a versioned package from map-tools' local feed,
  not a cross-repo project reference (§6.1).
- dm_lockdown's nav built per tree by `make` from the committed stock bsp through `ssmap nav3d`, bound by checksum; nothing new committed (§6.4.1).
- Test maps through the rooms pipeline, per tree, sources committed (§6.6).
- Respawn intervals are seeded from the game's convars (a player who knows
  the game knows them), then refined by observation (§5.1).
- Other players block sight, unlike stock NextBot (§4.1).
- Core primitives instead of `SourceSharp.Abi`'s `Vector`/`EntityHandle`
  (§1.2), so the no-Abi build fact holds.
- Position predictor = cell-probability map over the nav graph (§5.3), not a
  particle filter; ammo estimate = range + small histogram, not a scalar.
- Skills: stock's four presets as profiles over a 60-point pool with cap
  10; Headhunter replaces Soloness (§10).
- No `SourceSharp.Ai.Interface` assembly (§1.3); UI types in
  `SourceSharp.Ai.Hl2mp.Ui`, never in a `*.Interface` assembly.
- A headless client process per bot (a 100 %-managed, zero-ABI shape) was
  not taken: an engine process per bot, perception rewritten client-side,
  and no bots from a dedicated host's create-server flow; three generated
  rows cost nothing of the kind (§3.1).
- A create-server screen with a typed map name; the map list waits on
  `FindFirst/FindNext` rows (§3.5).
- The decide tick, not the thread, fixes a step's inputs (§2.6).
- `.airec`/`.navgraph` are our own binary formats, versioned, length-prefixed;
  profiles are JSON with `format: 1`.
- **The zero-native fact reads per AI commit, not `base..HEAD`** (found in
  Phase 1, 2026-11-01): §3.3's `git diff --stat <plan base>..HEAD` over the
  native dirs holds only while the lane is alone; once it lands, main's other
  lanes change native code after the base and the fact would go red for work
  that is not the AI's. `ZeroNativeTests` (src/ai/tests/Boundary) takes an
  AI commit to be one in `1ca008249..HEAD` that touches `src/ai/` (and the
  uncommitted tree, when it does), and holds both rules over those: no native
  path, and no `docs/native-symbols.tsv` row beyond the three §3.1 slots.
  `tools/ai-mutations` arms `native-line` and `native-symbol` turn it red.
- **The derivation reads the file through `INavSource`** (Phase 2,
  2026-11-01): `NavGraphFromNav3d` (src/ai/hl2mp/server/Nav) is pure over a
  small interface shaped on §1.1's description of `Nav3dReader` (leaves with
  floor, walkable, water, ladder, cost; `Standable`; `Neighbours`; `StepUp`;
  `Jumps`; obstacles and their leaves), so it and its facts landed before the
  `SourceSharp.MapFormats` package; the adapter over the real reader, and the
  facts over a `Nav3dWriter` fixture, land with the package (step 2, M0).
  The thresholds come from the movement code (`Hl2mpNavNumbers.Stock`:
  step 18, jump rise 21 + 18 = 39, the file's 56, safe drop
  526.5² / (2 × 600) ≈ 231 u).
- **The funnel alone does not straighten a grid path** (Phase 2,
  2026-11-01; §2.3, §3.4.3 assumed funnel + Catmull-Rom was enough): on a
  4-connected grid many cell paths tie for cheapest, and A* or a flow field
  returns one that runs along a side, so the funnel through it bends (11° on
  a 3 × 12 corridor). `PathSmoother.Shortcut` cuts walked corners where
  `NavGraph.WalkableLine` says a straight line is walkable (each crossed cell
  admits the class and is reached by a passable Walk/Door edge); forced
  corners (jump, drop, ladder) are kept. The heading fact holds after it.
- **Two §1.1 citations are off at this base** (the movement row): `sv_stepsize`
  is `src/server/managed/MoveVars.cs:250` (not under `src/shared/interop/`),
  and `StockJumpHeight` is `GameMovement.StockJumpHeight`,
  `src/shared/interop/Movement.cs:567` (not :504). The derivation reads the
  numbers from `SourceSharp.Shared.Movement.Current` and
  `MoveMath.PlayerMaxSafeFallSpeed` instead of restating them.

- **`docs/native-symbols.tsv` does not see forwarders** (Phase 3 step 1,
  2026-11-01; §3.1 and §3.3 expected the census to gain the three rows):
  `tools/native-symbols` reads only `server_sourcesharp` and
  `client_sourcesharp` (its `MODULES`), and the forwarders are static
  functions of `libss_fwd_server.so` (`src/fwd/native`), so `--write` after
  the rows was a no-op (4,477 functions; 0 added, 0 gone). The rows commit
  is held instead by `ZeroNativeTests`: exactly one lane commit whose subject
  starts `AI rows:`, changing exactly the vendor header, `tools/vendor-strip`,
  `tools/engine-forwarders` and the three files the generators write
  (`fwd_server.g.inc`, `ServerForwarders.g.cs`, and the test fake
  `src/test/native/fakes/fake_engine_server.g.h`, which `tools/native-fakes
  --write` regenerates: §3.1 did not name that generator), each added line
  naming one of the three slots or a count that moved. The census allow-list
  stays as the guard against a server.so symbol.
- **`tools/vendor-layout snapshot` of vendor/ needs a windows-cross build**
  (`farm/<config>/build-windows-cross`), which this tree does not have; the
  Itanium layouts were compared Linux-only against the pristine snapshot:
  `IVEngineServer` slots 20/86/118 equal (`IndexOfEdict`,
  `SetFakeClientConVarValue`, `CreateFakeClientEx`). MSVC is unaffected by
  construction: neither name is overloaded, so the restored declaration takes
  its stub's place in either ABI.

- **FL_FAKECLIENT is the game's, and is `1 << 9`** (Phase 3 step 2,
  2026-11-01; §3.1 said the engine sets it and cited `vendor/shared/public/const.h:86`):
  :86 is the single-player block (`1 << 8`); HL2MP compiles the multiplayer
  block, whose `FL_FAKECLIENT` is `(1<<9)` (the clone's `src/public/const.h:161`;
  vendor/ keeps only its comment). The engine's `CreateFakeClient`
  sets no flag: stock's `NextBotCreatePlayerBot`
  adds `FL_CLIENT | FL_FAKECLIENT` after the call (`NextBotPlayer.h:74-75`)
  and `CBasePlayer::Spawn` keeps it (`player.cpp:5049-5052`). `BotPlayers`
  does the same on the player's flag word (`ServerPlayerMove.Move.Flags`),
  as `ServerCommandRules.FlFakeClient`.
- **Our server does not read `cl_playermodel`** (Phase 3 step 2; §3.1 said it
  does, citing `src/server/managed/PlayerNames.cs:24`): that line is the
  comment saying CHL2MPRules' `cl_playermodel` half is not ported, and every
  player is `SsPlayer.PlayerModel` (`models/humans/group03/male_01.mdl`,
  `src/server/managed/Entities/Players/SsPlayer.cs:42`). A bot's
  `cl_playermodel` is still set and reads back (the fact), so the model
  follows the convar once the player model choice is ported; until then a
  bot looks like every human. `cl_defaultweapon` is read (`SpawnWeapon.cs:40`).

- **`IPlayerCommandRunner` and `IPlayerCommandObserver` are in
  `SourceSharp.Server.Interop`** (Phase 3 step 3; §3.2 and §3.4.4 said
  `SourceSharp.Server`): the loop they wrap (`PlayerCommandQueue`, its
  shipped sink) and the stages (`ServerPlayerCommands`) are interop types,
  the runner holds the side's `EngineSide` for the shadow step as
  `PlayerCommandsBinding` does (game logic may not name it), and the observer
  is called from the queue's own sink so a human's and a bot's command reach
  it by one path. `IBotPlayers` is in `SourceSharp.Server`. The runner adds
  `Queue(player, in cmd)` (a packet of one) beside `RunQueued`, because a mod
  cannot reach `PlayerCommandQueue.Queue`'s pointer form. The observer's
  signature is `OnCommand(player, in UserCmd)`: the command carries its tick.
- **A bot's random seed is its command number's, as a human's** (Phase 3
  step 3; §2.4 and §3.2 said `RandomSeed` from the bot's stream): the queue
  stores `UserCmd`, which has no seed, and the server derives every
  command's seed from `CommandNumber` (`UserCmdCodec.RandomSeedFor`,
  `src/shared/interop/UserCmdCodec.cs:62`; `Arsenal.cs:1072`), as stock's
  server does from `command_number`. The applier controls a bot's spread
  through its monotonic command number; no seed field is written.

- **`weaponselect` is the weapon catalog's type + 1, not an entity index**
  (Phase 3 step 4; §2.4 said an entity index): the server reads the wire as
  `Arsenal.SwitchType(player, cmd.WeaponSelect - 1)`
  (`src/server/managed/ServerModule.cs`, `OnStandalonePlayerCommand` phase 0).
  The applier still selects by the bot's own inventory slot: `EngineBotSelf`
  takes `IEnginePlayers.GetWeaponEntity(player, slot)`, its class name, and
  `WeaponCatalog.IndexOf` + 1.
- **A bot's command runs at `IFrameLifecycle.OnPreThink`, humans' at
  `OnThink`** (Phase 3 step 4, as §3.2 step 2 planned): native runs humans'
  queues from `StandaloneHierarchy.OnThink` (`FrameStage.Standalone`, first in
  that pass, `src/server/managed/StandaloneHierarchy.cs:214`), so both run
  before the entities think, the bots a stage earlier. The motion's skill
  curves are a first cut in code (`MotionCurves`: peak by overall spend,
  reaction through stock's recognition times, overshoot and lag by
  Accuracy); Phase 5b replaces them with the JSON curves.

- **A bot's fixangle is never sent, so the runner counts it as delivered**
  (Phase 3 live run, 2026-11-01; §3.2 assumed the human stages run a bot's
  command unchanged): the spawn sets `FIXANGLE_ABSOLUTE`, the engine clears
  it only when it sends it to a networked client and returns first for a fake
  client, and our stages keep an absolute fixangle until it is
  sent (`ServerCommandRules.CommandAngles`), so a bot's view never turned
  (live: `ai_bot_drive Alyx 0 2` moved it 174 u with its view still at 270).
  Stock's bots snap their eyes every tick instead (`NextBotPlayerBody.cpp:324`),
  which §3.3 forbids. `ServerPlayerCommands.FakeClientStage`, which the runner
  uses, takes an absolute fixangle as delivered: the applier reads the server's
  view before every command and rebases on it, so the set angle reaches the
  bot as it reaches a client. Facts: a human's stays held, a bot's command
  turns; `tools/ai-mutations fake-fixangle` turns the second red.

- **A level change ends every bot** (Phase 3 live run, 2026-11-01): the
  engine clears its fake clients when it inactivates the clients
  (`InactivateClients`), so no bot survives a
  `changelevel` (live: `[SourceSharp/Ai] bot Alyx left` at the reload, the
  server up and a new bot added after it). `BotPlayers` forgets its bots at
  `OnLevelShutdown`; stock's quota manager re-adds bots each level, and so
  will `ai_bot_roster` (§3.5). The bots-across-a-reload arm of the live gate
  is therefore "the server survives and bots can be added again", not "the
  same bots continue".

- **The derivation fits a player at the voxel's centre** (Phase 2 step 3,
  2026-11-01; corrects §6.2's `Standable(leaf, z, 32, 72, Player, shut)`):
  the plain fit counts a box as fitting only with its origin anywhere in the
  16 u voxel, so a 32-wide player needs 48 u across and loses dm_lockdown's
  narrow passages and ladders (map-tools measured 20 of 86 targets joined that
  way, 86 of 86 with the centre fit; format §7.6, §17.6). `Nav3dNavSource`
  asks `StandableAtCentre`, `FitsAtCentre` and `PassableAtCentre`, and the
  places and moves are those of map-tools' reference `Nav3dWalk` for
  `Nav3dWalker.Player` (walk to a column beside within the step, the file's
  jump links, ladders up and down and on and off). `INavSource` was reshaped
  to those questions. Facts: our cells are exactly `Nav3dWalk`'s places, and
  each of its components lies inside one of ours (`Nav3dFixtureTests`,
  `DmLockdownNavTests`); `tools/ai-mutations centre-fit` turns the first red.
- **A sheer step's foot holds no centred player, so the graph also moves
  two columns along** (Phase 2 step 3): with the centre fit, the column at
  the foot of an 18 u step (or a ledge, or a 100 u platform's side) is no
  place (a box centred 8 u from the face overlaps it), and map-tools' jump
  links skip a pair with a floor between (LevelNavLinker.FindJumps), so
  `Nav3dWalk` leaves the top of a sheer step in a component of its own
  (`Nav3dFixtureTests.TheStepJoinsWhatMapToolsLeavesApart`). The derivation
  adds the move two columns along an axis when the column between is free
  from the higher floor up through the crouched height, typed by rise as a
  move beside is (Walk, Jump, CrouchJump, Drop). Ours therefore joins a
  superset of map-tools' components. A note for map-tools, not changed there.
- **An obstacle's leaves are the places it takes when shut** (Phase 2 step
  3; §6.2 read `ObstacleLeaves` as the door's leaves): the file's records name
  a dynamic obstacle in every leaf within reach of it (cells are built from
  solids within 128 u, format §17.6), so taking `ObstacleLeaves` as the door
  turned 2,371 of 4,860 fixture edges into Door edges. The derivation keeps a
  leaf for obstacle `o` only when the player stands there with every
  obstacle open but not with `o` shut (`StandableAtCentre` with `blocking`),
  and every obstacle kind (door, mover, toggle, breakable, physics, prop) is a
  graph obstacle the binding blocks from its entity's state; only a door's
  edges are typed Door. `tools/ai-mutations obstacle-reach` turns
  `OnlyTheLeavesTheDoorTakesCarryIt` red.

- **The validator's standing box is 31 wide above the step band, an entity
  on the spot is counted apart, and its solid arm sweeps a slab** (Phase 2
  step 3, live on dm_lockdown; §6.3 said "a `Hull` trace of the standing box
  at the cell's floor"). At the floor a 16 u column's floor is the highest
  surface in it (a ramp or displacement rises inside it), so the box starts
  18 u up (the engine steps a player out of that band); at 32 wide 25 of
  2,000 cells failed against the world, at 31 wide 6, every one a 32 u gap
  the file fits exactly (the engine's box traces stop a fraction short); a
  weapon, a charger or a player on the cell is no geometry the file was built
  from. A solid voxel is probed by a slab swept from the cell's free column
  across it, since a displacement is a surface a box only meets.
- **The validator fails the 0.5 % ceiling on dm_lockdown, on its solid arm**
  (Phase 2 gate, 2026-11-01; numbers in §12.3): the standing arm, the one
  that would send a bot into a wall, is 0–0.1 %; the solid arm is 1.15–1.4 %,
  places where the file is solid and the world is open. `ai_nav_probe`
  shows phantom floors: at (-3128 1688) the file's floor is 16.5 and the
  world's ground -3.3; at (-3288 1416) the file stands a player at 109 with
  no ground within 64 u. map-tools documents its solids as over-estimates
  (format §17.6: a prop's `.phy` pieces as boxes, a displacement extruded a
  voxel), so a solid arm under 0.5 % does not hold for a bsp-built file by
  construction; the second case is a nav defect to raise in map-tools (it can
  put a bot's route over air). Recorded as the gate's one red item.
- **The validator is three arms (ruled by the coordinator 2026-11-02;
  §6.3)**: standing and floor at 0.5 %, solid at 3 % as drift evidence.
  The floor arm is the phantom floor the previous entry found by hand;
  on dm_lockdown it is 0.05–0.20 % (4, 1, 4 of 2,000; the four of seed 1 are
  at (-2920 1368 73), (-2840 1512 116), (-2936 1592 50), (-2920 1416 70)),
  so it is green and needs no waiver; the solid arm is 1.25–1.55 % and
  green under its 3 %. The previous entry's "one red item" is closed by the
  ruling. Facts: `NavValidatorTests` (the course on every arm, the 32 u
  shift, one drift per arm), each with an `ai-mutations` arm.
- **dm_lockdown's RPG room is reached through a crawl** (Phase 2 gate; the
  gate said "by a `Stand` route"): the only way in from the spawns is an
  L-shaped stretch (x -3232..-3088, y 5680..5824, floor 2) with 39 u of head
  room by the nav, and the world agrees (`ai_nav_probe`: a 32-wide box clears
  36 u there, then the world). `DmLockdownNavTests` therefore joins every
  spawn to the 18 weapons and 59 items crouching where the map makes a
  player crouch; standing, the RPG room's 10 targets are not reached.
- **The `.navgraph` cache lives in `maps/ai-nav/`** (Phase 2 step 3; §6.2
  said `bin/<config>/mods/test/ai-nav/`): a game started with `-instance`
  (every tool launch) runs from a private game dir per process, so a cache
  there died with the game; its `maps` is a link to the tree's, so the cache
  goes there (cache read 61 ms against 207 ms derived).
- **Every dynamic obstacle's state comes from what a player sees of its
  entity** (Phase 2 step 3): matched once at load by `targetname`, or,
  unnamed, the entity of its class nearest the place the file gives it
  (206 of 215 on dm_lockdown); a door blocks while it sits where and as it
  spawned, a breakable or toggle while it stands, a physics or dynamic prop
  while within 16 u of its place, a mover never (`ObstacleRule`), re-read
  every 8 ticks. A shut door that would open on a touch is still a wall to
  the planner; opening doors is Phase 5's.
- **The sight table is per sight node, not per cell pair** (Phase 2 step 3;
  §6.2 said "between cell pairs within 1,024 u"): with 16 u cells that is
  ~10^8 rays on dm_lockdown; cells are grouped into 128 u squares per 64 u
  floor band (1,048 nodes, 139,496 pairs within range, a ray each, 0.4 s).

- **`make debug` builds no map, so the per-tree nav is `make map` /
  `make ai-nav`** (Phase 2 step 5; §6.4.1 and §6.6 said `make debug` builds
  the generated maps "already"): `make debug` is `buildsourcesharp debug`
  and compiles no map; the sandbox map is `make map MAP=ss_sandbox`, which
  the daily gate runs as its own step (`tools/daily-gate` `SANDBOX_MAP`).
  So `make map MAP=dm_lockdown` (any of `NAV_MAPS`) runs `tools/ai-nav-build`,
  and `make ai-nav` builds every one; the per-tree facts skip, visibly, in a
  tree that has not. Making `make debug` need map-tools would break CI's
  build-only jobs. The `.nav3d` and its stamp go beside the bsp in
  `bin/<config>/mods/test/maps/` (where the sandbox's bsp is built), not in
  `game/mod_test/maps/`. `tools/ai-nav-build --self-test` (a checks row) holds
  the stamp: a no-op when current, a rebuild on a changed bsp, lock, reader
  version or nav, with the stand-in ssmap's run count as the differential
  (a count of files cannot tell a kept nav from a rebuilt one).

- **The bot stuck at (-3195 3768 3) was our collision rules, not the spawn**
  (Phase 3 step 5, live 2026-11-01; the previous run left it "unexplained"):
  the nav has a standing cell there (cell 23440); an `item_ammo_pistol` lies
  18 u from that spawn, and a player spawned there was held inside it
  (ground -1, `ai_bot_drive` moved it 0 u; killing the ammo boxes freed it:
  366 u in 2 s). `CollisionRules.ShouldCollide` transcribed `CGameRules`'s
  predicate but not the override both hosted games' rules add:
  `PLAYER_MOVEMENT` passes through `COLLISION_GROUP_WEAPON` (`CHL2MPRules::
  ShouldCollide`, `hl2mp_gamerules.cpp:909`; `CTFGameRules::ShouldCollide`).
  Fixed in the shared rules, a human's case too; `tools/ai-mutations
  item-collide` turns its fact red.

- **The live walk (Phase 3 step 5) runs on the nav, and ladders wait for
  Phase 5** (2026-11-01, dm_lockdown): `ai_bot_goto <name> <classname|x y
  z>` holds `Follow` along a flow field (`NavFollower`: field to the cells
  that touch the target, the corridor funnelled and shortcut each tick, a
  Jump/CrouchJump edge out of the bot's cell a jump toward its landing, a
  crouch-only cell ahead held ducked). Evidence: "bot 1 (Alyx) picked up
  weapon_ar2 at (-3394 1507 0): PickedUp", "bot 1 arrived cell 1752 at
  (-3416 1457 0) after 15.7 s (Alyx)", then "lodle killed Alyx with
  physcannon". A route that takes a Ladder edge stops at the ladder's foot
  ("stuck at (-2845 3443 0) ... next Ladder"): dm_lockdown's ladders are
  `func_useableladder`s, mounted with +use and climbed by looking, which the
  applier does not do yet; climbing is Phase 5's (§3.4), and until then a
  walk's target is chosen off the ladders. A held weapon's entity is the
  core's `ss_weapon` shell, so a bot's own holdings (and the weapon-select
  slot) come from `Arsenal.Holdings` (`ArsenalBotInventory`), not the
  entity's classname as Phase 3 step 4 had it.

- **The test maps go through the rooms pipeline with two map-tools
  defects worked round** (Phase 2 step 4, 2026-11-01): a door stands on the
  floor only at the full height (`door_height` = cell − 2 × wall, 480 in a
  512 cell; `ssmap rooms` refuses a shorter one), so the rooms are joined by
  floor-to-ceiling doorways. (1) A `func_useableladder`'s `point0`/`point1`
  are not moved by the room split, the room compile or the link (only
  `origin` is), so its climb lands where the library put it: the ladder room
  is first in the library and in the level, where the frames agree. (2) A
  brush entity with an `origin` key gets its obstacle box about the map
  origin (its model's own bounds, `(-6 -32 -56)..(6 32 56)` for the door), so
  the door has none. Both are map-tools bugs to raise there. The library
  and level are generated (`src/mapgen` `aimaps`) into
  `game/mod_test/maps/src/ai/` and committed; `make map MAP=ss_ai_nav` (or
  `make ai-maps`) regenerates and links them per tree into the test mod's
  `maps/` (15 s for both; `tools/setup` links the sources, so a fresh tree
  runs `make setup` first).

- **The Phase 2 and Phase 3 gates, 2026-11-01** (tip `6d528cebd`; `make
  test` rc=0, every leg passed; `make test-full` rc=0; the Valve clone
  clean). Phase 2: ss_ai_nav's graph joins its spawn to every pickup by the
  edge type its room needs (`SsAiNavTests`); dm_lockdown's joins every spawn
  to all 18 weapons and 59 items, crouching through the RPG room's crawl
  (a `Stand` route does not exist; the world agrees, entry above); the
  refusal facts are green; the PNG golden matches; the derivation and nav
  build times are in §12.3. **Red: the validator, 0.58–0.75 % on
  dm_lockdown against the 0.5 % ceiling**, all of it the solid arm (entry
  above). Phase 3: the facts of steps 2–4, the applier allow-list and the
  zero-native fact are green; the live walk is logged ("bot 1 arrived cell
  1752 ... after 15.7 s", "picked up weapon_ar2", "lodle killed Alyx"), and
  on ss_ai_nav a bot crouch-jumped to the 357 ("arrived cell 2038 after
  4.7 s"); a level change keeps the server up and bots can be added again.
- **A live scoreboard with named, tagged bots** (2026-11-01, `266ceab79`):
  "Pia Easy Prey (Hard)", "Kofi Turtle (Custom 45)", "Tariq Berserker
  (Easy)" beside an untagged human, BOT in each bot's ping column, and the
  join lines name the bots without the tag. "Easy Prey" (headhunter's low
  pool) read as a taunt beside "(Hard)" and became "Picks On Weak".

- **Phase 4 step 1, the vision pass** (2026-11-02): `VisionPass` and
  `SnapshotBuilder` (src/ai/hl2mp/server/Senses) over the core's pure
  `SightTracker`, `TraceBudget` and `VisionMath` (src/ai/core/Perception).
  Choices: (1) `ITraceQueries.Line` takes the engine's mask as a number, so
  the sight mask is `VisionPass.SightMask` (0x2006041, stock's
  `MASK_BLOCKLOS_AND_NPCS|CONTENTS_IGNORE_NODRAW_OPAQUE`, a fact holds the
  bits) and no `TraceMask` value was added (§4.1 said one would be). (2) The
  budget serves a pair whole (its five sample points, 5 traces), so 32 a tick
  serve 6 pairs; 4 bots × 3 others (12 pairs) are each served every second
  tick. (3) A view holds an actor only while recognised **and** clear this
  tick: the lost-sight grace delays the `SightLost` event, never shows a
  position behind a wall. (4) The §4.1 negatives run over a fake engine in
  the AI's own tests (`SenseWorld`: `DispatchProxy` fakes of
  `IEnginePlayers`/`IEngineEntities`, a slab tracer over boxes with
  contents), not a `FakeShimRoot`, which the AI test project does not
  reference; "a PVS slot that answers false" is its `Pvs` answer.
  (5) Recognition by Alertness through stock's four times at the presets'
  Alertness (2/4/6/7 → 1.0/0.5/0.3/0.2 s); lost sight after 0.5 s.
  (6) Humans are actors with their handle's serial and bit 30 set
  (`ActorDirectory.HumanActor`), so no human equals a bot. (7) `ai.sense.us`
  is the binding's own counter (`ai_sense_cost`, and `/ai/counters` from step
  7), not a core `/counters` group: the core's groups are a fixed list a mod
  cannot add to. Live, dm_lockdown, 4 bots and one human (`hl2mp-ai` step 1
  tree, debug): "actor 4#3 sees actor 1#1073741824 at (-3667 3439 2)" and
  `ai.sense.us mean 110.2 max 557.9 over 300 ticks; 4 bots; ai.sense.traces 5
  last tick, 8030 in all`. Two bots that spawned on dm_lockdown's 128 u
  balconies stuck at a `Drop` edge ("next Drop to cell 11463"): the follower's
  drop, not the senses; Phase 5's.

- **Phase 4 step 2, hearing** (2026-11-02): `ISoundEmitHook` sits in the
  shared `SoundEmitterCore`'s two emit arms (a raw wave and a script), after
  the engine was handed the sound, and the server's `SoundEmitter` calls the
  registered hooks with the final filter's indices; one place covers
  `EmitPredicted` (the weapons' `IWeaponSounds.Emit`), `MoveSound` (the
  footsteps' bridge) and every entity sound (§4.2 named three call sites).
  A sound naming no point is placed at its source's world-space centre, the
  point its PAS was asked from. `SoundTap` classifies by the weapon table's
  own names (`FireSound`, `Secondary.Sound`, `ReloadSound`, `EmptySound`;
  no second list) and by stock's script families for the rest; a dry click
  is a new `SoundKind.DryFire` (it says a clip is empty, §5.3.4). The reach
  is `CPASAttenuationFilter`'s (`2 · SOUND_NORMAL_CLIP_DIST / attenuation`),
  of which Alertness hears 50–100 %; the heard place's error is 30 % of the
  distance at Alertness 0, 5 % at 10. The facts run on `SoundTap.TryHear`
  with an `EmittedSound` built in the test; `ISoundEmitHook`'s own fact is in
  the server's tests (`SoundEmitHookTests`).

- **No player animation event reaches a client in this port** (Phase 4
  step 3, 2026-11-02; §4.5 said a sighted reloader is seen "while its
  animation state is in `PlayerAnimEvent.Reload/ReloadLoop/ReloadEnd`",
  citing `MultiplayerAnimState.cs:1328-1343`): `MultiplayerAnimState.
  DoAnimationEvent` (`src/shared/managed/Anim/MultiplayerAnimState.cs:1317`)
  has no caller on either side, and nothing sends stock's
  `TE_PlayerAnimEvent`, so the reload gesture a stock client draws is not
  drawn here, and there is no event to tap. What is true of the game is
  stock's: every other client is shown a player's attack and reload
  gestures. So the core's arsenal tells a new `IPlayerWeaponEventHook` (in
  `SourceSharp.Server`) of each new command's shot (rounds), reload start,
  shell and end, from the weapon state the command changed, and the
  binding's `WeaponEventTap` turns them into `SeenFire`/`SeenReload` only
  for a bot that sees the player that tick (its `SightTracker.Sees`); the
  same tap keeps each player's `ActorActivity` (Reloading between start and
  end, Firing for the tick) for the views. `SeenFire` carries its rounds in
  `Code`, `SeenReload` its weapon in `Code2` and a loop's shells in
  `Amount`. The "unperceived changes nothing" facts at the estimate land
  with the estimate (step 5); here an unsighted shooter's shot is no event,
  and the 357's row names no reload sound for the hearing to count.

- **Phase 4 step 4, damage, deaths and the scoreboard** (2026-11-02): a
  mod may not subscribe to the core's game events (analyzer SS0013), so the
  hits come by a new core `IPlayerHurtHook` (`SsPlayer.Hurt`, where
  `player_hurt` is made) and the deaths by the existing `IPlayerDeathHook`.
  Each bot is told only what its HUD shows: its own hits taken (`Damaged`,
  with the damage indicator's direction, which `VisionPass.DirectionFrom`
  computes so no other type reads a position), its own hits dealt (a new
  `DealtDamage`, its hit marker, carrying the health left, §5.1's
  health estimate), every death on the kill feed (a new `KillFeed`, victim
  and killer), its own death (`Killed`) and respawn (`Spawned`, from its own
  life turning), and the scoreboard rows (the player directory's kills and
  deaths, what the player resource networks) with their rank in `Amount`
  (most frags, then fewest deaths, then slot), pushed twice a second when a
  row changes.

- **Phase 4 step 5, knowledge and memory** (2026-11-02). `WeaponKnowledge`
  (core) is built by `WeaponKnowledgeBuilder` from the weapon table (clip,
  refire `Interval`, projectile speed), the view model's `ACT_VM_RELOAD`
  sequence length through `ModelDescriptors` (the reload animation §5.0
  names), the shotgun's shell-by-shell behaviour, and the audible reloads:
  the four behaviours whose code plays `ReloadSound` through
  `IWeaponArms.Sound` (a fact reads their IL; the crossbow's is
  `ClientSound`). The scripts fact reads `game/mod_test/scripts/weapon_*.txt`
  through `WeaponScriptDatabase` and diffs `clip_size`. `MapKnowledge` lists
  the lump's weapons and items in lump order with the respawn convars'
  values (a charger has none); dm_lockdown: 18 weapons, 9 spawns, every
  item exactly the lump's (per-tree fact). Choices: (1) a weapon seen
  switched starts its estimate **unknown** (§5.1 said it narrows to
  `clip − shots`; the bot cannot know the new weapon's clip). (2) A shot
  heard and seen at the same tick is one shot (the larger of the two
  counts). (3) The gap widening counts from the last perception: down by
  the shots the cadence allows, up to a full clip once the gap could hold
  a reload, the mass blending to flat at half a share per reload length.
  (4) An opponent's habits are keyed by its user id (a client keeps it while
  connected, across map loads) and kept per bot **name** in
  `Hl2mpAiSession` (the engine drops every bot at a level change, §12.4
  above, so a bot's serial does not survive one; a re-added bot of the same
  name finds its habits); in memory only, which an IL fact holds (no core
  type calls `System.IO`'s file APIs). (5) Items are observed by a slice of
  (bot, spawn) pairs a tick inside `VisionPass` (24 checks, 4 traces), an
  `ItemSeen` pushed on a change or every 2 s; a gone item is expected back
  after the rule, and an earlier reappearance shortens it (never below half).
  (6) Memory's halves: confidence by `memoryHalfLife` = 2 + Alertness s;
  habits by 120 s (the route prior's bytes shift once per half-life).

- **The map-tools bump to `8f4be03` / MapFormats 1.0.2** (2026-11-02, the
  coordinator's instruction, which overrode the brief's "don't change
  `maptools.lock`"). Map-tools fixed static-prop pieces (solid only to their
  own top: phantom floors 61 → 0 by `ssmap nav3d -check`), brush entities
  with an origin (obstacle boxes where they stand), linked ladders'
  `point0`/`point1`, and taught `Nav3dWalk` to cross a sheer step two
  columns along. Measured here (§12.3): dm_lockdown's solid arm fell from
  1.25–1.55 % to 0.05–0.15 %; every one of the 215 obstacles now matches its
  entity (206 before); the facts `DmLockdownNavTests`, `SsAiNavTests` (the
  ladder room's Ladder edges) and `SsAiSightTests` pass on the rebuilt per-tree
  navs. **Our two-column step stays, and gains map-tools' test**: the course
  fixture's 18 u step is still left apart by `Nav3dWalk` 1.0.2
  (`Nav3dFixtureTests.TheStepJoinsWhatMapToolsLeavesApart` passes), so ours
  is not a duplicate; and on dm_lockdown `Nav3dWalk` now joins 524 leaves in
  16 of our components that ours did not (stairs of 16 u risers two columns
  apart, e.g. (-3312 6240 24) to (-3312 6208 8)), because ours asked the
  column between for a leaf whose bottom is at or under the higher floor,
  and map-tools asks the first voxel at or above the feet with a centred
  crouched box (`Nav3dWalk.Crosses`). The derivation now takes either
  (`INavSource.FitsAbove`, `CrossedAbove`), and
  `EveryJoinMapToolsMakesIsOneOfOurs` is green again;
  `tools/ai-mutations crossed-above` turns it red. The floor arm's four
  dm_lockdown "phantom floors" at (-2840..-2936, 1368..1592) were ground the
  31-wide slab's sweep slipped past and a ray finds (`ai_nav_probe`: the
  ground 3.6 u below the floor), the shower pipes map-tools named; the arm
  now asks the slab, then a ray at the centre, and is 0 of 2,000 on three
  seeds. No offline fact models it (a box world's slab meets whatever a ray
  meets); the live numbers are the evidence.

- **The bots stuck on dm_lockdown's balconies were a follower without a
  way round** (2026-11-02; the step 1 entry above called it the follower's
  drop, and the coordinator ruled it fixed in this run). Reproduced: a bot
  spawned at (-2651 4225 128) stopped at (-2656 4065 128) steering at full
  forward to its next corner ("forward 450 side 0"), against a
  `prop_physics` (entity 308 at (-2632 4032 154)) the file's obstacle box
  under-states, so the graph's cells there stay open. `NavFollower.
  ReportStuck`, called when a bot makes no progress for 3 s, avoids a strip
  of cells 64 u ahead and a player's width across for 8 s and rebuilds the
  field (`FlowField.Build` takes the avoided cells; shortcuts are skipped
  meanwhile, since a straight line knows nothing of them); with no way
  round it crouch-jumps at the blockage instead. Live, the same bot: "is
  stuck ... routes round 12 cells", then "arrived cell 19182 at (-3587 3438
  0) after 13.9 s". The stuck line now names the corners and the command
  the applier sent. Fact: `NavFollowerTests.AStuckBotRoutesRoundWhereItStuck`;
  `tools/ai-mutations stuck-no-reroute` turns it red.

- **Phase 4 step 6, the predictors** (2026-11-02; core `Predict/`). Numbers
  (ai-tests, seeded, synthetic streams the test reads and the estimators
  cannot): **position** — corridor A then B, 2 s after sight is lost at A's
  end: 81.5 % of the mass on B with the route prior and the last velocity,
  25.0 % for the flat baseline (no prior, no velocity); the two halves
  alone: prior without velocity 43.1 %, velocity without prior 44.9 %. So
  §5.3's "≤ 35 % with a flat prior" holds only for a baseline that knows
  neither where the opponent goes nor which way it went (the predictor's
  mass keeps going the way it arrived: a player rarely turns back). Loop of
  corridors, unseen ≤ 3 s: arg-max within 2 cells 79.6 % (flat 5.8 %).
  **Ammo** (an SMG1 duel, 120 s, 95 % of shots heard in hearing, deaf
  spells): the range holds the true clip 93.0 % of 6,676 ticks in hearing,
  is at most half a clip wide 74.2 % of them (ignore-ammo baseline: never);
  the push fires inside the true reload window 98.0 % of 49 pushes, the
  health-only push 21.8 % of 731. To get there the estimate changed from
  step 5: the low end keeps room for one missed shot and a tenth of those
  counted since the clip was known (a mass ramp over the range); in hearing,
  silence is evidence (no downward widening, no unheard audible reload);
  widening never narrows; a shot fired during a perceived reload ends it,
  and a shot the range has no round for is an unperceived reload.
  **Lead**: the plan's "300 u/s crossing target at 100 u/s bolt" has no
  intercept (a bolt slower than a crossing target never meets it; a fact
  says so); the fact uses 1,000 u/s (the RPG's order) and lands on the
  analytic intercept. **Intent**: retreat tendency 0.8 vs 0.2 flips Retreat
  over Approach at equal health. **Discipline**: 10 pushes on 0.6 with a
  0.2 s margin, 0 never. The position predictor runs per known opponent in
  `BotMemory` (lost sight places the mass, hearing collapses it, each step
  spreads it at HL2MP's 190 u/s run by the opponent's route prior); its
  negative evidence (`SeenEmpty`) waits on the brain's view of which cells
  it saw (Phase 5's search), and the accuracy over the scenario recordings
  is step 8's.

- **Phase 4 step 7, the inspector's data** (2026-11-02). `BotInspectRecord`
  (core `Inspect/`): the memory part (each known opponent with confidence,
  last seen and heard, health and ammo estimates — the ammo bar's width is
  the range over the clip — the belief's arg-max, entropy and mass by cell,
  the predicted intent, the habits), the investigations, the items, and the
  skills part with what they drive; "doing and planning" says it is Phase
  5's. Routes: `/ai/bots`, `/ai/bot/<slot>[/memory|skills|perception]`,
  `/ai/counters` (`ai.sense.us`), served through the binding's one
  `IDebugRouteProvider` (a mod registers a contract once:
  `BindingCompositionTests` caught a second provider), and the core's
  provider routes now serve the paths under a route ending in '/' (a fact).
  Perception's candidate positions are the debugger's (the inspector reads
  `VisionPass`'s reads), not the bot's. Web UI: an `AI` tab (bot list,
  memory and skills parts) and the map tab's cone (eye, field edges, a line
  per candidate in §7.1's stage colours) and heat layers (each unseen
  opponent's belief), polled once a second while the nav layers are on;
  Vitest facts over recorded samples (a full memory, an empty one) and the
  layer builders, shown red with the bar's width broken. `tools/ai-replay
  heat <map> <recording>` replays a recording with the brains remembering
  over the map's graph (`AiReplayer.Replay` takes a `MemoryWorld` and a
  per-snapshot callback) and draws each bot's beliefs every N ticks. Not
  here: the offline `POST /ai/replay/load` and the live-vs-offline agreement
  fact (Phase 6's record/replay live), the trace and aim parts (Phase 5).

- **Phase 4 step 8, the scenario maps and harness** (2026-11-02).
  `tools/ai-scenario sight|hearing` starts a headless game on the per-tree
  map (its own instance, temp dir, dev-API dir and port), starts
  `ai_record`, adds the scenario's bots, places them with the dev API's
  teleport (setup, outside the bots' command path), drives the scripted
  target through `ai_bot_act` (fire, reload, select) and `ai_bot_drive`,
  and writes `src/ai/tests/recordings/<map>.airec` and `.json` (the scenes'
  tick windows and expectations, the hearing truth, the map source's
  sha256, the counters); `SsAiSightScenarioTests` and
  `SsAiHearingScenarioTests` replay them, and a recording made from another
  map source is refused (`tools/ai-mutations scenario-stale-map`).
  **ss_ai_sight**: open floor seen whole, the wall hiding, the window
  (an opening, part of the target seen), another player hiding, the closed
  door hiding, the stacked crates hiding, open again: every scene as
  expected live. **ss_ai_hearing** (new: three rooms, partitions, a 357, a
  shotgun and an SMG1 on the floors): from the first scene on, the
  listener's heard events equal the recipient truth the tap logged at emit
  time, sound for sound; the 357's shots are heard and its reload never;
  the SMG1's and the pistol's reloads are heard with their weapons.
  Premises found false: (1) **footsteps are not server sounds here**: the
  server's `PlayStepSound` is a no-op (`src/server/interop/
  ServerMoveWorld.cs:166`), so no footstep reaches `ISoundEmitHook` and the
  hearing scenario has none (§6.6 and §4.2 named footsteps; the own-steps
  rule is held offline in `HearingTests`). (2) `ssmap link` lays a level's
  rooms 512 u apart (the level grid), not at the library's 768 spacing
  (`AiTestMaps.Origin`): ss_ai_sight's door stands at x 770–782, its
  crates at x 640. (3) ss_ai_sight has no glass and no grate (its "window"
  is an opening), so the window/grate negatives stay offline
  (`VisionPassTests`, the mask fact); half cover was not exercised live (a
  40 u block under a standing eye hides nothing). (4) Before the first
  scene, the bots' spawn-time claw sounds (`Weapon_PhysCannon.Open/
  CloseClaws`) show in the truth log without matching heard events; the
  fact starts at the first scene and the cause is open (the in-scene sounds
  match one for one). Costs (live, debug, recording on): ss_ai_sight 3
  bots `ai.sense.us` 79.8 µs mean, 189.4 worst; ss_ai_hearing 2 bots 137.2,
  3,259.8 worst; `ai.publish.us` (the inline brains' steps and the
  recording) 2,894 and 4,514 µs: the publish, not the senses, is the
  main-thread cost to watch (§12.3).

- **Relocked to map-tools main `38446d1`** (2026-11-02, the coordinator):
  PR #136 merged as squash commit `38446d1` (parent `83bbf57`), whose tree
  is `8f4be03`'s (`git diff 8f4be03 38446d1` empty), so MapFormats stays
  1.0.2. `maptools.lock` → `38446d1aa577…`; the override to the
  `mt-nav3d-from-bsp` worktree is gone (the old `maptools.lock.local` moved
  aside, `make setup` with the default `MAPTOOLS_DIR` wrote
  `../source-sdk-map-tools` back: "map-tools: ../
  source-sdk-map-tools at 38446d1aa577 (maptools.lock), SourceSharp.MapFormats
  1.0.2"); `make mapformats-pack` built `SourceSharp.MapFormats.1.0.2.nupkg`
  in the default checkout, the restore took it from there; `make ai-nav`
  rebuilt dm_lockdown's nav: 733,923 bytes, sha256 `84740bf87513da51…`,
  the bytes the bump recorded.

- **The Phase 4 gate's live run** (2026-11-02, dm_lockdown, one human,
  3 then 4 bots). Two defects it found, fixed with facts: (1) a bot's
  memory listed itself and its scoreboard-only rivals with a decaying
  confidence (`TheBotIsNotAnActorItRemembersAndARowIsNoPlace`,
  `tools/ai-mutations memory-self`); (2) the inline brains cost 13.1 ms a
  tick with 4 bots, the beliefs spreading over all of dm_lockdown's 35,373
  cells: a belief now keeps at most 2,048 cells and stops spreading 8 s
  after the loss (`TheBeliefStaysOnABoundedSetOfCellsAndStopsSpreading`,
  `belief-unbounded`), 1.1–1.6 ms after. **The publish is still over the
  §9 main-thread ceiling** (1,000 µs for sense + publish + apply with 8
  bots): the brains run inline until Phase 6's worker pool takes them off
  the main thread, which is that phase's to measure. Evidence: "actor 2#1
  sees actor 1#1073741824 at (-3450 3439 2), tick 3348", Alyx's
  `/ai/bot/2/memory` names slot 1, serial 1073741824 (the human's handle
  serial with bit 30, `status`: client 1 "lodle") at (-3450 3439 1.8),
  last seen tick 3729, confidence 0.67, weapon 11 (the gravity gun).

- **The Phase 4 gate, 2026-11-02**: `make test` at `c0e60ca75` rc=0, all 9
  legs passed; `make test-full` at `d5996a998` rc=0 (ai 419, managed 2,261,
  server 9,070 + 6 skipped, client 4,263, tf2 3,616, tf2_descent 172, ui
  503, native 159 binaries, runner 71, checks 35, checks-full 4, oracle
  237 + 37, census 3); the Valve clone clean. `tools/ai-mutations`, every
  arm: "96 arm(s), every one red, every one green again after restore"
  (no-pvs, zero-route-prior and true-clip-view among them). The §4.1
  negatives, the §5.3 numbers (above) and the scenario facts are green;
  `ai.sense.us` is within its 400 µs ceiling live (4 bots × 4 others,
  71.9–114.8 µs mean) and offline (`SenseCostTests`, thread CPU time).
  Red against the plan: `ai.publish.us` (the inline brains, 1.1–1.6 ms
  live) over §9's 1,000 µs main-thread ceiling until Phase 6's pool.

- **Phase 5's first two commits are the divergences Phase 4 found**
  (2026-11-02). (1) **Footsteps.** The server's `PlayStepSound` and
  `UpdateStepSound` were empty (`src/server/interop/ServerMoveWorld.cs:166`).
  Stock's HL2MP server arm (`CBasePlayer::UpdateStepSound`'s timer and
  volumes, `CHL2MP_Player::PlayStepSound`'s model prefix, its no-step while
  ducking, `sv_footsteps`) is `StepSoundRules` (shared, pure) over
  `PlayerStepSounds` (the timer on the move state, the step side on the
  player's record), and the step goes to `SoundRecipients.PasOutsidePvs`:
  the PAS of the feet less the PVS. The six `RunFootstep` scripts were not
  precached (live: "hardboot_generic3.wav not precached") and now are. The
  in-PVS half is a core hook, `IClientStepHook`, told of each step with the
  PVS's players as its recipients: the step is taken where the server's
  movement decides it, which is the networked movement the PVS's clients
  make it from by the same rules (their per-frame timer over an estimated
  velocity differs by at most a frame); `SoundTap` hears both ways by one
  rule. Live (dm_lockdown): "client step 974 to 2: npc/footsteps/
  hardboot_generic4.wav owner 2 in 1" beside "sound 1222 to 3: ... owner 2
  in 1" for a bot outside the walker's PVS; the re-recorded ss_ai_hearing
  has the target's steps heard. **Found, not in the brief: the client makes
  no footstep either** (its own, predicted, nor anyone else's: the move
  helper's step effects reach native with no player on a client command,
  `shell_movement.cpp:697-705`, and nothing does C_BasePlayer::Simulate's
  step for other players), so a human hears only the server's PAS-less-PVS
  share. The shared rules are the client arm's when it is ported; it is
  client sound work outside the AI and is reported to the coordinator.
  (2) **Animation events.** The premise was half true: nothing called
  `MultiplayerAnimState.DoAnimationEvent`, so no client saw another
  player's attack or reload gesture, but stock HL2MP does not send
  `TE_PlayerAnimEvent` (only the SDK, TF2 and CS players do): its
  `CHL2MP_Player::SetAnimation( PLAYER_ATTACK1 / PLAYER_RELOAD )` restarts
  the weapon's `ACT_HL2MP_GESTURE_RANGE_ATTACK_*` / `_RELOAD_*` (its
  acttable) on the server's networked overlay layers. This port animates
  each player in every client's own copy of the multiplayer state and
  networks no layers, so the event travels as the SDK's does:
  `TE_PlayerAnimEvent` to the PVS of the eyes, from the arsenal where a
  new command's shot or reload is known, its data the weapon's catalog type
  (stock's client read the weapon from the networked active weapon, which
  this port does not network for others), the client's
  `ClientTePlayerAnimEvent` playing the acttable gesture on that player.
  The crossbow's shot and the shotgun's reload show none, as stock. Not
  covered: a melee swing, the physcannon and the SMG1's grenade, whose
  stock code calls `SetAnimation( PLAYER_ATTACK1 )` without the arsenal's
  clip-or-reserve shot (the behaviours have no animation arm). Live:
  `scratchpad/ai-p5-anim-pair.jpg` (a bot before and 0.35 s after its SMG1
  reload: the hands come to the weapon). `IPlayerWeaponEventHook` stays the
  AI's tap. (3) **The spawn-time claw sounds** in ss_ai_hearing's truth
  without heard events were the binding's: the taps pushed a joining bot's
  first events before the senses pass told the session of it, so the
  session dropped them; the taps now push through `Hl2mpSenses.Push`, which
  brings the session up to the bots first. Re-recording found a second
  defect, in `tools/ai-scenario`: the console log is shared by every game
  of a tree and the truth read all of it; it now reads from the log's size
  when its own game's socket appeared. The hearing fact runs from tick 0.

- **Phase 5, deciding** (2026-11-02, `hl2mp-ai` `3dcac97a8`..`314b5d6f7`).
  (1) **BT runtime** (core `Bt/`): sequence, selector, utility selector
  (best first, a failure falls to the next, ties by a permutation drawn
  once from the brain's seed), condition, action, cooldown/once/timeout; a
  node runs once per decide; `BtTrace` keeps 64 decides in fixed arrays.
  (2) **Skill curves**: `game/mod_test/scripts/ai/hl2mp_skills.json`, 19
  decision parameters, each a value per level of one skill with a declared
  direction; refused by name when wrong. Vision, memory and motion keep
  their Phase 4/3 curves in code (motion is Phase 5b's); Discipline's push
  trust and margin moved from `AmmoWindow.ForDiscipline` into the file at
  the same values. `coverWeight` and `routeAltWeight` are in the file but
  drive nothing yet (no cover table, no route alternatives in the
  follower); Cover's observable is the lull reload threshold and Cunning's
  the ambush. (3) **The decider is the binding's** (`Trees/Hl2mpDecider`),
  behind a core `IDecider`, and reads only the core (an IL fact). Its
  output is a goal, a look and the hands; `BrainDriver` turns a goal into a
  follower's corners each tick, rebuilding at most every 0.5 s, the field
  stopping a margin past the bot's cell (`FlowField.Build` with `from`).
  The push test takes the nav distance as the straight one × 1.25 (an A*
  per decide costs 4–6 ms on dm_lockdown). A weapon is asked for by catalog
  kind (`EngineBotSelf.ByKind`), as off the HUD's list; the holdings reach
  the brain as a `Holdings` event. (4) **Doors are a way through**:
  `NavObstacleState.OpenDoors` (the binding's), a shut door's Door edges
  passable at their wait and the bot holding +use at one; Phase 2 left a
  shut door a wall, which kept ss_ai_nav's climb room out of reach.
  (5) **Ladders**: +use at the foot, forward looking past the far end on
  it, +use again when stalled at the top. Live on ss_ai_nav a clean climb
  (156 u); on dm_lockdown the bot gets on and off twice on the way up
  before the top (the stall rule's +use fires on slow stretches) and
  arrives. (6) **Two follower defects found by the nav scenario** and
  fixed: a corner the bot stands by was steered back to at a drop's edge;
  a plain jump's 32 u ledge was never made (apex ~19 u), so Jump edges are
  taken ducked. (7) **Premise false, open: the bot's own reload never
  reaches its view live.** `SnapshotBuilder` now sets `SelfFlags.Reloading`
  from the weapon tap's activity of the bot's own slot (fact
  `TheBotsOwnReloadIsInItsHud`), yet over 63 live decides the think log's
  `self` was only `Alive` and no 'retreat (own reload)' was logged in two
  2-minute runs (53 'reload empty' in one); the cause is not found in this
  phase and the branch is held by `ABotReloadingInSightBacksAwayAndHoldsFire`
  offline only. (8) **Live, dm_lockdown, 4 bots and an idle human**:
  'think 5549 Alyx: Fight/push verdict 'push' target 5 ... P(reloading)
  1.00 window 1.41s arrive 0.57s', 'think 1682 Hunter: Hunt/hunt ...
  target 3 ... scoreboard 1.00', 'Barney killed Alyx with pistol', the
  ladder lines above. (9) **Brain cost is red live in debug** (§12.3:
  2,251 µs mean per decide), the memory's belief spreading being most of
  it; publish 1,198 µs. The gate's other items are green: the ten
  observables with their flat-curve mutants, the ammo and Headhunter
  facts, the scenario facts (duel, routes, nav), 1,000 steady steps
  allocating nothing, the web inspector's tests. **The gate's runs**: `make
  test` at `314b5d6f7` rc=0, all 9 legs passed (ai 485, managed 2,261,
  server 9,098, client 4,264, tf2 3,616, tf2_descent 172, native 1,771
  gtests in 152 binaries, ui 505, checks 35); `make test-full` at
  `314b5d6f7` rc=0, all 14 legs (+ runner 130, checks-full 4, oracle 237 +
  158 in 37 binaries, census 35 in 3); the Valve clone clean;
  `tools/ai-mutations`: "135 arm(s), every one red, every one green again
  after restore" (two old arms' needles followed this phase's edits:
  crouch-cells, follow-jump).
- **Phase 5c, bot setup** (2026-11-02, `hl2mp-ai-ui` from `871c11e08`).
  (1) **Premise false: `AiUiSources.cs` cannot sit in
  `SourceSharp.Ai.Hl2mp.Ui`** (§3.5, §11). The UI loader holds a mod's UI
  assemblies in its own collectible context
  (`src/client/ui/host/UiModScreens.cs:21-27`) and the container resolves
  a screen's sources by interface type identity, so the client assembly's
  adapters and the screens must name one type the parent context holds:
  TF2 met the same and keeps its contract in `TF2.Client.Interface`
  (`src/tf2/interface/TFUiSources.cs:1-13`). The interfaces live in a third
  project, `src/ai/hl2mp/interface/SourceSharp.Ai.Hl2mp.Client.Interface`
  (interface role, data only); `.Client` answers them, `.Ui` draws them.
  (2) **The profile store's directory and listing are not on
  `IFwdBaseFileSystem`** (§3.5 "Storage"): the client's table has
  `ReadAll`, `Open`, `Write` and `Close` but no `CreateDirHierarchy` (a
  server-only `IFwdFileSystem` row) and no `FindFirst`, and the engine's
  `Open` for writing makes no directory, so a fresh game dir could never
  hold `cfg/ai/bots/<name>.json`. The bytes still go through the engine on
  the `MOD` path; `ModProfileDisk` makes and lists the directory under
  `IModInfo.GameDir` (the `-game` dir the MOD path names), as the UI host
  reads its theme file from disk. No forwarder row was added. The file
  carries each revision's number (`"n"`), so "restored #n" keeps meaning
  across loads; a missing skill is refused as an unknown one is.
  (3) **`ai_bot_roster` adds its bots on the frames after the level's
  start**, not inside `OnLevelInitPostEntity`: the service reads and clears
  the convar there and queues the judged entries; a frame adds them while
  the bots number fewer than `maxplayers − 1`, so a roster never takes the
  listen server's own player's slot (the rest are dropped with a line). An
  entry is a preset word or `name=<n>`, `skills=…`, `profile=<p>` fields
  joined by `:`; a profile is read from the server's own game paths. The
  quoted `;` and `:` survive the console (live: `ai_bot_roster
  "easy;easy;name=Deadeye:skills=8,7,6,6,6,6,1,1,2,2;name=Cheat:skills=10,…"`
  then `changelevel` added "Pia Wrecker (Easy)", "Kofi No Tricks (Easy)",
  "Deadeye (Custom 45)" and refused entry 4 naming its 100 of 60 points).
  Under `-instance` the game dir, and so the profiles' MOD path, is the
  instance's own copy (`/tmp/ssi-<user>/<pid>/test`).
  (4) **Create server and the bot editor are two windowed screens**
  (`createserver`, `boteditor`), not a `UiPageStack` page: each is a
  window with its own samples and goldens (§8.2 names both), the editor
  opens over the list (`cs_ui_open boteditor` from Add custom / Edit) and
  Done puts the bot on it. The main menu's Create server is generic
  (`IMainMenuSource.CanCreateServer`, wired only when the menu layer holds a
  `createserver` screen). Start sends its lines through
  `IFwdEngineClient.SubmitConsoleLine` (`ClientCmd`, as the menu's Play
  does), not `InputHost.ClientCmdUnrestricted`: the input host is not a
  service the UI's adapters can take, and `ClientCmd` is unrestricted while
  the client sets no restriction. (5) **No shift-click**: the toolkit has no
  modifier state, and the Descent sheet's ±5 is a step toggle (1 / 5), not a
  shift-click; the editor copies the toggle. (6) **The derived parameters
  are the inspector's names** (`BotInspect.Skills`, e.g. `AimErrorDeg`,
  `reaction_ms`), each under the skill whose curve drives it; vision,
  memory and reaction under Alertness and Tenacity. (7) A built-in preset
  loads as one undoable edit (`EditHistory.Apply`); a saved profile loads
  as that profile, with its name and revisions. A + that would pass the cap
  or the pool is drawn dead, so the editor cannot make an overspent profile
  and Save cannot write one; the store and the server judge again.
  (8) **Live, two findings fixed in step 6.** Start sends its lines as
  one console text, newline-split as stock's dialog does: a `wait` delays
  only the commands added in the same text (the command buffer's tick is
  per add), so line by line the waits delayed nothing; and it waits 30
  frames, not stock's two, after `disconnect`: with bots on the server two
  were too few ("Cannot change maxplayers while the server is running"
  before the bots were dropped). `AiBotRosterService` adds after
  `Hl2mpBots` has followed the core's bots (frame order 550 > 500): a
  restart ends every bot, and a roster bot added first took an old bot's
  slot and the old entry was rebound to it (`/ai/bots` listed five for
  three). (9) **The live start** (debug, this tree, `-instance`): from the
  main menu's Create server, max players 10, bots 2 at Easy, Add custom
  (Medium + 10: Accuracy 8, Alertness 7, Aggression 6, Cover 4), Save as
  "Deadeye" (`cfg/ai/bots/Deadeye.json` written with revision #1 "saved as
  Deadeye"), Done, Start: "maxplayers set to 10", `ai_bot_roster for
  dm_lockdown: easy;easy;name=Deadeye:skills=8,7,6,4,3,3,4,3,4,3`, "bot Pia
  Wrecker (Easy) added", "bot Kofi No Tricks (Easy) added", "bot Deadeye
  (Custom 45) added"; Start again in game with max players 12: the three
  left, three new joined, "maxplayers set to 12", `/ai/bots` three. The
  scoreboard: "Deadeye (Custom 45)", "Ines Stands In Open (Easy)", "Wren
  Straight Line (Easy)", BOT pings, 4 / 12; the web inspector's AI tab
  shows each one's allocation (easy 20 of 60; Deadeye 45 of 60, levels
  8,7,6,4,3,3,4,3,4,3). The AI tab lists no bots when it is first shown
  before the page has chosen its game (it fetches once per showing);
  shown again it lists them.
  (10) **The gate's runs**: `make test` at `66e5955b4` rc=0, all 9 legs
  (ai 581, managed 2,261, server 9,098, client 4,284, tf2 3,616,
  tf2_descent 172, native 1,771 gtests in 152 binaries, ui 505, checks
  35); `make test-full` at `66e5955b4` rc=0, all 14 legs (+ runner 130,
  checks-full 4, oracle 237 + 158 in 37 binaries, census 35 in 3; the ai
  leg 581 with none skipped after `make ai-maps`); `make ui-lint` 0
  findings; `tools/ai-mutations` over the 15 Phase 5c arms and the five
  older bot-setup arms (redo-clear, undo-depth, pool-sum, skill-cap,
  pool-refusal-server): "20 arm(s), every one red, every one green again
  after restore"; the Valve clone clean. Two Phase 5 allocation facts
  (`Hl2mpTreeTests.AThousandSteadyBrainStepsAllocateNothing`,
  `BtTests.ASteadyDecideAllocatesNothing`) were red in 2 of 11 `make
  ai-test` runs on this tree (3,720 bytes over 1,000 steps once), each green
  alone 3 of 3: flaky under a busy run, not touched here.

- **Phase 6's first leftover: the bot's own reload, and every weapon and
  hurt tap, were dead live** (2026-11-02). Phase 5 (7) left the cause
  open. It was not the snapshot builder: `ServerModule.Initialize` never
  registered `IHooks<IPlayerWeaponEventHook>`, `IHooks<IPlayerHurtHook>`
  nor `IHooks<IMapCleanupPreserve>`, and the arsenal, the player and the
  map cleanup take those chains as optional constructor parameters, so
  the container built each with null and nothing threw. Every fact handed
  the chain in, so the taps were green offline only: live, no bot ever had
  `SeenFire`, `SeenReload`, its own reload or a `Damaged` event (Phase 4's
  "P(reloading) 1.00" came from hearing), and TF2's
  `TFMapCleanupPreserve` was never asked. The three are registered; the
  systemic fact `ServerHookRegistrationTests` reads every `IHooks<T>`
  constructor parameter in the server assembly and requires its
  registration (red with the three missing; `tools/ai-mutations
  weapon-hook-unregistered`). Live (dm_lockdown, 4 bots): 20 'retreat (own
  reload)' in 179 think lines, e.g. "think 1406 Kleiner: Fight/back off
  reloading verdict 'retreat (own reload)' target 2 ... self Alive,
  Reloading"; Alyx's `/ai/bot/2/trace` at tick 7306: `own reload` success,
  `reloading in sight` success, `back off reloading` success.

- **Phase 6's second leftover: the client's footsteps** (2026-11-02), the
  divergence Phase 5 found (`shell_movement.cpp:697-705` has no player on
  a client command, and nothing did `C_BasePlayer::Simulate`'s step). Now
  managed and no native line: `ClientStepSounds` (the CLIENT_DLL arms of
  `UpdateStepSound` and `CHL2MP_Player::PlayStepSound` over the shared
  `StepSoundRules`), the prediction's move world playing the local
  player's step on a command's first run only, its timer the predicted
  move state's (a re-run's count-down is discarded, as stock's prediction
  table restores `m_flStepSoundTime`), and `OtherPlayerSteps` once a frame
  for every other player. Two choices differ from stock and are stated in
  the class: the other players' velocity is the networked one their
  animation reads (stock estimated it from the interpolated origin's
  history), and the ground is a 64 u ray, not the player's box. Facts
  `ClientStepSoundsTests` (9); `tools/ai-mutations` client-steps-local,
  client-steps-other, client-steps-frame. Live (dm_lockdown, a human and
  two bots, `sv_soundemitter_trace 1`): "(cl) EmitSound: Raw wave emitted
  'npc/footsteps/hardboot_generic4.wav' (ent 2)" 138 times for the bot in
  the human's PVS while the server's "(sv)" steps went to the other bot's
  PAS less PVS; the human walking 150 ticks (`+forward`): 5 "(cl) ... (ent
  1)".

- **Found with the first leftover: a reload switched away from never
  ended** (2026-11-02). The arsenal tells the weapon-event hooks from the
  hands' weapon's own state, so a reload the player left by switching
  weapons (or by dying) was never told over: live, a bot's own
  `Reloading` held for 37,114 ticks in one run (a reload is about 100),
  and the trees' 'retreat (own reload)' with it. The arsenal now keeps
  the reload it told begun and tells its end, the clip unfilled, at the
  first command whose hands are not reloading it
  (`PlayerWeaponEventHookTests.AReloadSwitchedAwayFromIsToldAsEnded`, red
  before; `tools/ai-mutations reload-abort-untold`).

- **Phase 6's third leftover: the gestures Phase 5 did not cover**
  (2026-11-02). Compared with stock's code: `CBaseHL2MPBludgeonWeapon::Swing`
  calls `SetAnimation( PLAYER_ATTACK1 )` on a hit and a miss
  (`weapon_hl2mpbasebasebludgeon.cpp:361`), so the crowbar's and the
  stunstick's swings play their acttable's `..._MELEE` gesture (the
  server's arms count a swing; the shot test reads ammo, which a melee
  weapon spends none of); `CWeaponSMG1::SecondaryAttack` calls it for the
  grenade (`weapon_smg1.cpp:237`), so an alt-fire paid from the secondary
  pool plays `..._SMG1` (the AR2's ball calls none, `weapon_ar2.cpp`).
  **Premise half false: HL2MP's physcannon shows no gesture** — its
  `weapon_physcannon.cpp` (game/shared/hl2mp) calls no `SetAnimation` at
  all, so it joins the crossbow's shot as "none, as stock", and
  `ShotShowsGesture` no longer answers yes for it. The weapon-event hook
  is unchanged (a swing and a grenade are not rounds of a clip). Facts:
  `PlayerWeaponEventHookTests.ACrowbarSwingSendsTheAttackEvent`,
  `TheSmg1sGrenadeSendsTheAttackEvent`, `ThePhyscannonShowsNoGesture`;
  `tools/ai-mutations` anim-swing-none, anim-secondary-none,
  anim-physcannon.

- **Phase 6's fourth leftover: `coverWeight` and `routeAltWeight` act**
  (2026-11-02). §10 names an observable for each, so they are wired, not
  removed. Cover: a bot reloading in sight of its opponent, or retreating
  with no health kit to run to, goes for the nearest place within
  `coverWeight` × 512 u along the graph that the opponent's cell does not
  see in the map's static sight table (`NavSight`, now behind a core
  `ICellSight` on `MemoryWorld`, planning only as §6.2 says; beyond the
  table's 1,024 u it seeks none). Cunning: an approach to an opponent lost
  from sight (Chase, Hunt) goes, with chance `routeAltWeight` drawn once
  per approach from its own seeded stream, by a flank waypoint half the
  distance out and at most 512 u to one side, then to the opponent.
  Facts `SkillObservableTests.CoverSeeksUnseenPlacesFarther` (the layouts
  in which the bot ends unseen rise with Cover) and
  `CunningTakesTheLongWayMore` (the share of flanking approaches rises with
  Cunning); `tools/ai-mutations` flat-cover-weight, flat-route-alt (and the
  old flat-cover, flat-cunning) red.

- **Phase 6, the worker pool** (2026-11-02, `hl2mp-ai` `cc449e401`..).
  (1) **How the count stays out of the result.** A step is handed over
  with its own copy of the bot's view at its decide tick and the events
  since the bot's last step, so the snapshot ring is never read off the
  main thread; each bot has a lane whose steps run one after another on
  whichever worker takes it; the main thread takes results back in
  hand-over order, (tick, slot), stopping at the first unfinished one
  (`AiSession.Drain`), so the applier, the recording and the inspector
  see the same intent stream inline and at any thread count. A lane with
  `LaneDepth` (8) unstarted steps drops its oldest, counted
  (`ai.steps.skipped`), its events carried into the next: §2.5's "a step
  whose snapshot left the 8-tick ring", without the ring. (2) **Found:
  the brains asked the engine from a worker.** `MemoryWorld.IdentityOf`
  (an opponent's habits key, §5.2) called `IEnginePlayers` on whatever
  thread stepped the brain; the identity is now learnt on the main thread
  when the actor is first sensed (`Hl2mpAiSession.KnowActor`) and only
  read by the brains. Also read off the main thread before: the think log
  read the decider's `Doing` (now the step's copy, taken back with its
  intent) and the inspector routes read memory while a worker might step
  it (now `TryReadBrain`, a lock taken without waiting: 503 "ask again").
  (3) **The pool's life** is the level's: started in the session's
  `OnLevelInitPostEntity` with `ai_threads` (0: `min(4, cores − 1)`),
  stopped and joined in `OnLevelShutdownPreEntity` (a lane already
  running finishes its queue), steps not run counted; `process.threads`
  75 before and after two `changelevel`s live. `ai_sync 1` runs the
  brains inline (debugging); `ai_step [ticks|off]` holds them and lets the
  next ticks' decides run, a held tick unrecorded so its replay steps
  exactly what ran. (4) **A new goal's flow field is built on a worker**
  (`BrainDriver.Post`): until it is done the bot keeps its old way (or goes
  straight at the goal); a stuck re-route still rebuilds on the main
  thread (4 of 634 builds in two minutes live). (5) **`ai.apply.us` is the
  AI's own share** (intents taken back, followers, motion model, each
  command made); the bots' commands run as players (movement and weapons,
  what a human client costs the server too) are `ai.run.us`, reported
  beside it and not in `ai.main.us`. (6) **Format 2 of `.airec`** adds the
  World record (what the brains knew), so a live session replays offline
  over the tree's graph with the game's trees; `ai_record stop` takes back
  every step in flight first (the first live recording was one intent
  short without it). (7) **Premise false, §8.2's live `bots` step: "the
  spin-bot detector over the step's recording".** The detector is Phase
  5b's (human motion metrics) and Phase 5b has not been done; the step
  says so and checks the recording's determinism at 1, 2 and 4 threads
  instead (`tools/ai-replay verify`). (8) **§9 Phase 6 step 4's "make
  setup + make debug build it"** repeats Phase 2's false premise (`make
  debug` builds no map): `tools/daily-gate` now runs `make ai-nav
  ai-maps` after the sandbox map, and the gate's `ai-nav` step fails on
  the §6.3 refusal (the counters' `nav.refusal`).

- **What the live gate's runs found** (Phase 6 step 5, 2026-11-02; each
  fixed with a fact that was red first, and a `tools/ai-mutations` arm).
  (1) **The senses stood still after every map change**: they ran on a
  tick newer than the last (`Hl2mpSenses.IsNewTick`), and the snapshot ring
  refused a tick no newer than the last published (`SnapshotRing.Reset`
  at level start), while a new level counts its ticks from low again: no
  bot decided, saw or heard on any level after the first until its tick
  passed the old one's (the console: "Hl2mpSenses.OnPostThink threw:
  snapshots are written in tick order", 22 times in one run).
  (2) **A bot that left kept its scripted act, walk and goal**, submitted
  every tick for a gone actor (82 stale-handle and 6 no-bot refusals).
  (3) **A weapon found empty in hand was asked for again every second**
  (the decider took every HUD weapon not in hand for loaded): a bot
  flipped pistol and SMG1 for minutes. (4) **`GET /ai/bots` kept the
  server's collectible load context alive** ("ServerALC did NOT unload" at
  every gate shutdown): System.Text.Json's caches over the binding's
  anonymous type; the list is written by hand now. **Open:** the
  inspector's record and the replay frame (`/ai/bot/<slot>`,
  `/ai/replay/bot/<slot>`) still serialise the core's records through the
  serializer and leave the same leak when asked before a shutdown (a
  resolver of the options' own did not help); the gate does not ask them.
  **Closed 2026-11-02:** every AI route now writes through one writer,
  `AiJson` (public properties onto a `Utf8JsonWriter`, the same spelling
  byte for byte), and nothing in the AI calls `JsonSerializer`; facts
  `AiJsonTests.TheServersContextUnloadsAfterTheRecordRoutesAnswered` (a
  second, collectible load of the AI's assemblies writes a record and an
  intent and is collected), `AiJsonSpellsWhatTheSerializerSpelled`,
  `NoAiRouteCallsTheSerializer`; `tools/ai-mutations` routes-serializer.

- **The bot editor's rows read as a player reads them** (2026-11-02). The
  rows showed the inspector's raw parameter names ("AimErrorDeg 5.8 ·
  LeadQuality 0.52", "fov_deg 90 · reaction_ms 500"). The model now hands
  each row its parameters as data (`BotParameter`: a PascalCase key and a
  value) and the screen labels each from the mod's language file,
  `#Ai_Param_<Key>` with `%s1` for the value and its unit ("Aim error
  5.8° · Lead 0.52", "Field of view 90° · Reaction 500 ms", a `...Pct`
  share as a percentage); the web inspector keeps the raw names. The step
  toggle reads "Step ±1" / "Step ±5". Facts `AiSkillRowTests` (client),
  `BotEditorModelTests.EveryParameterARowShowsHasALabelInTheLanguageFile`;
  `tools/ai-mutations` editor-raw-names.

- **Landing on main's GameUI (2026-11-02).** Main's G1-G3 gave the core
  menu its own Create server (stock's OpenCreateMultiplayerGameDialog) and a
  core `createserver` screen. The lane's menu hook (`CanCreateServer`, a
  second button) was dropped in the rebase; the AI's screen is now named
  `createserverbots` and answers `createserver` through `UiScreen.Aliases`,
  so on the test mod Create server, `gamemenucommand
  OpenCreateMultiplayerGameDialog` and `cs_ui_open createserver` open the
  bot setup in place of the core's dialog (the core's server and game
  pages, hostname and password, are not on it: a bots page in the core
  dialog would be the follow-up that keeps both). Facts
  `UiMenuHostTests.A_mods_screen_answering_createserver_opens_in_place_of_the_cores`,
  `AiUiSourceUseTests.The_ai_create_server_answers_the_cores_name_under_a_name_of_its_own`.
  (5) **The gate's server holds four players** (`-maxplayers 4`), so the
  `bots` step fits three bots beside the human, not §8.2's four; with
  three on dm_lockdown a minute can pass with no death, so the step plays
  until a bot has killed and a bot has died, at most five minutes. (6)
  **The process's thread count wanders** with the runtime's thread pool
  (80 to 83 across one map change, the AI's workers the same), so the
  gate counts the AI's own workers by name (`ai.pool.os_threads`) against
  the pool's count. (7) A placed walker spawned inside the human on
  ss_ai_nav stood stuck: the step places it as `tools/ai-scenario` does.
  (8) Not reproduced: once, a bot's pistol reload was told begun and never
  over for a minute (its `Reloading` held); the abort fix of the first
  leftover tells a switched-away reload over, and later runs showed none.

- **The Phase 6 gate, 2026-11-02** (`hl2mp-ai` at `d758acc3a`). The live
  gate by hand as §9 names it, `tools/live-gate --steps bots,map-change
  --passes 3`: PASS PASS PASS, exit 0, the shutdown clean; per pass a bot
  killed and a bot died, `ai.main.us` 244.7 / 274.9 / 240.5,
  `ai.brain.cpu.us` 670.0 / 642.0 / 591.1, `ai.sense.us` 77.0 / 123.4 /
  95.1, `ai.pool.us` 59,485 / 31,414 / 17,813, the recordings (2,036 /
  2,037 / 2,037 intents) identical inline and at 1, 2 and 4 threads; the
  map-change's census 475 back each time. The wider run before the ALC
  fix (`--steps ai-nav,bots,ss-ai-nav,ss-ai-sight,ss-ai-hearing,map-change
  --passes 3`, `7875092dc`) passed every step in all three passes (§12.3),
  only its shutdown fault open, which `d758acc3a` closed. `make test` at
  `b30665281` rc=0, all 9 legs (ai 512, managed 2,261, server 9,103,
  client 4,273, tf2 3,616, tf2_descent 172, native 1,771 gtests in 152
  binaries, ui 509, checks 35); `make test-full` at `f0434b9ea` rc=0, all
  14 legs (+ runner 130, checks-full 5, oracle 237 + 158 in 37 binaries,
  census 35 in 3); the Valve clone clean; `tools/ai-mutations`: 156 arms,
  every one red and green again after restore (93 + 1 + 62 over three
  runs: two arms' needles and one mutant that no longer compiled followed
  the code first, `29623357d`, the belief-unbounded commit after it).

- **The follow-ups after the landing (2026-11-02, base `a26b0fbb5`).**
  *Human recording (Phase 5b's first step).* Premises checked: `IPlayerCommandObserver`
  exists but carries no tick, so the tap reads the frame's (`IEngineFrame.TickCount`, and
  the command's own `TickCount` is kept); `ai_sync` carried no cheat flag, now it does.
  A recording names a person by a serial drawn for that recording, in every record
  (events, the kill feed's codes, snapshots, intents, usercmds, frames). A person's sight
  is the vision pass's own stages, traced every tick apart from the bots' budget, so the
  bots' sight and traces are what they were without the person (a fact). **Time to
  acquire and reaction start from a bot's `SightGained` after its recognition delay, but
  a person's at the first clear line**: Phase 5b's gate has to add the recognition back
  when it compares them. A step counts only while the actor lives and did not teleport
  (the first live recording showed "6,121 °/s": a respawn's first command carries the
  dead view). A recording started mid-game announces the bots already playing: it
  measures, it does not replay. `make headless` runs on an instance removed at exit, so
  a recording with no path lands in the tree's mod dir through the instance's `maps`
  link (the first cut followed `gameinfo.txt`, whose link goes on into the repo's
  `game/mod_test`, and wrote a recording there). **Open for 5b's tuning:** bots' strafe
  interval is 75 ms at the median (`SideMove` flips with the follower's steering), far
  from the plan's `strafeMeanMs`: measured, not fixed here.
  *Create server.* The bots are `CreateServerPage`, a generic toolkit seam (a tab after
  Server and Game, found in a mod's UI assemblies, a refusal and console lines before
  the map); the AI's screen and its `createserver` alias are gone. The toolkit holds
  the seam because a mod's UI assembly may reference only the toolkit, and a preview
  host (`CreateServerPagePreview`) because it cannot build the core's window. The AI's
  typed map field and its facts went: the core's window lists only maps on disk. The
  window grows to a page's minimum (`MinWidthDu`, `MinHeightDu`). The core's Start is one
  text with `wait 30` (the 5c finding, now for every mod). Left as found: the core's
  `ServerSettingsSource.Save` issues `maxplayers` before the disconnect, so a Start from a
  running server prints one harmless "Cannot change maxplayers while the server is
  running"; the line in the one text, after the wait, is the one that takes.
  *Roster.* §3.5.2, §12.1. `ai_bot_reserve_slots` is a convar (default 1) so the gate's
  `bots` step, on `-maxplayers 4`, can keep its four-slot minute: the step sets 0 and
  restores 1, and `ai_map_step` kicks its bots before going home (the roster would carry
  them). The brief's live "a full server (maxplayers 4) with 3 bots and 1 human" cannot
  stand with a reserve of 1: 4 slots hold 1 person and 2 bots, the third bot benched from
  the start. Followed the reserve; the live run is that. "The bot comes back" is the oldest
  benched: on that server Tariq, benched since the start, returned, not Kofi, who had made
  room for the second person a minute before. **Seen once, not chased:** in one 60 s
  recording (`372be9481`) a bot spawned on the balcony at (-3226 4438 128) stood there the
  whole minute, firing nothing and seeing nobody, with 0 sights while another bot and the
  person shot it; another run from the same spot moved off. **The first numbers for §12.3,
  from a client aimed by `setang_exact`, no player:** bots 1.4 % to 3.6 % over 110 to 211
  shots at Medium. That is what the user's recording is for.
- **The 3D view's brief, against what was there (§7.4, 2026-11-02).** The
  `heard` list of `/ai/bot/<slot>` holds one last-heard place per actor, so it
  is no history: at 5 Hz a burst of fire is one row. The blackboard's
  investigations are only the unexplained sounds and go when their source is
  sighted. So a new `HeardLog` holds each bot's last 48, filled where the tap
  hands the brain the event; in a firefight that is 2–4 s of the 5 the view
  fades over. `buildConeLayer` is flat (yaw only); the map tab keeps it, and the
  3D view draws a round cone tilted with the pitch, which is what the vision
  pass judges. There is no scripted face command with a pitch: the live check
  turned a bot with `/player/teleport ang=`, thinking off.
- **Framing the players, not the map (§7.4).** dm_lockdown's bounds take in a 3D
  skybox far from the playable map, so `View.frame` left the bots a few pixels
  across; the panel frames once for the clip planes, then fits the living
  players once a map and when asked.
- **A level change, found only live (§7.4).** The vision pass's reads outlive
  their level until the senses next run, so the first answer on a new map placed
  the human where it had stood on the old one, and the view framed that for good:
  a black canvas over a good wireframe. `/ai/world` now shows no read more than
  33 ticks from `VisionPass.LastRun`, the panel drops the old wireframe at once,
  and fits again on the new map. The roster now brings the bots back after the
  change: live, 781 route points over 12 s on `ss_ai_nav`, none outside its bounds.
- **The route is the follower's, as of its last move.** `NavFollower.Route`
  gives the corners it steers by and then the field's cells on to the goal, a
  straight run as its two ends. A move with no way (airborne off the graph, no
  route) has no route for that poll, so a line can drop out for a poll in the
  air: it is what the follower holds, not smoothed over. A brain's goal with no
  field built yet shows the goal and no line.
- **Live, a bot on dm_lockdown's z 128 ledge near (-3026, 4502) refused every
  `ai_bot_goto`** ("no cell reaches ... from the bot") and showed a goal and no
  route for as long as it stood there, while another bot on the same ledge later
  routed off it. Again at the tip: a scripted walk along that z 128 walkway from
  (-2811, 3651) kept within 26 u of its route for 19 polls, then at (-2810, 4083),
  cell 25314, the follower logged `NoRoute, cost left Infinity` and the route went
  from the view, the walk's goal at z 0. Twice in a session, not chased: it is the
  nav's, not this view's. The view is what made it visible.

- **Jank score (§3.4.5), what differs from its brief.** (1) A wall bump counts any
  move key, not only forward: a bot's wish is decomposed in its view's frame, so
  a bot backing or sidling into a wall holds no forward, and forward alone would
  miss it. (2) Stage 1 was to leave the decider alone; naming a leaf's branch
  needed one line there (`NodeBranches`, from the tree's own shape), and the
  format went to 4 so a recording names its own leaves, because the decider's
  node ids will move in stage 2 and would then misname every earlier recording.
  (3) The speeds read the frames' origins: `AiActorFrame.Velocity` was reading
  zero for players (the aim lane's velocity fix), and origin is what looks wrong
  anyway. (4) The strafe interval is §3.4.4's definition and reads 45 to 60 ms
  median on bots against a person's 1,230 ms: not key presses but the sign of a
  wish decomposed in a view that wanders, so a near-zero `SideMove` flips. It is
  reported as defined, with a small weight; whether a person would see it is not
  shown, and §3.4.4's own gate should read a `SideMove` above a dead zone. (5)
  `tools/box-ready check` waited over fifteen minutes on idle cores taken by
  services outside this repo (postgres, `manage.py`, load over 100); the build
  went with `BOX_READY_NEED_CORES=2`, its documented override. (6) The daily
  gate's own bisect was running when the `ai-jank` step was recorded (250 commits
  left, in `ss-daily-gate`); no session's gate was, and the step ran on its own
  worktree, API directory and port, touching nothing of it.
- **Bots stuck: the ladder, the walkway, the rail, the balcony, each other**
  (2026-11-02, `hl2mp-ai-ladder`; user reports "stuck on top of the ladder",
  "on the walkway up top and cant jump over the hand rail", "stuck next to each
  other"). Live on dm_lockdown; the movement port read term by term against
  `hl_gamemovement.cpp` is stock's, so humans were not affected by the ladder.
  (1) **The graph had a way down through everything.** A near move two columns
  along was a Drop with no question asked of the column it landed in: 11,287
  Drop links in `/ai/nav`, through a walkway's floor, wall and rail, down to
  1,872 now. A drop now needs a crouched body to fall clear down the column, a
  voxel at a time, in whichever leaf holds the height (a real file splits a
  column's open run; the one-column stride's question of the lower floor's own
  leaf answered no nearly always). The graph cache names a derivation revision.
  (2) **The rail** at y 4313 is 40 u over the walkway by the game's traces, past
  a plain jump's 39: a CrouchJump, its top a Drop on. The user stood on it and
  says it needs a crouch-jump. A follower holds the duck until it lands
  (letting go in the air dropped the feet 36 u into the rail), lets go of the
  jump key every 8th tick (stock jumps on the press), overshoots a drop's
  landing (or the box stands on the lip), and does not steer while falling.
  (3) **A window's pane** is open floor to the file on both sides: a jump or a
  drop through a standing pane or toggled brush now carries it, ahead of any
  prop. (4) **The follower's place and corners.** A bot over a column whose only
  cell is a floor far below was taken to be on that floor; corners were "passed"
  by being near across, through a wall (the balcony at (-3226 4438 128)) or to
  a ladder's foot; a corner on another floor was "reached" by being under it; a
  straight line ran to a corner on the floor beneath. (5) **The balcony's minute**
  is the graph's three false drops from its cell, then that corner: not a cause
  of its own. (6) **The climb.** The stall's first height was NaN and never
  written, so +use fired every 33 ticks and let go mid-span; the climb lived on
  the follower, lost to a new goal or the mount's forced move, holding the bot at
  z 72 or pressing at the top; the look asked up or down from where the bot was;
  forward with the view across the ladder is stock's auto-dismount, so the bot
  looks along it (pitch and yaw) first, and faces the ladder for +use, since the
  far end's cell can be behind it; a Ladder link along a floor is walked. (7)
  **Stuck detector**: only a scripted walk had one. Now any bot of the brains
  with no fall in the field's cost for 3 s acts, whatever the edge, across new
  goals: route round, the failed link avoided, jump. A goal nothing reaches is
  gone as near as the bot can get after 0.5 s, and a pickup there is told to the
  brain as seen gone. With no way out a field goes through props a player can
  shove (props cut 1,756 and 986 cells off a spawn's field, measured alone over
  the file by kind). (8) **Corner hold**: a walking bot keeps the corner it was
  making for until passed, gone from sight or no longer leading to the
  objective: two routes round a block cost the same, so the field's next step
  flipped on the ridge. (9) **Each other**: two coming straight at each other keep
  right; a bot held up by a player in front gives way if it is the higher slot,
  clear across if there is room, else back the way it came; a lower bot behind
  someone still routes round after 1 s; a bot leaves a pickup to a nearer player
  in sight and stands off a place someone is on. (10) **Overlap, against stock**:
  the spawn check looked at the first 16 entities within 128 u, so a spot among
  lights and decals never saw a player on it, and two stood in each other for
  minutes at (-4116 4600 2): a game bug, a person's too, fixed. Stock's spawn
  frag stays out on purpose (`SpawnPoints`' header); `docs/todo.md`.
  **Numbers**, one bot by `ai_bot_goto`, expert unless said, debug, box loaded,
  trials arrived before -> after: ladder (-2865 3418) 0/6 (held z 72) -> 20/20
  with 20 mounts; (-2720 5060) 0/8 -> 20/20 with 20; easy 10/10 with 10; walkway
  rail 0/3 -> 20/20 with exactly 20 crouch-jumps, easy 10/10; the wall spot 0/2 ->
  10/10; balcony -> 10/10, no stuck line; rail top 5/5; stair landing to the kit
  under it 5/5. Two bots head on: one-cell walkway 2/5 -> median 3.7-6.4 s, 12 to
  20 of 20 both arrived within 25 s (a miss: the first arrived and, with
  `ai_think 0`, stands idle in the doorway the other needs), three-cell 3/4 ->
  9/10. Free play, 6 expert bots and an idle human, 5 min: ladder get-offs at the
  top 3 of 19 -> 4 of 4; pairs within 40 u unmoved 3+ s 1 in 200 samples -> 0 in
  221; stuck lines were none (no detector), then 121 mostly NoRoute, now 46.
  Metrics on the live recording's recipe (four bots, 2,400 ticks, `tools/ai-replay
  metrics`), main `897b627b4`'s then this lane's: strafes 174/63/39/55 -> 31/46/27/18,
  median ms 75/255/240/45 -> 1065/255/675/495, reversals a minute
  134.7/86.9/64.4/84.0 -> 62.7/102.7/38.3/41.8. Open: `docs/todo.md`'s ladder at
  (-4148 4188), off the graph by a gap in the file's climb, and the barred gate
  at (-3644 4664), which the file calls floor and the detector walks round.
- **Bot chat: the brief's premises against the tree** (2026-11-02, §3.6).
  `IPlayerChatHook` was already there, chained and registered: the missing
  generic piece was the listener's rule, so `HostSay.CanHear` is the relay's own
  condition moved out, with its own facts. HL2MP has no dead-chat rule (stock's
  `CHL2MP_Player::CanHearAndReadChatFrom` only refuses a console line); "dead"
  is whatever an `IChatAudience` says, TF2's, and a fact holds a vetoed line
  unheard. A kill's weapon comes from `IDeathNoticeHook` (`DeathNoticeFacts.Weapon`),
  so `PlayerDeath` did not change. A mod registers a contract once (the side
  registry's "registered twice"), and `CombatTap` holds `IPlayerHurtHook`, so chat
  reads "in a fight" through a small `IBotFightClock` it answers, polled twice a
  second. `qwen3:1.5b` is not in the registry; `qwen3:0.6b` and
  `gemma3:270m` are.
- **Bot chat: no canned pool** (§3.6). With no server the bots stay quiet: a
  canned line reads canned, and saying nothing is what a player does.
- **Bot chat: loopback only.** `ai_chat_url` off this machine is refused by the
  writer, one console line: players' text is in the prompt.
- **Bot chat: the model** (2026-11-02, `tools/ai-replay chat-eval`, 200 lines
  each, the game's prompts and filter, the private instance on the AMD, a busy
  box, load 50-180): `llama3.2:3b`, 2,204 MiB all in VRAM, first token 68 ms
  mean / 127 p95, whole line 132 / 229 ms, 96 % through the filter. Read side
  by side it writes the most believable lines (real gamer register, on topic) and
  it rarely obeys a hostile message. It was often wrong about who is who: "nice
  one lodle" straight after killing lodle, or a third player named out of the
  scoreboard. The prompt now says plainly who won a fight and who is talking to
  the bot, which helped by reading: of the 10 kill, death and revenge lines in the same
  30-line sample, about 7 praised or confused the victim before and about 1
  after, the tic "nice one" becoming "nice try". Better, not cured. The table
  in the report is the prompt before that change; `llama3.2:3b` alone was
  measured again after it: 98 % through the filter, 110 / 211 ms first token,
  207 / 374 ms whole line.
  `qwen2.5:3b` is close (92 %) and slower, and it wrote slurs and "fuck" ten times
  for the filter to catch; `gemma3:1b` passes 96 % but says "Seriously?" to
  everything; `qwen3:0.6b` recites the scoreboard; `qwen3:4b` passes 0 %, writing
  its reasoning as its content despite `think: false`; `tinyllama` 25 %. The
  table and 30 unedited lines per model are the eval's report, not committed:
  it holds what the models wrote unfiltered, slurs among it, and this repo is
  public. The numbers are one run, with other jobs on the box; the NVIDIA card's
  memory moved by hundreds of MiB with others' games, so placement is proved by
  the runner's absence from `nvidia-smi pmon` and the AMD's VRAM rise, not by
  that memory figure.

- **Bot chat, live** (2026-11-02, `make headless` on dm_lockdown, 3 bots of
  easy, normal and hard, a listen-server client, `llama3.2:3b` on the AMD, a
  busy box, `ai_chat_interval 8` and `ai_chat_cooldown 12` so a short run says
  enough). Kills and deaths were said as the bots' chat, and a client naming a
  bot was answered through the say path (screenshot opened). Model latency 244-253 ms
  mean, 458 ms worst, no timeouts. **Cost:** `ai.chat.main.us` 9.5-14.7 µs a
  tick mean; the main thread's CPU per tick (`/proc`, wall windows of 45-90 s),
  off 6.86 and 6.20 ms, on 6.30 and 5.89 ms: no difference above the noise; tick
  rate 66.2-66.7 either way. `ai.chat.main.us.max` reached 13 ms, then 110 ms
  once in about 36,000 ticks, in the URL-at-nothing window; wall clock on a loaded box,
  nothing there waits on the worker, and the cause was not looked for further.
  **Nothing at the URL:** one console line, the bots quiet, kills going on, and
  the next line after the URL came back was answered. **Determinism:** a
  recording started before the bots joined, with chat off then on, replayed
  `identical` inline and at 1, 2 and 4 threads (18,703 intents). A first
  recording started after the bots joined replayed `DIFFERENT`: its start
  misses their warm brains, and that was the script's order, not chat. **Unload:**
  a map change and a quit with chat on printed `UnloadSide(server)` and no
  "did NOT unload"; that request was not caught in flight live, so
  `ChatUnloadTests` is what proves an in-flight one. **The console:** an unquoted
  `http://...` is cut at its `//` to `http:` (the first run's failure), so
  `ai_chat_url` takes `127.0.0.1:11435`, and the refusal says so.
  `tools/ai-mutations`: 61 chat arms, every one red, over several runs (six stopped
  at a mutant that did not compile or was the same as the arm before it, fixed
  in the harness), and the last run of each green again after restore. One fact was found unable to
  fail (`AConversationIsForgottenOnAMapChange` read after a join that hid it)
  and fixed.

- **Decision commitment (§5.4), what the measuring showed.** The brief's premise was
  that bots change their minds too often. They do (goal jumps 29-50 per bot-minute),
  but commitment alone did not move stuck: goal jumps halved and stuck stayed. The
  link between a moving goal and stuck seconds was correlation, and it was reported
  to the coordinator as the cause before it was tested, then corrected. What moved
  the score was the classes of §12.3: the turn-back definition, the sight grace, and
  acting sooner on a stopped body. The share of the fall due to each fix was not
  measured apart. Commitment also exposed a bug it did not cause: an ambusher jiggled
  on an ambush spot that was a point in the air, unseen while ambushes lasted a decide.
  Stuck is still about 9 times a person's and spreads thinly (no spot over about 18 s
  in a run); wriggling is a person's last resort, and the props should really be on the
  nav (`docs/todo.md`'s gate at (-3644 4664) is the same kind of thing). Budgets for
  `ai-jank` wait for stage 3.

- **Personality (§5.4), the choices and what is short.** (1) `grudgeWeight` is
  Tenacity's: a bot that keeps after someone. (2) A grenade at the corner is not built.
  (3) Time in cover is read as the time nobody held sight of the bot, from the other
  players' sight events, needing no nav; it does not separate campers from chasers
  (their fights keep them seen), so it is reported and not relied on. (4) **The
  presets' spread is not enough for traits at Easy or Medium** (§12.3): the curves are
  absolute, so a Medium bot's best skill of about 7 gives `camp` 0.56, whose 0.43 never
  beats a hunt's 0.5. A bot named "Tommy Camps Alot" at Medium hunts like the rest.
  Proposed, not done: read `camp` and the hunt's pull from a level's height above the
  bot's own mean, so a favourite shows at any difficulty; it changes what difficulty
  means, so it is the user's to rule on. (5) The moment's number on a dead bot's record
  read as a new moment on each life, repeating the last one and printing an empty one
  (41 lines in one run, 9 and 18 since): found by the live run, not the facts, and now
  held by one. (6) `tools/ai-scenario
  live` is the recipe for the committed live recording, which had none. A recording
  made after `bf7f595e2` also showed `LiveRecordingTests` had a copy of the loader's
  derive that had drifted from it; it now uses the loader.

- **Prefire and camping: what the measuring showed** (2026-11-02). (1) **A lost sight carried the truth.** `VisionPass` sent `SightLost` with where the target had got to by the end of the half-second lost-sight wait: up to 95 u behind the wall, seen by nobody. The brief's "only from what it knows" would have failed through it; it now carries where they were last seen, with a fact. (2) **A held view was frozen.** `StimulusOf` hashed a point to 8 u, so a sway across a place was a new stimulus each decide, each restarting the reaction: the view never moved (166 s idle in one run once holds lasted). `LookKind.Watch` is one stimulus a place. (3) **Betweenness over all cells is a statement about area.** The first map's top two were an open yard's floor, since half the cells, so half the sources, are that yard. Routes between spawns and pickups, and dividing by openness, gave places that look like chokes. (4) **Two campers: a rule, not a shared board.** They are opponents and brains share nothing (§2.7), so a place falls to one slot of 3 by the place's number and the time; a bot seen near a place makes it taken. Slots equal mod 3 can still meet, and being seen covers that: 0.0 s shared in the runs. With 6 slots a camper's next place was a long run off, and it walked as a chaser does. (5) **A search that gets nowhere gives up on its noise** (beyond the brief): with Tenacity reading a height, a favourite searched 25 s against a wall. (6) **A camper with a known corner stopped camping**: `PlanAmbush`'s lower worth won over `PlanCamp`'s. A bot of Cover or patience keeps its camp's worth; Cunning alone still goes at the corner, so §10's flank and pre-aim stand. (7) The prefire's chance is drawn only once a place is in reach, or a bot looking the other way spent its chance. (8) `SkillObservable`'s and the opposite-spreads simulation's numbers moved: the search fact now walks (a still body "gets nowhere"), and the simulation's walked comparison is chaser over camper, not 1.5 times: on its floor a chaser hovers at a belief it reached, and the live row has the distances. An aim fact on one seed (`AMovingTargetIsAimedAheadAndAccuracyAllowsForMore`) was noise-sized, about 8 u, and now reads 12.
- **Style: the choices** (2026-11-02). (1) **The formula has the bot's own spread in it**, beyond "height above its mean": a Hard bot's walk moves more points than an Easy one's, so raw height made Hard's second favourite a camper while Easy's first was not. (2) **The anchor is 4.5.** At 3.5, a bot's non-favourites read about 2.5, under any preset's levels, and every bot retreated at about 0.5 health: jank rose to 34-40. At 4.5 they read about Medium's 3 to 4. (3) **Agility reads its level.** The ruling's list of competence does not name it; a bot's own strafing costs its hit rate (§12.3's Expert row), so moving it would move the calibration; a named Dodger still stands out, since its level is above its peers'. (4) **`reloadBelowPct` reads style and `pushTrust` level**: when it likes to reload is manner, how far it trusts an estimate is skill. (5) A low Aggression now camps and a low Tenacity gives up (`giveUpHealth`), or those names lied. "Never Reloads" had no behaviour behind it and is "Burns Ammo". (6) Monotonic facts stay as they were: with the rest at Medium, a level is a height, and one level's curve can only reach its clamp sooner. The flat arms now return the curve's middle for the skill, red as before.
- **Spectators: what was there** (2026-11-02). Vision was already right for an observer mode (`Living`), not for team 1 with none; `NavObstacleField`'s rosters and `GiveWay`'s list never held one; the roster counts client channels, so a spectator counts: those three needed no change, and their facts could not fail first, so they carry no arm but `spec-actor`. What was wrong: memory kept them and their last place (231 of 261 samples live), the board ranked them, a source slot's sound was heard. **Dead is not spectating**: a dead player waits in an observer mode too (`Players.DeathView`), and is on the kill feed and the board. **Chat answers them**, under `HostSay.CanHear`, as anyone in the server; its board leaves them out. A grudge fades through dormancy at its usual half-life, not paused.
- **Crouch: what the brief assumed** (2026-11-02). (1) Bots already duck 0 to 10 % of their shooting with no crouch feature: route crouches, firing as they cross. `crouchShare` is the fight's own, on top, so its Medium height was halved after the first live run (about 6 % to 2.5 %). (2) In the fight's holding leaf at range the SMG's walk closes past 1.4 times its preferred range, so a crouch that only joined a strafe would almost never run: a crouch stops the walk and it goes on afterwards. (3) Crouching makes no difference to a bot's aim, because a bot sees the eye height and aims at the lower chest, as a client sees it (§12.3). A choice: a bot that did not would be blind to something a person sees.
- **Streaks: the choices** (2026-11-02). Chances by feel, with rates measured: a kill 25 %, two within 8 s 60 %, from nothing 0.1 a minute, hot 8 to 20 s, cold 6 to 12 s, 45 s of rest. A death ends a hot one. The cap is 6.5, not 7: Expert's Alertness is 7. A bot with no aim to lift (at the cap) has no hot streak to show, and one a cold spell would cost under a tenth has no cold one. `ai_bot_streak <name> hot|cold` exists for the aim range; `tools/ai-aim-range` turns streaks off unless one is asked for, so a measurement is of what it names.
- **Recoil: the brief against the tree** (2026-11-02). (1) `FireStyle.Burst` was a held key: `HeldAction` treated it as Spray, so every burst weapon was a hose. It fires bursts now. (2) A bot reads its punch through `IEnginePlayers.GetPunch`, a new read beside `SetPunch`: its own crosshair, in the HUD class of §2.4. (3) The kick, as main wrote it, moves only the punch, not the eye angles, so the view needs no resync (`Diverged` stays quiet). (4) A .357's kick is back inside its 0.75 s cadence, so the pause barely slows it (about 0.8 s a shot); it is there as asked. The pull is for a burst's climb only. (5) **The AR2's ball: no code needed.** `grep` over `src/ai` finds no reader of the ball or its blast: no tree ever chooses `ActionKind.AltFire` and `WeaponKnowledge` has no splash; the one mention is chat's word for it. Bots do not throw it, which main's change makes a stronger weapon to leave unused: a choice for later.
- **Measuring beside other games**: more than about 4 games at once on the box's 8 GB NVIDIA card fail device creation (`DxvkAdapter: Failed to create device`, exit 133, 8 of about 65 starts in this lane; others' games count). The lane's batches ran 3 at a time.
- **Bot chat's rate, by the numbers** (2026-11-03, §3.6, §12.3). The brief's counters
  were one `rate_limited`, so `ChatLimit` splits it and `ai.chat.triggers` and
  `chance_missed` came first; the interval was all of it. A refused line gives back
  what it spent, or a tic would have cut the rate as well as the line. A bot's reply
  to a line naming nobody went to a fifth of a player's, or more lines would have meant
  many more replies among bots. `ai_chat_reply_chance` now means the player's: 50.
- **Bot chat: the premises** (2026-11-03). `WeaponKnowledge` has no value; `Hl2mpWeaponRanges.Rank`
  is what bots rate a weapon by, and rank 6 and up is exactly the ruling's five.
  `ai_chat_reply_chance` at 10 % was a chance over all hearers: it was never the limit. The
  brief's "13 of 44 start with nice" is 15 by the log's words. The brief's "up the ladder"
  is `ChatPlaces.NeedsLadder`, and no item on dm_lockdown is up one; "by a ladder" is what shows.
  "By the choke" was left out: `ChokeMap` knows where routes meet, and "by the choke" means
  nothing to a person; a chest-high crate would be a better word and the lump does not have one.
  Static props are not in the entity lump, so no "by the crates". **The tone:** it never
  followed the name: `PersonaOf` drew its tie-break from the actor's serial and the name from
  the roster's seed, and Easy and Medium tie most of their skills, so "Bobby Never Quits" often
  spoke as another trait. Same seed now. Difficulty reached no line: a low or a high spend now
  adds to the tone. A cold streak was thrown away while a hot one spoke: both speak.
- **Bot chat: friendly lines** (2026-11-03). The rule is a data list both ways and only
  bites on a reply: "thanks" gets `replyFriendly` and a line holding an insult is refused
  (2 of 88 in the eval). Trash talk stays for everything else, a rude line included.
- **Bot chat: the openings** (2026-11-03). The ring refuses only unprompted lines: a reply
  to a person is wanted more than variety, and an answer is a fact.
- **Bot chat: what a line in public says** (2026-11-03). A bot that can see the asker says how
  far the thing is "of you", and that is public chat, so someone else reading learns the asker
  is 6 m south of it. The brief asked for it; it tells nobody anything they could not see
  from where the bot stands, and the distance on the marker is private. Say if it should go.
- **Bot chat: the arms** (2026-11-03). All 140 chat, answer, help, marker and place arms were
  red and green again after restore, over three runs at this lane's tip before its last
  rebase. Five facts turned out unable to fail and were fixed on the way: an exchange ended by
  the new self-address rule, a chance left at a fifth, a small game's interval, a line nobody
  in a fight would say anyway, a filter on a plain line. `chat-stop-token` went green once
  and red on the rerun: its fact is a race, 200 starts and stops, as it was.
- **Bot chat: the model's share** (2026-11-03). A strict check over a tiny model means most answers
  are the plain line, and those are what make it true. A larger model might get more voice
  through it; `chat-truth` is the measure, and no model was tried beyond the default.
- **A crash seen, not chat's** (2026-11-03). One 12-bot run of four (each 5 min) segfaulted inside
  `vphysics.so` during a burst of kills: a dead player's hull, its rules changed with no recheck, hit
  a sleeping prop (fixed; the cause is in that commit and what is left in `docs/todo.md`).
- **Mutation arms, others' needles** (2026-11-03). `tools/ai-mutations` has 11 stale arms outside
  chat (`aim-*`, `crouch-flat`, `reroll-*`, `field-big-blocks`, `break-trigger`): their subjects moved,
  and they are the owners' to fix.

## 13. Stock references (read-only, `../source-sdk-2013-valve`)

- `src/game/server/NextBot/Player/NextBotPlayer.h` — `NextBotCreatePlayerBot` (:36–60), `_NextBot_BuildUserCommand` (:558), `PhysicsSimulate` (:577): how a stock bot synthesises its usercmd.
- `src/game/server/tf/tf_bot_temp.cpp:695` `RunPlayerMove` — the older usercmd-per-think bot path.
- `src/game/server/NextBot/NextBotEventResponderInterface.h` — 53 `On…` events (vocabulary), `OnInjured` :67, `OnSight/OnLostSight` :71–72, `OnSound` :74, `OnWeaponFired` :76.
- `src/game/server/NextBot/NextBotVisionInterface.h` — FOV 90 (:142), range 2,000 (:215), recognition (:183); `.cpp` for the LOS mask.
- `src/game/server/hl2mp/bot/` — `hl2mp_bot.h:201` difficulties; `hl2mp_bot_vision.cpp:122–151` recognition times and 6,000 u range; `behavior/` 27 files for tree vocabulary; `hl2mp_bot_manager.cpp:196` (nav-mesh dependency we replace).
- `src/game/shared/basecombatweapon_shared.cpp` — `WeaponSound` recipient rules (:1915–1942: PAS by soundlevel, prediction rules exclude the owner, `play_to_owner_only`); `DefaultReload`'s `WeaponSound(RELOAD)` under `#ifdef CLIENT_DLL` (:2042–2045), which is why most reloads are inaudible to others.
- **Aim and alt fire: the brief against the tree** (2026-11-03). (1) `crouch` held from a target's first tick is one re-aim a rep, so the aim range gained `dip` (stands 1.5 s, then down and up about every 1.2 s), and the baseline ran it too. The baseline moved from `22ff50a04` to `a207acb6e` on the way, a hold of the user's playing having stopped the first. (2) **`IPlayerStances` is a core service**: the binding may not call the entity directory (`PerceptionCensusTests`). (3) `cs_sv_model_heights` lives with the skeleton instruments, debug only, for the same reason. (4) **The SMG grenade is not in the spawn kit**: stock's `GiveAmmo( 1, "grenade" )` is the frag's, so a bot has grenades only from `item_ammo_smg1_grenade`, and balls only from `item_ammo_ar2_altfire`. Bots walk to them only near by (§5.4's `Arm` goal). (5) **A friend near has no meaning yet**: HL2MP's bots are free-for-all and `ActorFacts` carries no team, so `FriendNear` is false here and the rule waits for a team game. (6) **The ball's charge** landed on main from another session (`181e8180e`, stock's 0.5 s; live the ball exists 0.59 s after a press; primary 0.5 s after, next alt 1 s; 1000 to what it touches; it bends toward players at bounces, never the shooter's: `EnergyBall.OnTouch` and its aim both skip the shooter, read). A bot does not assume when it goes: pressed, the view stays on its lead until the pool shows it went, or 1.2 s, even if sight goes. It goes at nothing nearer than 400 u, where a charging bot with no gun for 0.6 s would lose, and at half the chance of anything else. (7) A format 5 record's new data is a tail on World and Snapshot, read if present, so human sessions and older recordings still read.
