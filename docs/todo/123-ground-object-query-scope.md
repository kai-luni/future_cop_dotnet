## Problem

The port's dynamic ground-object query (`MapObjectRegistry.ProbeGroundObjects`, `func_8006320C`)
must see every object retail registers through `gRegisterGroundObject` (`func_8006314C`), and each
registered entry must answer the probe the way the C does. Otherwise walking onto such an object
falls through to the terrain height instead of standing on its box.

## Status

All four non-elevator registration sites are wired. The three sites that shipped records reach have
shipped-data regressions (`ShippedGroundObjectRegistrationTests`). The fourth (rail mover,
`flags & 0x4000`) is unreachable in shipped data; the search is recorded below. The remaining
parity items are listed under `## Open`, so the file stays on the board.

## Evidence

- PS1: `src/game/gameplay-ai/gFindGroundObjectAtPosition.c:39` (`func_8006320C`). For each entry of
  `D_800A31A0` (count `D_8009F838`):
  - It requires `obj->flags & 0x20000000` (asm 0x80063264-0x80063270).
  - It rejects when `func_8001A750(obj + 0x5C, pos) >= (lh(obj + 0x6E) << 4)`: 0x80063280
    `addiu $s1,$s0,0x28`, 0x80063284 `lh $v1,0x46($s1)`, 0x8006328C `sll $v1,$v1,4`, 0x80063290
    `slt` + `beqz`. The test is strict, so equality rejects. `func_8001A750` computes
    `|dx| + |dz| - min/2` (0x8001A750-0x8001A7A8).
  - It builds the view matrix (`func_80018860`) and transforms `pos` (`func_8001A970`).
  - It walks the strided box table starting at table + 8 + `lh(obj + 0x70) << 4`
    (0x800632B4-0x800632CC), skipping the first box when `count >= 2`. The first hit wins.
  - C suite: `tests/host/leaf_ai_r4_harness.c:600`, marker `@leaf 8006320C`.
  - Port: `GroundObjectEntry.Probe`, pinned by `GroundObjectQueryTests`.
- **The probe radius is the +0x6E halfword, not the +0x68 culling radius.** `func_80013AF0`
  (`gInitModelInstance.c:83-85`) writes two different fields:
  - `instance +0x40 = lh(frame +0x14) << 4` (0x80013B10-0x80013B1C): obj +0x68, frame-0 word 6,
    `CollisionCoord.Radius`.
  - `instance +0x46 = lhu(frame +0x16)` (0x80013B3C-0x80013B44): obj +0x6E, frame-0 word 7,
    `CollisionCoord.Width`.
- **The flag is a run-time bit.** Only the active-set cull writes `0x20000000`
  (`gCullActiveEntitiesSplit.c:141` and its solo twin). `func_8006314C` stores only key and id, and
  `func_8006320C:56` reads `obj->flags` live.
- Registration sites (C) and the handlers that reach them (`gGetEntityHandlerForType.c`):
  - type 12 placed prop: `gHandlePlacedPropMsg.c:86`, unconditional on message 2.
  - linked prop: `gInitObjectFromDef.c:399-401`, gated on `st->unk40 & 0x10` (tACT +0x40). Reached
    by kinds 6/8/30/33/36 through `gHandleLinkedPropEntity` (`:64-69`).
  - rail mover: `gInitRailMoverEntity.c:124-126` (`func_800378BC`), gated on the **+0x24 entity flag
    word** `& 0x4000`. Its only caller is `gHandleType5Entity` message 2
    (`gHandleType5Entity.c:177`). That handler is reached by type 5 directly, type 28
    (`gInitType28Entity.c:53`), type 20 (`gSetupMountedTurretCarrier.c:73`) and type 26
    (`gSetupType26Entity.c:68`).
  - type 25 mover object: `gInitMoverObject.c:195` (`func_8002EED8`, via
    `gHandleMoverEntityMsg.c:42-43`), gated on `obj->flags & 4`. Here `obj->flags` is the **+0xA2
    options byte** copied from st +0x25 (`gInitMoverObject.c:138`), not the +0x24 word.
  - elevator: `gInitElevator.c:120` (already ported, unchanged). `gStepElevator.c` only declares the
    symbol.
- **Shipped-data census.** Covers every CW and PA `.MIS`; the DEM files carry no Cact/Csac requests.
  It uses the record walk of `MissionEntities.Parse`, Cact and Csac, with source = tACT + 8:
  - type 12: CW 22 records (M2C 13, OV 3, M1A1 2, M3B 2, LAX1 1, M3A 1), PA 0.
  - type 25 with st +0x25 & 4: M3B Cact 26/72/73 (0x04) and OV Cact 28/128/179/180/276/431/443/647
    (0x05). Every other type-25 record and all of PA have bit 4 clear.
  - kinds 6/8/30/33/36 with +0x40 & 0x10: only M4A1 Cact type-6 record 163 (+0x40 = 0x14).
  - types 5/20/26/28 with flags & 0x4000: none, across every Cact and Csac record of those types in
    every mission.

## Task

1. Mirror the four remaining registration sites:
   - type 12 on the placed-prop setup message;
   - the `st->unk40 & 0x10` gate inside the `gInitObjectFromDef` port;
   - the rail mover behind `flags & 0x4000`;
   - type 25 behind its options bit 4.
2. Make a registered non-elevator entry see the live `0x20000000` bit written by the active-set cull.
3. Keep the elevator registration and `CullActiveElevators` as they are.

## Acceptance

- Each reachable site has a test that fails when the registration call is removed. Tests go through
  the real loader, use shipped records when available, and identify synthetic cases. A provably
  unreachable site records the search instead.
- One test proves the cull coupling: a registered non-elevator entry is a miss while its
  `0x20000000` bit is clear and a hit after the cull pass sets it, with no test-side write to
  `Flags` in between.
- `GroundObjectQueryTests` and `ElevatorTests` stay green, and the retail suite stays green.

## Implementation

- **Live entry.** `GroundObjectEntry.ForEntity(surface, model, id, pose)` refreshes `Flags`,
  `Matrix`, `RadiusCenter` and `Radius` from a `GroundObjectPose` delegate on every probe. This is
  what `func_8006320C` does by dereferencing `Entry.obj`.
- **Type 12** (`MapObjectRegistry.CreateMissionObject`, `PlacedProp`): registered on message 2. The
  pose reads the frame centre (+0x5C) and `bounds[7]` (+0x6E). Regressions:
  - synthetic: `PlacedPropGroundObjectTests.Type12PlacedProp_*`, `PlacedPropGroundObjectTests.CullPass_*`;
  - shipped: `ShippedGroundObjectRegistrationTests.ShippedM2CPlacedProps_RegisterAtLoad_AndHitOnlyWhileTheCullKeepsThemActive`.
- **Type 25 mover object** (`MapObjectRegistry.cs:1276-1280`, `MoverObject`): `Options & 4` (the
  +0xA2 byte, st +0x25) registers entry id 0, with the pose radius from frame-0 word 7. This is the
  type-25 gate, distinct from the type-5 `0x4000` flag-word gate. Regressions:
  - synthetic: `PlacedPropGroundObjectTests.Type25Mover_*`;
  - shipped: `ShippedGroundObjectRegistrationTests.ShippedM3BMovers_OptionBit4_*` (M3B movers
    26/72/73 register; the two other M3B movers register nothing).
- **Linked prop `unk40 & 0x10`**:
  - Cact path: `CactLinkedPropLoader.LoadFromRecords`, any of kinds 6/8/30/33/36.
  - Csac path: `CsacUnitSpawner.TrySpawn`, type-8 turret and type-6 prop arms.
  - Regressions: `GroundObjectRegistrationTests.ConftType8Turret_Unk40Bit10_*` (Csac, re-authored
    shipped record) and
    `ShippedGroundObjectRegistrationTests.ShippedM4A1Record163_LinkedPropUnk40Bit10_RegistersAtLoad_AndHitsOnlyWhileTheCullKeepsItActive`
    (shipped Cact record 163; a shipped type-6 neighbour without the bit has no entry).
- **Rail mover** (`CsacUnitSpawner.TrySpawn`, Csac types 5/28 with `flags & 0x4000`): wired, with
  synthetic coverage in `GroundObjectRegistrationTests.RailMoverWith*`. No shipped record reaches it
  (census above), so it has no shipped test.
- **Probe radius fix (this delivery).**
  - Defect: `CactLinkedPropEntity.GroundObjectPose` and `SpawnedCsacUnit.GroundObjectPose` passed
    `(short)CollisionCoord.Radius`, the +0x68 culling radius truncated to s16. For shipped record 163
    that is 2570 << 4 = 41120, which truncates to -24416, so its registered entry could never hit.
  - Fix: **both producers now read the same halfword as the C**, `(short)CollisionCoord.Width`
    (+0x6E, frame-0 word 7). `PlacedProp.GroundPose` and `MoverObject.GroundPose` already used it.
  - Producer/consumer audit: `GroundObjectPose` is built only by
    `CactLinkedPropEntity.GroundObjectPose`, `SpawnedCsacUnit.GroundObjectPose`,
    `PlacedProp.GroundPose` and `MoverObject.GroundPose`. Its only consumer is
    `GroundObjectEntry.Probe` (`Radius = pose.Radius`, then `ApproxDistanceXz(...) >= (Radius << 4)`).
    That matches `sll $v1,$v1,4` at 0x8006328C and the strict reject on `func_8001A750`.
  - Fixture correction: the synthetic `GroundObjectRegistrationTests.PlatformModel` carried its
    radius only in word 6, leaving word 7 = 0, which is probe radius 0 in the C. It now carries the
    radius in word 7 and 0 in word 6, so a producer that passed the culling radius would reject
    every probe. No assertion changed. No shipped-data test changed result: the 4566 baseline
    tests stay green at the new head.
- **Box base index (this delivery).** The C starts the box walk at the instance frame index, not at
  frame 0: `gFindGroundObjectAtPosition.c:61` `offset = (t->index << 4) + 8` with `t->index` =
  `lh(obj + 0x70)`, then `:67` adds the table stride once and drops one box when `count >= 2`.
  - Frame-index trace: `gInitEntityBase.c:143` binds the instance through `func_80013BD8` ->
    `func_80013AF0`, which resets `instance->frame = 0` (`gInitModelInstance.c:87`); that is the value
    a freshly initialised object carries. Only `func_800175F8` (`gSetModelFrame.c:70-76`) advances it,
    together with the +0x68 radius and the +0x6E halfword. Its animation-step callers on the
    registered paths are `gUpdatePropTick.c:293-296` (linked prop: `func_80044B34`, then
    `func_800175F8(&obj + 0x28, obj + 0xD4)`) and `gHandleType5Entity.c:283` plus its type-28 twin
    (rail mover: `func_800175F8(&obj + 0x28, obj + 0xD4)`).
  - Fix: `GroundObjectPose` carries `Frame` (obj +0x70) and `GroundObjectEntry.Probe` refreshes
    `BoxIndex = pose.Frame` on every probe, next to `Flags`, `Matrix`, `RadiusCenter` and `Radius` -
    the same fields the C re-reads through `Entry.obj`. Producers: `CactLinkedPropEntity.GroundObjectPose`
    and `SpawnedCsacUnit.GroundObjectPose` report the live `UnitAnimation.Frame` (obj +0x12C / +0xD4);
    `PlacedProp.GroundPose` and `MoverObject.GroundPose` report 0, because no arm of
    `gHandlePlacedPropMsg` / `gStepMoverObject` calls `func_800175F8`. No per-model special cases; the
    `count >= 2` skip is unchanged.
  - Shipped census (walker parked on the object, one production `LevelScene.AdvanceSoloFrame` per
    tick, 120 ticks per object, all 14 loadable shipped missions - FE.MIS has no Cptc/GRDB header; the
    record walk of `MissionEntities.Parse` still stands for the PA archives, where no Cact/Csac
    object loads):
    - type 12: M2C 280/281/282/284/285/233/234/324/79/78/86/833/834, OV 61/672/141, M1A1 97/71,
      M3B 94/28, LAX1 47, M3A 57 - frame 0 at every tick. Models 18/53/99 carry 3-4 boxes, so a
      non-zero base would have moved the walk.
    - type 25 option bit 4: M3B 26/72/73, OV 28/128/179/180/276/431/443/647 - frame 0. OV 128 and 431
      could not be sampled: the shared frame tick aborts in the unported lob-shot path
      (`EnemyWeaponFire.cs:291`, `8005F6E8.c:264`). Their model 48 has one box and `gStepMoverObject`
      never calls `func_800175F8`, so the base cannot leave 0.
    - Cact linked prop: M4A1 163 (model 52, 5 boxes) - frame 0 for 120 ticks; model 52 carries no AnmD
      clip, so `func_80044B34` returns before moving the track and `func_800175F8` early-returns on the
      unchanged frame.
    - Csac: no spawned unit of any mission passed either registration gate (`flags & 0x4000`, or the
      type-8/type-6 arm with `st + 0x40 & 0x10`), so no Csac entry has a frame index to spend.
    - Non-vacuous control: the animation does move frames in the same archives - M4A1 type-8 record 162
      (model 50, 12 boxes) swings 0..11, M3A type-6 211/213/214 (model 70, 15 boxes) swing 0..9, and
      the LAX1 (model 56) and LAX2 (model 48) type-6 props swing 0..1 - but every one of those records
      carries `tACT +0x40` without bit 0x10 (0x23/0x00/0x03), so none of them is registered.
    - Result: no shipped record pins a non-zero base. The negative census is recorded in
      `ShippedGroundObjectRegistrationTests.ShippedM4A1Record163_FrameIndexStaysZero_AndTheAnimatingNeighbourIsNotRegistered`
      (M4A1 163 stays at 0 and still hits at `BoxTopProbe`, while the animating type-8 neighbour 162
      leaves frame 0 and has no entry).
  - Regressions:
    - synthetic `GroundObjectQueryTests.LiveEntry_BoxWalkStartsAtThePoseFrameIndex_NotAtFrameZero`:
      a two-frame one-part model whose boxes differ only in x, so base 0 hits frame 0's box and misses
      frame 1's, base 1 the other way round, and `BoxIndex` follows the live pose.
    - shipped: the census test above (negative result, non-vacuous control).
  - Mutation: `BoxIndex = pose.Frame` back to `BoxIndex = 0` (`GroundObjectEntry.cs:89`) fails
    `LiveEntry_BoxWalkStartsAtThePoseFrameIndex_NotAtFrameZero` and nothing else - 36 of the 37
    ground-object/elevator/placed-prop tests stay green; restored byte-identically (`sha256sum`
    8c0ea8880512cb3d3f6b7bfe927ce37416ac27912d06b4959a48e48f6f6bf204, rebuilt before the restore run).
- **Cull coupling.**
  - Shipped proofs: each `ShippedGroundObjectRegistrationTests` case runs one
    `LevelScene.AdvanceSoloFrame` with the walker out of range (bit clear, miss) and one with the
    walker on the object (bit set, hit), with no test-side write to any flag word.
  - Synthetic twin: `GroundObjectRegistrationTests.RegisteredRailMover_MissesUntilTheActiveCullRaisesTheProbeBit`.
  - `CullActiveElevators` and the elevator registration are unchanged.
- **Mutations** (each restored with `git checkout --`; filter = ground-object, elevator, placed-prop,
  linked-prop and linked-turret suites, 58 tests):
  - Cact registration call removed (`CactLinkedPropLoader.cs`): 1 failed, `ShippedM4A1Record163_*`.
  - Cact radius back to `coord.Radius`: 1 failed, `ShippedM4A1Record163_*`.
  - Csac radius back to `coord.Radius`: fails `RailMoverWithFlag4000_*` and `RegisteredRailMover_*`.
  - Mover registration (`MapObjectRegistry.cs:1278`) removed: 2 failed, `Type25Mover_*` and
    `ShippedM3BMovers_*`.
  - Type-12 registration (`:1263`) removed: 3 failed, `Type12PlacedProp_*`, `CullPass_*` and
    `ShippedM2CPlacedProps_*`.
  - Cact pose forced to report `0x20000000`: 1 failed, `ShippedM4A1Record163_*` at its pre-cull
    miss.

## Done

- Review rework (PR #61): the probe radius is now pinned by boundary probes - `GroundObjectRegistrationTests.RegisteredRailMover_ProbeRadiusIsWord7ShiftedByFour` (word 7 = 1 -> 16 units: XZ 15 hits, 16 misses) and `ShippedGroundObjectRegistrationTests.ShippedM4A1Record163_ProbeRadiusIsFrame0Word7_HitsAtDistance40351_MissesAt40352` (2522 << 4 = 40352, plus `pose.Radius == FrameBounds[0][7]`, 0x80013B44 -> 0x80063284); they kill the previously green mutants Csac `(short)(coord.Width << 4)`, Cact `(short)0x7FF` and Csac `(short)0x7FF`.

## Open

- **Rail mover for Cact and types 20/26.** The port registers only Csac types 5/28.
  `gInitRailMoverEntity` is also reached by Cact rail movers and by types 20/26. No shipped record of
  types 5/20/26/28 carries `0x4000` (census above), so this stays unwired by design.
- **Csac linked-prop kinds 30/33/36.** On the Csac path, the `unk40 & 0x10` gate is wired on the
  type-8 and type-6 arms only. No shipped Csac linked-prop record carries the bit.
- **Types 89 and 99.** They carry `unk40 & 0x10` (e.g. CONFT type 89 id 318, type 99 ids 69-80), but
  `gGetEntityHandlerForType.c` does not route them to `gInitObjectFromDef`. Whether another handler
  routes them there is untraced.
- **Type 16.** `gRotatingPropEntityHandler` is not decompiled. It is not in the
  `gRegisterGroundObject` caller list (`gInitObjectFromDef`, `gInitMoverObject`,
  `gInitRailMoverEntity`, `gInitElevator`, `gHandlePlacedPropMsg`, `gClearTerrainState`).
- **Type-12 draw and damage.** The draw uses the scene-node window as a stand-in (no retail per-view
  entity grid or message-3 pass), and the base damage arms of these props are not ported.
