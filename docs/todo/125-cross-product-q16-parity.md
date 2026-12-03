## Problem

`MechMath.Cross` is the port of `gCrossProductQ16` (`func_8001AD20`) and is on the hover ground
projection path, but no test pins it. The component order, the `>> 16` per product and the store
order (which is observable when `out` aliases an input) can all be changed without a failure.

## Evidence

- PS1: `src/game/utilities/gCrossProductQ16.c:34` `gCrossProductQ16(s32 *, s32 *, s32 *)`
  (`__asm__("func_8001AD20")`). Each product is `(hi << 16) | (lo >> 16)` (the `FMUL` macro at
  `:4`), the outputs are `b[2]*a[1] - b[1]*a[2]`, `b[0]*a[2] - b[2]*a[0]`,
  `b[1]*a[0] - b[0]*a[1]`, and `out[0]` is stored before `b[0]` / `a[0]` are read.
- C suite: `tests/host/leaf_more_harness.c:76`, marker `@leaf 8001AD20`. With the file's fixture
  vectors `a = (2, -3, 4)` and `b = (-1, 5, 2)` (16.16, the same vectors as the dot-product case
  above it) the expected results are `out = (-26, -8, 7) * Q16`; `gCrossProductQ16(a, a, out)`
  writes three zero words and leaves `out[12..15]` at the `0xa5` fill.
- Port: `src/FutureCop.Game/Mech/MechMath.cs:242` `Cross(int[] a, int[] b, int[] output)` with the
  same expression order and store order; production callers are
  `src/FutureCop.Game/Mech/MechHover.cs:245-246` (ground projection), reached from the hover tick.
- Missing-test proof, from the port root: `git grep -n 'MechMath.Cross(' -- tests` exits 1 with no
  output; `git grep -n -w 'gCrossProductQ16' -- tests` likewise exits 1, and `8001AD20` appears only
  in the legacy C harness under `tests/host/mech`.

## Task

Add `CrossProductQ16ParityTests` that transfers the `leaf_more` fixture to `MechMath.Cross`: the two
fixture vectors, the self-product degeneracy and the `out[12..15]` guard words of a 4-word buffer.
Keep the original symbol and address in the comment.

## Acceptance

- The three components equal `-26`, `-8`, `7` scaled by `0x10000`, exactly as the C fixture.
- The self-product writes three zeros and does not touch the fourth word.
- Swapping any two output components, dropping one `Fmul` (i.e. using a raw `*`) or changing the
  store order to compute all three products first makes a case fail; the aliasing case
  (`Cross(a, b, a)`) is documented as a retail-order behaviour, not asserted as a value contract.
- `dotnet test ... --filter 'FullyQualifiedName~CrossProductQ16ParityTests'` passes without skips.
