## Problem

Replacing the planar distance mask with `Math.Min` looks equivalent for normal coordinates. It changes the result when one wrapped absolute difference is `0x80000000`. Protect this arithmetic boundary without claiming that shipped maps reach it.

## Evidence

- PS1 `b0b3084dbdc67f316ce746b6da90429d120397e7`: `tests/host/leaf_a1_harness.c:154-173` (`t_triangles`, `@leaf 8001A750` → `gApproximateDistanceXzHalfMin`) and `tests/portable/a1-a2.v1.json:220-227` cover ordinary inputs. `src/game/utilities/gApproximateDistanceXzHalfMin.c:41-52` derives the mask from the sign of **the difference**, not a comparison of the two operands.
- Retail `SLUS_007.39` (589824 bytes), file offset `0xAF50` at `0x8001A750`: the 23 instruction words use wrapping `subu` for subtraction and negation, then `addu`, `subu`, `sra 31`, `and`, `addu`, `sra 1` and a final `subu` in the return delay slot. `src/game/gameplay-ai/gApplyRadialContactDamage.c:191-202` tests the signed result against the radius and inner bound.
- Port `5dcd5de9b63355626f956ba55cbe8dfc70848211`: `src/FutureCop.Game/EnemyMath.cs:44-53` implements the mask. `src/FutureCop.Game/RadialContactDamage.cs:137-145` consumes it. `tests/FutureCop.Assets.Tests/EnemyMathTests.cs:81-90` checks ordinary planar pairs; the minimum-word test at `tests/FutureCop.Assets.Tests/EnemyMathTests.cs:107-125` targets the different three-axis `ApproxVectorLength`.
- `git grep -nE '(ApproxDistanceXz|8001A750).*(MinValue|80000000|2147483648)|(MinValue|80000000|2147483648).*(ApproxDistanceXz|8001A750)' -- tests` exits 1. `tests/FutureCop.Assets.Tests/RadialContactDamageTests.cs:189-203` tests the radius cutoff, not wrapped coordinate subtraction.

## Task

Add signed-word vectors for `EnemyMath.ApproxDistanceXz` and a radial-contact regression. Use the original routine as the oracle, not the managed helper. Keep these cases separate from the 3D norm and projectile leash tests.

## Acceptance

- Run the C suite and transfer the eight portable calls, including ignored Y, odd minimum and aliasing. Confirm the extra cases against the original MIPS routine: with the other point at zero, `(dx,dz) = (INT_MIN,0)` gives `-1073741824`, but `(0,INT_MIN)` gives `-2147483648`. Preserve inputs and test both argument orders. These are machine-word cases, not portable signed C overflow assumptions.
- Through `RadialContactDamage.Apply`, use eligible recipients, zero inner bound, no band or cone and the existing strength 100/radius `0x1000` fixture. A minimum-word Z separation must not throw or deliver a hit; a nearby control must receive one. Keep the receiver live and inspect its messages.
- Replacing the masked minimum by `Math.Min` must fail the Z vector, and checked absolute value must fail the contact case. Restore byte-identically and rebuild green.
