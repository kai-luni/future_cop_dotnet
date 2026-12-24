## Problem

Three Crime War flipbooks advance without updating their faces. Their UV destination is four bytes into a textured record, not eight: a leading four-byte colour record shifts the entire 3DTL layout.

## Evidence

- PS1 `b0b3084`, `src/game/memory-resources/gRelocateModelResource.c:85-108,118-128` relocates the destination relative to the triangle list, not a 16-byte boundary. `gStepAnimations` (`func_800136C8`), `src/game/gpu-2d-hud/gStepAnimations.c:121-126,155-170`, wraps type 1 backwards and writes four halfwords with flag bit 0 set. `tests/host/leaf_systems_harness.c:210-247,259-276`, `ls_test_anim`, `@leaf 800136C8`, separates stride and reverse-wrap cases.
- Reassembled CW/OV.MIS (5,750,784 bytes), Cobj 69 at 0x1C4F1C: 3DTL starts with `01 00 7B 7F`, then textured records at 0x04, 0x14 through 0x74. Polygons 1, 8, 23 and 24 (zero-based) reference 0x74. The sole 3DTA entry has max 4, type 1, flags 0x09, rate 45 and destination 0x78. CW/M4A1.MIS (9,068,544 bytes), model 45 at 0x18AD9C, and CW/M2C.MIS (5,627,904 bytes), model 126 at 0x1B7590, have the same layout and frame bytes.
- Port `5dcd5de`, `src/FutureCop.Assets/TextureList.cs:48-77` walks these sizes correctly. `src/FutureCop.Assets/TextureAnimation.cs:24-36,126-136` instead computes base 0x70 and word 2, excluding the entry. `src/FutureCop.View/LevelScene.cs:2009,4721,6904-6912` steps the set but draws by actual record offset.
- `git grep -inE 'CoversUvPair|DstOffset' -- tests` returns only `tests/FutureCop.Assets.Tests/MechLightAnimationTests.cs:79,81,89,91` (destinations 0x14 and 0x24). The timer cases in `tests/FutureCop.Assets.Tests/TextureAnimationStepTests.cs:23-35` do not exercise record binding.

## Task

Bind a complete UV pair against the parsed textured record at destination minus four. Correct the misleading offset description. Do not round down, patch unrelated words, or change animation modes or entity UV offsets.

## Acceptance

- Load all three archives through `MisFile`. For OV 69, step five ticks from timer/frame zero. Require frame 3 and bytes `38 64 53 64 53 68 38 68` at 0x78 in the effective draw data, replacing `54 69 6F 69 6F 6D 54 6D`. Preserve colour, CLUT/page and other records.
- Exercise the real face draw with a referenced 0x74 quad and assert the emitted UVs, not just the timer. Check normal aligned flipbooks, a non-UV destination and a three-halfword entry as controls. Do not infer a visible mission symptom from archive membership alone.
- Run the C suite and managed regressions. Restoring the alignment mask must break the draw assertion; restore byte-identically, rebuild and pass.
