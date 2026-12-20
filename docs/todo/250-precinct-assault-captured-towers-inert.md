## Problem

In Precinct Assault the towers can now be captured, but after capture they look wrong and neither
turn nor fire. Kai's playtest of PR #67 (head `2738172`), 2026-12-13: "man kann tuerme in precinct
assault jetzt einnehmen, aber sie sehen komisch aus und schiessen/drehen sich nicht".

This is a new symptom after the package-1212b deliveries, distinct from todo 120 (paused corner
turrets that could not be activated) and todo 36 (turrets not erected).

## Evidence

- Playtest report above; map CONFT (Precinct Assault). Which object Kai captured (record id, type,
  cell) and what "looks wrong" means (model, texture, pose, missing parts) is not recorded yet.
- Leads, none proven to be the cause:
  - Type-0x24 outposts are capturable. `CaptureObjective.TryCapture` (CaptureObjective.cs:538-596)
    follows `8002D1A0.c:197-212`: it sets team, mode and the +0x92/+0x93 counters and mirrors them
    onto the child part (`ChildPart`, built through the gInitType11Entity mode-0x24 branch,
    CaptureObjective.cs:328-333, 348-357). PR #67 todo 230 now draws the +0x92/+0x93 UV offset, and todo
    229 ported the entry-pass opcodes and the radar +0x23.
  - PR #67 todo 228 now loads, ticks and draws the animated type-11 actors that were skipped
    before. Todo 120 (Implementation) names 16 CONFT type-11 records (models 28/29) in the corner
    compounds. Todo 102's findings (`Type11AttackKeyTests`) say retail type 11 installs no attack
    slot (`gHandleType11EntityMessages.c:60-100`).
  - The type-8 linked turret family (`LinkedTurretPlacement`) is the one that turns and fires
    (`TurretFireDeliveryTests`).
- A turret that neither turns nor fires after capture may be retail behaviour for that family.
  It is a defect only if retail shows a different result for the same object and trigger.

## Task

Identify the captured object from the disc data (record offset, type, model, child part) and
compare its capture result in retail and in the port: model and texture (UV offset) after capture,
the turning and firing path, and which C function would drive them. Fix only proven deviations,
with production-path tests. If retail behaves the same, record the C evidence and close this todo.

## Acceptance

- The captured tower family is named with its record offset(s) and C evidence for its capture,
  draw and (if any) attack path.
- Each visible deviation after capture (look, turning, firing) is either fixed with a
  production-path regression that is proven red without the fix, or proven to match the original.
- The full retail Assets and Gpu suites pass.

## Implementation

The captured object is the type-0x24 outpost pair: 32 `Csac` records of `PA/CONFT.MIS` (ids 13, 40,
41, 42, 44, 46, 61, 112, 113, 118, 119, 148, 165, 181, 209, 216, 265..280), all with the aRSL pair
`Cobj` 31 (the platform, the outpost object itself, `record.Model(0)`) and `Cobj` 32 (the shaft, the
type-11 child part at `obj+0x104`, `record.Model(1)`). Nothing in the state block differs between
them except the two angles, so one family and one symptom.

- **State block (tACT body) of every record.** `+0x04` = 0x24 (kind), `+0x20` = 0x65 (slot),
  `+0x14` = 0x00110148 (flags), `+0x18` = 500 (health), `+0x1C` = 0 (neutral team),
  `+0x38` = 0x0000/0x0200/0x0400/0x0600/0x0800/0x0A00/0x0C00/0x0E00 (heading), `+0x3A` = 0 (lift),
  `+0x3C` = 0x0999, `+0x3E` = 0x1800, `+0x40` = 0x07 (state flags), `+0x44` = 0 (child slope flag),
  `+0x46` = 0x0000..0x0E00 (child angle), `+0x48..+0x4D` = `01 02 01 02 3C 00` (teams, marks,
  steps), `+0x4E` = 0x0400 (reach word). Capture, its counters and its UV shift were already ported
  (todos 229/230) and are unchanged.
- **Look — fixed.** Retail spawns the child part from the record and places it at the record
  position with the yaw-only basis of tACT `+0x46` (`gInitType11Entity.c:139-148,170-180`; `+0x44` bit 0
  is clear in all 32), then moves the outpost object onto that part's vertex 0
  (`gTransformPartVertex`, func_80017668, `gInitObjectFromDef.c:386`) and keeps the tACT `+0x38`
  heading matrix (`:364-369`). Part 0 is the low byte of 4DGI word 9, so for model 32 it is vertex
  24 = (0, 510, 0): the platform (model 31, y 15..255) belongs 510 units above the shaft origin,
  i.e. on top of the shaft. The port drew both models unrotated at the record origin
  (the pre-250 draw block at `LevelScene.cs:4324-4345` of the base commit, "both at the outpost
  position, unrotated like pickups"), which left
  the platform at ground level inside the shaft — the reported "sieht komisch aus".
  `CaptureObjective` now keeps tACT `+0x38`/`+0x46` and derives both poses in `SpawnPoses(Model?)`;
  `LevelScene` draws each half with its own matrix.
- **Turning — retail-inert, port matches.** Message 6 is `gUpdatePropTick` (func_8002CC30,
  `8002D664.c:139-140`). `obj+0xEC` **and** `obj+0xF2` are the tACT `+0x38` heading
  (`8002C584.c:364-369`), so the spawn yaw equals the heading; `obj+0xDF` becomes `0x19` — fixed
  target `0x10`, pitch `8`, steering `1`, no spin (`:357-363,371-378`) — which sends the tick to the fixed
  target at `obj+0xB8` (`gUpdatePropTick.c:183-186`) and skips the 1500-tick own search (`:192`).
  That pair is cleared at spawn (`80060668` slot `+0x18`/`+0x1C`) and never written, so the fallback
  aim is the heading the yaw already has: no angle changes, no matrix rebuild, at any speed 11.
  Capture (`8002D1A0.c:197-212`) writes teams, `+0xA6`, `+0xDE`, the counters and `+0x24` bit 0
  only. The port's type-0x24 message 6 returns 0 and reproduces that outcome.
- **Firing — retail-inert, port matches.** The `obj+0xA0` slot is installed from tACT `+0x24`
  unconditionally (`8002C584.c:393`, func_80060668): key 3, flag word `0x0206`, search mode 3,
  target class 4, filter value 10, range word `0x1800`, cone words `0x1000`, retry rate `0x20`. Key 3
  is a loaded definition (type 2, `+0x02` = 0x4E20), so both scheduler gates pass
  (`80060238.c:169-176` needs type != 0 and `+0x20` != 0; bit `0x100` of the flag word is clear),
  the timeline raises `+0x22` after 601 ticks, and acquisition then runs func_800600E8 →
  func_8004E80C with type 4, i.e. compare candidate `+0x18` against 10 (`gFindTargetEntity.c:130`).
  Teams are 0/1/2 — the capture writes 1 and 2 (`8002D1A0.c:197-200`) — so nothing matches, the
  target stays null and func_80060238 returns before func_8005F6E8. No fire in retail.
- **Latent, not a shipped effect.** Message 6 (the `+0xC` command queue opcodes 0x29..0x2D and any
  later acquisition) is still not ported for type 0x24; no shipped script sends to these record ids.
  The pair's height uses the port's capture-point ground query (`LevelGround.Height`, `LevelScene.cs:791`,
  with the Csac spawn callback at `LevelScene.cs:1113`)
  instead of `gQuerySurfaceHeight(-1) + lift`, a pre-existing offset that moves both halves alike.

## Status (2026-12-20, base `408f4a3`, task/1223-250)

Docs-only re-verification at base `408f4a35b098e9dec046a80763ac8a29359723c0` (branch
`task/1223-250`): no `src/` or `tests/` change at commit time; the only mutation was the witness
below, restored byte-identically. With `FC_REQUIRE_RETAIL=1`,
`FC_RETAIL_DISC=$PWD/build/disc/files` and `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the
forced Assets project build (`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj
-m:1 --no-incremental -v q`) succeeded (exit 0, 26 warnings, 0 errors). Each class below was run
separately with `dotnet test <proj> --no-build -m:1 --filter "FullyQualifiedName~<class>"`, the exit
code captured immediately after the command:

| Class | Exit | Failed | Passed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| `CaptureObjectiveTests` | 0 | 0 | 46 | 0 |
| `OutpostPlacementTests` | 0 | 0 | 2 | 0 |
| `Type11AttackKeyTests` | 0 | 0 | 2 | 0 |
| `EntityUvOffsetTests` | 0 | 0 | 11 | 0 |
| `TurretFireDeliveryTests` | 0 | 0 | 1 | 0 |
| `LinkedTurretTrackingTests` | 0 | 0 | 14 | 0 |
| `LevelSceneRasterGoldenTests` | 0 | 0 | 39 | 0 |
| `PeriodicParticleEmitterTests` | 0 | 0 | 71 | 0 |

The totals reproduce the `80d9741`/`7bcba6b` records exactly.

**Witness mutation re-proven at this base.** Reverted the `LevelScene` outpost draw block (now at
`src/FutureCop.View/LevelScene.cs:4905-4924`, the `SpawnPoses` call at `:4913`) to the pre-250
unrotated ground-origin draw loop (both halves at the record origin through
`PlacedMatrix(objective.X, objective.Y, objective.Z, view)`) and rebuilt `--no-incremental -m:1`
(exit 0, 0 errors):

- `OutpostPlacementTests`: exit `1`, Failed `1`, Passed `1`, Skipped `0` —
  `ConftOutpost_DrawsThePlatformOnTheChildPartVertex_UnderTheAuthoredYaws` red at
  `OutpostPlacementTests.cs:170` (`Assert.Contains`).
- `EntityUvOffsetTests`: exit `1`, Failed `1`, Passed `10`, Skipped `0` —
  `ConftOutpostCapture_ThroughAdvanceSoloFrame_ShiftsOutpostAndChildTexturedUvs_AndSoftwareRaster`
  red at `EntityUvOffsetTests.cs:715` (`Assert.Contains`).

Restored via `git checkout -- src/FutureCop.View/LevelScene.cs`; the sha256 of
`src/FutureCop.View/LevelScene.cs` before the mutation and after the restore are byte-identical:
`98db76e458794cb5b14ad8a13c7b5b0b103a774eec69ba8e6bb372328f1a7392`. Rebuilt `--no-incremental -m:1`
(exit 0, 0 errors) and re-ran both filters green (`OutpostPlacementTests` exit `0`, 0/2/0;
`EntityUvOffsetTests` exit `0`, 0/11/0).

**Citations re-checked at this base.** Survived unchanged (port): `CaptureObjective.cs:328-333`
(`:329`, `ChildPart` construction), `:348-357` (`:355-357`, `FromRecord` mode-0x24 branch),
`:435-447` (`SpawnPoses`), `:538-596` (`TryCapture`, the out-claimant overload at `:546-596`),
`:671-674` (`HandleMessage` message 6), `:694` (`EnemyAttackScheduler.Step`), `:113-114`
(`ObjectiveChildPart.HandleMessage` message-6 `return 0`); `LevelScene.cs:791` (`LevelGround.Height`
in `EnableObjectives`) and `:1113` (Csac spawner); `OutpostPlacementTests.cs:170` and
`EntityUvOffsetTests.cs:715` (the witness `Assert.Contains` lines). Survived unchanged (C evidence
repo, read-only): `gInitObjectFromDef.c:357-363,364-369,385-386,388-391,393,394-396`,
`gTryCaptureObjective.c:197-212` (`:202-206`),
`gInitType11Entity.c:139-145,139-148,153-162,163-164,170-180,182-184`,
`gHandleType11EntityMessages.c:60-100,91-96`, `gHandleLinkedPropEntity.c:139-140`,
`gUpdatePropTick.c:162-197,183-186`, `gStepAttackScheduler.c:169-176`, `gQuerySurfaceHeight.c`
(mode -1 returns the highest surface, `case -1` at `:225`), `gFindTargetEntity.c:130` (the case-4
arm; the `+0x18` compare itself sits at `:131`).

**Re-pinned at this base** (re-pinned by content grep, symbol named beside the new pin; the
historical blocks below keep their own-base pins):

| Citation as written in the older blocks | Now at `408f4a3` | Symbol |
| --- | --- | --- |
| `LevelScene.cs:4917-4943` outpost draw block | `LevelScene.cs:4905-4924` | two-pose outpost draw, `SpawnPoses` call at `:4913` |
| `CaptureObjective.cs:573-578` | `:578-581` | `TryCapture` slot writes (`Slot.TargetClass06 = 4` .. `Kind = OpposingTeam`) |
| `CaptureObjective.cs:682-708` | `:682-713` | `StepPropTick` |
| `CaptureObjective.cs:775-799` | `:775-802` | `DispatchModelVariantCommands` |
| `CaptureObjective.cs:710-767` | `:715-772` | `StepSteering` (call at `:708`) |
| `CaptureObjective.cs:706-707` | `:711-712` | `Animation.Advance` (`anim.Advance(dt, 0)`) |
| `CaptureObjective.cs:457-502` | `:457-482` | `ArmAttack` |
| `LevelSceneArmy.cs:117-128` | `:115-128` | `SyncArmyObjectives` |
| `LevelSceneArmy.cs:165-174` | `:140-181` | `ArmySlotPartVertex` |
| `CaptureObjectiveTests.cs:543-559` | `:543-560` | `Message6DispatchesVariantCommandsBeforeNullModelGuard` |
| `CaptureObjectiveTests.cs:561-629` | `:563-629` | `ConftOutpost_FromRecord_InstallsSlotAndExecutesMessage6PropTick` |
| `CaptureObjective.cs:104-105` (7bcba6b block) | `:113-114` | `ObjectiveChildPart.HandleMessage` message-6 `return 0` |
| `gUpdatePropTick.c:192` (1500-tick own search) | `:195-196` | `gFindTargetEntity` call at `:195`, `self->timer = 1500` at `:196` (`:192` is now the closing brace of the `!self->mode` arm) |

**No contradiction found at this base.** Every cited symbol is present and every cited arm reads as
the entry claims; the only C-side drift is the `gUpdatePropTick.c` line shift tabled above, which
does not change the claimed behaviour (the fixed-target branch at `:182-186` still skips the own
search). The `80d9741` shipped-record census (164 type-0x24 records, no AnmD clip tables, ground
queries equal) was not re-run at this base; it stands as the prior base's evidence.

## Status

### Settlement of the Minor residuals at 80d9741 (task/1221-250, 2026-12-20)

Docs-only settlement of both Minor residuals at base `80d974194737fe251f2778e1af804f1bf99079d3`
(branch `task/1221-250`): no `src/` or `tests/` change, so no mutation witness applies (there is
no code delta to revert); the filtered classes were re-run green at this head (counts below).

- **Item 1 — child message-6 animation step: unreachable with shipped data, code unchanged.**
  Census over every shipped type-0x24 record on the disc (a python re-implementation of
  `MissionEntities.Parse` and the `MisFile` chunk walk over `build/disc/files`, cross-checked by a
  second probe through the production parsers `MissionEntities.Parse` + `MisFile.Models`; both
  probes agree and stay in scratch, uncommitted): 164 records, all in `PA/` (CONFT 32, HK 35,
  JOKE 29, OVMP 39, SLIM 29), with the aRSL Cobj pairs [31,32] x71, [32,33] x57, [32,21] x29,
  [43,44] x7. None of the six models involved (21, 31, 32, 33, 43, 44) carries an AnmD animation
  clip table (`AnimationClips.Count == 0` for every parent and every child model). Retail gates
  the message-6 step on the model's clip-table pointer `model+0x10 != 0`
  (`gHandleType11EntityMessages.c:91-96`); the same pointer is what starts the track at spawn
  (`gInitType11Entity.c:182-184`) and arms the outpost's own track (`gInitObjectFromDef.c:394-396`).
  With no shipped clip table the step can never run, so `ObjectiveChildPart.HandleMessage`
  keeping `return 0` on message 6 (`src/FutureCop.Game/CaptureObjective.cs:113-114`) matches
  retail for every shipped record.
- **Item 2 — capture-point height source: no observed difference on any shipped record.**
  All 164 records carry tACT `+0x34` = 0 (selector -1), `+0x3A` lift = 0 and the `+0x44` slope
  flag clear, so the retail child anchor is exactly `gQuerySurfaceHeight(-1) + 0`
  (`gInitType11Entity.c:153-162`; the `flag & 1` `gGetGroundHeight` branch at `:163-164` is never
  taken). The outpost itself never ground-queries while a child part exists: its y is the child's
  part-0 vertex (`gInitObjectFromDef.c:385-386`; the query at `:388-391` runs only childless).
  Compared the port's `LevelGround.Height(map, x, 0x100000, z)` (`LevelScene.cs:791`, `:1113`)
  against `LevelGround.PlacementHeight(map, x, z, -1) + 0` for all 164 records through the
  production parsers: identical everywhere, 0 differences. Examples: CONFT id 113
  (x 684032, z 1077766) 2560 = 2560; CONFT id 41 (697344, 733190) -11520 = -11520; HK id 113
  (634880, 1428488) 7424 = 7424; OVMP id 41 (1034752, 1048590) -16384 = -16384; the values span
  -19712..+16384 with 37 records at 0. Settled as no observed difference; the two queries can
  still differ in principle (func_80066F78's quadrant filter and ceiling limit against
  func_80067684's absolute highest surface), which is noted here and left unpatched per task.
- **Citations verified** (read-only `/home/kai-luni/git/future-cop-lapd-ps1`):
  `gHandleType11EntityMessages.c:91-96`, `gInitType11Entity.c:139-145,153-164,182-184`,
  `gInitObjectFromDef.c:385-396`, `gQuerySurfaceHeight.c` (mode -1 returns the highest surface).
  Port pins re-checked at this head: `src/FutureCop.Game/CaptureObjective.cs:113-114` (child
  message 6), `LevelScene.cs:791,:1113` (capture-point `LevelGround.Height`).
- **Filtered evidence re-measured at `80d9741`** (`FC_REQUIRE_RETAIL=1`,
  `FC_RETAIL_DISC=<repo>/build/disc/files`, `FUTURECOP_SLUS=<repo>/build/disc/files/SLUS_007.39`,
  built with `-m:1`, then `dotnet test --no-build -m:1 --filter "FullyQualifiedName~<class>"`),
  every class exit 0: CaptureObjectiveTests 0 failed / 46 passed / 0 skipped; OutpostPlacementTests
  0/2/0; Type11AttackKeyTests 0/2/0; EntityUvOffsetTests 0/11/0; TurretFireDeliveryTests 0/1/0;
  LinkedTurretTrackingTests 0/14/0; LevelSceneRasterGoldenTests 0/39/0; PeriodicParticleEmitterTests
  0/71/0.

Re-verified at base `7bcba6b137c1bcf2be8a763082ce01bca64359d2` (branch `task/1219-250`; docs-only
re-verification, no `src/` or `tests/` change).

- **Delivery present and re-pinned at this head.** `CaptureObjective.SpawnPoses`
  (`src/FutureCop.Game/CaptureObjective.cs:435-447`) and the two-pose outpost draw block
  (`src/FutureCop.View/LevelScene.cs:4917-4943`) remain in the tree, and all seven test classes
  named in the prior Status exist and pass under `tests/FutureCop.Assets.Tests/`.
- **Port citations re-pinned against `7bcba6b`.** `CaptureObjective.ChildPart` construction:
  `CaptureObjective.cs:328-333` (`:329`); `CaptureObjective.FromRecord` mode-0x24 branch:
  `CaptureObjective.cs:348-357` (`:355-357`); `CaptureObjective.SpawnPoses`:
  `CaptureObjective.cs:435-447`; `CaptureObjective.TryCapture`: `CaptureObjective.cs:538-596`
  (`TryCapture(CaptureCandidate, out CaptureCandidate?)` at `:546-596`); `LevelScene` outpost draw
  block: `LevelScene.cs:4917-4943`; `LevelGround.Height` in `EnableObjectives`:
  `LevelScene.cs:791` (Csac spawner at `:1113`). The historical reference to the pre-250 draw
  block at `LevelScene.cs:4324-4345` (`88d8dd8^`) remains historical.
- **C citations spot-checked.** Checked read-only in `/home/kai-luni/git/future-cop-lapd-ps1`:
  `gTryCaptureObjective.c:197-212`, `gInitObjectFromDef.c:364-369,385-386,393`,
  `gInitType11Entity.c:139-148,170-180`, `gHandleLinkedPropEntity.c:139-140`,
  `gUpdatePropTick.c:162-197`, `gStepAttackScheduler.c:169-176`, `gFindTargetEntity.c:130`.
- **Code divergence since `b4207f1a` (message 6 and post-capture turning/firing superseded).** Commit
  `bedadc2` landed the type-0x24 prop tick and attack filter update, so `## Implementation` above
  no longer describes the live code on turning, firing, or message 6:
  - `CaptureObjective.TryCapture` (`CaptureObjective.cs:573-578`) writes `Slot.TargetClass06 = 4`,
    `Slot.Value08 = OpposingTeam`, `Mode = 4`, and `Kind = OpposingTeam` (matching
    `gTryCaptureObjective.c:202-206`, which writes `self->unkA6 = 4`, `self->unkDE = 4`,
    `self->unkA8 = self->unkF7 / self->unkF6`, and `self->unkDC = self->unkA8`). Thus only
    neutral outposts (initial tACT class 4 / value 10) stay inert; captured outposts retarget
    the opposing team.
  - `CaptureObjective.HandleMessage` message 6 (`CaptureObjective.cs:671-674`) now runs
    `StepPropTick` (`:682-708`), dispatching `DispatchModelVariantCommands` (opcodes
    `0x29..0x2E`, `:775-799`), `EnemyAttackScheduler.Step` (`:694`), `StepSteering` (`:710-767`),
    and `Animation.Advance` (`:706-707`), armed via `ArmAttack` (`:457-502`) from
    `LevelSceneArmy.SyncArmyObjectives` (`src/FutureCop.View/LevelSceneArmy.cs:117-128`) and
    resolved by `LevelSceneArmy.ArmySlotPartVertex` (`:165-174`).
  - Verified by running `CaptureObjectiveTests` filtered (`exit 0`, Failed 0, Passed 46, Skipped 0),
    including `ConftOutpost_FromRecord_InstallsSlotAndExecutesMessage6PropTick`
    (`CaptureObjectiveTests.cs:561-629`) and `Message6DispatchesVariantCommandsBeforeNullModelGuard`
    (`:543-559`).
- **Witness mutation re-proven at `7bcba6b`.** Reverted the `LevelScene` outpost draw block
  (`src/FutureCop.View/LevelScene.cs:4923-4943`) to the pre-250 unrotated ground-origin draw loop
  and rebuilt `tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj` with
  `--no-incremental -m:1`:
  - `OutpostPlacementTests`: exit `1`, Failed: `1`, Passed: `1`, Skipped: `0` —
    `FutureCop.Assets.Tests.OutpostPlacementTests.ConftOutpost_DrawsThePlatformOnTheChildPartVertex_UnderTheAuthoredYaws`
    failed at `OutpostPlacementTests.cs:170` (`Assert.Contains`).
  - `EntityUvOffsetTests`: exit `1`, Failed: `1`, Passed: `10`, Skipped: `0` —
    `FutureCop.Assets.Tests.EntityUvOffsetTests.ConftOutpostCapture_ThroughAdvanceSoloFrame_ShiftsOutpostAndChildTexturedUvs_AndSoftwareRaster`
    failed at `EntityUvOffsetTests.cs:715` (`Assert.Contains`).
  - Restored via `git checkout -- src/FutureCop.View/LevelScene.cs`; sha256 before mutation and after
    restore match byte-identically:
    `77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6`. Rebuilt with
    `--no-incremental -m:1` and re-ran both filters green (`OutpostPlacementTests` exit `0`, 0/2/0;
    `EntityUvOffsetTests` exit `0`, 0/11/0).
- **Filtered evidence re-measured at `7bcba6b`** (`FC_REQUIRE_RETAIL=1`,
  `FC_RETAIL_DISC=<repo>/build/disc/files`, `FUTURECOP_SLUS=<repo>/build/disc/files/SLUS_007.39`,
  built with `-m:1`, then `dotnet test --no-build -m:1 --filter "FullyQualifiedName~<class>"`):
  - `Type11AttackKeyTests`: exit `0` — Failed: `0`, Passed: `2`, Skipped: `0`
  - `TurretFireDeliveryTests`: exit `0` — Failed: `0`, Passed: `1`, Skipped: `0`
  - `OutpostPlacementTests`: exit `0` — Failed: `0`, Passed: `2`, Skipped: `0`
  - `LinkedTurretTrackingTests`: exit `0` — Failed: `0`, Passed: `14`, Skipped: `0`
  - `EntityUvOffsetTests`: exit `0` — Failed: `0`, Passed: `11`, Skipped: `0`
  - `LevelSceneRasterGoldenTests`: exit `0` — Failed: `0`, Passed: `39`, Skipped: `0`
  - `PeriodicParticleEmitterTests`: exit `0` — Failed: `0`, Passed: `71`, Skipped: `0`
- **Still open at this head.** Human playtest / in-game visual and audible verification of captured
  outpost placement, turning, and firing; full retail Assets and Gpu suites (not run in this
  filtered verification); and the `ObjectiveChildPart` message-6 animation step (`CaptureObjective.cs:104-105`).

### Earlier status at b4207f1a (task/1218-250v)

Re-verified at base `b4207f1a9496e15ad40f157aca92b670111e00ef` (branch `task/1218-250v`; docs-only
re-verification, no src/ or tests/ change).

- **Delivery present at this base.** `CaptureObjective.SpawnPoses`
  (src/FutureCop.Game/CaptureObjective.cs:435) and the two-pose outpost draw block
  (src/FutureCop.View/LevelScene.cs:4917-4943) are in the tree, and all seven test classes named
  above exist in `tests/FutureCop.Assets.Tests/`.
- **Bullet 1 — met, citations re-checked.** Family, record ids, models and C functions are named in
  `## Implementation`. The C citations were spot-checked against the unchanged evidence repo and
  survive: `8002D1A0` = gTryCaptureObjective.c:197-212, `8002C584` = gInitObjectFromDef.c:364-369,
  385-386, 393, `8002DC94` = gInitType11Entity.c:139-148, 170-180, `8002D664` =
  gHandleLinkedPropEntity.c:139-140, gUpdatePropTick.c:183-186, 192, `80060238` =
  gStepAttackScheduler.c:169-176, gFindTargetEntity.c:130. Three port-side line citations went stale
  as the sources grew and are re-pinned here (the sections above keep their original text):
  `CaptureObjective.cs:316-358` (TryCapture) → now `CaptureObjective.cs:538-596`;
  `CaptureObjective.cs:250-255` (ChildPart mode-0x24 branch) → now `FromRecord` at
  `CaptureObjective.cs:348-357`, construction at :329; `LevelScene.cs:698` (capture-point
  `LevelGround.Height`) → now `LevelScene.cs:791` in `EnableObjectives` (second call at :1113). The
  historical citation "pre-250 draw block at `LevelScene.cs:4324-4345` of the base commit" was
  checked against `88d8dd8^` and is accurate as history; the fixed block now lives at
  `LevelScene.cs:4917-4943`.
- **Bullet 2 — re-proven at this base by mutation witness.** Reverting the `LevelScene` outpost draw
  hunk to the pre-250 flat placement (both halves at the record origin, unrotated) and rebuilding
  with `--no-incremental`: `OutpostPlacementTests` exit 1, 1 failed / 1 passed —
  `ConftOutpost_DrawsThePlatformOnTheChildPartVertex_UnderTheAuthoredYaws` red at its first
  platform-triangle `Assert.Contains` (OutpostPlacementTests.cs:170); `EntityUvOffsetTests` exit 1,
  1 failed / 10 passed — `ConftOutpostCapture_ThroughAdvanceSoloFrame_...` red, exactly the claimed
  11/11 → 10/11. Restored via `git checkout`; the sha256 of `src/FutureCop.View/LevelScene.cs`
  before the mutation and after the restore are byte-identical:
  `77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6` both times. After `touch` and
  a `--no-incremental` rebuild both classes returned to green (counts below). The turning and firing
  halves remain the retail-inert outcome, pinned as C evidence plus the shipped-data census in
  `OutpostPlacementTests.ConftOutpost_ShippedDataHasNothingToTurnToOrFireAt` (data coverage, not
  executed behaviour).
- **Filtered evidence re-measured at this head** (`FC_REQUIRE_RETAIL=1`
  `FC_RETAIL_DISC=<repo>/build/disc/files` `FUTURECOP_SLUS=<repo>/build/disc/files/SLUS_007.39`;
  csproj built with `-m:1`, then `dotnet test --no-build -m:1 --filter
  FullyQualifiedName~<class>`), every class exit 0: Type11AttackKeyTests 0 failed / 2 passed / 0
  skipped; TurretFireDeliveryTests 0/1/0; OutpostPlacementTests 0/2/0; LinkedTurretTrackingTests
  0/14/0; EntityUvOffsetTests 0/11/0; LevelSceneRasterGoldenTests 0/39/0; PeriodicParticleEmitterTests
  0/71/0. These filtered runs include the re-pinned raster pins (the OVMP orbit frame-0 hashes and
  the `PeriodicParticleEmitterTests` control digest).
- **Bullet 3 — not re-verified at this base.** The full retail Assets and Gpu suites were not run in
  this re-verification (filtered classes only, per task); the 4995/144 counts in the previous Status
  date from the old head `task/1216-250` and are unverified here.

## Open

- **Playtest and visual/audible checks (Kai) — the only remaining behavioural criterion.** No human
  has confirmed in-game at `408f4a3` that a captured CONFT outpost draws with its platform atop the
  shaft instead of at ground level, and turns and fires against the opposing team with audible shot
  cues after capture.
- **Full retail suites.** Acceptance bullet 3 (full retail Assets and Gpu suites) was not run in
  this filtered docs-only re-verification; the filtered counts in the Status block above are the
  evidence at this base.
- **Superseded claims from `b4207f1a`.** The prior Open claim that message 6 for type 0x24
  (command queue opcodes `0x29..0x2D`, later acquisition) is unported and that captured outposts
  are retail-inert is superseded by `CaptureObjective.cs:578-581,671-713,775-802` and
  `LevelSceneArmy.cs:115-128,140-181` (covered by `CaptureObjectiveTests.cs:543-629`).
- **Minor residuals — settled at `80d9741` (2026-12-20), see the Status block below.** The child
  message-6 animation step (`ObjectiveChildPart.HandleMessage`,
  `src/FutureCop.Game/CaptureObjective.cs:113-114`) is unreachable with shipped data: no shipped
  outpost model carries an animation clip table, the retail gate of
  `gHandleType11EntityMessages.c:91-96`. The capture-point ground query (`LevelGround.Height`,
  `LevelScene.cs:791`, `:1113`) equalled retail `gQuerySurfaceHeight(-1) + lift` for all 164 shipped
  type-0x24 records at `80d9741` (0 differences; the census was not re-run at `408f4a3`), so no
  observed difference remains.
