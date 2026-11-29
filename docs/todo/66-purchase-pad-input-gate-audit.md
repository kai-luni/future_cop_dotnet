## Problem

The port triggers a purchase pad purely by the mech entering the pad region in walker form. It is
unproven whether the original also requires a button press (the player asked for a "use" key), so a
missing input requirement would let pads fire earlier than in retail.

## Evidence

- `src/FutureCop.View/LevelScene.cs:776-779` only tests `PurchasePadSystem.IsInsidePad` and then calls
  `TryTriggerPad`; the only input-derived state used there is the walker-form gate
  (`src/FutureCop.Game/PurchasePadSystem.cs:1041`, `Flags & 0x04`).
- Ported gates so far: type-95 `80031C74.c:84-108`, type-14 `8002F8B8.c:76-122`, map-zone
  `80031DE8.c:126`, same-frame dedupe `8003151C.c:115`.
- Not yet checked against the original: whether those functions receive or read a translated pad word
  (button state) before running the pad script, and which button the retail manual/control screen
  assigns to building a unit.

## Task

Audit the original C sources for the purchase-pad trigger path (`8002F8B8.c`, `80031C74.c`,
`80031DE8.c`, `8003151C.c`) and the input translation that feeds them, and state for each gate
whether a button is required, which one, and whether the port is missing that condition. Fix the
port only where the original is proven to read a button.

## Acceptance

- Every pad gate cites the original lines it was compared against, including the function signature
  and how the input word reaches it, or an explicit statement that no button is read.
- If a button is required, the ported gate is added with a regression that fails without it; if not,
  the finding is recorded in the todo and the board entry is closed with that evidence.
- Full Retail suite green.
