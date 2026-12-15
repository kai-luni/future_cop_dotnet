## Problem

In Precinct Assault neutral turrets can now be taken over, but they do not shoot. Kai's playtest of
package 1216 (PR #72), 2026-12-15: "neutral turrets can now be taken over in precint assault, but
they dont shoot".

This is the object family of todo 250 (captured type-0x24 outposts), whose look fix is in package
1216. The report is about the firing half: 250 concluded that firing is retail-inert for this
family, and this playtest is the evidence that the question is still open - the earlier conclusion
may have missed the trigger, the target class or the family Kai captured.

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
  `gTryCaptureObjective.c:112`); the type-8 Csac turrets and the other linked-prop types are not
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

## Implementation

Settled: the port matches retail, and retail cannot fire this family. The claimed outpost keeps an
attack slot that is armed and stepped every frame, whose class-4 filter names a team that exists
nowhere in the shipped data, and nothing in the capture, the capture script, the child part or the
remaining tick writes that filter. No production change was needed or made; the delivery is the
census below plus one production-path regression that pins it.

- **Family and records.** The captured object is the type-0x24 outpost pair of todo 250: 32 `Csac`
  records of `PA/CONFT.MIS` (ids 13, 40, 41, 42, 44, 46, 61, 112, 113, 118, 119, 148, 165, 181,
  209, 216, 265..280), team `+0x1C` = 0 on all 32. The same family exists in the other four
  missions: HK.MIS 35, JOKE.MIS 29, OVMP.MIS 39, SLIM.MIS 29 records - 164 in total, and every one
  of them carries the *identical* 16-byte attack descriptor at tACT `+0x24`:
  `03 00 | 06 02 | 03 | 04 | 0A 00 | 00 10 | 00 10 | 00 18 | 20 00`
  = key 3, flag word `0x0206`, search mode 3, target class 4, filter value `0x000A`, half-angles
  `0x1000`/`0x1000`, range word `0x1800`, rate word `0x20` (struct `Unk60668In`,
  `80060668.c:15-25`; the port's reader is `LinkedTurretPlacement.ReadDescriptor`).
- **The slot is installed, and it stays installed.** `gInitObjectFromDef` copies that block into
  `obj+0xA0` unconditionally (`8002C584.c:393` -> func_80060668): class byte `+0x06` = 4, value word
  `+0x08` = 10 (`80060668.c:86-104`; ported as `EnemyAttackScheduler.InitSlot`). Capture writes
  `other->unk18` into `self+0x18` and `self->unk104->+0x18`, `+0xA6` = 4, `+0xDE` = 4,
  `+0xA8`/`+0xDC` = opposing team, `+0x23` = mark, `+0x92`/`+0x93` = counters, `+0xFE` = mode and
  clears bit 0 of `+0x24` (`8002D1A0.c:197-212`) - not one of those is inside `+0xA0..+0xC7`, so
  the claimed tower keeps class 4 / value 10 for either claim mode.
- **The slot is armed immediately, not after 601 ticks.** The prop tick steps it every frame -
  `if (self->script) gStepAttackScheduler(&self->script, dt, self, 0, 1);`
  (`gUpdatePropTick.c:172`, fire flag 1, no second object) - and all scheduler gates pass: key 3 is
  CONFT's definition tACT id 4 (`AttackDefinitionLoader`), type `+0x01` = 2, gate `+0x02` =
  `0x4E20`, and `0x0206` carries none of `0x20`, `0x100`, `0x4000`, `0x8000`
  (`80060238.c:169-177`). Definition 4 ships one burst (`+0x06` = 1), `+0x08` = 601, `+0x0A` = 0,
  so the repeat branch (`80060238.c:182-199`) is taken, its step is 0 and `+0x22` is set on the
  first tick; the slot then re-acquires every 602 frames (retry reload `(0x20 << 12) / 218` = 601,
  `800600E8.c:71-76`). Todo 250's "the timeline raises `+0x22` after 601 ticks" conflated the two:
  601 is the retry reload, `+0x22` is already 1.
- **Acquisition finds nothing, in any owner state.** `gAcquireAttackTarget` searches through
  `gFindTargetEntity` with the slot's class 4 and value 10 (`80060238.c:273`, `800600E8.c:74-76`);
  class 4 rejects every candidate whose team byte `+0x18` differs from the value
  (`gFindTargetEntity.c:130-132`). A census of all 374 tACT entity records of CONFT.MIS finds
  teams 0, 1 and 2 only - no record carries `+0x1C` = `0x0A` - so the search returns null, `+0x18`
  stays null, and `80060238.c:265-283` returns 0 before func_8005F6E8. The cone and range are not
  the block: the `0x1000` half-angles yield the `0xFFFF0000` "no cone" cosine
  (`8006062C.c:31-41`) and `0x1800 << 4` covers 6144 world units.
- **The field means "the team to fight" everywhere else, and there it works.** The families that do
  shoot ship the enemy team in the same `+0x2A` word of their own tACT `+0x24` block: type 8 (32
  records, 1 or 2), type 5 (10 records, 1/2), type 9 (12 records, 1/2), type 0x1C (2 records, 1/2),
  type 0x25 (4 records, 1). The outpost family ships 10 - a value no owner can have, since a
  capture only ever alternates between 1 and 2. That is the whole difference between a turret that
  fires (todo 67's type-8 record 26, class 4 / value 2 in `TurretFireDeliveryTests`) and the
  claimed outpost.
- **The capture script cannot change it.** All 32 CONFT outposts share one header script triple
  (damage 1807, retire 1807, capture 1595); offset 1595 of the RPNS pool is `63 03 1E` - 
  `SessionPointerBank[3] = 63`, the id the port's capture test observes - and END. The whole
  CONFT.MIS RPNS pool holds 80 three-operand command sites (ops 56-58) and the only kinds they send
  are `0x3C`, `0x3D`, `0x3E`, `0x44`, `0x4C` and `0x7A`; none is in `0x1F..0x23` or `0x26`, the set
  `gApplyAttackCommands` (`8005FFB8.c:80-101`) needs to rewrite class, value or definition.
- **No other part of the pair carries a slot.** The type-0x11 child shaft is spawned through
  `gInitType11Entity`, which installs no attack slot, and `gHandleType11EntityMessages` case 6 only
  advances the animation (`8002DEA8.c:91-96`); `obj+0x100` is null for type 0x24
  (`8002C584.c:323`). The remaining arm of `gUpdatePropTick` is dead as well: the family runs with
  `+0xDF` = `0x19`, so `gUpdatePropTick.c:182` takes the fixed-target branch, and `+0xB8`/`+0xBC`
  are exactly the scheduler's cached target pointer and id - null forever. The class-4 own search
  at `:195` (class `+0xDC` = opposing team, mode `+0xDE` = 4, i.e. a working self-defence rule) is
  unreachable while bit `0x10` of `+0xDF` is set.
- **What the report would need.** An entity command `0x1F..0x23` (class/value) or `0x26`
  (definition) delivered into the outpost's `+0x0C` queue - the only writer besides the record - or
  a record edit of `+0x2A..+0x2B` to the enemy team of the capturing side. Neither exists in any
  shipped mission, and a capture cannot know which team to name while the record is shared.

## Status

Settled with evidence on branch `task/1217-273`; **no production change** (the port already matches
retail, common rules: do not invent a change).

- **Acceptance 1 - met.** Family, record ids, capture, slot fields and search filter are named in
  `## Implementation`, with the full shipped census (164 type-0x24 records over all five missions,
  one descriptor) and the contrast against the five families that do carry a team in that word.
- **Acceptance 2 - not applicable.** No divergence was proven, so there is no fix to be red
  without. The new regression
  `ConftPlayerCaptureTests.CapturedOutpostStaysInert_ItsShippedClassFourFilterNamesTeamTen`
  instead pins both halves on the production path: the shipped descriptor installed through
  `EnemyAttackScheduler.InitSlot` and stepped 800 times through `EnemyAttackScheduler.Step` with a
  team-2 candidate in range (armed on the first tick, no shot, no target), the same slot acquiring
  that candidate once the field carries the `2` the firing families ship
  (`EnemyAttackScheduler.Acquire`), and the real scene, where outpost 113 is claimed through
  `AdvanceSoloFrame` and the Sky Captain's drone (type 0x25, team 2) then stands inside the shipped
  acquisition box for 60 frames without a shot. Sensitivity measured by mutating
  `EnemyAttackScheduler.ClassFilter` case 4 to accept every candidate: the test fails at
  `Assert.Null(slot.Target18)` (1 failed / 1 run); the file was restored byte-identically
  (`sha256sum` 0a9e0787...c2b89 before and after), rebuilt and re-run green.
- **Acceptance 3 - met.** Full retail suites on this head with `FC_REQUIRE_RETAIL=1
  FC_RETAIL_DISC=<repo>/build/disc/files`:
  `FutureCop.Assets.Tests` 5164 passed / 0 failed / 0 skipped (base 5163 plus the new test),
  `FutureCop.Gpu.Tests` 144 passed / 0 failed / 0 skipped. No golden changed - the fix moves no
  pixel because there is no fix.

## Open

- Kai's re-test: a claimed outpost will still not shoot, and that is the original's outcome. If a
  captured tower is *supposed* to defend itself, it is a design change (record field `+0x2A` plus a
  command path that names the opposing team after the claim), not a port fix, and needs a decision
  before any code is written.
- Latent, carried over from todo 250: the message-6 prop tick itself (`gUpdatePropTick`,
  `8002CC30`) is still not ported for type 0x24 - the port's `CaptureObjective.HandleMessage` case
  6 returns 0. That is the same observable result for this data (no turn, no fire, no animation
  step), but it means the slot install and the scheduler step of this family have no port site yet.
