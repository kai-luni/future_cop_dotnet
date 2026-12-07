## Problem

The audio and moving-platform ports each implement PS1 two-component rotation. Existing tests observe a platform quarter-turn and pan after output quantization, but do not pin the two raw components for a fractional-angle case that distinguishes shifting each product from shifting the combined sum.

## Evidence

- C: `src/game/utilities/gRotateVector2Q16.c:34-60` (`func_8001A578`) shifts each signed product by 16 before addition/subtraction. `tests/host/leaf_century_d_harness.c:151-188` (`@leaf 8001A578`) checks cardinal angles and a repeatability case. It does not supply exact fractional-angle vectors.
- .NET: `src/FutureCop.Audio/SpatialSound.cs:47-53,105-110` implements and uses `RotateVector2Q16`; `src/FutureCop.Game/Mech/MechPlatform.cs:58,77-85` uses a separate `Rotate2`. `git grep -nE 'RotateVector2Q16\(|MechPlatform\.Rotate2\(' -- tests` is empty. The indirect checks are `tests/FutureCop.Assets.Tests/PositionalWorldSoundTests.cs:144-155` and `tests/FutureCop.Assets.Tests/MechHoverFormPlatformTests.cs:91-95`. Todo 85's positional sound work remains separate.

## Task

Run the original routine with the retail trigonometry table to obtain at least one signed noncardinal rounding case, then use the same verified vectors for both .NET rotation methods. Do not derive expected values from either port.

## Acceptance

- Assert both raw output components for the cardinal cases using each implementation's actual table convention, and for signed fractional cases whose expected values come from the original routine. Account for any endpoint differences between the C host table and retail data rather than copying the host constants unverified.
- A mutation that combines products before shifting fails at least one case. Keep the existing platform and pan tests green and cite `func_8001A578`.
