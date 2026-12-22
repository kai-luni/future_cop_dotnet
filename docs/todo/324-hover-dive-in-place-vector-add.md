## Problem

`AddScaled_AliasingAllowed` allocates a fresh result. It cannot catch a destination clear that destroys the input when a falling flyer updates its acceleration, velocity and position in place.

## Evidence

- PS1 `76bbd148`: `tests/host/leaf_follow_b_harness.c:137-159` (`@leaf 8001ACA4`, `gVectorAddScaled` / `func_8001ACA4`) passes `av` as both base and output. `src/game/utilities/gVectorAddScaled.c:34-69` reads each base word before storing the sum. `src/game/gameplay-ai/gHandleTumblingFlyer.c:74-91` enters state 3; `gUpdateHoverEnemy.c:247-249,278-289` chains three aliased calls while airborne, with one random draw after the first.
- Port `b0779b5a`: `src/FutureCop.View/LevelSceneSkyCaptain.cs:766-770,1126` reaches `src/FutureCop.Game/HoverEnemyTick.cs:34-48,69-71,158-163,188-194,348-349`. The destination overload is `src/FutureCop.Game/EnemyMath.cs:15-19`; lines 22-26 allocate instead.
- `git grep -nE 'EnemyMath\.AddScaled\(' -- tests` finds only `tests/FutureCop.Assets.Tests/EnemyMathTests.cs:17,26,36`, all `out var result`. `UnitHitAndDeathAnimationTests.cs:87-117` checks the dive, clip and retirement, not the three intermediate vectors. `ShotMotion.cs:34` is a separate integrator.

## Task

Test the actual destination overload and one airborne `HoverEnemyTick.Tick` in a dedicated hover regression. Use `EnterDeathTumble` to produce the initial vectors, not a pre-filled post-tick state. Leave projectile motion alone.

## Acceptance

- Replay the C alias case: base and destination are the same `[1,2,3]` array, direction is three `0x10000` words, scale is `1`. The original array becomes `[2,3,4]`; direction is unchanged. Keep a distinct-output control.
- For a live type `0x25` above ground, start with `Dir=(0x10000,0,0)`, `F4=0x2000`, three entry draws of `0x800`. Confirm `DC.x=8192` on entry. With `dt=4` and next draw `3`, assert state 3, `E8.x=-128`, `DC.x=8190` and X displacement `127`, in that order of dependence. Check against the original calls, not the helper under test.
- Run `leaf_follow_b_test.sh`. Clearing the destination before reading the base must fail the new test; restore byte-for-byte, rebuild and pass.
