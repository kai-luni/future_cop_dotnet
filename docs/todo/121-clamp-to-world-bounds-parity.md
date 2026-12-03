## Problem

`MechWalker.ClampToWorld` is the port of `gClampToWorldBounds` (`func_8006943C`) and runs on every
hover tick, but no port test ever calls it. A change to the margin, the axis order or the return
bitmask would leave the whole suite green.

## Evidence

- PS1: `src/game/gameplay-ai/gClampToWorldBounds.c:42` `gClampToWorldBounds(s32 *)`
  (`__asm__("func_8006943C")`). It clamps Z against `D_800A2950[0] + 0x800` /
  `D_800A2950[1] - 0x800` (bit 0), then X against `D_800A2950[2] + 0x800` /
  `D_800A2950[3] - 0x800` (bit 1); equality does not move a coordinate and Y is never touched.
- C suite: `tests/host/leaf_more_harness.c:168`, marker `@leaf 8006943C`. Cases: exact limits left
  unchanged (`0`), `z` above the upper limit (`1`, value `0x4f800`), `x` below the lower limit (`2`,
  value `-0x2f800`), both axes at once (`3`) with `y == 123` preserved.
- Port: `src/FutureCop.Game/Mech/MechWalker.cs:822` `ClampToWorld(MechBody, LevelMap)` reads
  `map.Header.WorldClipRect` and reproduces the C order and bitmask; the caller is the hover tick at
  `src/FutureCop.Game/Mech/MechWalker.cs:661`, right after the velocity is added to the position.
- Missing-test proof, from the port root: `git grep -n -w 'ClampToWorld' -- tests` exits 1 with no
  output; `git grep -n '8006943C' -- tests` only hits the legacy C harnesses under `tests/host/mech`.

## Task

Add `ClampToWorldBoundsParityTests` that transfers the `leaf_more` fixture to `ClampToWorld` with a
`LevelMap` whose `Header.WorldClipRect` is `{ 0x10000, 0x50000, -0x30000, 0x70000 }`. Keep the
original symbol and address in the test comment (`func_8006943C`, `8006943C`). Drive the real hover
tick once so the wiring at `MechWalker.cs:661` is exercised, not only the static call.

## Acceptance

- The four C cases assert the same return words (0/1/2/3) and the same clamped values, with Y
  unchanged in the both-axes case.
- Removing the Z clamp, swapping the `1`/`2` bits or using `<=`/`>=` instead of the strict
  comparisons makes at least one assertion fail.
- `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --filter
  'FullyQualifiedName~ClampToWorldBoundsParityTests'` passes without skips; the retail suite
  (`FC_REQUIRE_RETAIL=1`) stays green.
