## Problem

Todo 88 set the 600-tick hit-reaction control lock on the production path, but the port reads the
lock one frame later than retail and therefore masks the pad for one frame too long. The delivered
test cannot see this because it checks the first frame and the state 75 frames later, never the
frame in which the timer runs out.

## Evidence

- Retail order: `gUpdatePlayerEntity.c:223-225` decrements `info + 0x31A` first, and only then
  `gStepPlayerFormOnScratchpad` reaches the mask test in `gUpdatePlayerFormAndMotion.c:254`
  (`state->unk31A <= 0`). So the frame that brings the counter to 0 is already unmasked.
- Port order: `src/FutureCop.View/LevelScene.cs:1893` copies `_walker.HitControlBlock =
  playerUnit.HitFlash31A` **before** `MechPlayer.Update` masks with it, and `LevelScene.cs:1918`
  calls `playerUnit.Tick(ticks)` — which decrements — only afterwards. So the port masks with the
  pre-decrement value.
- Measured by the independent reviewer with a scratch probe, kind-0x10 hit, 8 ticks per frame:
  port masks **75** frames, retail masks **74**. On frame 75 the port's `HitFlash31A` goes 8 -> 0
  and the pad is still masked to `0x40000`.
- The delivered test `HitReactionControlLockTests.cs:20-27` asserts the first frame and the state
  after 75 frames, so the boundary frame is unobserved.

## Task

1. Move the read so the mask sees the post-decrement value, matching `gUpdatePlayerEntity.c:223-225`
   -> `gUpdatePlayerFormAndMotion.c:254`. Do not change the decrement itself and do not shift the
   tick to a different part of the frame.
2. Add the missing boundary assertion: the frame in which the counter reaches zero must be
   **unmasked**, and the frame before it masked. Pin the exact frame count (74 for the case above)
   rather than only the start and the end state.
3. Send the hit through a shot on the production path rather than calling
   `player.HandleMessage(14, ...)` directly, so the test proves the wiring and not the consumer.
4. The `0xCD` spawn at `PlayerUnit.cs:266-270` is asserted nowhere; cover it or say why it cannot
   be reached from a kind-0x10 hit.

## Acceptance

- The masked-frame count equals the C's for at least two tick sizes, and the test fails when the
  read is moved back before the decrement.
- The hit arrives through a real shot, not a direct message call.
- Full `.NET` retail suite green.
