Status: OPEN — pkg 1227 delivered partial scope (save-code display decoder in CodeDisplayDecoder.cs, but CodeDisplayDecoder has no caller in src or tools; task/1227-342b, merge 926c31d); the Acceptance items not named above stay open.

## Status (pkg 1227)

Delivered on `task/1227-342b` (merge `926c31d`): save-code display decoder
(`CodeDisplayDecoder.cs`) — partial scope, missing production caller: `CodeDisplayDecoder` has no
caller in `src` or `tools` (only its own file and `CodeDisplayDecoderTests.cs` reference it). Any
Task or Acceptance item not named above stays open.

## Problem

The save-code/profile display decoder is not ported, so the position-dependent glyph alphabet and text-draw arguments from the round-8 test have no managed equivalent.

## Evidence

- Audit base: `8e01ee034052e67ad08fae648d2911ea24845d9c`. `git grep -nE 'func_8007F128|gDecodeCodeDisplay' -- src tests` returns nothing.
- Retail: `src/game/gpu-2d-hud/gDecodeCodeDisplay.c:34-98` decodes ten packed bytes: even positions use `(byte + i) & 0xF` into the hex table, odd positions `(byte + i) & 7` into the octal table, NUL-terminates a 12-byte buffer and forwards position/colour/alignment/font to the multiline text draw. Callers identified in the source comments are `func_8007F1F8` and `func_80080038`.
- C test: `tests/host/leaf_queue_r8_harness.c:1024`, `test_8007F128`. Existing `HudFont`/text measurement does not perform this packed-code transform.

## Task

Port the decoder as a pure reusable transform plus a thin production text-draw adapter, and connect the verified code-entry/profile caller. Transfer all position/table-mask and draw-argument cases, including wraparound arithmetic. Do not infer or implement password unlock/checksum behavior, which this function does not contain.

## Acceptance

- Transfer the cited round-8 QEMU cases to the managed production path, preserving the original inputs, state transitions, ordering, signed arithmetic and boundary/negative cases. Expectations derived from the C must identify that evidence; do not bless the current port output as a golden.
- Prove each new regression by disabling or mutating the implementing arm, rebuilding to RED, then restoring byte-identically and rebuilding GREEN. Run the applicable full Retail Assets/Gpu suites at the delivery SHA and report Passed/Failed/Skipped; asset-free CI is separate.
- Keep external hardware callees as explicit adapters. Do not claim native PS1 hardware parity from recording stand-ins, and do not replace the production path with a test-only model.
