## Problem

The port delivers message 6 to every loaded purchase pad, so pads outside the active-entity cull still
consume their queued commands.

## Evidence

- Original: `src/game/gameplay-ai/gRunSoloSessionFrame.c:178` rebuilds the culled active table `D_800A8F90` through
  `gCullActiveEntitiesSolo` (`func_8004DF28`), and `:180` broadcasts message 6 over that table
  (`gBroadcastEntityMessage(6, gFrameDelta, 0)`), so only pads that survive the cull consume their
  `+0x0C` command slots.
- Port: `PurchasePadSystem.StepPadCommandSlots` (`src/FutureCop.Game/PurchasePadSystem.cs`) walks every
  loaded pad with a runtime id; its own comment states that the pad walk does not ride the culled table.

## Task

Deliver the pad phase of message 6 only to pads in the culled active set.

## Acceptance

- A pad outside the cull range does not consume its queued commands; a pad inside it does.
- Existing pad enable and purchase tests stay green.

## Status

TODO (pre-existing, not introduced by todo 204).
