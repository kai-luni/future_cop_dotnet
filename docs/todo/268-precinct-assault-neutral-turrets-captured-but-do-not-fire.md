## Problem

In Precinct Assault neutral turrets can now be taken over, but they do not shoot. Kai's playtest of
package 1216 (PR #72), 2026-12-15: "neutral turrets can now be taken over in precint assault, but
they dont shoot".

This is the object family of todo 250 (captured type-0x24 outposts): its look fix is in package
1216 and the towers now stand right. The report is about the firing half: 250 concluded that
firing is retail-inert for this family, and this playtest is the evidence that the question is
still open - the earlier conclusion may have missed the trigger, the target class or the family
Kai captured.

## Evidence

- Report above. Which tower (record id, cell), position relative to which enemy (ground unit,
  turret, Sky Captain), after which capture claim and whether the tower was ever seen firing are
  not recorded yet.
- Todo 250's firing conclusion: `obj+0xA0` is installed from tACT `+0x24` unconditionally
  (`8002C584.c:393`, func_80060668): key 3, flag word `0x0206`, search mode 3, target class 4,
  filter value 10, range word `0x1800`, cone words `0x1000`, retry rate `0x20`. Class 4 compares the
  candidate team byte `+0x18` against the value (`gFindTargetEntity.c:130`: `if (o->unk18 != val)
  continue`); capture writes team 1 or 2 (`gTryCaptureObjective.c:197-200`), so with value 10
  nothing matches. Todo 250 records that as no fire in retail, but only for the neutral spawn state
  and that filter value; the filter value, the slot fields and the search modes of a claimed tower
  were not re-checked after capture.
- Capture path: only type 0x24 calls `gTryCaptureObjective` (message 10 of func_8002D664,
  `gTryCaptureObjective.c:112`); the type-8 Csac turrets and the linked-prop families are not
  capturable in the C. Port entry points: `CaptureObjective.TryCapture`
  (`CaptureObjective.cs:363-395`), `LevelScenePlayerCapture.AdvancePlayerCapture`
  (`LevelScenePlayerCapture.cs:22-44`), the attack slot install in `EntityLifecycle` /
  the prop tick (`gUpdatePropTick`), and the firing scheduler/fire path the type-0x24 tick feeds.
- The capture is proximity-based (`gTryCaptureObjective.c:153-195`), so the tower claimed is the
  one the player's mech stood next to; the report does not say whether the player was team 1 or 2
  (claim mode 1 or 2) or where an enemy stood.

## Task

1. Pin the report: record id, cell, claim mode/team, which towers Kai captured, whether a target
   was in range at any point, and what "shoot" was expected to hit.
2. Re-check the firing path of the *captured* type-0x24 outpost against the C: the `+0xA0` slot
   fields after capture, the scheduler gates (`80060238.c:169-176`), the timeline that raises
   `+0x22`, the class-4 filter value and what `+0x18` of the candidates is at that moment, and
   whether any other family of the captured tower pair (child part type-0x11, the outpost
   platform) carries its own attack slot. Fix a proven divergence on the production path.
3. If retail really never fires for any captured tower family (C evidence for the shipped CONFT
   records), record that and close this todo with the evidence, or name the missing trigger the
   playtest would need.

## Acceptance

- The captured tower family and record ids are named with the C evidence for its capture, attack
  slot and search filter, or the family is proven to have no firing path in retail.
- A proven firing divergence is fixed with a production-path regression that is red without the fix
  and green after restoring the file byte-identically.
- The full retail Assets and Gpu suites pass; no golden changes unless the fix moves drawn pixels,
  and then re-derived and explained.
