## Problem

A kind-33 (0x21) linked prop spawns two children in retail: the type-11 base and a type-6 entity at
the base's part-1 vertex. The port carries the base pose only, so every shipped kind-33 record draws
without its third model.

## Evidence

- Original `gInitObjectFromDef.c:303-325`:
  - For `st->unk04 == 0x21`, it swaps `st->unk38` with `unk42` and swaps the request's `+0x04` pair
    for its `+0x24` pair, sets `unk04 = 6`, then `obj->unk100 = gSpawnQueuedEntity(d)` (`:312`).
  - It restores the fields, links `unk100`/`unk104` and sets 0x800000.
  - It places the child at `gTransformPartVertex(base + 0x28, 1, child + 0x50)` (`:318`) and
    transforms its +0x5C.
- Port: `77-…md:400-406` records the gap. `LinkedPropPlacement.Create` builds only `BaseModel`/`BasePose`
  (`src/FutureCop.Game/LinkedPropPlacement.cs:128-158`). There is no child entity tree for Cact props
  (`CactLinkedPropLoader.cs`).
- Shipped: CW/M1A1 Cact type 33 ids 128, 129, 207, 210, 238, 400, 378, 472 (aRSL Cobj 50/51/50).
  No other mission carries kind 33.

## Task

Establish from the C and asm what the `+0x04`/`+0x24` pair of the request is (model resource or
position) and spawn the type-6 child accordingly. Run its own linked-prop init and tick as a live
entity linked to the parent, and draw it in the unit pass.

## Acceptance

- Loading CW/M1A1 spawns, for record 128, a type-6 child at the base part-1 vertex with heading
  tACT +0x42, ticked through `AdvanceSoloFrame` and drawn (its faces attributed).
- A kind-8 record spawns no such child.
- Mutation: skipping the child spawn turns it red.
- Full retail suite green, 0 failed, 0 skipped.
