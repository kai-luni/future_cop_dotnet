## Problem

The WVE block decoder tests use full retail frame streams and compare their output length, sum and prefix. They do not isolate the immediate stream terminator or assert every word of a compact block that crosses the refill boundary in a secondary-table literal escape.

## Evidence

- C: `src/game/gpu-2d-hud/gMovieDecodeVlcStream.c:58-81,84-138` (`func_80089BBC`) copies the first two words, skips word 3, decodes primary and secondary entries, emits the raw escape word and pads with exactly 64 EOB words. `tests/host/leaf_hud_r4_harness.c:102-128` (`@leaf 80089BBC`, `tests/host/leaf_hud_r4_test.sh`) sets three synthetic entries and asserts both exact streams, including their trailers.
- Port: `src/FutureCop.Assets/WveBlockDecoder.cs:29-130` is the decoder used by `src/FutureCop.Assets/CanmPortraitBank.cs:76-87`. Its tables expose the four arrays at `src/FutureCop.Assets/WveVlcTable.cs:65-75`. `git grep -nE '80089BBC|WveBlockDecoder' -- tests/FutureCop.Assets.Tests` leads to full-frame, trailer and truncation tests at `tests/FutureCop.Assets.Tests/WveBlockTests.cs:64-99` and downstream MDEC/panel tests; the existing `tests/golden/wve-block.vectors` cases are frame1, frame3, frame4 and frame6, not these two synthetic streams. Todo 165 covers portrait output, not the decoder's compact bit-reservoir vectors.

## Task

Transfer the two C vectors into `WveBlockTests`. Use a fresh `WveVlcTable` instance and seed the same synthetic entries and lengths as the C harness. Do not decode those inputs with untouched retail tables: the harness deliberately controls the entries. Preserve the existing shared retail frame tests.

## Acceptance

- The immediate `0x1FF` stream returns `0xACE1, 0x0087` followed by exactly 64 `0xFE00` words. The mixed stream returns `0x1234, 0xFEDC, 0x1555, 0x2468, 0x9234, 0xFE00` followed by exactly 64 `0xFE00` words. Assert the complete arrays and unchanged inputs.
- Reading the reserved fourth word into the bit reservoir or skipping the refill after the raw escape fails the focused test. Cite `func_80089BBC` and retain the real-frame fixtures.
