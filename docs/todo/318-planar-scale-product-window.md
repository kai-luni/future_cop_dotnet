## Problem

The hover speed scale can produce a product whose shifted value exceeds a signed word. Clamping that value instead of retaining bits 16 through 47 changes both components. The half-scale example does not exercise that distinction.

## Evidence

- PS1 `tests/host/leaf_more_harness.c:58-64` (`@leaf 8001ABE0`, `gScaleVector2Q16`) checks negative half and zero. `src/game/utilities/gScaleVector2Q16.c:34-53` joins the shifted HI and LO words. `src/game/gameplay-ai/gTickHoverPhysics.c:414` uses `0x92147`.
- `src/FutureCop.Game/Mech/MechHover.cs:13,175-177` passes that factor to `src/FutureCop.Game/Mech/MechMath.cs:36,48-52`. `tests/FutureCop.Assets.Tests/FixedPointLeafParityTests.cs:87-94` covers the small cases; `tests/FutureCop.Assets.Tests/MechHoverFormPlatformTests.cs:262-267` derives the expected X through Fmul with zero Z. `git grep -nE '1213317129|1213317130' -- tests` exits 1.

## Task

Pin Scale2 independently of Fmul using the leaf_more `func_8001ABE0` object under QEMU and an asset-free managed test. Use synthetic raw words at the helper boundary; do not inject them as normalized hover state.

## Acceptance

- Scale `(0x40000001,-0x40000001,0x1234)` in place by `MechHover.SpeedLimit` (`0x92147`). Assert the QEMU words `(1213317129,-1213317130,0x1234)` including the untouched guard.
- Saturating the shifted products in Scale2 must fail the test. Restore and rerun with the original small cases.
