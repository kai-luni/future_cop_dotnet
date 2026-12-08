## Problem

During the Precinct Assault playtest, turret fire appeared not to damage Sky Captain. It is not yet known whether the shots missed, a valid contact did not change health, or the feedback was misleading. This is not a confirmed regression.

## Status

FIXED (task/eight-1208-182) — a demonstrated port divergence, not a miss and not misleading feedback.
Retail delivers a turret's type-2 direct shot to the Sky Captain drone through the region pair pass
and subtracts the weapon damage from its health; the port never offered the drone to its enemy-shot
contact pass, so a bolt that reached the drone changed nothing. `LevelEnemyFire.DeliverContacts` now
adds the world's `ExtraRadialRecipients` (the port's list for retail table members kept outside
`Active`, which already holds the Captain) to its candidates. Damage rules are unchanged.

## Evidence

- Kai reported the symptom while discussing the playtest of PR #55 (`d980510f`). The exact build that showed the symptom, map, turret type and location, shot path, and before/after health were not recorded.
- `TurretFireDeliveryTests.cs:33–40,89–101` verifies that CONFT type-8 turret record 26 targets Sky Captain and fires from its live muzzle; it does not assert a hit or a health change. `TurretTargetingTests.cs:85` checks damage to the player walker, a different target. Delivered Todo 59 (PR #32) covers Sky Captain radial damage, not this turret-to-target path. Todo 120 tracks turret appearance and activation, not damage from a firing turret.
- Port entry points: `LevelEnemyFire.cs:506–556` dispatches direct-shot contact; `LevelSceneSkyCaptain.cs:1103–1126` provides Sky Captain's moving collision center. PS1 starting points: `gFireEntityWeapon.c:414–416` for direct-shot spawn and `gHandleDirectShotProjectile.c:127–156` for pair gating and contact. Select the actual weapon path from the retail record before interpreting either code path.

### Resolved scenario (retail data)

- Map `PA/CONFT.MIS`. CONFT type-8 record 26, team 1 (the player's team), health 500, at
  (605936, 15056, 836128). Its obj +0xA0 slot: key 3, flags 0x4246, class-4 search value 2 (the
  enemy team), range 6144. Attack definition key 3 is type 2 (direct shot): damage +0x0C 100, lead
  speed +0x12 13, leash +0x16 6144, impact column 43, muzzle column 220, bolt model 14.
- Sky Captain: record 287, type 0x25, team 2, health 750, model 56, record flags 0x92348
  (bits 0x200 and 0x2000 set, no 0x800000). Its three slots are attack types 12, 3 and 4, so the
  drone itself never fires a type-2 bolt in this data.
- Retail chain for the pair: the region grid walks the whole D_800A8F90 table
  (`gBuildSingleViewObjectGrid.c`, drone included); `gProcessCellCollisionPairs.c:48–52` needs
  0x2200 in the OR of both flag words (the bolt's 0x0084030B carries 0x200, the drone's 0x92348
  carries 0x200 and 0x2000) and asks message 10 only of the 0x800000 side (the bolt);
  `gHandleDirectShotProjectile.c:127–143` only vetoes the owner record, a same-kind type-2
  projectile and the types 0x12/0x15 owners, none of which is the drone; `gTestEntityPairCollision.c:91–100`
  then runs `gTestPartPairHit` and sends message 11 to both; the drone's `func_800357C0`
  message 11 only latches the AI event word for the local player's id and falls to
  `func_80032F3C` → `gEntityBaseHandler` case 11 → `gApplyEntityBaseDamage`, which subtracts the
  projectile's +0x1A from +0x1C unless +0x24 bit 0x80 is set (`8002AA1C.c:87–103`).

### Matched original run (unchanged C under qemu-mipsel)

A host probe built like `tests/host/model-part-contact/run.sh` (gcc 2.7.2, maspsx,
`crt0.s`, software model of the two COP2 helpers) links the unchanged reference units at
`76bbd148`: `gProcessCellCollisionPairs`, `gTestEntityPairCollision`, `gTestPartPairHit` with its
four leaves, `gHandleDirectShotProjectile`, `gHandleTumblingFlyer`, `gEntityBaseHandler` and
`gApplyEntityBaseDamage`. `func_800357C0` itself is not executed (computed-goto jump table); its
message-11 case is read from source and the probe calls `func_80032F3C` directly. Every other
extern is a fail-stub; the quartile notify and the damage script are counters. Inputs are the
closest-approach frame of the .NET production run below and the retail 3DBB shapes of models 56
and 14; the bolt's flight basis is the port's `ShotMotion.FlightBasis` (the original needs a
COP2 cross product). The harness was not committed (outside the owned files); its source,
inputs and output are kept in the task report.

| Case | Part test | Message 11 to drone | Drone health |
| --- | --- | --- | --- |
| A matched frame, bolt first in cell | mask 0x80004000 (bolt part 0, drone part 1) | 1 | 750 → 650, +0x24 gains 0x02000000, quartile notify 1, damage script 1 |
| B same frame, drone first | mask 0x40008000 | 1 | 750 → 650 |
| C bolt 0x8000 further along +x (miss) | not reached | 0 | 750 |
| D drone id equal to the shooter's (owner gate) | not reached | 0 | 750 |
| E drone +0x24 bit 0x80 | mask 0x80004000 | 1 | 750 (contact, no damage) |
| F three contacts | 3 | 3 | 750 → 450 |

### Matched .NET run (production frame, before the fix)

Same scene (`LevelSceneRetirementTests.FindMission()` = CONFT), record 26 spawned through
`CsacUnitSpawner`, `AdvanceSoloFrame` with the normal locomotion delta, the drone pinned 0x3000
ahead of the live muzzle: the slot acquired the drone (`TargetId` 287), fired 12 shots over 900
frames, a bolt passed within 1328 units of the drone's pair centre (radius 10736;
`ReachesPartTest` true), no `ProjectileContact` was spawned, and `SkyCaptainTarget.Health` stayed
750 → 750. Cause: `LevelEnemyFire.DeliverContacts` scanned `EntityWorld.Active` only, and the
Captain's target block is deliberately kept outside that list (`LevelScene.cs:398,576`) in
`EntityWorld.ExtraRadialRecipients`, which only the radial walk and the player's weapon path
(`Weapons.ExtraHitTargets`) consulted.

## Task

Reproduce the report with a known turret and map, starting with CONFT record 26 as a candidate, not an identification. Compare the matched PS1 and .NET cases from targeting and shot spawn through collision, damage dispatch, and resulting Sky Captain health. Record the impact feedback separately. Correct only a demonstrated parity difference.

## Resolution

- `src/FutureCop.View/LevelEnemyFire.cs`: `DeliverContacts` iterates
  `world.Active` concatenated with `world.ExtraRadialRecipients`; those entries carry no runtime
  id, so the id gate applies to the active list only. The owner gate (`PassesShotGate`), the flag-4
  skip, the null pair coordinate of the grounded corpse and the message-10 veto still apply to
  them. No damage rule, health word or message order changed.
- `tests/FutureCop.Assets.Tests/TurretSkyCaptainDamageTests.cs`:
  `OwnTurretDirectShotDamagesTheSkyCaptainItTargets` spawns record 26, pins the drone 0x8000 ahead
  of the muzzle, and asserts through `AdvanceSoloFrame` that the slot acquired and fired, a bolt was
  in flight before contact, health went 750 → 650, `Drone.Body.F1C` follows and the 0x02000000
  damaged flag is set. Without the fix it fails with 750 (RED shown by stashing the production
  change), with it 650 (GREEN).
  `OwnTurretShotInFlightDoesNotDamageAGroundedCorpse` is the rejection control: the same bolt is in
  flight when the drone becomes a corpse (+0xFA 5), and health and the damaged flag stay unchanged
  because the pair coordinate is null, as retail's flag-4 corpse stays out of the pair pass.
- Impact feedback was not examined; the port draws no hit effect for this contact beyond the
  existing muzzle effect, which was not part of the report.

## Acceptance

- Identify the map, turret record/type and team, weapon, and target state. Record whether the shot was fired, whether contact was accepted, and Sky Captain's health before and after the shot in both versions. — Done above: fired yes in both; contact accepted in retail (case A/B) and in the port after the fix, not before; health 750 → 650 in both.
- If the port diverges, cover the corrected behavior with a regression test that fires through the production turret update and asserts the resulting health; do not inject the hit directly. Include a miss or rejection control. If the behavior already matches the original in the reported case, document the evidence instead of changing damage rules. — Done: `TurretSkyCaptainDamageTests` (hit through the production frame, corpse rejection control). `FC_REQUIRE_RETAIL=1 FC_RETAIL_DISC=$PWD/build/disc/files ~/.dotnet/dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj`: 4419 passed, 0 failed.

## Open

- A pure geometric miss could not be arranged through the production path: the drone's pair
  volume (radius 10736 plus the bolt's 1024) is large against the slot range and the bolt leash
  (both 6144 << 4), and the turret aims at the drone. The rejection control therefore uses the
  grounded corpse; retail's miss (probe case C) and owner gate (case D) are covered by the
  original-side probe only.
- `LevelEnemyFire` still accepts a contact on the coarse pair gate alone
  (`EntityPairCollision.ReachesPartTest`) and gives its bolt a 0x400/0x400/0x400 coordinate, while
  retail runs the two-sided part test (`gTestPartPairHit`, models 56 and 14 both carry parts) and
  the bolt's own 3DBB radius 280 << 4. This is the pre-existing rule for every entity on that path
  (tanks, walker, outposts) and is not changed here; for the matched frame both accept.
- The exact playtest occurrence (map, turret, moment) remains unidentified; the resolved scenario
  is record 26 on CONFT, the candidate named in this todo.
