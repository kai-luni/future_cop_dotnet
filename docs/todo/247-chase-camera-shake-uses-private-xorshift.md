## Problem

The chase-camera shake jitter draws its two offsets from a private xorshift generator. Retail draws them
from the primary PRNG `func_80019668`, so the jitter values differ from retail and retail's two extra draws
per shaking frame are missing from the primary sequence.

## Evidence

- C: `src/game/gpu-2d-hud/gUpdateChaseCamera.c:516-533` (`func_800569EC`): when `info->shake != 0` the mask
  is the highest bit of `min(shake, 255)`, then `(func_80019668() & (mask - 1)) - mask / 2` is drawn first for
  `axis64` and then for `axis58`, each applied with `gVectorMulAdd(..., random << 3, ...)`.
  `gAdvancePrimaryPrng.c` lists `gUpdateChaseCamera` among its callers.
- Port: `src/FutureCop.Game/ChaseCameraState.cs:588-598` - the comment says the field "stands in for the
  global PS1 RNG func_80019668"; `_shakeRandom = 0x9E3779B9u` with a `<< 13 / >> 17 / << 5` xorshift.
  `ShakeJitter` (`:606-614`) uses it for both draws.
- Production path: `PlayerUnit` damage invokes the shake hook (`src/FutureCop.Game/PlayerUnit.cs:198-199`),
  `LevelScene.cs:2308` forwards it to `ChaseCamera.AddShake`, and `LevelScene.ApplyCameraShake`
  (`LevelScene.cs:3296-3298`) calls `ShakeJitter` per rendered view.
- Test: `tests/FutureCop.Assets.Tests/ChaseCameraShakeUnitTests.cs:55-68` checks the range and asserts
  that two camera instances draw the same jitter, i.e. it pins the per-instance generator.

## Task

Draw both jitter offsets from the primary PRNG instance of the level (see todo 246) in C order (`axis64`
first, then `axis58`) and remove the xorshift. Do not change mask, decay or how the offsets are applied.

## Acceptance

- With a seeded primary stream, `ShakeJitter` returns `(r1 & (mask-1)) - mask/2`, `(r2 & (mask-1)) - mask/2`
  for the next two primary draws `r1`, `r2`, and the stream has advanced by exactly two draws; zero charge
  draws nothing.
- The production-path regression fails with the xorshift restored.
- The per-instance determinism assertion is replaced by the stream-sharing assertion; full retail suite green.
