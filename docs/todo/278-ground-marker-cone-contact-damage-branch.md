## Problem

The `+0x98 & 0x400` (cone) branch of `gDrawGroundMarker` is not ported: retail applies cone contact
damage from the node's placement basis instead of drawing the flat marker. Carried from todo 252
item 6 `## Open` (a); this entry takes that branch out of 252 so it can be delivered alone.

## Evidence

- C: `src/game/renderer-scene/gDrawGroundMarker.c:95-107` — `if (e->unk98 & 0x400)` resolves
  `base = gResolveNodeTransform(...)`, picks `gSinCos(0x100)` when `+0x98 & 0x200` else
  `gSinCos(0x200)`, and calls `gApplyConeContactDamage(base + 0x24, e->unk20->unk2E,
  (unk12 + unk70 [*2 if +0x98 & 0x10]) << 4, unk12 << 4, base + 0x18 (axis), cosine, owner)`. The flat
  branch is `:108-137`.
- The axis `base + 0x18` comes from the node placement built in `gBuildNodePlacement.c:283-302`
  (record `+0x3C`/`+0x3E` rotated by the owner block); the port's node does not keep that row
  (todo 252 `## Open` (a)).
- Port: todo 252 records that the level's `DrawGroundMarker` is the flat branch only and the cone
  branch is skipped deliberately.
- Census (from 252, to be re-measured by the worker): 28 of 590 shipped kind-0x5C records set `+0x52`
  bit `0x400`, e.g. row-1 `0x6B` (`+0x2E = 50`); 252 states no weapon-reachable column takes the branch.
  Reachability through non-weapon owners (enemy/scripted cell events) is the unpinned part.

## Task

Re-measure the census and find a shipped producer that reaches a `0x400` node. If one exists, keep the
placement row `base+0x18` on the node and port the cone branch with `gApplyConeContactDamage` through
the existing contact-damage path. If none exists, record the negative census with its command and stop.

## Acceptance

- Census command and counts recorded; any port change maps to `gDrawGroundMarker.c:95-107` and
  `gBuildNodePlacement.c:283-302` line by line.
- A production-path regression using a shipped record asserts the cone damage (axis, half-angle
  `0x100`/`0x200`, radii), red with the branch removed, green after restore and rebuild.
- Full retail Assets suite green; no guessed axis.
