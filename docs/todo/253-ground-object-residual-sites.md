Status: OPEN — pkg 1226 delivered (pkg/1226; task/1226-253: type-12 base-damage arm); the Open items below stay open.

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
  type-12 records, all with `0x80`. The port's per-view pass is in `LevelScene.cs:4722-4773`;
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

- **Csac type-28 mounted children — draw landed (task/1225-253); contact wired, runtime witness open.**
  Spawn, slot inheritance, tick, damage sync, retirement and the child fire-sound path are landed
  through the production spawner (`gInitType28Entity.c:60-77`, `gHandleType28Entity.c:86-141`;
  task/1224-253b), and the parent-pass child draw is now landed too (newest Status;
  `gHandleType28Entity.c:76-88`, `LevelScene.cs:5614-5639`). The carrier is silent in retail once
  the children hold the slots (:76-77 clears +0xA0; `gHandleType5Entity.c:292-294`), and
  ArmyFireSoundTests is re-pinned accordingly. Still open: a shipped runtime witness that a
  contact (msg 11/14) actually reaches a mounted child - the forwarding is wired and
  direct-dispatch witnessed (newest Status), but no shipped record is observed reaching it -,
  runtime resolution of each presence word against the live retail registry (approximated by the
  mission model table), and the lead-owned spawner fire counts/timing.
- **Type-20 child production bindings — partial.** The child inherits the carrier's +0xA0 slot
  unless flag 0x4 is set. The flag-0x8 scheduler and muzzle actor selection now have shipped Cact
  witnesses (newest Status); these do not prove all actor-dependent paths. In particular the
  scheduler's target-loss/acquisition script block and VM callback are wired for the mounted-child
  owner (pkg 1228, `af169b8`, see newest Status); the carrier-as-owner view has no script block,
  and ordinary-path secondary-before-primary command order still lacks a live witness.
  Animation advance is wired but no shipped child model carries a clip table.
- **Type-20 child occupancy witness — settled negatively on shipped data (attempt 2).** No shipped
  Cact carrier child can produce a deferred entry: 60 of 64 type-20 records have column byte 0,
  the four with 0x65 fail the self-positioned or ColumnKind-0 guards, and the type-28 children with
  nonzero columns fail the ColumnKind-0 guard. The production path performs the calls; the entry
  cannot arise (data coverage, not executed behavior — mutation M9 in the newest Status block).
  A mutation-backed positive witness remains impossible on shipped data by the C's own rule.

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

## Status (2026-12-21, base bed40557de5e5f8b40eb3b9725e6be2fe75d8a26, task/1225-253)

Csac type-28 mounted-children draw landed; the contact path verified as already wired, its shipped
runtime witness still open. Filtered runs only, retail env (FC_REQUIRE_RETAIL=1,
FC_RETAIL_DISC=$PWD/build/disc/files, FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39, .NET at
/home/kai-luni/.dotnet).

- **Draw (landed).** `LevelScene.cs:5614-5639` (spawned-unit pass): the type-28 parent pass of
  `gHandleType28Entity.c:76-88` (message 3; the brief's and older notes' `:63-83` numbering is
  stale against the current decomp source - the verified lines are cited here). The parent's
  `flags & 0x20` gate (`:77`) skips the children with the parent; the parent submits first
  (pre-existing pass behavior), then every present child in slot order through the base-handler
  draw at its own part transform (`part.Position`/`part.Basis`, `part.Frame`, the child model, the
  +0x92/+0x93 UV bytes), each child's own `flags & 0x20` gating its submission
  (`gEntityBaseHandler.c:83-87`). The kind-0x15 child's own message-3 arm returns 0 without
  drawing (`gHandleMountedPartMsg.c:76-78`), so the parent pass is the only draw. The parent model
  lookup changed from `continue` to a conditional so a missing parent model no longer skips the
  children (the C runs the children loop regardless of the parent's submission). The
  `SpawnedCsacUnit` doc comment (`CsacUnitSpawner.cs:126-129`) updated - it still said the draw
  pass was absent.
- **Contact (verified wired; shipped runtime witness open).** C: `gHandleMountedPartMsg.c:115-137`
  - msgs 11/14 on the child forward to the parent's handler by parent type (0x14 ->
  `gHandleMountedTurretCarrierMessages`, 0x1C -> `gHandleType28Entity`) unless the child's +0xE8
  carries bit 0, otherwise the base handler answers on the child;
  `gHandleType28Entity.c:115-141` - the parent runs the class-5 arm then the sync tail. Port:
  already wired - `MountedCarrierChildEntity.HandleMessage` forwards 11/14 to
  `ParentEntity.HandleMessage` (`MountedCarrierChildEntity.cs:331-333`, gate `_part.TurretFlags &
  1`), and `SpawnedCsacUnit.HandleMessage` runs the base arm plus `SyncChildDamage`
  (`CsacUnitSpawner.cs:417-419,427-433`); witnessed by direct dispatch in
  `ConftType28ChildrenSyncDamageForwardHitsAndRetireWithTheCarrier` and
  `Type28SlotFlagBit0GatesTheParentSideSyncAndChildForwarding`. Shipped census/reachability: 30
  Csac type-28 records (10 PA + 20 CW); the port's production msg-11 producers are the projectile
  pair walks over `world.Active` (`LevelScene.DeliverShotContact`, `LevelScene.cs:4341-4359`;
  `LevelEnemyFire.cs:551-578`) and the msg-14 `DirectHit` walks (`LevelWeapons.cs`); a child inside
  the cull range is an Active member with RuntimeId > 0 and non-null `PairCoord`
  (`MountedCarrierChildEntity.RefreshCoord`), so the walks can offer it, but no shipped runtime
  witness of a contact actually reaching a child exists (runtime question, same class as the other
  runtime-witness items; test output is not an in-game observation). Kept in `## Open`.
- **New regression** `ConftType28ChildrenAreDrawnFromTheParentPassThroughLevelSceneRender`
  (`MountedCarrierChildBindingTests.cs:584`): CONFT record 7 through the production spawner (burst
  0x47 + one solo frame) rendered through `LevelScene.Render` with the caller orbit camera;
  asserts the pass's own `QueueModel` arithmetic for the four children equals the submitted delta,
  both `flags & 0x20` gates (the child's own and the parent's), and a pixel witness (hiding the
  children changes the rendered frame).
- **Verification** (filtered, unpiped, rc captured on the next line): `dotnet build
  tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental -v q` rc 0
  (0 errors); `dotnet build tests/FutureCop.Gpu.Tests/FutureCop.Gpu.Tests.csproj -m:1
  --no-incremental -v q` rc 0. `dotnet test ... --no-build -m:1 --filter
  FullyQualifiedName~<f> -v q`, all rc 0, Failed 0, Skipped 0: MountedCarrierChildBindingTests 13
  (12 + the new test), MountedCarrierClassFiveTests 4, MountedTurretCarrierTests 7,
  CsacUnitSpawnerTests 18, GroundObjectQueryTests 8, CactClassFiveResidualTests 4,
  ArmyFireSoundTests 8, CsacUnitHeadingTests 4, TurretLifecycleTests 5, LinkedPropPlacementTests 22,
  PurchasePathTests 44, AnimatedType11ActorTests 5, SplitScreenViewTests 20,
  LevelSceneRasterGoldenTests 49. Filters overlap and are not a full-suite result.
- **Digests: none moved.** LevelSceneRasterGoldenTests 49/49 with unchanged pins (baseline 49/49
  at the base before the change); frame-0 digests untouched; no re-pin, no digest table.
- **Mutation** (forced `--no-incremental` rebuild, byte-identical restore): skipping the child
  submission (`if (false && childModel.Vertices.TryGetValue(...))` in the new loop) -> build rc 0,
  MountedCarrierChildBindingTests Failed 1 / Passed 12 / Skipped 0, rc 1 (exactly the new test);
  restored byte-identically, sha256 of `LevelScene.cs` before == after:
  `a3a31d04035704837740e6b0b5ac47dc5ee8000445d21d3fa29233bddf70bc0c`, rebuild rc 0, green 13/13
  rc 0.
- **Observed adjacent residuals (not changed, out of scope):** the spawned-unit pass draws the Csac
  parent without checking the parent's own `flags & 0x20` (the base-handler draw gate
  `gEntityBaseHandler.c:83-87` is not modeled on the parent draw for any Csac type; command 0x45
  hide sets the bit, `PurchasePadSystem.cs:1623-1631`), and the Cact class-5 child loop
  (`LevelScene.cs:5693-5706`) likewise does not check the child's own `flags & 0x20`. Both pre-date
  this task; recorded here, not fixed.
- Still open for this arm: the shipped runtime contact witness above, runtime resolution of each
  presence word against the live retail registry (still approximated by the mission model table),
  and the lead-owned spawner fire counts/timing. Full retail Assets/Gpu suites, asset-free CI and
  the in-game playtest remain lead-owned. No Status: DONE.

## Status (2026-12-21, base fe934f4, task/1224-253b)

Csac type-28 mounted children ported through the production spawner; attempt 1's set-aside
experiment is landed and its ArmyFireSoundTests conflict is resolved from the C. Spawn:
`CsacUnitSpawner.SpawnType28Children` runs inside the parent's `SpawnBeforeAppend` callback
(`CsacUnitSpawner.cs`), one kind-0x15 `MountedCarrierChildEntity` per present aRSL entry 3+slot in
slot order (`gInitType28Entity.c:60-75`), ids parent+1..+k with the children linked in directly
before the parent (`gSpawnQueuedEntity.c:57-59`), flag 0x10 per child (:69), one occupancy queue
per child from its own `gInitEntityBase` tail (`8002A5F4.c:167`; the type-28 loop has no second
queue, unlike the type-20 arm at `gSetupMountedTurretCarrier.c:79`). Slot inheritance: tACT +0x24
for slot 0, the per-slot config at +0x44+0x10i that :62-64 re-installs into the carrier's slot
before spawning child i, skipped when the per-slot flag byte +0x4C+i carries bit 0x4
(`gInitActorFromSpawn.c`). Carrier silence: :76-77 clears the carrier's +0xA0 word, modeled as the
`_carrierSlotCleared` gate in `StepArmyAttack` (`gHandleType5Entity.c:292-294` steps only when
+0xA0 != 0); the carrier's actor block stays a live candidate. Lifecycle: the msg-6 arm ticks every
present child after the class-5 tick and runs the sync tail (`gHandleType28Entity.c:86-96,114-141`),
msgs 9/11/14 sync flag bit 0x02000000 and health per child, msg 5 retires the children and clears
the slots (:100-112); a retiring Csac-parented child also retires its attack-world owner block.
`MountedCarrierChildEntity` now binds either parent kind (`CactParent`/`CsacParent`);
`LevelScene.cs` (muzzle `TransformPartVertex` override only, scheduler wiring) branches on the
parent kind.

ArmyFireSoundTests reconciliation (old -> new, cause): the old pin had record 7 in
`FreeStandingUnitFirePlaysTheFireSoundPositionallyAtTheShooter` asserting the CARRIER played 0x50
at its own +0x50/+0x58. The C answers the brief's question directly: yes, the carrier is silent in
retail once the children hold the slots (:76-77 clears +0xA0; `gHandleType5Entity.c:292-294` gates
the step on +0xA0 != 0), and the children play the sound from their own part positions
(`gUpdateMountedTurret.c:354-364` -> `gFireEntityWeapon.c:451-453` at the firing actor's
+0x50/+0x58). New pin `Type28CarrierIsSilentAndItsMountedChildrenPlayTheFireSoundAtTheirPartPositions`
keeps every assertion meaning (positional kind, id 0x50, started voice, audible, volume < 0x7F,
exact pan) re-pointed at the child actor, plus carrier-silence witnesses (no fire sound at the
carrier position any frame; the carrier slot's FrameAcc24/Playing22/Burst26 frozen across the run).
Record 77 (type 5) keeps the old carrier-fires pin unchanged. No assertion weakened.

Shipped census and reachability: 30 Csac type-28 records on the disc (10 PA + 20 CW), all
reachable through the production `LevelScene` spawner (burst command 0x47 + one solo frame).
Witnesses: PA/CONFT 7 and 57 spawn 4 children (aRSL 3..6 = Cobj 38/38/39/39, flag bytes 0x00, column
0x65, key-3 descriptors -> sound 0x50); CW/UN 450/243 spawn 2 (slots 2/3 null - the presence gate is
not vacuous); CW/M2C 175 spawns 3; CW/OV 455 spawns 4; CW/M1A1 53 spawns 4 with DISTINCT per-slot
descriptors (flags 0x0000 from +0x26 for slot 0 vs 0x0526/0x0006/0x0006 from +0x56/+0x66/+0x76) -
the differential witness that the Csac path reads +0x44+0x10i for i>0. Occupancy verdict: the PA
children carry column 0x65 and are not self-positioned, and CONFT's D_800A0C70[0x65] carries
ColumnKind 0, so no deferred entry can reference a child (pinned in
`ConftType28ChildrenProduceNoDeferredOccupancyEntry`).

Verification (retail env: FC_REQUIRE_RETAIL=1, FC_RETAIL_DISC=$PWD/build/disc/files,
FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39, .NET at /home/kai-luni/.dotnet):
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental -v q`
rc 0 (28 warnings, 0 errors); `dotnet build src/FutureCop.Gpu/FutureCop.Gpu.csproj -m:1
--no-incremental -v q` rc 0. Filtered `dotnet test ... --no-build -m:1 --filter
FullyQualifiedName~<f> -v q`, all rc 0, Failed 0, Skipped 0: ArmyFireSoundTests 8,
MountedCarrierChildBindingTests 12, MountedTurret 7, Csac 64, GroundObject 30,
LevelSceneRasterGoldenTests 49, SplitScreenViewTests 20, PeriodicParticleEmitterTests 71. Filters
overlap (two new tests also match ~Csac) and are not a full-suite result. No golden/split digest
moved; frame-0 digests untouched.

Mutations (each with a forced --no-incremental rebuild and byte-identical restore, run against the
delivered file state; sha256 of `CsacUnitSpawner.cs` before == after:
78042af7a1c3add8a4ac0d50bedd7b92d22213d3c0359a678ee6f2be79e524c3):
- A, child spawn loop disabled (`slot < 4` -> `slot < 0`): MountedCarrierChildBindingTests Failed
  4/Passed 8/Skipped 0 rc 1 (exactly the four new tests), ArmyFireSoundTests Failed 1/Passed 7
  rc 1 (the new type-28 pin); restored (sha256 identical), rebuild rc 0, green 12/12 rc 0 and
  8/8 rc 0.
- B, carrier-silence gate disabled (`if (_carrierSlotCleared)` -> `if (false && ...)`):
  ArmyFireSoundTests Failed 1/Passed 7 rc 1, MountedCarrierChildBindingTests Failed 1/Passed 11
  rc 1 (carrier slot words advance); restored (sha256 identical), rebuild rc 0, green 8/8 rc 0
  and 12/12 rc 0. (B was run one doc-only edit earlier; its restore pair was
  e1e292f8193cd2345502d19d30e2c62464cb4f01ecbbca02b4a8d01d00244f68 before == after, and A was
  re-run on the final bytes above.)

Still open for this arm: the children's draw pass (`gHandleType28Entity.c:63-83`; LevelScene.cs was
authorized only for spawn/scheduler wiring), the mounted-part contact path, runtime resolution of
each presence word against the live retail registry (still approximated by the mission model
table), and the Cact path's second occupancy queue for type-28 children, which
`gInitType28Entity.c:60-75` does not perform (harmless on shipped data - ColumnKind 0 for every
shipped child column - observed here, not changed: CactClassFiveEntity.cs was out of scope).
Full retail Assets/Gpu suites, asset-free CI and the in-game playtest remain lead-owned.

## Status (2026-12-21, base c47b2c0d7c28f67d7c89409ce5ba98bb33a9c988, task/1224-253)

Partial delivery: Cact mounted-child scheduler actor selection and muzzle binding only. No Csac
children are delivered and scheduler script callbacks remain open; this does not claim full parity.
`gUpdateMountedTurret.c:348-364` selects carrier primary/no secondary for flag 8 and child primary /
carrier secondary otherwise; `gStepAttackScheduler.c:162-167` applies the secondary queue first.
`MountedCarrierChildEntity` binds the live parent queue and actor data, and `LevelScene` resolves
muzzle geometry from the actual firing actor (`gFireEntityWeapon.c:191`). Carrier tag/team follow
`gInitEntityBase.c:118-119`; queued opcode 0x43 updates team at
`gDispatchQueuedEntityCommands.c:148-150`. Shipped `CW/M2C.MIS` Cact 87 reaches flag 0x8, consumes
the carrier queue and fires from the carrier model, including after a team command; `CW/M1A1.MIS`
Cact 144 witnesses the ordinary branch consuming its carrier queue. These are not witnesses for
script callbacks or the competing-command ordering case. No golden/split digest moved.

With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39` and .NET at `/home/kai-luni/.dotnet`,
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental -v q`
exited 0 (28 warnings, 0 errors); `dotnet build src/FutureCop.Gpu/FutureCop.Gpu.csproj -m:1
--no-incremental -v q` exited 0 (0 warnings/errors). Individual Assets `dotnet test ... --no-build
-m:1 --filter FullyQualifiedName~<filter> -v q` filters all exited 0 with Failed 0, Skipped 0:
MountedCarrierChildBindingTests 8, MountedTurret 7, Csac 62, GroundObject 30,
LevelSceneRasterGoldenTests 49, SplitScreenViewTests 20, PeriodicParticleEmitterTests 71 and
ArmyFireSoundTests 8 passed. Filters can overlap and are not a full-suite result.

Targeted mutations, each forced `--no-incremental` rebuild and byte-identical restoration:
- Selecting child instead of carrier for flag 8: M2C queue witness red Failed 1/Passed 0/Skipped 0,
  rc 1; restored green Failed 0/Passed 1/Skipped 0, rc 0. Before/after SHA-256 of
  `MountedCarrierChildEntity.cs`: `124eabd4707f7323afdbd61d8b413b789bfcd3be294e0c4c3bbd44786f2b2299`
  / same (the subsequent team fix changed the final file).
- Disabling carrier-model muzzle resolution: M2C muzzle witness red 1/0/0 rc 1; restored green
  0/1/0 rc 0. Before/after `LevelScene.cs` SHA-256:
  `865b546fcdfb5af7ff74ed249d7d45e3576b8ac27fe335e05205ef28cc409fb3` / same.
- Replacing live team with spawn team: M2C team-command witness red 1/0/0 rc 1; restored green
  0/1/0 rc 0. Before/after `MountedCarrierChildEntity.cs` SHA-256:
  `1b6a10af9c87fe9ce9f58739ad74ef093e540b6c9553ef3cc752087580e59c0c` / same.

Csac type-28 is not ported: an experimental spawn of PA/CONFT record 7 produced four children,
then the existing ArmyFireSoundTests asserted the now-cleared carrier attack slot. The child's
actual sound/lifecycle path and an appropriate non-weakened test update were not verified, so the
experiment was set aside. Full retail Assets/Gpu, asset-free CI and playtest remain lead-owned.
The brief's rule line names a different branch/base; the explicit task and brief header specify
`task/1224-253` / `c47b2c0` and are the branch/base used here.

## Status (2026-12-20, base 19c8c04aa3690a1eff0e1d1e29880eeb36ab61e3, task/1223-253b)
Delivered in pkg 1223 (task/1223-253b); the residual criteria in Open remain open.

Attempt 2 finishes the mounted-carrier child bindings (Arm C remainder) and ports the type-28
multi-child ordering (Arm B) on the Cact class-5 load path, and re-derives the two census pins
attempt 1 broke. Filtered runs only; one commit on task/1223-253b; no raster golden re-pinned.

- **Arm C remainder — child bindings landed.** The kind-0x15 child now carries its inherited +0xA0
  attack slot (`ArmyTypeHandler.CreateMountedPartSlot`, `ArmyTypeHandler.cs:134`): the port
  initializes the slot directly from the descriptor the C's copy would carry, because nothing
  writes the carrier's slot between its class-5 init (`gInitRailMoverEntity.c:102`) and the copy
  (`gInitActorFromSpawn.c`, `self->unkA0 = p->unkA0` unless the per-slot flag byte carries bit 0x4).
  Type-20 child: descriptor at tACT +0x24, gate byte +0x4C. Type-28 slot i: +0x24 for slot 0, the
  per-slot config at +0x44+0x10i for i>0 (`gInitType28Entity.c:64-66` re-installs the carrier slot
  first), gate byte +0x4C+i. The child joins the attack candidate table with its own owner block
  and the mounted part's func_80060238 / func_8005F6E8 / func_80044B34 seams are bound
  (`MountedCarrierChildEntity.ArmChildAttack`, `MountedCarrierChildEntity.cs:104`). Targeting:
  the child's +0xA6/+0xB8/+0xBC alias its slot's +0x06/+0x18/+0x1C (TargetClass06 / cached target
  / target id, `gAcquireAttackTarget.c:49`), so the part views are synced from the slot
  (`SyncTargeting`, :142). The parent arms are generalized to every present child: msg 6 tick
  (`StepChildren`, `CactClassFiveEntity.cs:636`; type 20 copies health before the tick, type 28
  ticks first and syncs after, `gHandleType28Entity.c:86-96,114-141`), msgs 9/11/14 sync
  (`SyncChildrenDamage`, :653; the type-28 arm skips children whose flag byte carries bit 0x1) and
  return 0 for types 20/28, msg 5 retires type-28 children with nonzero id and clears the slots
  (`gHandleType28Entity.c:100-112`), and the draw pass draws every present child
  (`LevelScene.cs:5215`). The child's own msg 5 drops its own +0x158 slot
  (`gHandleMountedPartMsg.c:103-121`).
- **Arm B — type-28 multi-child ordering landed.** `CactClassFiveLoader.SpawnRecord` spawns one
  child per present LSRa slot 3+i in slot order inside the parent's SpawnBeforeAppend callback, so
  parent id N is followed by children N+1..N+k and the list holds the children before the parent
  (`gSpawnQueuedEntity.c:57-59`; `gInitType28Entity.c:60-75`). Presence = the resolved entry-3+i
  word nonzero; the port approximates retail's func_80019BF0 registry lookup
  (`gLoadActorChunk.c:146-156`) with the mission model table (Cobj, nonzero id, model resolves) —
  on every shipped record the raw nonzero word and the resolved model agree. `MountedTurretCarrier`
  now accepts type-28 records and `AttachChild(slot)` derives the per-slot flag byte (+0x4C+i),
  column byte (+0x4D type 20 / +0x50+i type 28) and part index (slot i) — settling the previously
  unread +0x50+i byte: it is the child's +0x20 spawn-desc column byte
  (`gSpawnMountedPartChild.c:114`, read by `gGetSpawnDescColumn.c`).
- **Occupancy verdict (the witness attempt 1 left open): no deferred entry can arise on shipped
  data.** Census over all CW/PA missions: 64 Cact type-20 records, 60 with column byte +0x4D = 0
  (first guard of `gGetSpawnDescColumn.c`, tableIndex == 0); the four with 0x65 — M3B 13/14/325 and
  M4A1 4 — fail the second guard (the child keeps the parent's 0x40000 self-positioned bit; M3B
  parent flags 0x00040040) or the third (the installed D_800A0C70 slot descriptor carries
  ColumnKind 0; verified via `GetSlotDescriptor` in M4A1/LAX2/M3B). The type-28 children with
  nonzero column bytes (LAX2 134/82/255, +0x50+i = 0x32/0x65) fail the third guard the same way.
  The production path performs both occupancy calls per child (`gInitEntityBase.c:167` and
  `gSetupMountedTurretCarrier.c:79`); `MountedCarrierChildBindingTests.ShippedCarrierChildrenProduceNoDeferredOccupancyEntry`
  pins the census and the guards. This is a data-coverage verdict: the calls are unobservable on
  shipped data (mutation M9 below survives), not executed behavior.
- **Re-derived pins (the two attempt 1 broke, plus the Arm B consequences).**
  `CactClassFiveResidualTests` draw census 27 → 33 (M2C: 20 type-5 + 6 type-20 + 6 type-26 +
  1 type-28; the six type-20 records joined the loader in attempt 1), and its expected-primitive
  loop now mirrors the child draw. `LinkedPropTickResidualTests` M1A1 record 128 family
  55/56/57 → 69/70/71: ten class-5 records precede 128 in the archive — seven type-20 carriers
  (196, 271, 43, 50, 144, 145, 147) at two ids each plus three type-26 (274, 142, 143) at one —
  17 ids from 52. `CactArchiveOrderTests` M2C actor 115 RuntimeId 36 → 39 (type-28 record 27 at
  archive position 503, ahead of 115 at 535, spawns three children: LSRa 3/4/5 = Cobj 32/33/34,
  entry 6 null) and `AssertFamilyIds` now walks every present child in slot order (ids and list
  positions). M3B (143), OV (14/22) and M1A1 pins are unchanged — no Cact type-28 records in those
  missions; LAX1's walk covers its type-28 record 102. Named per the brief: the re-pinned files are
  `CactClassFiveResidualTests.cs`, `LinkedPropTickResidualTests.cs`, `CactArchiveOrderTests.cs`.
- **New tests** (`tests/FutureCop.Assets.Tests/MountedCarrierChildBindingTests.cs`, 4 tests, all
  production-path on shipped records): M1A1 144/145/147 child slot fields against the tACT +0x24
  descriptor (flags 0x0126, Range0A 6144, TargetClass06 0) with the bit-0x4 gate contrast on
  196/271/43 (flag byte 0x06 → no slot); M2C record 27's three children in slot order with ids,
  list positions, per-slot configs (child 2 flags 0x0106 vs child 0/1 0x0006) and the msg-5
  retirement; the bit-0x1 sync/forwarding gate both ways (LAX1 102 all-set vs M2C 27 all-clear — no
  shipped type-28 record mixes within one family); the occupancy census above.
- **Filtered checks** (retail env, nonincremental test-project build exit 0, 26 warnings 0 errors;
  every filter exit 0, Failed 0, Skipped 0): MountedCarrierClassFiveTests 4,
  MountedCarrierChildBindingTests 4, CactClassFiveResidualTests 4, LinkedPropTickResidualTests 12,
  CactArchiveOrderTests 6, ClassFiveGuardFieldCensusTests 1, ClassFiveRailGuardCensusTests 1,
  RailMoverGroundRegistrationTests 9, MountedTurretCarrierTests 7,
  CactClassFiveMessageActivationTests 2, CactClassFiveCensusTests 1,
  GroundObjectRegistrationTests 12, PlacedPropEntityDrawTests 3, MenuFlowTests 76,
  LevelSceneRasterGoldenTests 47 — 47/47 with unchanged digests, no re-pin (the brief's "43/43"
  note is stale: the class has 47 tests at this head after todo 313; the brief's
  "ClassFiveActivationTests" matches no class at this head — the activation class is
  CactClassFiveMessageActivationTests). Full retail / asset-free CI / GPU suites remain lead-owned.
- **Mutations** (each: targeted edit, `dotnet build ... -m:1 --no-incremental -v q` exit 0, filtered
  run with rc captured on the next line, restore, sha256 re-check, rebuild, green). The work was
  uncommitted at mutation time, so restores used verified backup copies instead of
  `git checkout --` (which would have wiped the uncommitted feature); every restore was confirmed
  byte-identical by sha256. Pre/post-restore pairs, all identical:
  `CactClassFiveEntity.cs` f65b387909fa218a8cb01a2eff356cc2ff96186eac1231e51c952bf7c1f0dadb,
  `MountedCarrierChildEntity.cs` 65459fd3920d8a9205196985d280981fbe876a8cc9c88bc1fcadcd5ed39ba739,
  `LevelScene.cs` cbdbe0a891cf454eed5458f844a231f655625bdab5c2ed47c919bca7b0ace2e0.
  M1 attack-slot gate flip (`& 4) == 0` → `!= 0`): new tests rc=1, Failed 2 / Passed 2 / Total 4.
  M2 presence rule (`"Cobj"` → `"Cnet"`): new rc=1 (3F/1P), CactClassFiveResidualTests rc=1 (1F/3P),
  CactArchiveOrderTests rc=1 (1F/5P). M3 slot-order reversal: new rc=1 (1F/3P), archive rc=1 (2F/4P),
  residual rc=1 (1F/3P). M4 initial targeting sync removed: new rc=1 (1F/3P). M5 sync gate forced
  false: new rc=1 (1F/3P). M6 draw-pass child loop emptied: residual rc=1 (1F/3P). M7 msg-5
  retirement loop emptied: new rc=1 (1F/3P). M8 AdvanceAnimation binding disabled: **survivor**
  (new tests 4/4 green) — no shipped child model carries a clip table (every LSRa-entry-3+ Cobj has
  AnimationClips.Count == 0), so the advance path is wired but data-coverage only; recorded gap.
  M9 outer occupancy call removed: **survivor** (new 4/4, MountedCarrierClassFiveTests 4/4) — the
  occupancy calls are unobservable on shipped data, which is the no-entry verdict itself; recorded
  as data coverage. Also recorded: the per-frame targeting sync sites (StepFromParent pre-tick,
  StepAttack post-step) are covered only collectively — the slot's targeting fields never change
  after init in these scenarios, so the initial sync (M4) covers them and arming either alone
  survives.
- **Deviations recorded in code.** (1) Retail's flag-0x8 scheduler path and mode-2 fire call pass
  the carrier block (info) as actor/context (`gUpdateMountedTurret.c:358-364`); the port's
  single-owner `ArmyTypeHandler.Step` seam steps with the child's own block because the type-20/28
  carrier keeps no attack owner (its +0xA0 is cleared after the copy) — documented on
  `ArmChildAttack`. (2) The +0x9C script-word copy of `gInitActorFromSpawn` is not modeled (the
  port's AttackSlot starts at +0xA0). (3) The presence proxy above.
- **Per-arm verdicts, rewritten.** Arm A: unchanged (code path reachable; shipped runtime hit
  witness undetermined; no msg-9 producer). Arm B: **ported on the Cact class-5 load path**
  (ordering, ids, per-slot configs, parent message arms, draw); remains: runtime resolution of each
  presence word against the live retail registry, the Csac spawner path (SpawnedCsacUnit mounted
  children and `gUpdateRegisteredSpawners.c:49-78` fire counts/timing — lead-owned). Arm C:
  **child bindings landed** (slot inheritance with the bit-0x4 gate, targeting alias, animation
  wiring, owner block, parent arms, draw); remains: runtime-only questions — whether a shipped
  mission delivers the frames/hits that exercise child firing, the flag-0x8 actor deviation above,
  and the unexercised animation advance. Arms D/E: unchanged (runtime-dependent as previously
  stated). No Status: DONE.

## Status (2026-12-20, base d122c97, task/1223-253)

- **Arm C — partial:** Cact type-20 carriers now enter the archive-order class-5
  loader and rail setup. The ground registration gate reads the rail word `+0x118 &
  0x4000`; setup spawns a kind-0x15 child before the parent is appended, clears the
  parent attack slot, sets child flag 0x10 and calls occupancy. The live scene draws
  and ticks the child with its parent. Real M1A1 records 144/145/147 register as
  ground objects; an unflagged carrier does not. The live OV Csac 455 spawn also
  registers. The child occupancy witness and full child attack/animation/target bindings
  remain open above; this is not a claim of complete turret behavior.
- **Arm A:** code path reachable; a shipped runtime hit witness remains undetermined,
  and no message-9 producer was found. **Arm B:** type-28 multi-child ordering is
  retail-reachable but remains unported. **Arm D:** destruction and message-6 routes
  are code-path reachable; target/contact and opcode-0x5A delivery remain undetermined.
  **Arm E:** message-11 contact and message-5 occupancy are code-path reachable;
  message-13 chase delivery and message-6 animation scale remain runtime-dependent.
  These prior verdicts are unchanged; see their detailed qualifications below.
- **Archive order:** `gSpawnQueuedEntity.c:57-59` assigns the parent id before child
  setup and appends it after the child; `gSetupMountedTurretCarrier.c:76` adds one child.
  M2C actor 115 is 26→36 (five carrier/child families), M3B prop 27 is 110→132
  (eleven), and OV actor 155 9→13 and prop 235 17→21 (two). M2C class-5 census
  is 33 rather than 27 after including six type-20 records.
- **Filtered checks**, retail environment, all exit 0, no failures/skips: guard census
  1, rail guard census 1, archive order 6, menu flow 76, mounted carrier class-five 4,
  rail ground registration 9, mounted turret carrier 7, class-five activation 2,
  raster golden 39. Nonincremental test-project build exit 0 (26 warnings, 0 errors).
  No raster golden was re-pinned. Full retail / asset-free CI / GPU suites are not run
  by this filtered-only assignment and remain lead-owned.
- **Mutation:** changed the new registration gate from `0x4000` to `0x8000`;
  nonincremental rebuild exit 0; mounted-carrier filter exit 1, 1 failed / 3 passed /
  0 skipped at M1A1 ground entry. Restored from the staged pre-mutation file with
  `git checkout --`, rebuilt exit 0, and all 106 affected-filter tests passed (0 failed,
  0 skipped). `CactClassFiveEntity.cs` pre/post SHA-256 is identical:
  `efa9d9e7dfc2081a2bc7f3bae44ebdaf2c90b09a71fa79fd888b7a10338a6068` /
  `efa9d9e7dfc2081a2bc7f3bae44ebdaf2c90b09a71fa79fd888b7a10338a6068`.

## Status (2026-12-20, pkg/1222 second attempt — per-arm reachability verdicts)

At base `e02c542e1e03df3beb3da61fcac4b8d6c6540c9f` (PS1 evidence
`76bbd148d7ffcbe195079bd9cd1d5aed738f094f`): docs-only settlement of the arms the
first attempt left open. No production code changed; no existing file edited; one new
test file added (`tests/FutureCop.Assets.Tests/ClassFiveGuardFieldCensusTests.cs`).

**Message numbering.** The decomp C doc comments in `gHandleType5Entity.c` and
`gHandleType26Entity.c` number cases by label declaration order; dispatch actually goes
through the asm jump tables (`jtbl_800113DC` `asm/us/main.s:1579-1596`, `jtbl_8001104C`
`:1283-1299`). Every message id in this block uses the asm tables. Class-5 true map:
1 size `0x15C`; 2 rail-mover init; 3 draw; 4 activation; 5 occupancy-nibble decrement +
`gRemoveGroundKeyEntry`; 6 per-frame physics (anim advance, attack scheduler, fall
motion); 7/8/10 base; 9 base countdown then the guard tail; 11 `gResolveRailMoverContact`
then the guard tail; 12 `+0x11E` when arg2==6; 13 `gUpdateChaseApproachSpeed`; 14 base
damage then the guard tail; 15 `+0x12A`; 16 `+0x159`/`1`. The `gStepIdleActorTurn` guard
tail (`0x8003839C`) is reached only from msgs 9/11/14 (asm `0x80038364 j .L8003839C`;
`0x80038394` jal then fallthrough); the C comment's "msg 6" is label-order numbering.

**Arm A — guard-field aliases and stores (`gStepIdleActorTurn` guard).** Asm-verified
alias map (source = tACT+8): `source+0x34` u16 → obj+0x118 low half and `source+0x46` u8
→ obj+0x118 bits 24..31 (`gInitRailSegment` asm `0x80050EC0-0x80050EE0`, mover+0x3C with
the mover block inline at obj+0xDC); `source+0x38` u16 → obj+0x102 (asm
`0x800510D8`/`0x800510EC`, mover+0x26); `source+0x18` u16 → obj+0x1C initial
(`gInitEntityBase.c:130`, the health word the guard reads signed); `source+0x04` →
obj+0x16. Writers of obj+0x1C: spawn init; msg-4 activation (=1); msg-6 piece-end (=-1,
+0x15A=2, obj+0x118 untouched); `gUpdateFallMotion` landing (=-1 with
obj+0x118|=0xC0000000 → idle state 3); `gResolveRailMoverContact` state-01 branch (same);
`gStepIdleActorTurn` case 1 (=0); and `gApplyEntityBaseDamage` (health -= amount, reached
through base handler cases 11/14, `gEntityBaseHandler.c:98-100`) — the class-5 msg-14 path
calls the base handler and falls into the guard tail in the same dispatch. Writers of
obj+0x102: rail init; `gUpdateFallMotion` decrement (falling state only); hover
init/update (hover class only, `gInitHoverEnemy.c:217`, `gUpdateHoverEnemy.c:168-170`).
Writers of obj+0x118: rail init (|= 0x40 when no next node); msg-4 (|= 0x40);
`gStepIdleActorTurn` (|= 0x40000000, &= -6); fall motion and contact resolve
(|= 0xC0000000). Senders: msg 6 broadcast every frame (asm `0x80027374`/`0x800277D4`
`addiu $a0,$zero,6`; `gRunSoloSessionFrame.c:180`, `gRunSessionFrame.c:228`); msg 11 =
real part-pair hit (`gTestEntityPairCollision.c:99-100`) and
`gUpdateLinkedDamageSource.c:98`; msg 14 = `gDispatchQueuedEntityCommands.c:104`,
`gApplySphereOverlapHit.c:87`, `gFireRayAttack.c:407`, `gHandleObjectEventMessages.c:111`;
msg 9: greps `update(9,`, `update(0x9,`, `callback(9`, `callback(0x9` returned 0 hits — no
producer found. Disc census (throwaway python3 replica of `MissionEntities.Parse`, run
against `build/disc/files`, deleted before commit): 682 type-5/20/26/28 records; 52 carry
`source+0x34 & 0x2000` (50 with signed `source+0x38 > 0`, 2 with zero); **0 of the 52
start with negative obj+0x1C** (all positive); **0 start in a non-zero idle-turn state**
(`source+0x46 >> 6 == 0` for all 52); **0 carry the obj+0x24 & 0x80 damage-immunity
bit** (`gApplyEntityBaseDamage.c:87`). Verdict: **reachable as a code path** — a msg-14
hit drives obj+0x1C negative through base damage and the same dispatch falls into the
tail, where the guard passes for the 50 shipped candidates (flag + positive offset +
damageable) and `gStepIdleActorTurn` acts in state 0 (12/16 random transition per call);
alternative chain: msg-6 piece-end on activated type-5 entities (+0x1C=-1 without
touching obj+0x118) followed by msg 11/14. **Not decidable from the C:** whether a
shipped mission actually delivers such a hit (or the piece-end + msg-11/14 sequence) to a
candidate entity — that needs a runtime witness. The msg-9 sub-arm has no found producer.

**Arm B — type-28 mounted-child ordering.** Claim checked: retail spawns up to four
kind-`0x15` children consuming sequential RuntimeIds while the port asserts one id per
class-5 record. Evidence: `gInitType28Entity.c:60-77` runs a counted loop over slots
0→3; the slot-i presence word is the aRSL pair (3+i) id word (aRSL chunk file offsets
+0x28/+0x30/+0x38/+0x40; `gLoadActorChunk.c:146-156` resolves each pair through
`func_80019BF0` before spawn), and each present slot is a full `gSpawnQueuedEntity`
(id = `++gEntityIdCounter` at `gSpawnQueuedEntity.c:57` before handler(2)); asm
`main.s:48862-48912` confirms instruction-for-instruction. Result: parent id N, children
N+1..N+k in slot order, active-list append order children-then-parent; 1+k RuntimeIds and
k 0xF0 pool blocks per record. Child kind is fixed `0x15`
(`gSpawnMountedPartChild.c:100`); per-slot source bytes: +0x48 s16 (speed seed), +0x4A s16
(heading), +0x4C+i u8 (flag halfword; bit 0x4 gates the parent +0xA0 init and the
child's AttackSlot copy), +0x50+i u8 (semantics unread in the audited C), attack config
at +0x44+0x10i. Census: 36 type-28 records (6 Cact + 30 Csac) across 15 MIS files, all
with ≥1 non-zero raw presence word (1-slot: 3, 2-slot: 4, 3-slot: 9, 4-slot: 20);
`CW/LAX1.MIS` id 102 has 3 present slots (Cobj 21/22/23) → retail consumes 4 RuntimeIds
vs the port's asserted 1 (`CactArchiveOrderTests.cs:111-117`). Verdict: **the retail
multi-child order is decidable from the C (reachable)**, and the port's
one-ID-per-record assumption is **contradicted** at C-semantics + raw-descriptor level.
Remains: runtime resolution of each presence word (registry state at spawn time), Csac
spawner fire counts/timing (`gUpdateRegisteredSpawners.c:49-78`), the `source+0x50+i`
byte semantics, and the port-side loader/assertion revision — lead-owned.

**Arm C — class-5 host / Cact type-20 carrier.** Claim checked: Cact type-20 ground
registration blocked on carrier class-5 host/load order. Evidence: the retail chain is
fully traced — type-20 handler `func_800395A8` case 2 → `gSetupMountedTurretCarrier`
(`func_80039504`) → `gHandleType5Entity(2)` → `jtbl_800113DC[1]` →
`gInitRailMoverEntity` → `gInitRailSegment` (mover init from the carrier's own
source+0x34/+0x38) → tail `flags & 0x4000` → `gRegisterGroundObject`
(`gInitRailMoverEntity.c:124-126`, asm `46711-46717`); the setup also spawns one
kind-`0x15` child at +0x158, sets child+0x24 |= 0x10, registers it via
`gQueueOrApplyMapOccupancy` and clears self+0xA0 (`gSetupMountedTurretCarrier.c:73-79`).
Census: 10 records carry `source+0x34 & 0x4000` — 3 `CW/M1A1.MIS` Cact type-20 (ids 144,
145, 147), 1 `CW/OV.MIS` Csac type-28 (455), 6 `CW/UN.MIS` Cact type-5 (200, 201, 203,
204, 270, 271) — exactly the previously claimed set; 147 type-20 records exist in total
(64 Cact + 83 Csac). Verdict: **reachable in retail; the shipped data decides it** (the
three M1A1 carriers register as ground objects at spawn through the class-5 msg-2 path).
The port deviation (`MountedTurretCarrier` placed via `PlaceMissionObjects` with no
class-5 host) is real. Remains: port-side class-5 host for Cact type-20 plus the
archive-order ID revision, and a runtime witness that M1A1 loads and registers —
lead-owned.

**Arm D — type-26 routes.** True message map from `jtbl_8001104C`: contact = msg 11,
destruction = msg 4, per-frame update = msg 6, target-consider = msgs 9/14, chase = msg
13. State fields init from source[0x48..0x4F] (`gSetupType26Entity.c:72-83`): +0x15F =
source[0x48], +0x160 = source[0x4F], +0x163 = source[0x49]|1, +0x164..+0x167 =
source[0x4A..0x4C,0x4E]. Census: 270 type-26 records, **all in CW** (94 Cact + 176 Csac;
PA maps contain zero); initial modes {0:98, 1:156, 3:8, 4:4, 5:4} verified; +0x160 init
{0:238, 1:16, 2:6, 3:10}; scheduler Key in 1..11 (all ≥ 0) and every record carries a
Cnet resource; the destruction type nibble (obj+0x19 = max(source[0x1F],15) →
`(15>>3)&0x1E`) is **0 for all 270**; 0/270 carry record flag 0x4000; health all
positive. Verdicts: destruction route **reachable as a code path** (per-frame msg-4
producer `gProcessDeferredEntityUpdates.c:54-60` on negative health; no shipped initial
mode is 7) but its case-4/case-8 sub-arms are **unreachable from shipped data** (type
nibble provably 0); target and contact routes **not decidable from the C** (producers
exist — msg-11 pair hit, msg-14 senders — but collision-cell membership, partner guard
values and the msg-14 candidate `*(data+0x08)` semantics are runtime; 0/270 carry the
0x4000 grid-insert flag); the msg-6 later-state route (cmds 0/1/5/6 via
`gDispatchType26Command`) is **reachable as a code path** (broadcast every frame); the
queued opcode-0x5A route is **not decidable from the C** (no C literal enqueues 0x5A —
the generic `gSendEntityCommand` is fed by script data, and 0x5A with arg=7 cannot
produce the cmd-7 side effects because of the state gate
`gDispatchType26Command.c:111`); the msg-9 sub-arm has no C producer.

**Arm E — class-5 msg 11/13/5/6 sub-arms.** Msg 11 contact: producer
`gTestEntityPairCollision.c:99-100` (real hit only; the pair loop needs combined
obj+0x24 flags & 0x2200, the hit branch & 0x200, d<0 and `gTestPartPairHit`) plus
`gUpdateLinkedDamageSource.c:98`; consumer msg 11 → activated-piece early guard →
`gResolveRailMoverContact` (guards at `gResolveRailMoverContact.c:79-129`). Verdict:
code path reachable; runtime co-occurrence not decidable. Msg 13 chase: obj+0x88
(closest) is written on a nearby non-hit when the partner carries obj+0x24 & 0x2000
(`gTestEntityPairCollision.c:103-104`); `gDispatchEntityMsg0D.c:47-53` dispatches msg 13
to entities with id>0 && +0x88!=0, then clears +0x88 and sets +0x90=0x7F00; consumer
`gUpdateChaseApproachSpeed` (`func_80037B28`) gates on +0x90≥0x4000, mover flags & 0x48,
state>>30==1, a vertical band and heading dot products, and writes mover+0x32 speed with
a +0x40=300 hold. Verdict: producer/consumer chain pinned in the C (this supersedes the
port-side "zero literal matches" note); runtime delivery not decidable. Msg 5 occupancy:
producer = retirement sweep `gSweepRetiredEntities.c:54`; consumer `0x80038650` reads
index obj+0x120 (= mover+0x44, the next-node index initialized by `gInitRailSegment` via
`gSelectNextPathNode` and updated by the mover integrator), bounds-checks it against the
map count at `*(map+2)` with map = `*(obj+0xDC)`, decrements the low nibble of
cell[index].unk08's low byte in the shared Cnet map data, then removes the ground key
entry when obj+0x118 & 0x4000. Verdict: code path reachable; the nibble's positivity at
retirement is runtime state in shared map data (the increment side was not fully audited
— honest gap). Msg 6 animation speed: consumer `0x800384B0` uses scale = frame delta
unless `(+0xCC)->+0x01 != 1`, in which case +0x84 * delta, then `gAdvanceAnimTrack`;
piece-end when the halved result is 3 with +0x16==5 && +0x15A==1 (sets +0x1C=-1,
+0x15A=2). Verdict: the condition is pinned exactly; which scale applies is runtime
state (+0xCC/+0x84) — not decidable from static records.

**New census test and mutation witness.** `ClassFiveGuardFieldCensusTests.cs` (new file)
asserts the Arm-A/C census numbers: 682 total records, 52 with `source+0x34 & 0x2000`,
50 of those with signed `source+0x38 > 0`, 0 with negative initial obj+0x1C, 0 with
non-zero idle-turn state, 0 damage-immune, and the exact 10-record `source+0x34 & 0x4000`
ground set. Filtered runs only, retail env (`FC_REQUIRE_RETAIL=1`, disc
`build/disc/files`, `SLUS_007.39`): project build exit 0 (27 warnings, 0 errors); filter
`FullyQualifiedName~ClassFiveGuardFieldCensusTests` exit 0, Failed 0, Passed 1, Skipped 0;
expected-set mutation (52→51) built exit 0, then the same filter exit 1, Failed 1,
Passed 0, Skipped 0; restored byte-identically and rebuilt `--no-incremental` exit 0,
filter green again exit 0, Passed 1, Failed 0, Skipped 0. SHA-256 of the test file:
original/restored `fdc86c8c3dbc612c3ad09b1c5c5dfef3593e0f0bd31373ca4f628e080494f22e`,
mutated `77559462beff3ba2f06ccb13a9706e238fd26872958149f34adf579b5d5c6059`.
`ClassFiveRailGuardCensusTests` re-run filtered alongside: exit 0, Passed 1, Failed 0,
Skipped 0. The mutation tests the static census assertion, not a gameplay regression.
Full retail Assets/Gpu suites on the integrated head, asset-free CI and Kai/device
playtest remain lead-owned and pending; historical mutations B–G were not rerun.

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

## Open (continued)

Remaining after task/1224-253 (2026-12-21; prior per-arm claims and evidence remain in the Status
blocks above):

- **Type-28 mounted parts — ported on the Cact class-5 load path (attempt 2, base 19c8c04).**
  Parent id N, kind-`0x15` children N+1..N+k in slot order for each present LSRa entry 3+i,
  active-list append children-then-parent; per-slot attack configs at +0x44+0x10i; the parent
  message arms (6/9/11/14/5) and the draw pass cover every present child. Still open: runtime
  resolution of each presence word against the live retail registry (the port approximates it with
  the mission model table), a shipped runtime contact witness for the Csac children (the Csac
  draw pass landed in task/1225-253 and the contact forwarding is wired and direct-dispatch
  witnessed - see the newest Status block; the Csac spawner path itself - spawn, slots, tick,
  damage, retirement, sound - landed in task/1224-253b), and
  `gUpdateRegisteredSpawners.c:49-78` fire counts/timing (lead-owned).
  The +0x50+i byte is settled: the child's +0x20 spawn-desc column byte.
- **Cact type-20 ground registration — host landed (attempt 1), child bindings landed (attempt 2).**
  The retail chain is fully traced (type-20 msg 2 → `gSetupMountedTurretCarrier` → class-5
  msg 2 → rail init → `+0x118 & 0x4000` → `gRegisterGroundObject`) and the shipped data
  decides it: the 3 `CW/M1A1.MIS` Cact type-20 records (144, 145, 147) register as ground
  objects at spawn. The class-5 host, rail registration, kind-0x15 child spawn and the
  archive-order ID revision landed in attempt 1; the child attack/targeting/animation
  bindings and the occupancy verdict landed in attempt 2 (newest Status block). Still
  open: a runtime witness that M1A1 loads and registers in the retail binary, and the
  Csac carrier path (lead-owned).
- **Class-5 & type-26 sub-arms — verdicts recorded in the Status block.** What remains is
  runtime evidence, not static audit: a witness that a msg-14 hit (or the msg-6 piece-end
  + msg-11/14 sequence) actually reaches a flag-`0x2000` candidate with positive `+0x102`;
  msg-11 contact and msg-13 chase co-occurrence in shipped missions; the msg-5 occupancy
  nibble state at retirement (its increment side was not fully audited); the msg-6 scale
  state (`+0xCC`/`+0x84`); the type-26 target/contact routes and the opcode-`0x5A` queue
  contents (script-data driven). Msg 9 has no found producer in either the class-5 or the
  type-26 handler (grep hit count 0). pkg-1229 delivered the message-11 contact/target
  and message-13 chase pass; the type-26 target pass on actual messages 9 and 14 remains absent:
  `jtbl_8001104C` maps message 9 to `L_C4B4` and message 14 to `L_C488`
  (`asm/us/main.s:1283-1299`), and `gHandleType26Entity.c:103-117` calls
  `gConsiderType26Target` after the base handler. Port `CactClassFiveEntity.cs:608-643` runs only
  the base handler for 9/14; `Type26TargetContact.Handle` is reached only from case 11 at
  `:618-625`. The type-26 destruction case-4/case-8 sub-arms are
  excluded by shipped data (type nibble 0 for all 270 records).
- **Deviation: base damage for a type-12 record without `0x80` remains unported.** The passing
  census pins all 22 shipped type-12 records with the flag and none without; `PlacedProp.OnMessage`
  returns 0 for the damage messages (`MapObjectRegistry.cs:877-889`), and the prop is not an
  `EntityWorld` member. This supports the shipped-record early return, not parity for a flag-clear
  record or proof that a future source cannot produce one.
- **Verification still open:** this round ran filtered builds/tests only (exact commands,
  exit codes and counts in the newest Status block); the lead owns full retail Assets and Gpu
  suites on the exact combined delivery SHA and asset-free CI. Previously quoted mutations B–G,
  per-kind linked-prop mutations, full dispatch-chain settlements for types 16/89/99, and a fresh
  draw-path mutation were not rerun here. Test output is not an in-game visual observation.
- **Kai's personal in-game playtest verification** remains open; no device/window playtest or
  device-only check was performed in this round.

## Status (2026-12-24, pkg/1228)

Open — pkg 1228: type-20 child slice delivered in `af169b8` (`SyncSpawnBlock` copies
the carrier's +0x9C script block; the scheduler's target-loss/acquisition gates call the VM
callback through `RunEntityScript`). Census: 147 Cact/Csac type-20 records, 8 with non-empty
blocks; M4A1 Cact 66 driven to a live acquisition through the production VM. The slice brief's
citations `gHandleType20EntityMessages.c:157-166` / `gResolveTargetScriptBlock.c:89-90` do not
exist at b0b3084; the behaviour was mapped to `gInitActorFromSpawn.c:225-230`,
`gStepAttackScheduler.c:250-262`, `gAcquireAttackTarget.c:94-98`. Mutation red (2 failed),
restored byte-identically; full retail at `af169b8`: Assets 5787/0/0. Still open: the type-28
mounted-child contact witness, secondary-before-primary command order, type-12 per-view draw /
flag-clear base damage, a separately driven target-loss case, and Kai's playtest.

Review deviation recorded 2026-12-24 (independent final review at `9a3782b`): the acquisition
script receives the wrong argument. `gAcquireAttackTarget.c:96-97` passes the target's `+0x14`
tag; the port passes `Team14` (`EnemyAttackScheduler.cs:300`), which holds the team for player
targets (`LevelSceneArmy.cs:224`). M4A1 Csac 164 and 456 branch on this value being zero; their
target is player team 31, so they take the right branch today. Fix: supply the real tag, or keep
this recorded gap.
