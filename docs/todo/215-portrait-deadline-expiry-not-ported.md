## Problem

When the `0xBB8` load deadline of a portrait stream expires, the port does not run retail's teardown: the
guarded portrait stop is skipped and the current stream id is kept.

## Evidence

- Original: `src/game/platform/gUpdatePortraitStream.c:44-50` clears `gPortraitStreamDeadline`, calls
  `gStopPortraitStreamAndVoice()` (`func_80029DD8`) and, with bit `0x40` of `gBitFieldState` still set,
  zeroes the bit field and writes `gOutStreamId = -1`; `:51-56` then restart the VAGM stream when the
  game is not suspended and the call gate is 0 or 2.
- Port: `LevelScene.ServiceScriptEvents` (`src/FutureCop.View/LevelScene.cs`) only clears the deadline
  and, with `0x40` set, the flags and the latch; it keeps `PortraitPlayback.OutStreamId` and never runs the
  guarded stop. This is a deliberate deviation (todo 211): the port has no audio-stream completion, and
  chunkless streams (PA/CONFT.MIS carries no `CANM`) use this deadline as their normal end.
- Pinned by `RepeatedPortraitRequestTests.DeadlineExpiryKeepsTheStreamIdSoADuplicateStaysTheSameStream`.

## Task

Port the expiry path (guarded stop, id reset while `0x40` is set) without breaking the end of chunkless
streams, which needs a port-side stream completion that ends them before the deadline.

## Acceptance

- When the `0xBB8` deadline of a still-loading stream expires, the port runs the guarded stop and resets
  the stream id.
- A chunkless stream keeps its current end behaviour.
- Both are asserted.

## Status

TODO.
