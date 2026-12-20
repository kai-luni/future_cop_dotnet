## Problem

Todo 123 left ground-object parity work tracked here. Subsequent deliveries implemented
several paths; the remaining mounted-child, carrier, handler and damage deviations are listed in
`## Open` below. The original latent-registration and scene-window premises were superseded:
retail uses the rail flags at `+0x118`, and ten shipped descriptors carry `0x4000` there; the
port now has class-5 loaders and a placed-prop per-view draw pass. Descriptor counts alone do not
prove runtime delivery of a particular message or conditional arm.

## Evidence

- **Rail mover.** `gInitRailMoverEntity.c:101-105,124-126` and
  `asm/us/main.s:46711-46717` show that registration uses `+0x118 & 0x4000`.
  `RailMoverGroundRegistrationTests.cs:326-375` checks zero `+0x24` flags and ten
  `+0x118` flags: six UN Cact type 5, one OV Csac type 28 and three M1A1 Cact type 20.
  The actual scan covers 10 CW and 5 PA missions, not the test's stale 14-mission comment.
  `CactClassFiveEntity.cs:63,813-834` covers Cact types 5/26/28 and
  `CsacUnitSpawner.cs:1549-1555` gates Csac types 5/20/26/28 on rail flags; the Cact
  type-20 host remains open below.
- **Type-12 draw and damage.** `PlacedPropEntityDrawTests.cs:127-160` checks 22 shipped CW
  type-12 records, all with `0x80`. The port's per-view pass is in `LevelScene.cs:4746-4797`;
  `PlacedProp.OnMessage` (`MapObjectRegistry.cs:877-889`) still does not implement base
  damage. The census supports the shipped-record early return, not flag-clear parity.

## Task

- Complete the remaining carrier, mounted-child, class-5 and type-26 arms described under
  `## Open`, following retail producers, recipients and tick order rather than inferring runtime
  delivery from descriptor counts.
- Preserve the type-12 per-view draw and address flag-clear base damage without claiming that
  an unshipped descriptor was observed in retail.

## Acceptance

- The rail-mover change has a regression that fails when the registration call is removed,
  through the real loader/spawner; the synthetic case is identified and the negative shipped
  census is recorded. The negative census applies to `+0x24`, not the actual `+0x118` gate.
- The type-12 draw/damage change has a production-path regression using shipped CW records,
  shown red without the fix and green after restore + rebuild; no existing assertion weakened.
- `GroundObjectQueryTests`, `ElevatorTests` and the full retail Assets suite (and Gpu if
  rendering is touched) stay green with no skips.

## Open

Earlier settlement notes, retained for context (base `1873c7a`):

- **Csac linked-prop kinds 30/33/36:** the old claim that only kinds 6/8 have the gate is stale.
  At `57aec567`, `CsacUnitSpawner.cs:1529-1543` calls `LinkedPropPlacement.Create` without a
  caller kind filter and tests `unk40 & 0x10`; `LinkedPropPlacement.cs:98-103` accepts kinds
  6/8/30/33/36. The earlier `CsacUnitSpawner.cs:1333-1344` citation is stale. This is a code
  inspection, not a new per-kind mutation proof; the kind-33 invalid part index refusal is an
  explicit deviation in `LinkedPropPlacement.cs:157-165`.
- **Types 89/99:** rechecked direct C dispatch: `gLoadActorChunk.c:118-119,136-137,145-163`
  routes these to `gRegistryLoad` / `gLoadActorDef59` instead of the default entity-spawn arm;
  neither loader directly calls ground registration or the entity-spawn function
  (`gRegistryLoad.c:70-105`, `gLoadActorDef59.c:51-55`), and
  `gGetEntityHandlerForType.c:51-104` has neither type. Transitive helper paths were not fully
  re-audited; this is direct-path inspection, not a fresh runtime test.
- **Type 16:** rechecked `gHandleRotatingPropMsg.c:81-115` and `gInitRotatingProp.c:78-122`:
  message 2 initializes through the base handler; neither file directly calls ground registration.
  The current original source's named registration callers are `gInitObjectFromDef`,
  `gInitMoverObject`, `gInitRailMoverEntity`, `gInitElevator` and `gHandlePlacedPropMsg`;
  `gStepElevator.c:87` only declares the symbol. Indirect helper paths were not fully re-audited;
  this is direct-path inspection, not a fresh runtime test.

## Status (2026-12-20, pkg/1222 partial audit)

At base `4a190bb1b1a9cc3c43110d746c24c04f0d130178`, PS1 evidence at
`76bbd148d7ffcbe195079bd9cd1d5aed738f094f`: a descriptor census and a partial C audit
correct the `+0x102` premise below, but do **not** settle every requested runtime arm.
No independent field/alias audit was performed; no absence or exclusivity verdict is confirmed.
No production code changed.

`ClassFiveRailGuardCensusTests` enumerates 682 Cact/Csac type-5/20/26/28 records in 10 CW
and 5 PA `*.MIS` files. It tests descriptor `+0x34 & 0x2000` and signed `+0x38 > 0`,
which are candidate initial rail fields when a path exists (`gInitRailMoverEntity.c:11-14,104`,
`gInitRailSegment.c:215-217,234-235,303-305`). Positive candidates: CW Cact types 5/20/28
= 6/5/1, CW Csac = 8/21/9; two further CW Csac type-5 descriptors have the flag with zero
height. None of the 270 type-26 or any PA descriptors has the flag. This is **not** a census
of valid path initialization, health, contacts or live message delivery. A positive offset can
also change before a message: `gUpdateFallMotion.c:92-113` decrements the aliased halfword.

Filtered project build exited 0 (27 warnings, 0 errors). At the base the named filters
`CactClassFiveResidualTests`, `CactClassFiveCensusTests`, `GroundObjectRegistrationTests`
passed 4, 1, 12 respectively (each exit 0, Failed 0, Skipped 0). The new census filter passed
1 (exit 0, Failed 0, Skipped 0). Mutating one expected-set label from positive to negative,
then building and running the same filter, gave exit 1, Failed 1, Passed 0, Skipped 0;
a `--no-incremental` rebuild after restoration exited 0 and the test passed 1, Failed 0,
Skipped 0. SHA-256 of `ClassFiveRailGuardCensusTests.cs`: original/restored
`4c18f10f42a1919df9a02f3bf6829238b30b1a788958693d4ece36de25f2c890`, mutated
`db9fd72f56207e3db571403fb3a01ff9225dabbe5e26bac1d0edc4c26dda4ad7`.
This mutation tests the static census assertion, not a gameplay regression. Integrated-head
full retail suites, asset-free CI and Kai/device playtest remain lead-owned and pending.

## Status (2026-12-20)

Re-verified at base `87727b4efbb3f2eccd36a5d46d38321bb657c2e1`, branch `task/1220-253`; this is
docs-only, not a gameplay delivery. The Status blocks below describe their own bases and are
kept as history. Every port file:line citation this pass relies on was re-pinned against this
head; the only drift found was `EntityLifecycle.cs:838-855` -> `842-858` (`SweepRetired`),
corrected in the Implementation trace notes below.

- Retail-required Assets build (`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj
  -m:1` with `FC_REQUIRE_RETAIL=1`, disc tree `build/disc/files` and its `SLUS_007.39`) exited 0
  (27 warnings, 0 errors). Each class named below was then run filtered and separately with
  `dotnet test ... --no-build -m:1 --filter "FullyQualifiedName~<class>"` under the same env.
  All exited 0, Failed 0, Skipped 0; Passed: `GroundObjectQueryTests` 8, `ElevatorTests` 14,
  `PlacedPropEntityDrawTests` 3, `CactArchiveOrderTests` 6, `CactClassFiveResidualTests` 4,
  `CactClassFiveMessageActivationTests` 2, `RailMoverGroundRegistrationTests` 9,
  `GroundObjectRegistrationTests` 12 (the substring filter also matches the five
  `ShippedGroundObjectRegistrationTests`), `CactClassFiveCensusTests` 1. Test-class
  declarations re-pinned at this head, all unchanged: `GroundObjectQueryTests.cs:8`,
  `ElevatorTests.cs:11`, `PlacedPropEntityDrawTests.cs:29`, `CactArchiveOrderTests.cs:21`,
  `CactClassFiveResidualTests.cs:22`, `CactClassFiveMessageActivationTests.cs:19`,
  `RailMoverGroundRegistrationTests.cs:21`, `GroundObjectRegistrationTests.cs:17`,
  `CactClassFiveCensusTests.cs:8`.
- Code re-pins re-checked at this head, all exact: `CactClassFiveEntity.cs:63,545,611,648,794,832`;
  `CsacUnitSpawner.cs:215-234,1549-1555` (the `RailMover?.Flags & 0x4000` gate carries no
  `unit.Flags` term); `ArmyTypeHandler.cs:63-69` with the type-26 mapping at `:67`;
  `MapObjectRegistry.cs:788-841,884-889`; `LevelScene.cs:4746-4792` (plus `:920`, `:956`,
  `:1006`, `:3868-3899`); `MountedTurretCarrier.cs:147,227`; `CactArchiveOrderTests.cs:111-117`;
  `RailPathMover.cs:549-552`; `PlacedPropEntityDrawTests.cs:127-160`;
  `RailMoverGroundRegistrationTests.cs:326-375`.
- `CactClassFiveCensusTests` re-run with a detailed logger printed the same census as the
  Implementation section: 10 CW and 5 PA mission files; CW Cact type 5/20/26/28 = 95/64/94/6,
  CW Csac = 83/83/176/20, PA Cact type 5 = 1, PA Csac type 5/28 = 50/10; type-26 initial states
  CW Cact 0=37, 1=57 and CW Csac 0=61, 1=99, 3=8, 4=4, 5=4. These are record counts, not
  runtime callback counts.
- Reproduced historical mutation A again at this head: deleted
  `EntityHandlerKind.Type26 => ArmyTypeHandlerKind.Type26Actor` (`ArmyTypeHandler.cs:67`).
  A forced `--no-incremental` build exited 0; `CactClassFiveResidualTests` went RED: exit 1,
  Failed 2, Passed 2, Skipped 0, failing
  `ShippedCactType26Records_CopyTheDescriptorBytesOfTheSetupTail` and
  `ShippedType26Actors_UseType26MessageDispatchSchedulerAndCsacRailClamp`. Restored with
  `git checkout --`; pre/post SHA-256 for that file both equal
  `5ffc15699f7a638cc892379f8d8d55aacd5b04f21b31a6dcbb934b9643ef5640`; after a forced
  `--no-incremental` rebuild (exit 0) the same filter was GREEN: exit 0, Failed 0, Passed 4,
  Skipped 0. This proves only that arm's witness, not the other historical mutations B-G.
- No full Assets or Gpu suite, asset-free CI, device test or personal playtest was run here;
  previous full-suite results below are historical and are not verification of this base.
  What stays open is unchanged from the Open section below: the type-28 mounted-part and Cact
  type-20 carrier deviations, the unported class-5/type-26 handler sub-arms, base damage for a
  type-12 record without `0x80`, the lead's full-suite runs on the integrated head, and Kai's
  in-game playtest.

## Status (2026-12-18)

Re-verified at base `57aec567601781c6632155bc98def38c4e918e5c`; this is docs-only,
not a gameplay delivery. Historical Status and Implementation below describe their own bases,
not current proof. The original Problem/Evidence contain stale premises: retail's ground gate is
`+0x118 & 0x4000`, not `+0x24` (`asm/us/main.s:46711-46717`); the shipped census below found
10, not zero, rail-flagged class-5 records. The old type-12 scene-node stand-in is no longer the
current draw path. The older Status's assertion that Csac also accepts `unit.Flags & 0x4000` is
stale: the current gate is `RailMover?.Flags` only (`CsacUnitSpawner.cs:1545-1555`).

- Code re-pins: `CactClassFiveEntity.cs:63,545,611,648,794,832` (Cact types 5/26/28,
  removal, type-26 frame and load/registration); `CsacUnitSpawner.cs:215-234,1549-1555`
  (types 5/20/26/28 rail initialization and registration); `ArmyTypeHandler.cs:63-69`
  (type-26 handler); `MapObjectRegistry.cs:788-841,884-889` and `LevelScene.cs:4746-4792`
  (type-12 setup, message stub and per-view admission/message-3 flag gate). The original
  `MapObjectRegistry.cs:725` and `CsacUnitSpawner.cs:1349-1351` references are stale.
- Retail-required Assets build (`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1`)
  exited 0 (27 warnings). With `FC_REQUIRE_RETAIL=1`, disc tree `build/disc/files` and its
  `SLUS_007.39`, each following Assets-project filter used `dotnet test ... --no-build -m:1
  --filter "FullyQualifiedName~<class>"`. All exited 0, Failed 0, Skipped 0; Passed:
  `GroundObjectQueryTests` 8, `ElevatorTests` 14, `PlacedPropEntityDrawTests` 3,
  `CactArchiveOrderTests` 6, `CactClassFiveResidualTests` 4,
  `CactClassFiveMessageActivationTests` 2, `RailMoverGroundRegistrationTests` 9,
  `GroundObjectRegistrationTests` 12 (includes the five `ShippedGroundObjectRegistrationTests`
  matching the substring), `CactClassFiveCensusTests` 1. Test-class declarations in
  `tests/FutureCop.Assets.Tests/`: `GroundObjectQueryTests.cs:8`, `ElevatorTests.cs:11`,
  `PlacedPropEntityDrawTests.cs:29`, `CactArchiveOrderTests.cs:21`,
  `CactClassFiveResidualTests.cs:22`, `CactClassFiveMessageActivationTests.cs:19`,
  `RailMoverGroundRegistrationTests.cs:21`, `GroundObjectRegistrationTests.cs:17` and
  `CactClassFiveCensusTests.cs:8`.
- The passing record-census tests check 22 type-12 records with `0x80` and zero without
  (`PlacedPropEntityDrawTests.cs:127-160`); this supports the shipped-data settlement, not the
  unimplemented damage path for records lacking that flag. The rail-flag test asserts zero
  `+0x24` and ten `+0x118` records: six UN Cact type-5, one OV Csac type-28, three M1A1 Cact
  type-20 (`RailMoverGroundRegistrationTests.cs:326-375`). `CactClassFiveCensusTests` printed
  10 CW and 5 PA mission files; the older claim of 14 missions as an exact count is stale.
  These are record counts, not runtime callback counts.
- Reproduced historical mutation A only: removed `EntityHandlerKind.Type26 =>
  ArmyTypeHandlerKind.Type26Actor` in `ArmyTypeHandler.cs:67`. A forced `--no-incremental` build
  exited 0; `CactClassFiveResidualTests` went RED: exit 1, Failed 2, Passed 2, Skipped 0.
  After restore, pre/post SHA-256 for that file both equal
  `5ffc15699f7a638cc892379f8d8d55aacd5b04f21b31a6dcbb934b9643ef5640`; after touch and forced
  `--no-incremental` rebuild (exit 0), the same filter was GREEN: exit 0, Failed 0, Passed 4,
  Skipped 0. This proves only that arm's witness, not the other historical mutations.
- No full Assets or Gpu suite, asset-free CI, device test or personal playtest was run here;
  previous full-suite results below are historical and are not verification of this base.

## Status

Task `1220-253` (base `9e6e3fd9c3b3f5817be43193a43b14e70cdd38f5`) adds a
reproducible **record-level census only**; it does not establish runtime message counts or deliver
any of the handler arms below. Those arms and Kai's playtest remain open. In particular the
record scan cannot prove an arm unreachable or count actual callbacks. No mutation proof applies
because this round changes no production behavior.

Delivered across `task/1216-253` (base `641a717`), `task/1217-253` (base `0e53a8b`),
`task/1218-253` (base `cf73510`), and now `task/1219-253` (base `851de50`).

Summary of what `task/1216-253`..`task/1218-253` already landed:
- Type-12 placed-prop entity draw (`LevelScene.Render` per-view grid gather + message-3 gate,
  `PlacedPropEntityDrawTests`) and negative shipped type-12 damage census (all 22 shipped records
  carry `0x80`, `8002AA1C.c:87-89`).
- `CactClassFiveLoader` + `CactClassFiveEntity` message-2 setup and message-3 draw (195 CW Cact
  class-5 records), plus archive-order ID pinning (`CactArchiveOrderTests`).
- Synthetic Csac type-5/20/26/28 `flags & 0x4000` registration (`CsacUnitSpawner`), type-26
  `+0x15F..+0x167` descriptor copy, and type-28 `ChildSlotCount = 4` (`+0xA0` cleared).

Delivered on `task/1219-253` (base `851de50`):
- **Corrections to stale premises (verified in `asm/us/main.s` and C sources):**
  - *Message 7 vs Message 4 / 5 / 12 / 15 / 16 (`asm/us/main.s:1579-1595`, `jtbl_800113DC`;
    `47370-47688`, `func_800382B4` / `gHandleType5Entity.c`):* retail maps class-5 activation to
    **message 4** (`jtbl_800113DC[3] = 0x800383E0`, `gHandleType5Entity.c:205-248`), **not**
    message 7 (messages 7, 8, and 10 at `[6,7,9] = 0x80038718` fall through to `gEntityBaseHandler`).
    Ground removal `gRemoveGroundKeyEntry` + hit-point nibble decrement sit on **message 5**
    (`jtbl_800113DC[4] = 0x80038650`, `asm/us/main.s:47618-47652`, `:313-340`), not message 13
    (which is `gUpdateChaseApproachSpeed` at `[12] = 0x80038498`). Messages 9/11/14 (`[8,10,13]`)
    check the activated-piece guard (`+0x16 == 5 && +0x15A == 1`), message 12 (`[11] = 0x800385FC`)
    returns `+0x11E` when `selector == 6`, message 15 (`[14] = 0x8003870C`) returns `+0x12A` (`OldYaw`),
    and message 16 (`[15] = 0x800386D8`) returns `+0x159` or `1` (or `+0x163` for type 26 at
    `jtbl_8001104C[15] = 0x8002C550`, `gHandleType26Entity.c:141`).
  - *Type-26 `+0xAA`/`+0x10C`/`+0x10E` initialization (`gSetupType26Entity.c:80-103`):* NOT
    uninitialized. `gInitAttackSchedulerSlot.c:83-94` writes `+0xAA` (`Field0C`) for any
    nonnegative key, and `gInitRailSegment.c:314-316` writes `+0x10C`/`+0x10E` whenever a `Cnet`
    path exists. Disc census across all 14 CW+PA missions shows all 270 type-26 records (94 Cact,
    176 Csac) carry `Key >= 0`, `Field0C` in `1228..6144`, and a `Cnet` resource.
  - *`+0x118 & 0x4000` vs `+0x24 & 0x4000` (`asm/us/main.s:46711-46717`, `47644`):*
    `gInitRailMoverEntity` (`func_800378BC`) and message 5 (`func_800382B4`) test `obj +0x118 & 0x4000`
    (`RailMover.Flags`, loaded from `tACT +0x34` by `gInitRailSegment.c:234`), not `obj +0x24`
    (`Entity.Flags`). Disc census across all 14 CW+PA missions: `0` class-5 records carry `0x4000`
    at `+0x24`, whereas **10** shipped records carry `0x4000` at `+0x118`: **6** `CW/UN.MIS` Cact
    type-5 (`200, 201, 203, 204, 270, 271`), **1** `CW/OV.MIS` Csac type-28 (`455`), and **3**
    `CW/M1A1.MIS` Cact type-20 (`144, 145, 147`).
- **Type-26 scheduler, lock range, mode `0/3` clamp, and consumer (`gSetupType26Entity`, `gHandleType26Entity`, `gUpdateType26Actor`) — implemented.**
  `ArmyTypeHandler.Create` now maps `EntityHandlerKind.Type26 => ArmyTypeHandlerKind.Type26Actor`
  (`func_8002C3F0` -> `gSetupType26Entity.c:68` -> `gInitRailMoverEntity.c:103`) and adds the
  `Step(int, EnemyEntity, EnemyWorld, int fireFlag)` overload. `CactClassFiveEntity` and
  `CsacUnitSpawner` initialize `+0x158` (`StateWord158`), randomized `+0x15A` lock range
  (`LockRange15A`), and the `jtbl_80010FAC` (`asm/us/main.s:1227-1235`) mode `0/3` speed clamp
  (`>> 2` when `(StateByte160 & 1) == 0`, clamp `TargetSpeed <= BaseSpeed`). `CactClassFiveEntity`
  and `SpawnedCsacUnit` run the `gUpdateType26Actor.c:124-165` frame consumer (`StepType26Frame` /
  `StepType26RetailMover`) and `CactClassFiveEntity` handles type-26 message 1 (`0x168`) and message
  16 (`+0x163`), rebuilds `Coord` (`+0x5C`) after `RailMover.Initialize` + `OrientBasis`
  (`gInitRailMoverEntity.c:116-122`), and syncs `Vec5CX/Y/Z`, facing, heading, `Team14`,
  `FlagWord24`, and `State1C` in `SyncAttackOwner`. `MapObjectRegistry.LiveEntityPosition` and
  `LevelSceneArmy.ArmySlotPartVertex` include `CactClassFiveEntity`.
  Regression: `CactClassFiveResidualTests.ShippedCactType26Records_CopyTheDescriptorBytesOfTheSetupTail`
  and `ShippedType26Actors_UseType26MessageDispatchSchedulerAndCsacRailClamp` (`CW/M2C.MIS` Cact 80
  fires through live `LevelScene.AdvanceSoloFrame` into `ArmyShots`; Csac 483 clamps `BaseSpeed`
  from 39 to 9).
- **Class-5 message dispatch, message-4 activation, and shipped `+0x118 & 0x4000` ground registration — implemented.**
  Fixed `CactClassFiveEntity.HandleMessage` per `jtbl_800113DC` (msg 4 activation -> `Health=1`,
  `SubState15A=1`, `RailMover.Flags|=0x40`, `Flags|=1`, `Clip158`, `EntityWorld.OnActivateSlotTypes`
  -> `ObjectRegistry.SpawnEntitySlotTypes(..., mode: 0)`; msg 5 -> `gRemoveGroundKeyEntry` on
  `RailMover.Flags & 0x4000`; msg 7/8/10 -> base; msg 9/11/14 -> activated guard; msg 12 ->
  `TargetArg` when `selector == 6`; msg 13 -> `0`; msg 15 -> `OldYaw`; msg 16 -> `Clip159` or `1`).
  Fixed `MapObjectRegistry.LoadFromMission` (`IsStreamedSdatContinuation` /
  `AssembleStreamedSdatPayload`) so multi-packet `Csfx` streams (`0x1000` `SHOC/SDAT` packets +
  `FILL` skips) reassemble completely instead of truncating after packet 1 (unblocking `CW/M3B.MIS`
  packet-3 column `97` for slot descriptor `110`). Switched `CactClassFiveLoader.SpawnRecord` to
  `RailMover.Flags & 0x4000` (`asm/us/main.s:46711`), closing all 6 `CW/UN.MIS` Cact type-5
  ground-surface records (`200, 201, 203, 204, 270, 271`), and accepted `RailMover?.Flags & 0x4000`
  alongside `unit.Flags & 0x4000` in `CsacUnitSpawner` (`CW/OV.MIS` Csac 455; keeping out-of-scope
  `GroundObjectRegistrationTests` green).
  Regressions: `CactClassFiveMessageActivationTests` (2 tests on `CW/M3B.MIS` 189 and `CW/OV.MIS` 208)
  and `RailMoverGroundRegistrationTests` (9 tests including `CW/UN.MIS` 6-record probe/remove and
  updated 14-mission `+0x24`/`+0x118` census).
- **Mutation proofs (task/1219-253, rebuild without `--no-build`, restored byte-identically with `sha256sum`):**
  - *A (`src/FutureCop.Game/ArmyTypeHandler.cs`, `sha256 5ffc15699f7a638cc892379f8d8d55aacd5b04f21b31a6dcbb934b9643ef5640`):* dropping `EntityHandlerKind.Type26 => ArmyTypeHandlerKind.Type26Actor` -> `CactClassFiveResidualTests` RED (`Failed: 2, Passed: 2, Skipped: 0, Total: 4`, exit 1); restored + rebuilt -> GREEN (`Failed: 0, Passed: 4, Total: 4`, exit 0).
  - *B (`src/FutureCop.Game/CactClassFiveEntity.cs`, `sha256 3f4a9c18e3152e89119d871401f69b6da6258f4b3f9f635e9cb46a26e9e9f1cc`):* disabling the `jtbl_80010FAC` mode `0/3` clamp -> `CactClassFiveResidualTests` RED (`Failed: 1, Passed: 3, Skipped: 0, Total: 4`, exit 1); restored + rebuilt -> GREEN (`Failed: 0, Passed: 4, Total: 4`, exit 0).
  - *C / C2 (`src/FutureCop.Game/CactClassFiveEntity.cs`, same `sha256`):* disabling msg `1` `0x168` + `StepType26Frame` (`C`) -> RED (`Failed: 1, Passed: 3, Skipped: 0, Total: 4`, exit 1); removing the `StepType26Frame` call alone (`C2`) -> RED (`Failed: 1, Passed: 3, Skipped: 0, Total: 4`, exit 1); restored + rebuilt -> GREEN (`Failed: 0, Passed: 4, Total: 4`, exit 0).
  - *D (`src/FutureCop.Game/CactClassFiveEntity.cs`, same `sha256`):* disabling message-4 activation -> `CactClassFiveMessageActivationTests` RED (`Failed: 2, Passed: 0, Skipped: 0, Total: 2`, exit 1); restored + rebuilt -> GREEN (`Failed: 0, Passed: 2, Total: 2`, exit 0).
  - *E (`src/FutureCop.Game/CactClassFiveEntity.cs`, same `sha256`):* reverting `+0x118 & 0x4000` to `entity.Flags & 0x4000` in `SpawnRecord` and msg `5` -> `RailMoverGroundRegistrationTests` RED (`Failed: 2, Passed: 7, Skipped: 0, Total: 9`, exit 1); restored + rebuilt -> GREEN (`Failed: 0, Passed: 9, Total: 9`, exit 0).
  - *F (`src/FutureCop.Game/CsacUnitSpawner.cs`, `sha256 88a05eb95446e5b3ff975104b67725de913176d93be5a1e0a4401d10a2dc33a9`):* dropping `Type26EntityType` from `RailMover` init -> `CactClassFiveResidualTests` RED (`Failed: 1, Passed: 3, Skipped: 0, Total: 4`, exit 1); restored + rebuilt -> GREEN (`Failed: 0, Passed: 4, Total: 4`, exit 0).
  - *G (`src/FutureCop.Game/MapObjectRegistry.cs`, `sha256 488a4d9bcd9af2ab28133ba7b9abb237bc869ed7c8d685b8ae7c0eb7604a7bd6`):* disabling multi-packet `Csfx` `IsStreamedSdatContinuation` reassembly -> `CactClassFiveMessageActivationTests` RED (`Failed: 1, Passed: 1, Skipped: 0, Total: 2`, exit 1); restored + rebuilt -> GREEN (`Failed: 0, Passed: 2, Total: 2`, exit 0).
  - Full suites after restoration (`FC_REQUIRE_RETAIL=1`): `FutureCop.Assets.Tests` `Passed: 5269, Failed: 0, Skipped: 0, Total: 5269` (exit 0); `FutureCop.Gpu.Tests` `Passed: 144, Failed: 0, Skipped: 0, Total: 144` (exit 0).

## Implementation

### Task 1220-253 partial census (record data, not observed callbacks)

`tests/FutureCop.Assets.Tests/CactClassFiveCensusTests.cs` enumerates direct `*.MIS` files
under the retail disc `CW` and `PA` directories, loads `MissionEntities` and the mission-local
model table, and groups record container/type, type-26 descriptor byte `+0x48`, and initial
class-5 clip type. It is a candidate census, not a count of records that were actually spawned,
updated, hit or retired. Reproduce from this worktree (the fixture is read-only):

```sh
export HOME=/home/kai-luni PATH=/home/kai-luni/.dotnet:$PATH NUGET_PACKAGES=/home/kai-luni/.nuget/packages
FC_REQUIRE_RETAIL=1 FC_RETAIL_DISC="$PWD/build/disc/files" FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39" dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --filter FullyQualifiedName~CactClassFiveCensusTests --logger 'console;verbosity=detailed'
```

Observed: 10 CW and 5 PA mission files. CW Cact counts type 5/20/26/28 = 95/64/94/6;
CW Csac = 83/83/176/20; PA Cact = 1/0/0/0 and PA Csac = 50/0/0/10. Initial type-26
modes: CW Cact 0=37, 1=57; CW Csac 0=61, 1=99, 3=8, 4=4, 5=4; no PA type-26
records. Class-5 type-5 initial clips: CW Cact 31 type-2, 3 type-1, 61 without clips;
CW Csac 41 type-2, 1 type-1, 2 type-0, 39 without; PA Cact one without; PA Csac 10
type-2 and 40 without. Type-28 clips: CW Cact six without; CW Csac three type-2, one
type-0, 16 without; PA Csac two type-2, eight without. `*.MIS` matching is case-sensitive.
All these counts refer to descriptor/model data only, and clip transitions are not scanned.

Trace boundaries for the next round:

- Message 11 can be produced by retail's cell pair pass (`gProcessCellCollisionPairs.c:48-52`,
  `gTestEntityPairCollision.c:91-104`); this port's `LevelScene.cs:3868-3899` and
  `LevelEnemyFire.cs:551-578` cover projectile pairs, not the full rail-actor pair walk.
  Shipped record flags alone do not establish a collision. Do not treat zero observed callbacks
  as an unreachability proof.
- The retail pair test stores the closest entity in `+0x88` on a nearby non-hit
  (`gTestEntityPairCollision.c:101-104`); `gDispatchEntityMsg0D.c:47-53` later sends
  message 13 to marked active entities. No port production `HandleMessage(13,...)` call was
  found under `src`; model that producer and its state before testing the chase arm.
- Message 5 is sent on retirement (`EntityLifecycle.cs:842-858`, the `HandleMessage(5, ...)` call
  at `:851`); the decrement itself reads
  a live node index and occupancy (`gHandleType5Entity.c:321-333`), which static records do not
  establish. The modelled `PathNode.Occupancy` handoff is in `RailPathMover.cs:549-552`.
- Retail broadcasts message 6 each active frame (`gRunSoloSessionFrame.c:178-180`), but each
  animation's current clip and speed are runtime state. `gHandleType5Entity.c:258-264` chooses
  the multiplier before the animation call; a type-2 descriptor is a candidate, not proof of
  a frame-level divergence. `gUpdateType26Actor.c:166-320` is entered after the earlier frame
  body for modes other than the early state-7 return; no per-arm runtime census was obtained.

- `src/FutureCop.Game/CsacUnitSpawner.cs`: the rail-mover arm covers types 5/20/26/28 on the
  `0x4000` flag word (`gInitRailMoverEntity.c:124-126`); `SpawnedCsacUnit.Type26EntityType` names the
  dispatch type of `gSetupType26Entity`. On `task/1219-253`: wired `Type26EntityType` `RailMover`
  initialization with `jtbl_80010FAC` mode `0/3` speed clamp (`gSetupType26Entity.c:90-103`),
  `StepType26RetailMover` (`gUpdateType26Actor.c:124-165`), `StepArmyAttack(..., fireFlag)`, and
  `RailMover?.Flags & 0x4000` ground registration alongside `unit.Flags & 0x4000`.
- `src/FutureCop.Game/ArmyTypeHandler.cs`: mapped `EntityHandlerKind.Type26 =>
  ArmyTypeHandlerKind.Type26Actor` (`gHandleType26Entity` / `gInitRailMoverEntity.c:103`) and added
  `Step(int, EnemyEntity, EnemyWorld, int fireFlag)`.
- `src/FutureCop.Game/CactClassFiveEntity.cs`: added `StateWord158`, `LockRange15A`, `StateByte15E`,
  `AttackState162`, `+0x158/+0x15A` + `jtbl_80010FAC` mode `0/3` clamp, `StepType26Frame`
  (`gUpdateType26Actor.c:124-165`), corrected `jtbl_800113DC` / `jtbl_8001104C` message dispatch
  (msg 1 `0x168`/`0x15C`, msg 4 activation, msg 5 `RailMover.Flags & 0x4000` ground removal, msg
  7/8/10 base fallthrough, msg 9/11/14 activated-piece guard, msg 12 `TargetArg`, msg 13 `0`, msg 16
  `+0x163` / `Clip159`), rebuilt `Coord` (`+0x5C`) after `RailMover.Initialize` + `OrientBasis`,
  completed `SyncAttackOwner` (`Vec5CX/Y/Z`, facing/heading, `Team14`, `FlagWord24`, `State1C`),
  and switched `CactClassFiveLoader.SpawnRecord` ground registration to `RailMover.Flags & 0x4000`
  (`asm/us/main.s:46711-46717`).
- `src/FutureCop.Game/EntityLifecycle.cs`: added `EntityWorld.OnActivateSlotTypes` (`mode 0`).
- `src/FutureCop.Game/MapObjectRegistry.cs`: `PlacedProp.ViewDisc`, `PlacedProp` out of
  `SceneRenderProps`, `LiveEntityPosition` case for `CactClassFiveEntity`, and multi-packet
  `SHOC/SDAT` reassembly for `Csfx` in `LoadFromMission` (`IsStreamedSdatContinuation` /
  `AssembleStreamedSdatPayload`).
- `src/FutureCop.View/LevelScene.cs`, `LevelSceneArmy.cs`, `SceneNodeState.cs`: `PlacedProp`
  entity draw/counters (`PlacedPropPass`), class-5 archive load + draw (`CactClassFivePrimitives`),
  `_entities.OnActivateSlotTypes`, and `ArmySlotPartVertex` arm for `CactClassFiveEntity`.
- Tests: `tests/FutureCop.Assets.Tests/CactClassFiveResidualTests.cs`,
  `PlacedPropEntityDrawTests.cs`, `RailMoverGroundRegistrationTests.cs`, and
  `CactClassFiveMessageActivationTests.cs` (new: msg 4 vs 7 activation and query arms).

## Open

Remaining at `87727b4efbb3f2eccd36a5d46d38321bb657c2e1` (re-verified 2026-12-20; the port
citations below were re-pinned at this head and are exact unless noted, but the runtime/message
censuses and playtest they describe remain unproven):

- **Deviation: type-28 mounted parts (`gInitType28Entity.c:60-75`, `gSpawnMountedPartChild.c:91-121`, `gHandleMountedPartMsg.c:66-139`, `gHandleType28Entity.c:60-144`, `gUpdateMountedTurret.c:174-366`) — blocked on archive-order IDs and multi-child class-5 host.**
  `gInitType28Entity` spawns up to four kind-`0x15` children via `gSpawnMountedPartChild` ->
  `gSpawnQueuedEntity` (`func_8004D444`), consuming sequential `RuntimeId` slots in `EntityWorld`.
  Out-of-scope `tests/FutureCop.Assets.Tests/CactArchiveOrderTests.cs:111-117` asserts that every
  `Cact` class-5 record consumes strictly one `RuntimeId` (`Assert.Equal(next++, classFive.RuntimeId)`),
  including `LAX1.MIS` id `102` (pos `125`, type `28` with 3 present `aRSL` child `Cobj`s `21/22/23`).
  `AssertFamilyIds` assumes one class-5 ID in this port; whether the correct retail child ordering
  needs a revised assertion and broader host implementation remains unresolved. `MountedTurret`
  (`src/FutureCop.Game/MountedTurretCarrier.cs:147`) is an
  `IRegisteredMapObject` coupled strictly to `MountedTurretCarrier` (type `20`), not a `LiveEntity`
  child, lacks type-28 handling (`MountedTurretCarrier.cs:227`), lacks `AttackSlot` cloning from
  `gInitType28Entity.c:62-64` (`gInitActorFromSpawn.c:225-230`), `CactClassFiveEntity` lacks
  `gTransformPartVertex` / `gFlagQuartileChange` / `+0x158..+0x164`, `LevelScene.Render` has no
  kind-`0x15` child pass, and `SpawnedCsacUnit` (`CsacUnitSpawner.cs:119-122`) has no mounted
  children for the 30 shipped Csac type-28 records.
- **Deviation: Cact type-20 ground registration (`gHandleMountedTurretCarrierMessages.c:63-65` -> `gSetupMountedTurretCarrier.c:73` -> `gHandleType5Entity(2)` -> `gInitRailMoverEntity.c:124-126`) — blocked on carrier class-5 host/load order and archive-order IDs.**
  3 shipped `CW/M1A1.MIS` Cact type-20 records (`144, 145, 147`, `Cobj 31`, `Cnet 10`) carry `0x4000`
  at `tACT +0x34` (`+0x118`). At this base, `LevelScene.cs:920` places `MountedTurretCarrier` via
  `ObjectRegistry.PlaceMissionObjects(records)` before `_csacSpawner.LoadPathNetworks` (`:956`) and
  `EnableArmyAttackWorld` (`:1006`), without a source caller wiring `ConfigureCarrier` (`Class5Handler`,
  `OnSpawnChild`, `RenderHandler` stay null); `MountedTurretCarrier` owns no `Model`,
  `RailPathMover`, `Coord`, or `IGroundSurface`, and moving Cact type-20 into `EntityWorld` would
  shift IDs ahead of subsequent `Cact` records in `CactArchiveOrderTests.AssertFamilyIds`. (Csac
  type-20 registration remains covered in `CsacUnitSpawner.cs:1549-1555`.)
- **Deviations: remaining class-5 & type-26 sub-arms — verdicts incomplete.** The following
  are static producers or candidate records, not observed callbacks; a full writer/reader and
  rebased-store audit and actual runtime witnesses remain required:
  - **Class-5 message 11 contact:** `gTestEntityPairCollision.c:91-100` emits callbacks on a
    real hit; `gHandleType5Entity.c:189-193` invokes `gResolveRailMoverContact`, whose partner,
    flags and link guards are at `gResolveRailMoverContact.c:76-115`. Shipped contact and each
    guarded branch remain unconfirmed.
  - **Class-5 message 13 chase:** collision proximity can set `+0x88`
    (`gTestEntityPairCollision.c:101-104`), and `gDispatchEntityMsg0D.c:47-53` dispatches to
    marked entities. The search `HandleMessage\(13|HandleMessage\(0x0[Dd]` under port `src/`
    returned zero literal matches; that search alone does not exclude aliases or other dispatch.
    No shipped producer-to-consumer witness has been obtained.
  - **Message 5 occupancy decrement:** `gHandleType5Entity.c:321-333` requires a live valid
    path index and positive node nibble; retirement calls the handler, but record counts do not
    establish that occupancy. **Message 6 animation speed:** `:254-264,282` chooses `dt` or
    `speed * dt`; initial clips are candidates, not proof of the current track at tick time.
  - **`gStepIdleActorTurn` guard:** `gHandleType5Entity.c:196-202` requires rail flag `0x2000`,
    negative `+0x1C` and positive signed `+0x102`. The prior claim that only hover writes this
    field was wrong. The exact `unk102|f102` search under PS1 `src/` finds the handler reader,
    `gInitHoverEnemy.c:217`, `gUpdateHoverEnemy.c:168-170`, and
    `gUpdateFallMotion.c:113`; additionally the rail subobject at `+0xDC` aliases its
    `+0x26` to entity `+0x102` (`gInitRailMoverEntity.c:104`,
    `gInitRailSegment.c:303-305`), with `gUpdatePathMoverMotion.c:53-59` another reader.
    The 50 static descriptor candidates above disprove the claimed descriptor-level absence,
    but do not establish simultaneous live guards. No negative/unreachable claim is warranted.
  - **Type 26:** `gSetupType26Entity.c:72-79` copies initial state, but queued opcode `0x5A`
    can write and dispatch later states (`gProcessType26StateCommands.c:51-60`), and
    `gUpdateType26Actor.c:166-320` contains subsequent transitions. Initial-state counts do
    not exclude states or sub-arms. Target, destruction and contact routes remain to be traced
    through actual producers and recipient/tick state (`gHandleType26Entity.c:96-128`).
    They have not been classified shipped-reachable or unreachable.
- **Deviation: base damage for a type-12 record without `0x80` remains unported.** The passing
  census pins all 22 shipped type-12 records with the flag and none without; `PlacedProp.OnMessage`
  returns 0 for the damage messages (`MapObjectRegistry.cs:877-889`), and the prop is not an
  `EntityWorld` member. This supports the shipped-record early return, not parity for a flag-clear
  record or proof that a future source cannot produce one.
- **Verification still open:** the lead owns the full retail Assets suite and, for the prior
  rendering delivery, Gpu suite on the exact combined delivery SHA; asset-free CI is also pending.
  Previously quoted mutations B–G, per-kind linked-prop mutations, full dispatch-chain settlements
  for types 16/89/99, and a fresh draw-path mutation were not rerun here. Do not infer their current
  result from mutation A. Test output is not an in-game visual observation.
- **Kai's personal in-game playtest verification** remains open; no device/window playtest or
  device-only check was performed in this round.
