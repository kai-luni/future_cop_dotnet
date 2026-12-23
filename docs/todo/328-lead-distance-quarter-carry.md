## Problem

Quartering the two smaller distance components separately can end lead prediction one march early. The existing direct distance examples use lower components divisible by four; even the solver vectors can keep the same exit when the distance changes by one.

## Evidence

- PS1 `76bbd148`: `tests/host/leaf_extra_harness.c:186-200` (`@leaf 8001A4E8`, `gApproximateDistance3` / `func_8001A4E8`) checks dominant axes and symmetry. `src/game/utilities/gApproximateDistance3.c:40-63` adds the two smaller magnitudes **before** shifting. `src/game/gameplay-ai/gSolveLeadDirection.c:67-103` compares after each march, then subtracts half a step and normalizes.
- Port `b0779b5a`: `src/FutureCop.Game/EnemyWeaponFire.cs:116` and `src/FutureCop.View/LevelWeapons.cs:1027` use `src/FutureCop.Game/LeadDirectionSolver.cs:25-52`, which calls `ShotMotion.cs:66-83`. This is not `CaptureObjective.OctagonalDistance` or a rocket-dispatch change.
- `git grep -nE 'ShotMotion\.OctagonalDistance\(' -- tests` finds only `tests/FutureCop.Assets.Tests/ShotMotionTests.cs:85-87,89-90,92,94`. `LeadDirectionSolverTests.cs:13-23` also checks final aim. Comparing the C distance with separate shifts at each march of `tests/golden/lead-direction.vectors:18-33` changed no exit in those 16 rows. `git grep -nE '1, -3, 64|1, -2, 64|0 -3 64 1 0 0 1024|0 -2 64 1 0 0 1024' -- tests/FutureCop.Assets.Tests tests/golden/lead-direction.vectors` returns no matches.

## Task

Add a paired distance and solver regression. Use `tests/host/lead-direction/lead_direction_test.sh --emit` with input-only rows, then replay the shared vectors in both languages. Its lines 12,48-49 expect address filenames: supply a scratch `DECOMP` with `include`, `tests`, `.toolchain` and the six `src/game/<address>.c` links resolved by the reference `tests/host/unit_path.sh`; set `OUT` outside the reference checkout.

## Acceptance

- Set target `(0,0,0)`, step `1`, limit `512`, direction `(1,0,0)`, scale `1024`. Starting at `(0,-3,64)` gives first point `(1,-3,64)`, distance `65` versus travel `64`, so a second march is required. Starting at `(0,-2,64)` gives distance `64` and stops on equality.
- Assert both distances and all final aim words. The unchanged C solver under QEMU emitted `(2047,-3071,65504)` and `(1023,-2047,65504)` respectively. Keep the existing vectors and run `leaf_extra_test.sh` as well.
- Replacing `((y + z) >> 2)` with `(y >> 2) + (z >> 2)` must fail the carry case while the equality control stays green. Restore byte-for-byte and rebuild green.
