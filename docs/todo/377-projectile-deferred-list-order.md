Status: OPEN — projectile blast semantics are assigned to message 4, but their shared deferred scheduling, kind-0xF contact step and list order are not faithfully represented.

## Problem and evidence

`gRunSoloSessionFrame.c:178-183` culls, broadcasts message 6 and processes deferred updates
before `gRunEntityWorldTick`; `gProcessDeferredEntityUpdates.c:49-66` walks the active entity
table in order and dispatches message 4 to each qualifying entity. Kind-7 message 4 invokes
`gUpdateLinkedDamageSource` (`jtbl_80011380` at `asm/us/main.s:1548-1560`); direct and kind-0xF
message 4 call the radial walk (`gHandleDirectShotProjectile.c:163-174`,
`gHandleProjectileMessage.c:89-93`). Beams instead apply their hits in the beam update
(`gBeamPartUpdate.c:352-365`).

The scene's player kind-7 and kind-0xF movers mark retirement before `RunDeferredUpdates`, but
`LevelScene.RunDeferredUpdates` drains all regular world entries and then each player's weapon
block separately. Projectiles therefore are not interleaved with the actual active entity list or
with each other by spawn order. Enemy projectiles are held outside that list too:
`LevelEnemyFire.Tick` both advances and detonates them inside `RunEntityWorldTick`, *after* the
scene deferred walk. Its shot contact and map/leash tests prove individual blast semantics and
frame-relative pair timing, not global message order or exact interleaving with player motion.
The direct and lob helpers call radial from that tick rather than an actual message-4 dispatch.
This was present before round 2; no visible impact has yet been demonstrated. TODO 375 separately
tracks radial recipient-table admission and order.

Kind-0xF shots also skip one motion step on contact (base defect, found in review round 3):
`gStepProjectileMotion.c` still advances the shot once before the message-4 blast, whereas
`LevelWeapons.RetireKind15` marks it stopped immediately; in the probe weapons 0x22 and 0x24
blasted at the contact point. Fix: route kind 0xF through the same pending-contact path as kind 7
(`Kind15Motion.ContactPending`).

## Acceptance

- Model runtime projectiles in the real active list or an equivalent proven ordering, including
  cull membership and capacity, spawn ages, both player blocks, enemy shots and regular entities.
- Broadcast motion, run map-zone triggers, then dispatch message 4 in retail list order before
  the player world tick; preserve kind-7 direct leash retirement and contact-next-motion behavior.
- Use production-fired mixed and same-frame fixtures with independent C/disc-derived ordering;
  mutation-prove each scheduling/order arm, restore byte-identically, and run focused and full
  Retail suites. Record any separate gameplay effect rather than assuming one.
