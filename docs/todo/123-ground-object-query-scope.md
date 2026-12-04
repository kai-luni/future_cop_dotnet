## Problem

The port's dynamic ground-object query only knows elevators. `MapObjectRegistry.ProbeGroundObjects`
walks the registered list, but the only production registration is
`GroundObjectEntry.ForElevator` (`MapObjectRegistry.cs:860`), so a non-elevator object that retail's
`gFindGroundObjectAtPosition` (`func_8006320C`) would test never enters the table. Walking onto such
an object would fall through to the terrain height instead of standing on its box.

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
- **The five `PA/*.MIS` archives alone never reach those four registrations, but the Crime War
  archives do.** An earlier version of this file counted only `PA/{CONFT,HK,JOKE,OVMP,SLIM}.MIS`
  and concluded "no shipped mission reaches those four registrations". That was wrong: the port
  loads `CW/FE.MIS` by default (`tools/FcMainMenu/MenuArchive.cs:22`) and the level bench takes
  any `CW/*.MIS`. Re-derived over all fifteen archives with `MissionEntities.Parse`:
  type 12 appears **22 times** (M2C 13, OV 3, M1A1 2, M3B 2, LAX1 1, M3A 1), type 25 appears
  **140 times** of which **11 carry `+0x25 & 4`** (OV 8, M3B 3), and type 5 appears 192 times of
  which none carries `0x4000`. So the type-12 arm (unconditional) and the type-25 `flags & 4` gate
  are open on shipped data, and the `unk40 & 0x10` gate is open on M4A1 records that reach the gun
  path. Only the rail-mover `0x4000` gate is closed on every archive.

  This matters because the port has no runtime class for type 12 or type 25: nothing steps
  `gStepMoverObject` and nothing draws `PlacedProp`/`MoverObject`. Registering them turns them into
  invisible but standable collision boxes, and every type-25 record also consumes a
  `LiveObjectRegistry` slot (M4A1: 114 of 128 shared slots, up from 57).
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

## Open

- **The type-12 and type-25 arms are NOT parity work.** They change live gameplay in the Crime War
  missions (22 props, 11 flag-4 movers) by adding invisible standable boxes and by occupying shared
  live-object slots. A delivery must therefore either port `gStepMoverObject` plus the draw path for
  these two kinds, or gate the registration until those exist. A test that only proves "registering
  makes a probe hit" is not sufficient: it documents the divergence instead of removing it.
- The `unk40 & 0x10` gate needs the same treatment for whichever handler routes the CW records with
  `0x10` set (`U8(0x40) & 0x10` is set on 92 type-92, 35 type-35 and 89 type-89 CW records); trace
  whether they reach the `gInitObjectFromDef` port before wiring it.
- Types 89 and 99 records do carry `unk40 & 0x10` (e.g. CONFT type 89 id 318, `unk40 = 0x11`;
  type 99 ids 69-80, `unk40 = 0x10/0x18/0x30`), but `gGetEntityHandlerForType.c` does not dispatch
  them to `gInitObjectFromDef`, so the gate is not reached for them. Whether another handler routes
  them into that function is untraced.
- The `gRotatingPropEntityHandler` unit (type 16, 50 records) is not decompiled in the reference
  repo, so whether it registers a ground object is unknown; the `gRegisterGroundObject` caller list
  does not name it.
