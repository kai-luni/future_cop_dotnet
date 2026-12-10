## Problem

The synchronized portrait produces mode-0 uploads to one fixed VRAM rectangle. Its playback tests do not pin the upload descriptor's individual fields or distinguish writing slot 3 from writing slot 0 on the next enqueue.

## Evidence

- C: `src/game/boot-frontend/gQueueVramUpload.c:46-63` (`func_8001BBEC`) writes the source, release word, mode byte and two coordinates, then advances the four-slot write index. `tests/host/leaf_more_harness.c:981-994` (`@leaf 8001BBEC`, `tests/host/leaf_more_test.sh`) checks index 3 to 0 to 1, the last record's fields and untouched neighbors.
- Port: `src/FutureCop.View/VramUploadRing.cs:38-65` stores a bank/frame pair instead of the raw C source pointer. `src/FutureCop.View/PortraitPlayback.cs:216-220,268-273` is the production producer and submit caller.
- `git grep -nE '8001BBEC|gQueueVramUpload|VramUploadRing|WriteIndex' -- tests` finds only comments in the portrait tests. `tests/FutureCop.Assets.Tests/PortraitPlaybackTests.cs:138-174` checks displayed texels and chunk progression at the fixed destination, not arbitrary descriptor values. This is separate from delivered todo 167.

## Task

Transfer the enqueue-only vectors through `VramUploadRing.Queue`, observing entries through a small internal read seam if needed. Build the fixture with valid `CanmPortraitBank` and frame identifiers in place of C pointer integers. Do not assert PS1 struct padding or decoder/release behavior in this test.

## Acceptance

- Seed slots 0–2 with distinct entries. Enqueue `(release 10, distinctive source/frame, x 30, y 40, mode 241)` into slot 3. Assert all fields, unchanged older entries and write index 0.
- Enqueue a different descriptor and assert slot 0 changed, slot 3 stayed intact and the index is 1. Mutating the wrap limit or exchanging X and Y fails. Cite `func_8001BBEC`.
