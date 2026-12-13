## Problem

Retail seeds the model UV offset bytes obj+0x92/+0x93 from tACT+0x22/+0x23 in every base spawn
(`gInitEntityBase`, func_8002A5F4, `gInitEntityBase.c:116-117`) and draws every base-handler entity
through `gSubmitModelWithUvOffset` (func_8002ACB4). Since todo 230 (delivered in af25f89) the port's
`LevelScene` applies `LiveEntity.ModelUvOffset` on the entity draw paths, but only
`CaptureObjective.FromRecord` seeds the bytes at spawn. Every other spawner/loader leaves
`Uv92`/`Uv93` at 0, so entities whose records carry a non-zero offset draw with unshifted UVs.
Elevators and clip-less terrain signs additionally never pass an offset to their draw call, and the
two linked-base model draws omit it as well.

## Evidence

Original C (read-only checkout `~/git/future-cop-lapd-ps1`):

- `gInitEntityBase.c:116-117`: `self->unk92 = src->unk22; self->unk93 = src->unk23;`. The draw gate
  `gSubmitModelWithUvOffset.c:62-67` tests the high half of the 32-bit word at +0x90 — the union
  `Unk90` (`gSubmitModelWithUvOffset.c:8-15`) overlays that half with the bytes +0x92/+0x93
  themselves — so it is open exactly when the offset is non-zero; the offset is applied, then reset
  to (0, 0). (The 0x7F00 written at `gInitEntityBase.c:166` sits in the low half and does not open
  the gate.)
- `gEntityBaseHandler.c:83-87`: message 3 draws via `gSubmitModelWithUvOffset(object, 1)` unless
  `flags & 0x20`.
- `gSetModelUvOffset.c:37-40` (func_80013AA0): `gModelUvOffset = (high << 8) | low`, called with
  (+0x92, +0x93) at `gSubmitModelWithUvOffset.c:63` — packed = (byte+0x93 << 8) | byte+0x92, matching
  `LiveEntity.ModelUvOffset` (`src/FutureCop.Game/EntityLifecycle.cs:165`).
- Elevators: `gInitElevator.c:87` (func_80041488) runs `gEntityBaseHandler(2, ...)` first;
  `gHandleElevatorEntityMessages.c:61` delegates message 3 to the base handler.
- Type-11 actors, signs and linked bases: `gInitType11Entity.c:140,147` runs
  `gEntityBaseHandler(2, ...)` in both mode branches; `gHandleType11EntityMessages.c:97-98`
  (default arm) delegates message 3 to the base handler.
- Linked bases (obj+0x104): `gInitObjectFromDef.c:285,297` spawns the base via
  `gSpawnQueuedEntity(&def)` with `def.state = st` — the same tACT record — so the base carries the
  same +0x22/+0x23 seed and draws through the type-11 handler.
- Excluded paths (todo 230, re-verified): scene nodes draw via `gSubmitModelInstance` directly
  (`gDrawCellWindowModels.c:235`); player mechs return 0 for message 3
  (`gHandlePlayerEntityMsg.c:86-87`).

Port at base 52ccc40 (line numbers pinned to that base; locate code by symbol, not line):

- Only seed: `CaptureObjective.FromRecord` (`src/FutureCop.Game/CaptureObjective.cs:256`) passes
  `record.U8(0x22)`/`U8(0x23)` into the constructor (`:218`) and the child part (`:222`).
- Missing seeds — each constructor copies the other `gInitEntityBase` fields but not `Uv92`/`Uv93`:
  - `SpawnedCsacUnit` ctor (`src/FutureCop.Game/CsacUnitSpawner.cs:136`, base fields `:170-176`),
    created by `CsacUnitSpawner.TrySpawn` (`:1265`, `new` at `:1287`); scene registration
    `LevelScene.cs:754` (`RegisterFromRecords`, `CsacUnitSpawner.cs:1146`). Drawn with
    `unit.ModelUvOffset` at `LevelScene.cs:3969` — visible gap.
  - `CactType11Entity` ctor (`src/FutureCop.Game/CactType11Entity.cs:18`, base fields `:37-45`) via
    `Create` (`:51`) / `CactType11Loader.LoadFromRecords` (`:179`); scene load `LevelScene.cs:881`.
    Drawn with `actor.ModelUvOffset` at `LevelScene.cs:4005` — visible gap.
  - `CactLinkedPropEntity` ctor (`src/FutureCop.Game/CactLinkedPropLoader.cs:31`, base fields
    `:42-51`) via `Create` (`:58`) / `LoadFromRecords` (`:261`); scene load `LevelScene.cs:863`.
    Drawn with `prop.ModelUvOffset` at `LevelScene.cs:3991` — visible gap.
  - `Elevator` ctor (`src/FutureCop.Game/Elevator.cs:29`), created by
    `MapObjectRegistry.CreateMissionObject` (`src/FutureCop.Game/MapObjectRegistry.cs:1256`). Not a
    `LiveEntity`: it carries no `Uv92`/`Uv93` at all, and the elevator draw (`LevelScene.cs:3915`)
    passes no offset — two-part gap.
  - `TerrainSign` (`src/FutureCop.View/LevelSceneTerrainSigns.cs:11`) built by `LoadTerrainSigns`
    (`:15`, add at `:33`; scene call `LevelScene.cs:710`). `QueueTerrainSigns` (`:41`) draws at
    `:51` with no offset — two-part gap.
  - `SkyCaptainTarget` ctor (`src/FutureCop.View/LevelSceneSkyCaptain.cs:1086`, base fields
    `:1094-1097`), created at `:290`. Drawn with `sky.Target?.ModelUvOffset` at
    `LevelScene.cs:3894` — same gap (latent on shipped data, see below).
- Base-model draws without offset: `LevelScene.cs:3961` (Csac `LinkedTurret` base) and `:3986`
  (Cact prop base); retail seeds both entities from the same record
  (`gInitObjectFromDef.c:285,297`).
- Runtime writer, not a spawn seed: the 0x44 entry-pass arm (func_8004CECC,
  `gDispatchQueuedEntityCommands.c:151-175`) is already ported at
  `src/FutureCop.Game/PurchasePadSystem.cs:1594-1610`; leave it unchanged.
- Different semantics, do not touch: the scene-node readers of the same record bytes —
  `MapObjectRegistry.cs:525` (Spin, `gSpawnSceneNode.c:246`) and `:646` (sweep,
  `gSpawnSceneNode.c:270`), `src/FutureCop.View/SceneNodeState.cs:95` (Amplitude).

Shipped data (read-only parse of the disc fixtures at board time, replicating
`MissionEntities.Parse`, `src/FutureCop.Game/MissionEntities.cs:98-141`, including the reversed
FourCC tags of `ChunkReader.TagValue`, `src/FutureCop.Assets/ChunkReader.cs:17-22`; no build):

- PA/CONFT.MIS: 374 entity records, 89 with non-zero +0x22/+0x23 (matches todo 230's census). All
  28 non-zero Csac records are team 2 — type 5 ×5, type 8 ×16, type 9 ×6, type 28 ×1 — confirming
  the todo-230 worker's report. All have +0x22 = 0; +0x23 = 24 (type 8), 76 (types 5/9, except
  id 6 type 9 = 51), 78 (type 28). Example ids: 77 (type 5), 18 (type 8), 33 (type 9), 57 (type 28).
  Team 0: 0/55 non-zero, team 1: 0/28, team 2: 28/28.
- CW/M4A1.MIS: the only mission with non-zero Cact loader-family records — type 6 ×4 (id 396:
  +0x22=0/+0x23=228; ids 501/502/503: 56/32) and type 11 ×18 (36/91 ×3, 29/0 ×6, 29/11 ×9; e.g.
  ids 485, 156, 517). Whether a type-11 record loads as an animated `CactType11Entity` or a
  clip-less `TerrainSign` depends on its model's clip table (`CactType11Entity.cs:68-74`,
  `LevelSceneTerrainSigns.cs:25`); identify the split through the production loaders. M4A1 also
  carries 16 non-zero Csac records (types 5/20/26).
- Latent families: all 62 type-10 elevator records and all 18 type-0x25 Sky Captain records across
  the 16 shipped MIS files carry +0x22/+0x23 = 0; CONFT's four elevators and every CONFT Cact
  type-11 record are zero. No shipped Cact kind 8/30/33/36 record is non-zero.
- CONFT Cact type-1 id 12 (player mech) carries +0x22 = 128; retail never draws it through
  func_8002ACB4 (exclusion above) — it must stay unshifted.

## Task

Seed obj+0x92/+0x93 from tACT+0x22/+0x23 at every spawn site listed in Evidence, per
`gInitEntityBase.c:116-117` (func_8002A5F4):

- `SpawnedCsacUnit`, `CactType11Entity`, `CactLinkedPropEntity`, `SkyCaptainTarget`: set
  `Uv92`/`Uv93` in the constructor next to the other `gInitEntityBase` field copies.
- `Elevator` and `TerrainSign`: carry the two record bytes and pass the packed offset
  ((+0x23 << 8) | +0x22) at their draw calls (`LevelScene.cs:3915`,
  `LevelSceneTerrainSigns.cs:51`).
- Pass the owner's packed offset at the two linked-base draws (`LevelScene.cs:3961`, `:3986`).

Map every change to func_8002A5F4:116-117 in an English comment. No other behavior changes; do not
touch the scene-node readers, the player mech draw, or the 0x44 runtime arm. The draw gate needs no
new port state: it is open exactly when the offset bytes are non-zero
(`gSubmitModelWithUvOffset.c:8-15,62-67`), and zero bytes pack to offset 0, so passing
`ModelUvOffset` unconditionally — todo 230's existing pattern — is behavior-identical.

## Acceptance

- A production-path test per spawner family shows the shifted UVs after scene load through
  `LevelScene.Render`: CONFT team-2 Csac units (at least one record each of types 5/8/9/28, e.g.
  ids 77/18/33/57) once the real spawner fires them (e.g. via `AdvanceSoloFrame`), on the
  spawned-unit pass; M4A1 Cact type-6 (id 501) on the linked-prop pass; M4A1 Cact type-11 records
  on the animated-actor and clip-less-sign passes — cover both passes, using the next bullet's
  test-time record pattern for any pass whose M4A1 records all load through the other one. The
  drawn textured primitives must carry the packed offset added to u/v — not merely a non-zero
  property.
- Elevator, terrain-sign and `SkyCaptainTarget` paths are tested through their real
  loader/constructor and draw call. Where no shipped record of a family/path carries non-zero
  bytes, set +0x22/+0x23 on a retail record at test time (existing pattern:
  `tests/FutureCop.Assets.Tests/LinkedPropPlacementTests.cs:72`) or drive a synthetic record
  through the same production call.
- Records with zero +0x22/+0x23 draw byte-identical to the base; any golden change is re-pinned
  only with per-pixel attribution to entities carrying a non-zero offset.
- Mutation proof: dropping each seed turns its family test red; restore, rebuild, green.
- Full Assets and Gpu suites green at the delivery SHA (0 failed, 0 skipped); delete this file in
  the delivering commit.
