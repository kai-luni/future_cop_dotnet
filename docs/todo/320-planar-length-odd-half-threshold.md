## Problem

The two branches of the planar approximation agree at (100,50). That equality example cannot reject an inclusive comparison. For an odd major axis the wrong branch can lose one unit, and the game and sound copies can drift independently.

## Evidence

- PS1 `tests/host/leaf_extra_harness.c:171-180` (`@leaf 8001A074`, `gApproximateLength2`) expects 112 for both (100,50) and (100,51). `src/game/utilities/gApproximateLength2.c:33-59` sorts magnitudes and branches only if `(a >> 1) < b`. `src/game/platform/gComputeSpatialSoundAttenuation.c:101` calls it.
- `src/FutureCop.Game/Mech/MechMath.cs:68-84` serves `src/FutureCop.View/RadarMarkers.cs:288`; `src/FutureCop.Audio/SpatialSound.cs:27,35,87` has its own comparison. `tests/FutureCop.Assets.Tests/FixedPointLeafParityTests.cs:53-64` transfers the eight leaf cases; `tests/FutureCop.Assets.Tests/PositionalWorldSoundTests.cs:101-105` includes signs and axes. `git grep -nE '101, 50, 113' -- tests` exits 1.

## Task

Add an asset-free theory calling both production ApproxLength2 implementations against the same original `func_8001A074` QEMU outputs. Do not use one copy as the oracle for the other.

## Acceptance

- Require 113 for each of `(101,50)`, `(-50,101)` and `(-51,101)` in both copies. Retain the original even boundary cases.
- Changing `<` to `<=` in either copy separately must fail the odd equality case (112 instead of 113). Restore both comparisons and rerun.
