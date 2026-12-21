## Problem

Folding the ground plane first instead of X and Y first can reverse a spawn-range decision. A single-axis check or a horizontal diagonal does not establish the order for three nonzero components.

## Evidence

- PS1 `tests/host/leaf_century_d_harness.c:89-101` (`@leaf 8001A100`, `gVectorLength3D`) includes a composed (6,8,10) case. `src/game/utilities/gVectorLength3D.c:38-45` applies `func_8001A074` to X/Y then combines the result with Z. `src/game/gameplay-ai/gSpawnObjectFromTable.c:299-308` checks the resulting distance against `0x1FFFF` when flag bits masked by 5 are clear.
- `src/FutureCop.Game/Mech/MechMath.cs:87-88` feeds `src/FutureCop.Game/SpawnTableFactory.cs:76,233-238,260-261,270,276-277,332`. `tests/FutureCop.Assets.Tests/FixedPointLeafParityTests.cs:66-72` isolates axes; `tests/FutureCop.Assets.Tests/DeferredSpawnStreamingTests.cs:199` pins a horizontal diagonal. `git grep -nE '131037|132107' -- tests` exits 1.

## Task

Add an asset-free permutation test for the production length and DistanceGatePasses. Link the original `func_8001A100` with the actual `func_8001A074` object under QEMU. Use one ground anchor `(0,0)` and zero cell flags so the production gate cannot bypass the comparison. No archive or spawn-row changes.

## Acceptance

- `(55200,73600,92000)` and `(73600,55200,92000)` must each give 131037 and pass. `(92000,73600,55200)` must give 132107 and fail. Assert both the QEMU length and the gate result for each position.
- Folding X/Z first must break the permutation test. Restore the original order and rerun with existing spawn-range tests.

## Open

- Package integration, full Retail and asset-free CI verification, independent review and board closure remain lead-owned.

## Status (2026-12-21, base 470ad4388dfb1b0bcfe145d874d9809ee21c8a4f, task/1224-321)

- Added asset-free theories asserting all three original lengths and production distance-gate decisions with one (0,0) ground anchor and zero flags. `gVectorLength3D.c:38-45` folds X/Y then Z; `gApproximateLength2.c:33-58` is its real dependee; `gSpawnObjectFromTable.c:299-308` applies the inclusive `0x1FFFF` gate. Separate original objects linked under QEMU yielded 131037/pass, 131037/pass, 132107/fail (six checks, exit 0). No digest moved.
- Forced non-incremental build succeeded. Retail-env filtered results (failed/passed/skipped, exit 0): FixedPointLeafParityTests 0/44/0; DeferredSpawnStreamingTests 0/8/0; MechHoverFormPlatformTests 0/17/0; HoverQuartileLatchTests 0/16/0; CellEventConsumptionTests 0/9/0. Asset-free scratch copy: new theories 0/6/0, exit 0.
- X/Z-first mutation, non-incremental rebuild: new theories 5/1/0, exit 1; restored and rebuilt: 0/6/0, exit 0. Production MechMath.cs SHA-256 before/after restoration: `d663a30ec7ce48ca4e7c46eb648503db7506b8e0325b130a223164f5a30dcfd3` / `d663a30ec7ce48ca4e7c46eb648503db7506b8e0325b130a223164f5a30dcfd3`.
