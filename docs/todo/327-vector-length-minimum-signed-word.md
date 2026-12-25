## Problem

`EnemyMath.ApproxVectorLength` throws on `int.MinValue` in any component. The PS1 negation wraps and the routine returns a signed word. This is a reproducible arithmetic boundary, not a claim that a shipped level places a sound source that far away.

## Evidence

- PS1 `76bbd148`: `tests/host/leaf_extra_harness.c:152-165` (`@leaf 80019F54`, `gApproxVectorLength` / `func_80019F54`) covers negative inputs and axis ordering, not the minimum word. `src/game/utilities/gApproxVectorLength.c:37-60` negates, compares and shifts. The retail listing `asm/us/main.s:12098-12133` uses `negu` at `80019F64/80019F78/80019F8C`, signed `slt`, `addu` and `sra`. This fixes the overflow semantics independently of host C defaults.
- `src/game/gameplay-ai/gSpawnObjectFromTable.c:424-431,457-469` passes an anchor-minus-player vector to that leaf and compares its signed return with `0x1FFFF`. Port `b0779b5a`: `src/FutureCop.View/LevelScene.cs:383` calls `src/FutureCop.Game/SpawnCreationSound.cs:66-81,95-107`; its subtraction wraps but `EnemyMath.cs:60-68` calls `Math.Abs(int)` three times.
- `git grep -nE 'EnemyMath\.ApproxVectorLength\(' -- tests` finds `tests/FutureCop.Assets.Tests/EnemyMathTests.cs:81` and `OwnerCueSplitPanTests.cs:201,203`. `git grep -nE 'int.MinValue|2147483648|0x80000000' -- '*EnemyMathTests.cs' '*SpawnCreationSoundTests.cs' '*OwnerCueSplitPanTests.cs'` has no hits. The `wrapped_min_distance` lead fixture exercises `ShotMotion.OctagonalDistance` (`8001A4E8`), a different routine.

## Task

Match the PS1 word negation in `ApproxVectorLength` only. Preserve signed comparisons, the wrapped sum and arithmetic shift. Extend the existing synthetic cue branch tests (`SpawnCreationSoundTests.cs:109-110,154-161`); do not change the cue gate or invent a retail spawn record.

## Acceptance

- With one component `int.MinValue` and the other two zero, each axis permutation returns `-536870912` without throwing or changing the input. This extra result was checked with the original C compiled with `-fwrapv`; retain the leaf controls `(12,-20,100) -> 108` and `(1,2,3) -> 3`.
- Through `SpawnCreationSound.Emit`, use type `0x64`, sound `0x10`, one player at zero and anchor `(int.MinValue,0,0)`. Assert exactly one non-positional `(0x10,0)` call and no positional call; keep the positive `0x20000` out-of-range control silent.
- Demonstrate the exception on the unchanged port, run `leaf_extra_test.sh` and check the extra boundary against wrapping C or MIPS. Rebuild and pass both the leaf and consumer regressions after the fix.
