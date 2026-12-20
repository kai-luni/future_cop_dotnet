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
- Port before the fix (base `0619b557a9e6458ebab1eed8c2591d396d355185`):
  `src/FutureCop.Game/CsacUnitSpawner.cs:1542-1554` registered types tank/20/26/heavy-tank when
  `(unit.Flags & 0x4000) != 0 || (unit.RailMover?.Flags & 0x4000) != 0`. Its comment at `:1542-1547`
  attributed the extra arm to synthetic `GroundObjectRegistrationTests.cs:90-114` records without a
  `+0x34` flag. At `74b83c25489dd894cfe812e7fabea21aa140a147`, `unit.Flags` is still the record flag
  word (`CsacUnitSpawner.cs:189`), not `+0x118`, and the rail-only gate is at `:1545-1555`;
  `GroundObjectRegistrationTests.cs:93-106` writes the rail flag into the source at this head.
- Historical census (CW/PA `.MIS`, Csac records of types 5/20/26/28; script parsing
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

Re-verified on branch `task/1220-280` at base `87727b4efbb3f2eccd36a5d46d38321bb657c2e1`.
With `PATH=/home/kai-luni/.dotnet:$PATH`, `FC_REQUIRE_RETAIL=1`,
`FC_RETAIL_DISC="$PWD/build/disc/files"`, and `FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`,
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` exited 0
(27 warnings, 0 errors). Each filter was run separately with `dotnet test` on that project using
`--no-build -m:1 --filter "FullyQualifiedName~<filter>"`; exit and Failed/Passed/Skipped:

- `GroundObjectRegistrationTests`: `0, 0/12/0`. This substring also selects five
  `ShippedGroundObjectRegistrationTests` cases; seven belong to the named class.
- `ShippedGroundObjectRegistrationTests`: `0, 0/5/0` (overlaps the filter above).
- `RailMoverGroundRegistrationTests`: `0, 0/9/0`.
- `GroundObjectQueryTests`: `0, 0/8/0`.
- `SplitScreenViewTests`: `0, 0/20/0`.
- `RailMoverGroundRegistrationTests.NoShippedClassFiveRecordCarriesFlag4000`: `0, 0/1/0`.
- `SplitScreenViewTests.SoloFrameIsByteIdenticalToTheRecordedBase`: `0, 0/1/0`.

The census test (`tests/FutureCop.Assets.Tests/RailMoverGroundRegistrationTests.cs:333-383`)
reconfirmed zero class-5 records with `0x4000` at the record flag word and the single Csac
`OV.MIS` type 28 id 455 with the rail bit. It does not assert the historical per-file counts above.
The extra record-flag arm is therefore latent on shipped records; this is not a playtest verdict.

Current port evidence: `src/FutureCop.Game/CsacUnitSpawner.cs:189` copies the record flags;
`:215-237` initializes the rail mover including type 20, and `:1549-1555` registers only on the
rail flag. `src/FutureCop.Game/RailPathMover.cs:168` reads `+0x34`, and `:189` assigns the rail
flags. `tests/FutureCop.Assets.Tests/GroundObjectRegistrationTests.cs:93-106` makes the test
record, and `:180-191` asserts the record-only flag cannot register. The synthetic four-type
case is `tests/FutureCop.Assets.Tests/RailMoverGroundRegistrationTests.cs:120-135`;
`tests/FutureCop.Assets.Tests/GroundObjectQueryTests.cs:8` names the query class, and
`tests/FutureCop.Assets.Tests/SplitScreenViewTests.cs:413-435` is the historical failing frame test.
C spot-checks: `gInitRailMoverEntity.c:104,124-126`, `gSetupMountedTurretCarrier.c:73`,
`gHandleType5Entity.c:176-177`, `gInitRailSegment.c:234`, and `asm/us/main.s:46711-46717`.

Witness: temporarily restored `(unit.Flags & 0x4000) != 0 ||` to the gate at
`src/FutureCop.Game/CsacUnitSpawner.cs:1549-1555`; `dotnet build` of the test project with
`--no-incremental -m:1` exited 0. The `GroundObjectRegistrationTests` filter exited 1 with
Failed/Passed/Skipped `1/11/0`: `RailMoverRecordFlag4000WithoutRailFlag_DoesNotRegister`
failed at `GroundObjectRegistrationTests.cs:190` because a ground hit was returned. Restored with
`git checkout -- src/FutureCop.Game/CsacUnitSpawner.cs`; SHA-256 before / after:
`e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76` /
`e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76`.
After a forced `--no-incremental -m:1` rebuild (exit 0), the same filter exited 0,
Failed/Passed/Skipped `0/12/0`.

Full retail Assets and GPU suites, asset-free CI, and Kai's playtest remain open; no full suite was
run in this re-verification. The orchestrator owns the full retail run at the integrated head.

## Status (previous verification)

Re-verified at base `57aec567601781c6632155bc98def38c4e918e5c` with the retail disc
(`FC_REQUIRE_RETAIL=1 FC_RETAIL_DISC="$PWD/build/disc/files" FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`).
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` exited 0.
Filtered `--no-build -m:1` runs against `FutureCop.Assets.Tests.csproj`:
- `FullyQualifiedName~GroundObjectRegistrationTests`: exit 0, Failed/Passed/Skipped `0/12/0` (Total 12).
- `FullyQualifiedName~RailMoverGroundRegistrationTests`: exit 0, Failed/Passed/Skipped `0/9/0` (Total 9).
- `FullyQualifiedName~RailMoverGroundRegistrationTests.NoShippedClassFiveRecordCarriesFlag4000`:
  exit 0, Failed/Passed/Skipped `0/1/0` (Total 1).
- `FullyQualifiedName~GroundObjectQueryTests`: exit 0, Failed/Passed/Skipped `0/8/0` (Total 8).
- `FullyQualifiedName~SplitScreenViewTests`: exit 0, Failed/Passed/Skipped `0/20/0` (Total 20), and
  `FullyQualifiedName~SplitScreenViewTests.SoloFrameIsByteIdenticalToTheRecordedBase`: exit 0,
  Failed/Passed/Skipped `0/1/0` (Total 1).

Citations at `57aec567601781c6632155bc98def38c4e918e5c`:
- `src/FutureCop.Game/CsacUnitSpawner.cs:189` (`Flags = record.Flags & 0xFFBFFFFFu;`),
  `:215-222` (type-20 rail mover initialization), and `:1545-1555` (rail-only `0x4000` gate at `:1553`)
  survive at the cited lines.
- `tests/FutureCop.Assets.Tests/GroundObjectRegistrationTests.cs`: `SpawnRail` is at `:93-106`
  (re-pinned from `:93-105`), `RailMoverRecordFlag4000WithoutRailFlag_DoesNotRegister` is at `:180-191`.
- `tests/FutureCop.Assets.Tests/RailMoverGroundRegistrationTests.cs`: class at `:21`,
  `NoShippedClassFiveRecordCarriesFlag4000` at `:333-383`.
- `tests/FutureCop.Assets.Tests/GroundObjectQueryTests.cs:8` and
  `tests/FutureCop.Assets.Tests/SplitScreenViewTests.cs:413` survive.
- In `/home/kai-luni/git/future-cop-lapd-ps1`: `gInitRailMoverEntity.c:124-126`,
  `asm/us/main.s:46711-46717`, and `gSetupMountedTurretCarrier.c:68-73` match; the earlier filenames
  `800378BC.c:104` and `80050E0C.c:234` are re-pinned to `gInitRailMoverEntity.c:104` and
  `gInitRailSegment.c:234`.

Witness mutation: restoring `(unit.Flags & 0x4000) != 0 ||` at
`src/FutureCop.Game/CsacUnitSpawner.cs:1553` and forcing
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental --no-restore`
turned `GroundObjectRegistrationTests` red (exit 1, Failed/Passed/Skipped `1/11/0`;
`RailMoverRecordFlag4000WithoutRailFlag_DoesNotRegister` failed at line 190). Restoring
`src/FutureCop.Game/CsacUnitSpawner.cs` byte-identically (SHA-256 pre/post pair
`e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76` /
`e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76`), touching the file, and
rebuilding with `--no-incremental --no-restore` returned `GroundObjectRegistrationTests` to green
(exit 0, Failed/Passed/Skipped `0/12/0`).

Unverified at `57aec567601781c6632155bc98def38c4e918e5c`: the full `FutureCop.Assets.Tests` suite
(previously `0/5400/0` at `74b83c25489dd894cfe812e7fabea21aa140a147`) and `FutureCop.Gpu.Tests`
(previously `0/144/0` in the `0619b557` run) were not re-run here.

## Open

- Kai's personal playtest remains outstanding; no playtest, audible, or visual verdict is claimed.
- Full `FutureCop.Assets.Tests` retail suite at the integrated head and asset-free CI remain for the
  orchestrator; the GPU suite has not been re-run for this verification either. The older
  `57aec567601781c6632155bc98def38c4e918e5c` suite requirement is superseded by the integrated-head
  requirement, not satisfied by the filtered runs.
- Synthetic coverage note: on shipped retail data only `CW/OV.MIS` Csac type 28 id 455 carries
  `0x4000` at `+0x34` (zero Csac records carry `0x4000` at `+0x14`), so type 5/20/26 Csac `+0x34`
  ground registration is verified only against synthetic records in `GroundObjectRegistrationTests`
  and `RailMoverGroundRegistrationTests`.
