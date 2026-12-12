## Problem

Retail draws every base-handler entity with a model UV offset taken from its +0x92/+0x93 bytes. A
captured Precinct Assault outpost shifts those bytes, so its texture changes with the owner. The port
computes the bytes but never applies an offset, so captured outposts (and every entity whose record
seeds a non-zero offset) draw with the default texture coordinates.

## Evidence

- Original:
  - `gEntityBaseHandler.c:83-87`: message 3 draws via `gSubmitModelWithUvOffset(object, 1)`.
  - `gSubmitModelWithUvOffset.c:54-72` (`:63`, `:67`): if the +0x90 word's high half is non-zero, call
    `gSetModelUvOffset(+0x92, +0x93)`, submit, then reset to (0, 0).
  - `gSetModelUvOffset.c:39`: `gModelUvOffset = (high << 8) | low`.
  - The offset is added to the packed u/v halfwords of each textured primitive:
    `gEmitFlatShadedPoly.c:86` (`base = gModelUvOffset`) and its additions at `:133-137,168-170`, and
    `gDrawModelInstanceParts.c:71`.
  - Seeds: `gInitEntityBase.c:116-117` (+0x92/+0x93 from tACT +0x22/+0x23).
  - Capture: `gTryCaptureObjective.c:208-211` (`+= unkFA/unkFB * mode`, mirrored to the child).
  - Other callers: `gHandleType5Entity.c:311`, `gHandleType26Entity.c:132`,
    `gHandleType27EntityMessages.c:77`.
  - C host: `leaf_hundred_a_harness.c:65` (`@leaf 80013AA0`).
- Port: `CaptureObjective` updates `Value92`/`Value93` (`src/FutureCop.Game/CaptureObjective.cs:347-356`),
  but `git grep -n '8009F580\|ModelUvOffset' -- src` is empty and no draw path reads them.
- Shipped: all 32 CONFT and all 35 HK type-0x24 records carry non-zero step bytes (tACT +0x4C/+0x4D),
  so every PA outpost capture changes the offset. 89 CONFT records carry non-zero tACT +0x22/+0x23.

## Task

Port `gSetModelUvOffset`/`gSubmitModelWithUvOffset` into the model draw. Apply the packed 16-bit add
to the u/v halfwords exactly as the retail primitive emitters do (including the carry from u into v),
for every entity draw that retail routes through func_8002ACB4. Cover the software raster and the GPU
sink. Reset to 0 after each entity.

## Acceptance

- After a CONFT outpost capture through `AdvanceSoloFrame`, the outpost's textured primitives carry the
  retail-shifted UVs. Before the capture they are unchanged.
- An entity with a zero high half draws byte-identical to today.
- Mutation: ignoring the offset turns the capture test red.
- Any golden that changes is re-pinned only with per-pixel attribution to entities carrying a
  non-zero offset.
- Assets and Gpu suites green, 0 failed, 0 skipped.

## Open

- Enumerated `func_8002ACB4` (`gSubmitModelWithUvOffset`, `gSubmitModelWithUvOffset.c:54-72`) callers in `asm/us/main.s` and their port draw paths:
  - **Direct callers in `asm/us/main.s` (4 `jal func_8002ACB4` sites total):**
    1. `0x8002ADC0` — `gEntityBaseHandler` (`func_8002AD58`, `gEntityBaseHandler.c:83-87`, case 3, unless `flags & 0x20`). Reached by every entity class that delegates message 3 to the base handler:
       - Types 6, 8, 30, 33, 36 (`gHandleLinkedPropEntity.c:229`): port `_objectives` slot 0 (`CaptureObjective`, type 0x24) and `CactLinkedPropEntity` (`LevelScene.cs`).
       - Type 11 (`gHandleType11EntityMessages.c:98`): port `_objectives` slot 1 (`ObjectiveChildPart`), `CactType11Entity`, `SpawnedCsacUnit` type 11 / `LinkedTurret` base, and `TerrainSign` (`LevelScene.cs`, `LevelSceneTerrainSigns.cs`).
       - Type 9 / 37 (`gHandleTumblingFlyer.c:101`, `gHandleStrategicDroneMessage.c:200`): port `SpawnedCsacUnit` flyers and `_skyCaptain` (`SkyCaptainTarget`).
       - Type 10 (`gHandleElevatorEntityMessages.c:61`), type 16 (`gHandleRotatingPropMsg.c:115`), type 20 / 28 (`gHandleMountedTurretCarrierMessages.c:70-72`, `gHandleType28Entity.c:78-84`), type 2 (`gHandleDirectShotProjectile.c:179`), types 12/13/14/25/29/31/32/35/38.
    2. `0x80038640` — `gHandleType5Entity` (`func_800382B4`, `gHandleType5Entity.c:311`, `jtbl_800113DC[2]` = `0x80038614`, case 3 when `unk16 == 5 && model->unk10 != 0`, else `gEntityBaseHandler`): port `SpawnedCsacUnit` type 5.
    3. `0x8002C528` — `gHandleType26Entity` (`func_8002C3F0`, `gHandleType26Entity.c:132`, `jtbl_8001104C[2]` = `0x8002C524`, case 3): port `SpawnedCsacUnit` type 26.
    4. `0x8002EE04` — `gHandleType27EntityMessages` (`func_8002ED7C`, `gHandleType27EntityMessages.c:77`, case 3): port `SpawnedCsacUnit` type 27.
  - **Excluded (do NOT call `func_8002ACB4`, must remain at offset 0):**
    - Scene nodes (`_sceneProps`): `gDrawCellWindowModels.c:235` calls `gSubmitModelInstance` directly.
    - Terrain: `gDrawRegionTiles` (`func_8006531C`), not model rendering.
    - Player 1 & Player 2 mechs (`_parts`, `_secondPlayer`): `gHandlePlayerEntityMsg.c:86-87` returns 0 for case 3; player instances are drawn by `gDrawGlowDiscEffect` (`func_800597C0`) via `gSubmitModelInstance` (and CONFT `Cact` 1 carries `tACT +0x22 = 128`, which retail never passes through `func_8002ACB4`).
    - Built units (`BuiltUnits`): retired port-only extension.
  - **Note on `+0x22/+0x23` seeding outside `CaptureObjective.cs`:** `CaptureObjective.FromRecord` seeds `Value92`/`Value93` from `tACT +0x22/+0x23` (`gInitEntityBase.c:116-117`); `CsacUnitSpawner.cs`, `CactType11Entity.cs`, `CactLinkedPropLoader.cs`, `Elevator.cs`, and `LevelSceneTerrainSigns.cs` are outside this task's allowed files and do not yet copy `tACT +0x22/+0x23` into `LiveEntity.Uv92/Uv93` at spawn.
