## Problem

Requesting the radio message that is already playing restarts the stream instead of replaying the
portrait that is already loaded, so the wrong animation frames are shown.

## Evidence

- Original: `src/game/boot-frontend/gServiceStreamRequestQueue.c:94-97` clears bit `0x08` and jumps to the
  queue tail when the requested id equals `gOutStreamId`, skipping the start block at `:114-118` that
  resets `gBitFieldState`, `gLatchFlag`, the `0xBB8` deadline and the deferred-release flush.
- Port: `src/FutureCop.View/LevelScene.cs:1396-1403` always sets `Flags = 0x40`, clears `Latch`, resets
  `StreamDeadline` and calls `StartStream(value)`.
- Measurement (analysis on M2C): repeating `0x2A` starts the next portrait's chunk at file offset
  2334756 instead of the first portrait's 2064420.

## Task

Add the equality shortcut before the start block with the original's observable effect: clear bit `0x08`,
keep the current stream, its chunks and its deadline.

Deliberate deviation at the load deadline: retail `src/game/platform/gUpdatePortraitStream.c:44-50`
clears the deadline, runs the guarded stop `gStopPortraitStreamAndVoice` and, with bit `0x40` still set,
zeroes `gBitFieldState` and writes `gOutStreamId = -1`. The port does not run that stop and keeps the
current stream id, because it has no audio-stream completion and chunkless streams (PA/CONFT.MIS has no
`CANM`) use that deadline as their normal end. Porting the retail expiry path is todo 215.

## Acceptance

- Requesting the same message twice replays the already-loaded portrait (same first chunk offset, no
  reload); a different id still reloads and plays.
- Removing the shortcut turns the regression RED.
- The existing portrait tests stay green.

## Status

DONE: delivered by commit `97ae35d`; the acceptance is proven by
`tests/FutureCop.Assets.Tests/RepeatedPortraitRequestTests.cs`. The deadline deviation comments were corrected afterwards; the unported expiry path is todo 215.
