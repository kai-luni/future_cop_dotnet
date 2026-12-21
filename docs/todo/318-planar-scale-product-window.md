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

## Status (2026-12-21, base 5a52da98e78fc92090cdc7c3f4b5944b9a6e1821, task/1224-318)

Added the asset-free boundary test `ScaleTwoWordsExtractsBits16To47WithoutSaturation` in `tests/FutureCop.Assets.Tests/FixedPointLeafParityTests.cs:115-131`, directly exercising production `MechMath.Scale2` (`src/FutureCop.Game/Mech/MechMath.cs:36,48-52`, called with `MechHover.SpeedLimit` `0x92147` from `src/FutureCop.Game/Mech/MechHover.cs:13,175-177`).

- **PS1 C and QEMU verification (read-only evidence repo `76bbd14`):** `src/game/utilities/gScaleVector2Q16.c:34-53` (`func_8001ABE0`, `tests/host/leaf_more_harness.c:58-64`, caller `src/game/gameplay-ai/gTickHoverPhysics.c:414`) multiplies each component by `$a0` with signed `mult` and extracts product bits 16..47 via `(hi << 16) | (lo >> 16)` (72 bytes at `SLUS_007.39` offset `0xB3E0`, sha256 `8d7f4cbc8fbeeaf6d6c0856585d57fb2ec303770cd7e6d2e2b5d47ea1d1e1e59`, exact 18/18 words matching `tests/host/build-leaf-more/8001ABE0.o`). Linking `tests/host/build-leaf-more/8001ABE0.o` into a standalone probe under `qemu-mipsel` with `v = (0x40000001, -0x40000001, 0x1234)` and `scale = 0x92147` produced `v = (1213317129, -1213317130, 0x1234)` in place with the guard untouched (3/3 checks pass). Production `MechMath.Scale2` / `MechMath.Fmul` (`unchecked((int)(((long)a * b) >> 16))`) already matches retail; no production code change was needed.
- **Digests:** no digest moved.
- **Mutation witness:** mutating `src/FutureCop.Game/Mech/MechMath.cs:48-52` (`Scale2`) to saturate each shifted product via `(int)Math.Clamp(((long)v[i] * scale) >> 16, int.MinValue, int.MaxValue)` (mutated sha256 `48c5456cd6075a8c405b619811d80addcfc72522022bb7b95f7cd8e7ca20af33`) and rebuilding `--no-incremental` (`rc=0`) turned `FixedPointLeafParityTests` RED (`Failed: 1, Passed: 35, Skipped: 0, Total: 36`, `rc=1`): only `ScaleTwoWordsExtractsBits16To47WithoutSaturation` failed (`Expected: [1213317129, -1213317130, 4660]`, `Actual: [2147483647, -2147483648, 4660]`), while the original small cases in `ScaleTwoWordsInPlace` remained green. Restoring `src/FutureCop.Game/Mech/MechMath.cs` gave byte-identical sha256 `d663a30ec7ce48ca4e7c46eb648503db7506b8e0325b130a223164f5a30dcfd3` before and after, and rebuilding `--no-incremental` (`rc=0`) returned green.
- **Filtered retail runs** (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"`, `FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`, unpiped; full suite not run here):
  - `FixedPointLeafParityTests`: Failed 0, Passed 36, Skipped 0, Total 36 (`rc=0`)
  - `MechHoverFormPlatformTests`: Failed 0, Passed 17, Skipped 0, Total 17 (`rc=0`)
  - `HoverQuartileLatchTests`: Failed 0, Passed 16, Skipped 0, Total 16 (`rc=0`)

## Open

None for the acceptance criteria in this todo; board closure and full-suite integration verification happen at the package head.
