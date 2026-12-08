## Problem

Precinct Assault still has turrets that look wrong and cannot be activated. Kai's playtest after PR
#45 (1 player): besides the turret family that Todo 112 made appear on the retail tick, there are
other gun positions on the map that render oddly and never become usable.

Related but distinct: Todo 36 covers grey remains / not-yet-erected turret state and the rebuild
timing; Todo 68 covers damage reaching a standing turret. Neither acceptance covers "renders oddly
*and* cannot be activated", so this todo carries that report on its own.
Todo 182 tracks whether shots from a firing turret damage Sky Captain, not whether the turret can be activated.

## Evidence

- Playtest report by Kai, 2026-12-01, after head `6e2ab3d` (PR #45): "es gibt noch andere geschuetze
  auf der map (precinct assault), die sehen irgendwie komisch aus und koennen nicht aktiviert
  werden".
- PR #52 playtest (`ff3104f`): Kai reports that the neutral ("wild") turrets are missing from the
  map. In the original he expects to select them and take ownership. It is not yet known whether
  these are the same records as the earlier report, or whether the missing representation is in
  the scene or the map interface.
- Todo 112 (merged in PR #45) fixed the startup countdown so Cfun T27/T29 arm the type-8 turret
  spawner on the retail tick; that family is therefore early and functional. The reported turrets are
  a different family or a different state.
- Not yet recorded: which map, which positions, which turret family (type byte / RPNS record), what
  "odd looking" means (grey remains, wrong model, wrong frame, missing parts), and whether
  "activate" is the purchase/arm action, the build state, or the attack arming that Todo 102 shows is
  never installed for type 11.

## Task

Identify the turret family at the reported positions from the disc data (CONFT records, spawner
commands) and compare its port rendering and activation path with the PS1 original. Fix only proven
deviations; if the odd look turns out to be a legitimate destroyed/erected state, say so and close the
todo instead of changing art.

## Parity audit

- **.NET vs PS1 — affected instance not identified; not safe to assume a missing activation.** `Type11AttackKeyTests.cs:41-62` identifies 12 CONFT type-11 spawner records and 24 map records; the live-spawn case (`:66-102`) confirms no attack slot. `gHandleType11EntityMessages.c:60-100` also does not install one. This can explain inactivity **if** the reported object is type 11, but does not explain an odd-looking model or rule out a different type/state.
- **Resolution.** Locate one reported object in a matched PS1 and port scene (map, world cell, team and screenshot). Decode the record offset/type and separate base/child pose, variant, build state and scheduler or input event. Compare type 11 to `gHandleType11EntityMessages`, type 8 to `gUpdatePropTick.c:170-195` and destroyed bases to Todo 36. If the record is only a stand, do not add an activation action it never had.
- **Reuse.** `Type11AttackKeyTests` for non-firing props, `TurretFireDeliveryTests.ConftType8Turret26_FireRequestBecomesSceneShot_DirectionFollowsTurretPose` for the working linked family, and `csac-spawner.vectors` for slot timing only. None identifies the reported object.
- **New tests.** Once identified, lock the exact record/model/pose in a real rendered frame and test its original activation input/script and expected follow-up state. Use a nearby different family as a control, or assert no activation if the matched retail object is inert. Until then keep both symptoms unconfirmed.

## Acceptance

- The reported family is named with its record offset and C evidence.
- Each visible deviation is either fixed with a production-path test or proven to match the original.
- A turret of that family can be activated in the same way as in the original, verified through the
  production input path.
- Identify the original representation and takeover input for the reported neutral turrets. At a
  verified retail location the turret is visible, can be selected as in the original, and changes
  to the correct team when taken over. Verify through live input and the actual renderer.

## Open

- Positions and family of the affected turrets; nothing about them is proven yet.
- Whether the family is the type-11 record set that Todo 102 proved never installs its attack slot.
