## Problem

The Csac class-5 ground-object registration accepts `0x4000` in two flag words, while retail tests only
the `+0x118` rail flag word. Reviewer note carried from package 1219.

## Evidence

- C: `src/game/gameplay-ai/gInitRailMoverEntity.c:124-126` — `if (self->flags & 0x4000)
  gRegisterGroundObject(self, 0);`; asm `asm/us/main.s:46711-46717` (`8003799C lw $v0, 0x118($s1)`,
  `andi 0x4000`, `jal func_8006314C`) reads only `+0x118`.
- C: `src/game/gameplay-ai/gSetupMountedTurretCarrier.c:68-73` forwards message 2 to
  `gHandleType5Entity` (`func_800382B4`, `800382B4.c:176-177`) -> `gInitRailMoverEntity` ->
  `gInitRailSegment` (`800378BC.c:104`), so type 20 also owns the `+0x118` rail flag word.
- Port: `src/FutureCop.Game/CsacUnitSpawner.cs:1546-1556` registered types tank/20/26/heavy-tank when
  `(unit.Flags & 0x4000) != 0 || (unit.RailMover?.Flags & 0x4000) != 0`; `unit.Flags` is the record
  flag word (`:189`, `record.Flags & 0xFFBFFFFF`), not `+0x118`. The comment at `:1543-1545` said the
  extra arm existed only because `GroundObjectRegistrationTests` (`:105-152`,
  `SpawnRail(spawner, model, 0x4000)`) builds synthetic records without a `+0x34` flag.
- Census (CW/PA `.MIS`, Csac records of types 5/20/26/28; script parsing
  `MissionEntities.Parse`: SHOC/SHDR `Csac` request -> tACT source, `+0x14` record flag word and
  `U16(+0x34)`): zero records set `0x4000` at `+0x14`; one Csac record sets it at `+0x34`:
  `CW/OV.MIS` type 28 id 455 (`flags 0x300c8`, `u34 0x4000`). Per-file counts of Csac 5/20/26/28:
  `LAX1 12/1/8/-`, `LAX2 3/-/1/-`, `M1A1 11/9/26/5`, `M2C 7/14/19/10`, `M3A 5/17/29/1`,
  `M3B 13/-/12/-`, `M4A1 15/35/8/-`, `OV 14/7/15/1`, `UN 3/-/58/3`;
  `CONFT 10/-/-/2`, `HK 10/-/-/2`, `JOKE 10/-/-/2`, `OVMP 10/-/-/2`, `SLIM 10/-/-/2`.
  Therefore the record-flag arm is dead on shipped data: the divergence is latent.
- In-repo census command (also asserts the Csac counts):
  `FC_REQUIRE_RETAIL=1 FC_RETAIL_DISC="$PWD/build/disc/files" FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39" dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --filter "FullyQualifiedName~RailMoverGroundRegistrationTests.NoShippedClassFiveRecordCarriesFlag4000"`
  — green.

## Task

Take the census, then drop the record-flag arm so the gate reads only the `+0x118` rail flag word, and
move `GroundObjectRegistrationTests` to records that carry `0x4000` at `+0x34` (through the real
loader), without weakening its assertions.

## Implementation

- `CsacUnitSpawner.cs`: the gate now tests only `((unit.RailMover?.Flags ?? 0) & 0x4000) != 0`
  (`gInitRailMoverEntity.c:124-126`, asm `46711-46717`); comment rewritten. Type 20 added to the rail
  mover initialization condition so its `+0x118` word comes from tACT `+0x34` via
  `RailPathMover.Initialize` (`80050E0C.c:234`) on the `gSetupMountedTurretCarrier.c:68-73` path.
- `GroundObjectRegistrationTests.cs`: `SpawnRail` now writes `0x4000` into tACT `+0x34`
  (`0x4040` ushort, same as the shipped rail flag pattern) for the flagged cases; new
  `RailMoverRecordFlag4000WithoutRailFlag_DoesNotRegister` carries `0x4000` only in the record flag
  word and asserts no ground registration. Existing assertions untouched.
- `RailMoverGroundRegistrationTests.cs`: synthetic class-5 test carries `0x4000` at tACT `+0x34` and
  a `Cnet` node grid so the rail mover initializes for all four types (5/20/26/28); the census test
  additionally asserts the Csac-only counts.

## Acceptance and measured evidence

- Census command/per-file counts: above.
- Regression: `RailMoverRecordFlag4000WithoutRailFlag_DoesNotRegister`; filtered
  `GroundObjectRegistrationTests` 12 tests: with the `unit.Flags` arm restored as a mutation, build
  green, test `Failed: 1, Passed: 11, Skipped: 0`; source restored byte-identically
  (`sha256sum` `e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76` before/after),
  rebuilt without `--no-build`, `Failed: 0, Passed: 12, Skipped: 0`.
- Filtered `GroundObjectRegistrationTests` + `RailMoverGroundRegistrationTests` +
  `GroundObjectQueryTests`: `Passed: 29, Failed: 0, Skipped: 0`.
- Full Assets retail suite (base `0619b557a9e6458ebab1eed8c2591d396d355185` + edits):
  `Failed: 1, Passed: 5295, Skipped: 0, Total: 5296`. The single failure,
  `SplitScreenViewTests.SoloFrameIsByteIdenticalToTheRecordedBase` (line 413, actual SHA `A0DB0E94...`),
  also fails with `src/FutureCop.Game/CsacUnitSpawner.cs` restored to the base commit: pre-existing
  baseline divergence, unchanged by this todo. Gpu suite: `Failed: 0, Passed: 144, Skipped: 0`.

## Status

Implemented and verified; committed locally. Full Assets suite has one pre-existing unrelated baseline
failure (`SplitScreenViewTests.SoloFrameIsByteIdenticalToTheRecordedBase`), so the "full suite green /
0 failed" bullet is not literally met on this base.

## Open

- `SplitScreenViewTests.SoloFrameIsByteIdenticalToTheRecordedBase` re-pin/divergence is a separate
  pre-existing baseline issue (reproduced with base `CsacUnitSpawner.cs`).
