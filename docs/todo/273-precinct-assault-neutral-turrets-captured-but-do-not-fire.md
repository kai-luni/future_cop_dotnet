Status: OPEN — pkg 1227 delivered nothing for this entry (blocked: no divergence proven; needs the playtest details — save record/cell, claim team, captured towers, target); the Open items below stay open.

## Status (pkg 1227)

No pkg 1227 branch or commit exists for this entry. Blocked: no divergence proven; the entry needs
the playtest details (save record/cell, claim team, captured towers, target) before the firing path
of the captured type-0x24 outpost can be re-checked against the C.

## Problem

In Precinct Assault neutral turrets can now be taken over, but they do not shoot. Kai's playtest of
package 1216 (PR #72), 2026-12-15: "neutral turrets can now be taken over in precint assault, but
they dont shoot".

This is the object family of the captured-tower symptom (captured type-0x24 outposts), whose look fix is in package
1216. The report is about the firing half: the captured-tower report concluded that firing is retail-inert for this
family, and this playtest is the evidence that the question is still open - the earlier conclusion
may have missed the trigger, the target class or the family Kai captured.

## Evidence

- Report above. Which tower (record id, cell), position relative to which enemy (ground unit,
  turret, Sky Captain), after which capture claim and whether the tower was ever seen firing are
  not recorded yet.
- The captured-tower firing conclusion: `obj+0xA0` is installed from tACT `+0x24` unconditionally
  (`8002C584.c:393`, func_80060668): key 3, flag word `0x0206`, search mode 3, target class 4,
  filter value 10, range word `0x1800`, cone words `0x1000`, retry rate `0x20`. Class 4 compares the
  candidate team byte `+0x18` against the value (`gFindTargetEntity.c:131`: `if (o->unk18 != val)
  continue`, case label at `:130`); capture writes team 1 or 2 (`gTryCaptureObjective.c:197-200`),
  so with value 10
  nothing matches. The captured-tower report records that as no fire in retail, but only for the neutral spawn state
  and that filter value; the filter value, the slot fields and the search modes of a claimed tower
  were not re-checked after capture.
- Capture path: only type 0x24 calls `gTryCaptureObjective` (message 10 of func_8002D664,
  `gTryCaptureObjective.c:112`); the type-8 Csac turrets and the other linked-prop types are not
  capturable in the C. Port entry points: `CaptureObjective.TryCapture`
  (`CaptureObjective.cs:546-596`, slot-filter writes `:578-579`),
  `LevelScenePlayerCapture.AdvancePlayerCapture` (`LevelScenePlayerCapture.cs:22-44`), the attack
  slot install in `EntityLifecycle` / the prop tick (`gUpdatePropTick`), and the firing
  scheduler/fire path the type-0x24 tick feeds.
- The capture is proximity-based (`gTryCaptureObjective.c:153-195`), so the tower claimed is the
  one the player's mech stood next to; the report does not say whether the player was team 1 or 2
  (claim mode 1 or 2) or where an enemy stood.

## Task

1. Pin the report: record id, cell, claim mode/team, which towers Kai captured, whether a target
   was in range at any point, and what "shoot" was expected to hit.
2. Re-check the firing path of the *captured* type-0x24 outpost against the C: the `+0xA0` slot
   fields after capture, the scheduler gates (`80060238.c:169-176`), the timeline that raises
   `+0x22`, the class-4 filter value and what `+0x18` of the candidates is at that moment, and
   whether any other family of the captured tower pair (child part type-0x11, the outpost
   platform) carries its own attack slot. Fix a proven divergence on the production path.
3. If retail really never fires for any captured tower family (C evidence for the shipped CONFT
   records), record that and close this todo with the evidence, or name the missing trigger the
   playtest would need.

## Acceptance

- The captured tower family and record ids are named with the C evidence for its capture, attack
  slot and search filter, or the family is proven to have no firing path in retail.
- A proven firing divergence is fixed with a production-path regression that is red without the fix
  and green after restoring the file byte-identically.
- The full retail Assets and Gpu suites pass; no golden changes unless the fix moves drawn pixels,
  and then re-derived and explained.

## Implementation

Ported the missing `gInitObjectFromDef` (`8002C584.c:357-405`), `gTryCaptureObjective`
(`8002D1A0.c:202-206`), and `gHandleLinkedPropEntity` case 6 -> `gUpdatePropTick`
(`8002D664.c:139-140` -> `8002CC30.c:162-299`) path for type-0x24 outposts on branch
`task/1219-273`, correcting the earlier `task/1217-273` analysis below.

- **Correction to `task/1217-273` (`+0xA6`/`+0xA8` are inside the `+0xA0` slot).** The earlier
  entry recorded that `gTryCaptureObjective` writes `self->unkA6 = 4` and `self->unkA8 = opposing
  team` (`8002D1A0.c:202-206`, `asm/us/main.s:35005-35021`), but stated those offsets fell outside
  `obj+0xA0..+0xC7`. In PS1 memory `obj+0xA0` is the `0x28`-byte `AttackSlot` (`Func80060238Obj`,
  `80060668.c:27-45`), so `obj+0xA6` (`slot+0x06`) IS `TargetClass06` and `obj+0xA8` (`slot+0x08`)
  IS `Value08`. Thus:
  - **Uncaptured (`CaptureMode == 0`)**: `Slot.Value08 == 10` from `tACT +0x24` (`8002C584.c:393 ->
    80060668.c:90`), so the neutral outpost acquires nothing and stays inert.
  - **Captured (`CaptureMode == 1` or `2`)**: `gTryCaptureObjective` overwrites `Slot.TargetClass06`
    (`obj+0xA6`) to `4` and `Slot.Value08` (`obj+0xA8`) to the opposing team (`2` for mode 1, `1`
    for mode 2), plus `Mode` (`obj+0xDE`) = `4` and `Kind` (`obj+0xDC`) = opposing team, and clears
    bit 0 of `Flags` (`+0x24`, `:212`). On subsequent message-6 ticks (`gUpdatePropTick`), the
    outpost acquires opposing-team targets in range (`0x1800 << 4`, mode 3 LOS) once the `601`-tick
    retry timer expires, turns toward `Slot.Target18` (`obj+0xB8`) at `dt * 11` (fixed-target flag
    `0x10` in `PropFlags = 0x19`), and fires key-3 direct bolts once within the `0x0206` facing
    cone (`0xEC82` dot threshold).
- **Port sites (`CaptureObjective.cs`, `LevelSceneArmy.cs`).**
  - `CaptureObjective.FromRecord` reads `Group` (`+0x1D`), `PropFlags` (`+0x40` -> `0x19`), `Speed`
    (`11`), `Range` (`0x1800`), `Mode` (`4`), `Kind` (`1`), `Heading`/`Yaw` (`+0x38`), and the
    `tACT +0x24` `AttackDescriptorConfig` (`8002C584.c:357-405`). Implements
    `IEntityCommandTarget` for the `+0x0C` queue.
  - `CaptureObjective.ArmAttack` (`8002C584.c:385-398`) installs `Slot` (`EnemyAttackScheduler.InitSlot`),
    places `Pose` on the child's part-0 vertex, computes `ReferenceVertex` (`+0x5C`), and creates
    the `EnemyEntity` owner in `EnemyWorld`. `LevelSceneArmy.EnableArmyAttackWorld` /
    `SyncArmyObjectives` arms initial and respawned outposts, and `LevelSceneArmy.ArmySlotPartVertex`
    resolves part-vertex muzzles (`8005F6E8.c:191`).
  - `CaptureObjective.TryCapture` writes `Slot.TargetClass06 = 4`, `Slot.Value08 = OpposingTeam`,
    `Mode = 4`, `Kind = OpposingTeam` (`8002D1A0.c:202-206`) and syncs `Team18`/`FlagWord24`.
  - `CaptureObjective.HandleMessage` case 6 executes `StepPropTick` (`gUpdatePropTick`,
    `8002D664.c:139-140 -> 8002CC30.c:162-299`): `+0x0C` variant dispatch (`:170`), null-model
    guard (`:171`), `EnemyAttackScheduler.Step` (`:172`), spin/steering and matrix/+0x5C rebuild
    (`:173-292`), and animation advance (`:293-297`). Case 5 clears `AttackOwner.Id = 0`.
- **Shipped record census (preserved from `task/1217-273`).** 32 `Csac` records in `PA/CONFT.MIS`
  (164 total across all five PA missions), all with `tACT +0x24` descriptor `03 00 | 06 02 | 03 | 04 |
  0A 00 | 00 10 | 00 10 | 00 18 | 20 00` (key 3, definition 4, flags `0x0206`, mode 3, class 4,
  neutral value `10`, range `0x1800`, reload `601`) and `tACT +0x40 = 0x07` (`PropFlags = 0x19`).
- **Tests and mutation proof (`ConftPlayerCaptureTests`, `CaptureObjectiveTests`).**
  - `ConftPlayerCaptureTests.NeutralOutpostStaysInert_ItsShippedClassFourFilterNamesTeamTen`:
    pins the shipped census, headless scheduler (`Value08 == 10` inert vs `2` acquires), and live
    `AdvanceSoloFrame` scene with uncaptured outpost 113 over 150 frames (past the 601-tick retry)
    keeping `Slot.Target18 == null`, `Yaw == Heading`, and `ShotCount == 0`.
  - `ConftPlayerCaptureTests.CapturedOutpost_OverwritesSlotFilterToOpposingTeam_SteersAndFiresThroughMessage6`:
    claims outpost 113 via `PadButtons.L1` in `AdvanceSoloFrame` (`Slot.TargetClass06 == 4`,
    `Slot.Value08 == 2`), and with the Sky Captain's team-2 drone in range proves acquisition,
    yaw steering, key-3 shot spawn, and drone health damage (`< 750`).
  - `CaptureObjectiveTests`: adds `TryCaptureWritesAttackSlotFilterAtA6AndA8` (modes 1 and 2),
    `Message6DispatchesVariantCommandsBeforeNullModelGuard`, and
    `ConftOutpost_FromRecord_InstallsSlotAndExecutesMessage6PropTick`.
  - **Mutation proof** (filtered `ConftPlayerCaptureTests|CaptureObjectiveTests`, 58 tests):
    1. Disabling `HandleMessage` case 6 (`return 0;` without `StepPropTick`): **4 failed / 54 passed / 0 skipped** (exit 1).
    2. Disabling `Slot.TargetClass06 = 4` / `Slot.Value08 = OpposingTeam` writes in `TryCapture`: **4 failed / 54 passed / 0 skipped** (exit 1).
    3. Restored `src/FutureCop.Game/CaptureObjective.cs` byte-identically (`sha256sum`
       `e85f856b54d2370a5e735c16aaf26675865456c936cc85d446055b0520b7cbf3`), rebuilt without
       `--no-build`: **0 failed / 58 passed / 0 skipped** (exit 0).

## Status (2026-12-20)

Docs-only re-verification at base `87727b4efbb3f2eccd36a5d46d38321bb657c2e1` (branch
`task/1220-273`). Delivery confirmed at this base: every cited symbol exists and the per-class
counts match the 2026-12-18 measurements exactly; no contradicting evidence.

Measured filtered runs (retail env `FC_REQUIRE_RETAIL=1`, disc at `build/disc/files`,
`FUTURECOP_SLUS=build/disc/files/SLUS_007.39`):

- `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1`: exit 0, 0 errors.
- `--filter "FullyQualifiedName~ConftPlayerCaptureTests"`: exit 0, Failed 0 / Passed 12 / Skipped 0.
- `--filter "FullyQualifiedName~CaptureObjectiveTests"`: exit 0, Failed 0 / Passed 46 / Skipped 0.

Witness mutation (the one quoted in Implementation: disabling the `Slot.TargetClass06 = 4` /
`Slot.Value08 = OpposingTeam` writes in `TryCapture`, `CaptureObjective.cs:578-579`):

- Forced `dotnet build ... -m:1 --no-incremental`: exit 0, 0 errors; combined filter
  `ConftPlayerCaptureTests|CaptureObjectiveTests`: **Failed 4 / Passed 54 / Skipped 0, exit 1** -
  reproduces the claimed red count exactly. Failing tests:
  `CaptureObjectiveTests.TryCaptureWritesAttackSlotFilterAtA6AndA8` (both `claimantTeam` cases),
  `CaptureObjectiveTests.ConftOutpost_FromRecord_InstallsSlotAndExecutesMessage6PropTick`,
  `ConftPlayerCaptureTests.CapturedOutpost_OverwritesSlotFilterToOpposingTeam_SteersAndFiresThroughMessage6`.
- Restored via `git checkout --`; sha256 before/after both
  `e85f856b54d2370a5e735c16aaf26675865456c936cc85d446055b0520b7cbf3` (equal); forced
  `--no-incremental` rebuild exit 0; combined filtered rerun: **Failed 0 / Passed 58 / Skipped 0,
  exit 0**. `src/` and `tests/` byte-identical to base at commit time.

Re-pinned citations at this head (port files):

- Confirmed unchanged: `CaptureObjective.TryCapture` `:538`/`:546-596` (writes `:578-579`),
  `ArmAttack` `:457-482`, `HandleMessage` `:643` with the case-6 `StepPropTick` call `:673` and
  `StepPropTick` `:682-713` (`src/FutureCop.Game/CaptureObjective.cs`);
  `LevelScenePlayerCapture.AdvancePlayerCapture` `:22-44`
  (`src/FutureCop.View/LevelScenePlayerCapture.cs`); `LevelSceneArmy.EnableArmyAttackWorld` `:55`,
  `SyncArmyObjectives` `:115`, `ArmySlotPartVertex` `:140` (`src/FutureCop.View/LevelSceneArmy.cs`);
  test classes `ConftPlayerCaptureTests` (`tests/FutureCop.Assets.Tests/ConftPlayerCaptureTests.cs:9`)
  and `CaptureObjectiveTests` (`tests/FutureCop.Assets.Tests/CaptureObjectiveTests.cs:13`), all five
  cited test methods present.
- Corrected drift: Evidence cited `CaptureObjective.TryCapture` at `CaptureObjective.cs:363-395`;
  re-pinned to `:546-596` (writes `:578-579`).

C spot-check (read-only, `/home/kai-luni/git/future-cop-lapd-ps1` at `76bbd14`): the
`gTryCaptureObjective.c` citations hold (`:112` message-10 caller, `:153-195` proximity, `:197-200`
team/mode writes, `:202-206` slot writes, `:212` flag clear). Corrected drift: the class-4 compare
statement `if (o->unk18 != val) continue` sits at `gFindTargetEntity.c:131` (case label at `:130`),
not `:130` as Evidence cited. The address-named C files were since renamed in the PS1 repo
(`8002C584.c` -> `src/game/boot-frontend/gInitObjectFromDef.c`, `8002D664.c` ->
`src/game/gameplay-ai/gHandleLinkedPropEntity.c`) with content and cited statement lines unchanged
(slot install still at `:393`; case 6 -> `gUpdatePropTick` still at `:139-140`); the address-based
citation style is kept per repo convention.

Stays open: Kai's in-game playtest; the full retail Assets and Gpu suites were not run in this
pass (filtered classes only, per the orchestrator's split); no audible or visual in-game claim.

## Status (2026-12-18)

Docs-only re-verification at base `57aec567601781c6632155bc98def38c4e918e5c` (branch
`task/1222-273v`). Delivery confirmed at this base (`git grep`): all cited symbols exist.

- `CaptureObjective.TryCapture` (`src/FutureCop.Game/CaptureObjective.cs:538`/`:546`, slot-filter
  writes at `:578-579`), `ArmAttack` (`:457`), `HandleMessage` case 6 -> `StepPropTick` (`:673`,
  `:682`); `LevelScenePlayerCapture.AdvancePlayerCapture`
  (`src/FutureCop.View/LevelScenePlayerCapture.cs:22`); `LevelSceneArmy.EnableArmyAttackWorld`
  (`:55`), `SyncArmyObjectives` (`:115`), `ArmySlotPartVertex` (`:140`) in
  `src/FutureCop.View/LevelSceneArmy.cs`.
- Test classes `ConftPlayerCaptureTests` (`tests/FutureCop.Assets.Tests/ConftPlayerCaptureTests.cs:9`)
  and `CaptureObjectiveTests` (`tests/FutureCop.Assets.Tests/CaptureObjectiveTests.cs:13`), with all
  five cited test methods present.
- Re-pinned stale citation: Evidence cites `CaptureObjective.TryCapture` at
  `CaptureObjective.cs:363-395`; at this base it lives at `:538-579` (writes `:578-579`) and
  `ArmAttack` at `:457`. `LevelScenePlayerCapture.cs:22-44` is still accurate.

Measured filtered runs (retail env `FC_REQUIRE_RETAIL=1`, disc at `build/disc/files`):

- `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1`: exit 0, 0 errors.
- `--filter "FullyQualifiedName~ConftPlayerCaptureTests"`: exit 0, Failed 0 / Passed 12 / Skipped 0.
- `--filter "FullyQualifiedName~CaptureObjectiveTests"`: exit 0, Failed 0 / Passed 46 / Skipped 0.

Witness mutation (the one quoted in Implementation: disabling the `Slot.TargetClass06 = 4` /
`Slot.Value08 = OpposingTeam` writes in `TryCapture`, `CaptureObjective.cs:578-579`):

- Forced `dotnet build ... -m:1 --no-incremental`: exit 0; combined filter
  `ConftPlayerCaptureTests|CaptureObjectiveTests`: **Failed 4 / Passed 54 / Skipped 0, exit 1** -
  reproduces the claimed red count exactly.
- Restored via `git checkout --`; sha256 before/after both
  `e85f856b54d2370a5e735c16aaf26675865456c936cc85d446055b0520b7cbf3` (equal); `touch` plus forced
  `--no-incremental` rebuild exit 0; combined filtered rerun: **Failed 0 / Passed 58 / Skipped 0,
  exit 0**. `src/` and `tests/` byte-identical to base at commit time.

No contradicting evidence: every count measured here matches the older claims. The older Status
line "targeted outpost/capture filter: 98 passed" was not re-measured in this pass (only the
filtered classes the todo names were run).

## Status

Code and production-path regressions implemented on branch `task/1219-273`; kept open for Kai's
in-game playtest verification.

- `gInitObjectFromDef` (`+0xA0` slot + prop state), `gTryCaptureObjective` (`+0xA6`/`+0xA8` filter
  overwrite to `4` / `OpposingTeam`), and `gHandleLinkedPropEntity` case 6 (`gUpdatePropTick`) are
  ported and wired on the production `LevelScene` path.
- Filtered regression suite (`ConftPlayerCaptureTests|CaptureObjectiveTests`): 58 passed / 0 failed /
  0 skipped (exit 0); targeted outpost/capture filter: 98 passed / 0 failed / 0 skipped (exit 0).

## Open

- Kai's in-game playtest re-test (not observed in this re-verification): verify in Precinct
  Assault that taking over a neutral turret now causes it to turn and shoot at opposing-team
  units (while uncaptured neutral turrets remain inert).
- Acceptance item "the full retail Assets and Gpu suites pass" remains unverified here: this pass
  ran the filtered classes the todo names only, per the orchestrator's split; the full suites
  were not run.
- No audible or visual in-game claim is made; none was observed.
