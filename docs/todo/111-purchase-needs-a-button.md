## Problem

Buying at a purchase pad may be wrong in kind: the port spends credits as soon as the player stands
on the pad zone, and no purchase key is involved. The playtest impression is that the original asks
for a button press before it debits.

## Evidence

- Playtest finding: "kaufen kann so noch nicht richtig sein, ich bin mir einer million prozent
  sicher dass es da einen knopf zu kaufen geben muss".
- Earlier port-side analysis concluded pads fire on zone occupancy or contact, so no key was
  implemented (`docs/todo/78-purchase-pad-solo-frame-cite.md` and the pad work in
  `src/FutureCop.Game/PurchasePadSystem.cs`, `FireMapZone`, plus the pad triggers).
- The retail side has no decompiled file with "purchase" in its name; the pad behaviour lives in the
  map-zone trigger update and the HUD prompt draw, and the on-screen prompt text lives in the
  front-end data. That is why the previous conclusion was drawn from the trigger code alone.

## Task

Settle it from the original: read the pad's trigger update (the routine that owns the pad zone and
its session words) and the pad prompt draw path, and determine whether a key edge is required. Check
in this order: the pad's state/session words, the button masks read in that frame (`gTranslatePadButtons`
masks, `gInitPadMapping` mapping table), the prompt string that the HUD draws when standing on a
pad, and any `0x4C`/`0x4E`-style script command the pad script sends on a press. Quote the exact
address that consumes the key, or the exact address of the code that spends on zone entry, and say
which one the retail binary actually runs.

## Acceptance

- Verdict backed by addresses: either "zone entry spends credits" or "a key edge spends credits",
  with the consuming instruction and the prompt path named.
- The port matches that verdict, including the key edge (press, not hold) if one is required, and
  the prompt appears exactly when retail shows it.
- Regression test drives the production path for the chosen verdict (zone entry alone must not
  spend if a key is required, and the key must not spend twice) and fails if the gate is removed.
