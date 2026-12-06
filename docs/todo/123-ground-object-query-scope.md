## Problem

The port's dynamic ground-object query only knows elevators. `MapObjectRegistry.ProbeGroundObjects`
walks the registered list, but the only production registration is
`GroundObjectEntry.ForElevator` (`MapObjectRegistry.cs:860`), so a non-elevator object that retail's
`gFindGroundObjectAtPosition` (`func_8006320C`) would test never enters the table. Walking onto such
an object would fall through to the terrain height instead of standing on its box.

## Status

IN_PROGRESS (task/1205c-123b) - two of the four sites wired; the other two have no loader (see `## Open`).

## Evidence

- PS1: `src/game/gameplay-ai/gFindGroundObjectAtPosition.c:39` (`__asm__("func_8006320C")`). For each
  entry of `gObjectKeyTable` (`D_800A31A0`, count `D_8009F838`): require `obj->flags & 0x20000000`,
  reject when `func_8001A750(matrix + 0x30, pos) >= (radius << 4)`, build the view matrix
  (`gBuildViewMatrix`, `func_80018860`: transpose the 3x3 through `func_80019470`, set the
  translation to `-(R^T t)` through `func_8001A81C`), transform `pos` into local space with
  `func_8001A970` (`src/game/utilities/gTransformPointQ16.c`), then walk the model's strided box
  table (`count`, `stride`, skipping the first box when `count >= 2`), and return the first hit with
  a rounded world height and the entry id. The hit height is mapped back with the **original**
  matrix, not with the view matrix.
- C suite: `tests/host/leaf_ai_r4_harness.c:600`, marker `@leaf 8006320C`. Identity matrix in every
  fixture, so the transform is not covered there.
- **The flag is a run-time bit, not a record field.** `0x20000000` is written by the active-set cull:
  `gCullActiveEntitiesSplit.c:141` (`nf = (flags | 0x20000000) & 0xFDFFFFFF`) and its solo twin. In
  the port that is `EntityLifecycle.cs:588` for live units and
  `MapObjectRegistry.CullActiveElevators` (`MapObjectRegistry.cs:826`) for placed lifts.
  `gRegisterGroundObject` (`func_8006314C`) stores only key and id; `func_8006320C:56` reads
  `obj->flags` live, so a registered object is probed only while the cull keeps it active. The port's
  `GroundObjectEntry.Flags` (`GroundObjectEntry.cs:39`) is a copy, so any new registration must have
  that copy refreshed by the same cull pass — otherwise the entry stays at flags 0 and is never hit.
- Registration sites at retail: placed prop `gHandlePlacedPropMsg.c:86` (type 12, unconditional on
  message 2); `gInitObjectFromDef.c:399-401` gated on `st->unk40 & 0x10` (reached for kinds
  6/8/30/33/36 through `gHandleLinkedPropEntity` message 2, `gGetEntityHandlerForType.c:64-69`);
  rail mover `gInitRailMoverEntity.c:124-126` gated on `self->flags & 0x4000` (type 5);
  mover object `gInitMoverObject.c:195` gated on `obj->flags & 4` (type 25); elevator
  `gInitElevator.c:120` (already ported). `gStepElevator.c` only declares the symbol (`:87`), it
  never calls it.
- **No shipped mission reaches those four registrations.** Parsing all five retail mission archives
  (`PA/{CONFT,HK,JOKE,OVMP,SLIM}.MIS`) with the same SHOC/SHDR + tACT walk that
  `MissionEntities.Parse` uses: type 12 appears 0 times, type 25 appears 0 times, type 5 appears 51
  times with flags `0x82148` (40: CONFT, JOKE, OVMP, SLIM), `0x2148` (10: HK) and `0x2009d` (1: HK)
  — none of the 51 carries `0x4000` — and the 64 kinds 6/8/30/33/36 records in CONFT all carry
  `unk40 = 0x7` (no `0x10`; the other four missions match). Only type 10 exists (CONFT ids
  15/24/37/39, JOKE and SLIM ids 249/262, `flags = 0x38298`), which is the elevator path that
  already works.
- Port, done and reviewed: `GroundObjectEntry` implements the flag gate, the strict radius test, the
  strided box walk with the first-box skip, first hit wins, the rounded height, and the inverse view
  matrix; `GroundObjectQueryTests` pins it with a rotated pose and a rotated-plus-translated pose
  against hand-derived heights.

## Task

1. Mirror the four remaining registration sites so the ports exist: type 12 on the placed-prop setup
   message, the `st->unk40 & 0x10` gate inside the `gInitObjectFromDef` port, type 5 behind
   `flags & 0x4000`, and type 25 behind `flags & 4`.
2. Refresh `GroundObjectEntry.Flags` from the same active-set cull that feeds `EntityLifecycle`, so a
   registered non-elevator object actually passes the `0x20000000` test instead of sitting at 0.
3. Keep the elevator registration and `CullActiveElevators` as they are.

## Acceptance

- Each of the four sites has a test that fails when the registration call is removed. Because no
  shipped mission carries such a record (see `## Evidence`), the test feeds a synthetic record
  through the real loader entry point of that path rather than through a hand-registered entry; the
  test comment must state that retail data does not exercise the path.
- One test proves the cull coupling: a registered non-elevator entry is a miss while its
  `0x20000000` bit is clear and a hit after the cull pass sets it, with no test-side write to
  `Flags` in between.
- `GroundObjectQueryTests` and `ElevatorTests` stay green and the retail suite stays green.

## Implementation

- `GroundObjectEntry.ForEntity(surface, model, id, pose)` creates an entry that refreshes `Flags`,
  `Matrix`, `RadiusCenter`, `Radius` and `BoxIndex` from a `GroundObjectPose` delegate on every
  probe, which is what `func_8006320C` does by dereferencing `Entry.obj` (`8006320C.c:56-58`). The
  pose comes from `SpawnedCsacUnit.GroundObjectPose()` (the obj +0x24 flags, the +0x2C matrix with
  the +0x50 origin, and the +0x5C centre / +0x68 radius of `func_80013AF0`). Because the flag word is
  read live, the existing `EntityWorld.CullActive` pass is the only writer of `0x20000000`;
  `CullActiveElevators` and the elevator registration are unchanged.
- Wired in `CsacUnitSpawner.TrySpawn`, both with entry id 0 like the C:
  - `gInitRailMoverEntity.c:124-126` (type 5 / 28, `flags & 0x4000`) after `RailPathMover.Initialize`.
  - `gInitObjectFromDef.c:399-401` (`st->unk40 & 0x10`, tACT +0x40) inside the `LinkedTurretPlacement`
    arm, with the gun model (`record.Model()`, obj +0x28) as the box table.
- `SpawnedCsacUnit` now implements `IGroundSurface`; its `Yaw()` answers message 0xF the way
  `gEntityBaseHandler.c:106-107` does, `gAtan2(unk78, unk80) & 0xFFF` over `DirX`/`DirZ`.
- Tests: `GroundObjectRegistrationTests` (5 cases). Mutations: disabling either registration call
  fails its site test; suppressing the live flag refresh fails the cull-coupling test.

## Open

- **Type 12 (`gHandlePlacedPropMsg.c:86`) is not wired.** The port has no placed-prop loader: no
  class handles `EntityHandlerKind.PlacedProp`, `CreateMissionObject` returns null for type 12, and
  `LevelScene.cs:193` already records that type 25 is never placed. Wiring it needs a type-12
  message-2 handler port first; that is outside this todo's scope and was not invented.
- **Type 25 (`gInitMoverObject.c:195`, `flags & 4`) is not wired** for the same reason: there is no
  mover-object loader in the port (`gStepMoverObject` / `func_8002EED8` have no counterpart).
- The `unk40 & 0x10` gate is wired for the only kind the port loads through `gInitObjectFromDef`
  (type 8). Kinds 6/30/33/36 also dispatch to that function in the C, but `LinkedTurretPlacement.Create`
  returns null for them, so they have no loader to hook.
- The four paths are parity work only: on the five retail missions every one of their gates is
  closed, so no gameplay change is expected from this todo. If a future asset or a cheat path opens
  one, the wiring has to already be there.
- Types 89 and 99 records do carry `unk40 & 0x10` (e.g. CONFT type 89 id 318, `unk40 = 0x11`;
  type 99 ids 69-80, `unk40 = 0x10/0x18/0x30`), but `gGetEntityHandlerForType.c` does not dispatch
  them to `gInitObjectFromDef`, so the gate is not reached for them. Whether another handler routes
  them into that function is untraced.
- The `gRotatingPropEntityHandler` unit (type 16, 50 records) is not decompiled in the reference
  repo, so whether it registers a ground object is unknown; the `gRegisterGroundObject` caller list
  does not name it.
