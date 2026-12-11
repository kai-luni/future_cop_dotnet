## Problem

The pad-enable command `0x7A` is applied inline, in the frame that runs the issuing script. The
original stores it in the pad entity's command slots and consumes it in the next frame's message 6, so
a pad opens one frame later and cannot be bought on the firing frame.

## Evidence

- Original: `src/game/gameplay-ai/gDispatchTriggerAttachmentEntity.c:123-126` queues the command into
  the pad's `+0x0C` slots; `gProcessTriggerEntityCommands.c:52-84` is the message-6 consumer. Script
  timers run after message 6 (`gRunSoloSessionFrame.c:180` vs `:211`).
- Port: `src/FutureCop.Game/PurchasePadSystem.cs:440-441` applies `0x7A` immediately, and the pad entity
  has no frame-message handler (`:158-159`).
- Data: CONFT timer T30 opens heavy pads 47 and 51; every Precinct Assault mission's scripts send
  `0x7A` to roughly sixteen pads. No shipped script sends `0x78` or `0x79`.

## Task

Route `0x7A` through the existing command-slot mechanism and add the message-6 consumer to the pad
entity, so the status change happens on the frame after the script issues it. Leave the timer position
(`LevelScene.cs:1561` vs `:211`) alone; that is a separate divergence.

## Acceptance

- On CONFT with 50 credits, the heavy pad stays closed with the command queued on the frame T30 fires,
  opens on the next frame, and refuses an L1 press on the firing frame.
- Ticket 158's aircraft/heavy-pad launch regression still passes, with at most a one-frame shift that is
  justified in a comment by the two C lines above.
- Restoring the immediate call turns the new regression RED.
- Full retail suite green.

## Status

DONE: delivered by commit `5dbc822`; the acceptance is proven by
`tests/FutureCop.Assets.Tests/PadEnableFrameDelayTests.cs`.
