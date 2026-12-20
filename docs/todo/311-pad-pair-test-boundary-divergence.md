## Problem

The port's type-14 purchase-pad position gate is a per-axis box that is wider
than the retail gate, so a walker can stand where the port fires a heavy-unit
pad but retail's collision-grid pair sweep would never deliver the contact.
Carved out of todo 157 at package base `4a190bb1b1a9cc3c43110d746c24c04f0d130178`
(pkg 1222); 157 keeps the retail-playtest and P2-coverage items and points here
for the boundary divergence. This is a load-time/shape divergence established
from the C decomp and the disc records, not a claim that a retail device or
captured frame was observed.

## Evidence

- Port gate: `PurchasePadSystem.IsInsidePad`
  (`src/FutureCop.Game/PurchasePadSystem.cs:1406-1415`, called from the pad scan
  at `src/FutureCop.View/LevelScene.cs:2227`) tests per axis
  `|d| - player.Radius - pad.Extent < 0`, strict. Type-14 pads load with
  `radius = rawRadius << 4` on all three extents
  (`src/FutureCop.Game/PurchasePadSystem.cs:770-786`, the shift at `:775-776`,
  the triple at `:783`). The player radius is the walker model's frame-record
  word: `LevelScene.PlayerCollisionRadius` (`src/FutureCop.View/LevelScene.cs:1648-1649`)
  via `CollisionCoord.FromFrameBounds` (`src/FutureCop.Game/EntityLifecycle.cs:50-58`,
  radius `b[6] << 4`, height `b[4]`, width `b[7]` at `:57`).
- Disc re-derivation at this base (throwaway probe through the production
  loaders on the extracted CONFT.MIS, since removed): pad 47 at
  (593664, 0, 897286) with extents (6544, 6544, 6544) = `409 << 4`, flags
  `0x16`, selector 2, target 12, script0 `0x63F`, script2 `0x70F`; walker model
  15 frame-0 3DBB record `[0,189,16,132,189,164,283,211]`, giving radius
  `283 << 4 = 4528`, height 189, width 211; a constructed `LevelScene` on
  CONFT reports `PlayerCollisionRadius = 4528`, confirming the live player
  carries the model-15 frame-0 radius word.
- Retail init shifts only the radius word: `gInitTriggerAttachmentEntity.c:111-112`
  (`unk68 = def->unk24 << 4`, while `unk6C`/`unk6E` keep the raw 409) and
  `:113-115` (`unkA1`/`unkA2`/`unkA0` from `def->unk29`/`+0x2A`/`+0x28`). The
  model instance triple is written the same way: `gInitModelInstance.c:83-85`
  and `gSetModelFrame.c:74-76` (radius `<< 4`, the other two words raw from the
  frame record).
- `gTestEntityOverlap` — broad-phase sums `(unk46a + unk46b) * 16` at
  `gTestEntityOverlap.c:107` (X/Z) and `(unk44a + unk44b) * 16` at `:126` (Y),
  rejecting only when the sum is below `|d|` (`:110-112`, `:119-121`,
  `:128-130`, so equality overlaps) — is wired only to type 0x26 under
  message 10 (`gDispatchTriggerAttachmentEntity.c:111-112`), not to the
  type-14 heavy pads, whose message 10 carries no position test at all
  (`gDispatchTriggerAttachmentEntity.c:104-120`: closed bit `:106-108`, field
  match `:109`, same-frame control-phase reject `:115-117`).
- The operative type-14 position gate is the collision-grid pair sweep:
  `gProcessCellCollisionPairs.c:49-52` (`combined & 0x2200` gate `:49`,
  message-10 pair approvals `:50-51`, then `gTestEntityPairCollision` `:52`).
  The sweep computes an approximate radial horizontal distance
  (`gTestEntityPairCollision.c:45-57`) and its hit test (`:91-96`) requires that
  distance below `((w_pad + w_walker) << 4)` (`:92`) and `|dy|` below
  `((h_pad + h_walker) << 4)` (`:94`) before `gTestPartPairHit` (`:95`); the
  looser radius-sum gate at `:58-59` uses the shifted `+0x68` words. On hit the
  sweep delivers message 11 to both entities (`:98-100`).
- Worked example, re-derived from the disc at this base: with the shipped
  CONFT records the retail hit-test bounds are `(409 + 211) << 4 = 9920`
  horizontal and `(409 + 189) << 4 = 9568` vertical, against the port's
  `4528 + 6544 = 11072` on every axis. A walker at (603664, 0, 897286) — 10000
  units east of pad 47's centre — is inside the port's box (10000 < 11072, pad
  can fire) but fails the retail width-sum condition (10000 >= 9920); a pure-Y
  offset of 10000 likewise breaks the 9568 height-sum condition. The port's
  test is also per-axis where retail's horizontal test is an approximate radial
  distance, and it measures radius + extent where retail sums the raw width and
  height words scaled by 16.
- Call chain, pinned further this round: message 11 routes to
  `gApplyTriggerAttachmentContact` (`gDispatchTriggerAttachmentEntity.c:121-122`),
  which stamps `unkA4 = gFrameTime` (`gApplyTriggerAttachmentContact.c:78`) —
  the stamp `m10`'s same-frame control-phase check reads
  (`gDispatchTriggerAttachmentEntity.c:115-117`) — and, with `flagsA0` bit
  `0x02` set (the pads carry `unkA0 = 0x16`) and `unk94 != 0`, runs
  `gInterpretEntityScript(unk94, 0, target->unk14 & 0x7FFF, self)`
  (`gApplyTriggerAttachmentContact.c:100-104`); with bit `0x02` clear it retires
  the source entity (`:105-107`). So the message that would run the pad's
  purchase script is pinned to message 11 through the contact handler. What the
  decomp still cannot settle is whether `+0x94` actually holds the purchase
  script offset for a type-14 pad: `gInitEntityBase.c:107-115` writes the spawn
  offset triple at `+0x94`/`+0x98`/`+0x9C` (`off->x` at `+0x94`) and
  `gInitTriggerAttachmentEntity` calls the base handler first
  (`gInitTriggerAttachmentEntity.c:108`) without writing `+0x94` afterwards, so
  the two struct guesses conflict. The divergence verdict rests on the position
  gates, which are cross-validated across files, not on the script-dispatch
  word.
- Filtered context counts at this base (required-retail, after building the
  Assets test project; failed / passed / skipped, each exit 0):
  `HeavyUnitPurchaseEnableTests` 0 / 9 / 0; `PurchasePathTests` 0 / 44 / 0.
  The unfiltered full suite was not run here; the orchestrator runs it at the
  integrated head.

## Task

Reproduce the retail type-14 position gate in the port's pad scan: the
collision-grid pair test's shape — approximate radial horizontal distance
against the width-sum bound and `|dy|` against the height-sum bound, both sums
of the raw pad `+0x24` word and the walker's frame-record width/height words
scaled by 16 — instead of the per-axis radius + extent box, without inventing a
box and without changing the shipped records. First settle the `+0x94`
script-word conflict (from the disassembly if the decomp cannot), so the fix
lands on the production path retail actually uses rather than on an assumed
dispatch. Keep the C function boundaries, rounding and strictness.

## Acceptance

- A walker at the worked-example offset (10000 units east of CONFT pad 47)
  no longer fires the pad through the production scan, and a walker inside the
  retail sums (within 9920 horizontal / 9568 vertical for the shipped records)
  still does — asserted through the production path from the disc records, not
  from constructed fixtures.
- The new gate matches the C pair test's shape with exact citations
  (approximate radial distance, `<< 4` width/height sums, strictness, message-11
  contact delivery), and the `+0x94` question is either resolved or recorded as
  unresolved with the reason.
- The filtered classes named by todo 157 stay green at their current counts
  (`HeavyUnitPurchaseEnableTests` 0 / 9 / 0, `PurchasePathTests` 0 / 44 / 0 at
  base `4a190bb1`), and a targeted mutation of the new gate fails the new
  boundary test.
- Retail-device or captured-frame confirmation of the boundary remains separate
  evidence; no such result is claimed here.
