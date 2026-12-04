## Problem

The port's existing texture animation tests cover reverse looping (type 1), but not the forward wrap, ping-pong turns or disabled entries in the same stepper.

## Evidence

- C: `src/game/gpu-2d-hud/gStepAnimations.c:65-173` (`func_800136C8`) advances the timer/frame on expiry. Type 0 wraps, type 2 changes direction at its endpoints, and flag 4 returns the entry unchanged. `tests/host/leaf_systems_harness.c:210` (`@leaf 800136C8`) pins these transitions and the no-copy case before timer expiry.
- Port: `src/FutureCop.Assets/TextureAnimation.cs:64-99` implements these branches in `TextureAnimationState.Advance`; `src/FutureCop.View/LevelScene.cs:973` advances the set on the production tick. `git grep -nE 'TextureAnimationState|TextureAnimationSet|gStepAnimations' -- tests` finds the two type-1 constructors in `tests/FutureCop.Assets.Tests/MechLightAnimationTests.cs:108-109`. The existing mech-light scene and raster tests remain prior coverage; they do not pin these state transitions.

## Task

Add the C-backed cases for the implemented forward, ping-pong and disabled paths. Do not expand the task to the unported random or sine modes or assume they occur in shipped archives.

## Acceptance

- Test type-0 reload and wrap, both type-2 endpoint reversals and the next step after each reversal, no change before expiry, and no frame or timer change under flag 4. Name `func_800136C8` and use the original vectors where they map to the port state.
- Demonstrate a test failure when a ping-pong reversal or the skip guard is removed; keep the mech-light regressions passing.
