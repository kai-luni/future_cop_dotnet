## Problem

A heavy hit does not stagger the mech. Retail locks the controls for 600 ticks and plays
a dedicated hit effect; the port decrements a timer that is never set and never masks the
controller word.

## Evidence

- Retail: `gHandlePlayerHitMessage.c:79-82` sets `info + 0x31A = 600` on a kind-`0x10` hit
  and spawns effect column `0xCD`; `gUpdatePlayerFormAndMotion.c:253-264` masks the
  control word to `0xC0000` while `+0x31A > 0`.
- Port: `src/FutureCop.Game/PlayerUnit.cs:101,141,215` sets a damaged flag and
  decrements/clears `HitFlash31A`, but nothing ever assigns `600`.
- `MechBody.ControlBlock` (`MechBody.cs:141`) is declared and read (`MechPlayer.cs:119`)
  but never written: `git grep -n "ControlBlock" -- src` yields declaration and read only,
  so the control mask can never engage.

## Task

1. Set the hit timer to 600 and spawn column `0xCD` when a kind-`0x10` hit arrives through
   the message path.
2. Mask the pad word to `0xC0000` in the mech update while the timer is positive, matching
   the retail window.

## Parity audit

- **.NET vs PS1 — confirmed missing writer and feed.** `PlayerUnit.cs:108,147,223` declares, decrements and clears `HitFlash31A`, but has no production assignment of 600. `MechPlayer.cs:119` reads the separate `ControlBlock` without a scene writer. Retail assigns the timer and spawns row 1/column `0xCD` specifically on message `0x0E`, kind `0x10` (`gHandlePlayerHitMessage.c:68-82`); the mask at `gUpdatePlayerFormAndMotion.c:253-264` applies on more than one condition.
- **Resolution.** Port that message/kind branch, feed the live timer to the form/motion mask before control effects, and share the retail clock/decrement order. Preserve the existing grab/block conditions and verify which input bits `0xC0000` retains; do not blanket-freeze physics or all input.
- **Reuse.** `mech-input.vectors` and `mech-form.vectors` cover normal translation/form controls. No C host vector was found for `800584BC`'s heavy-hit side effect; use the retail branch as the new oracle rather than transferring an ordinary damage test as proof.
- **New tests.** Deliver an actual message `0x0E` through the entity path; observe the effect, the masked movement/fire inputs through the last positive timer tick and restoration at expiry. Add a normal-hit control and separate timer-writer and input-mask mutations.

## Acceptance

- A kind-`0x10` hit delivered through the entity message path leaves the walker unable to
  move or fire for exactly 600 ticks, then restores control.
- Regression test fails when the timer assignment or the mask is removed; full retail
  suite green.
