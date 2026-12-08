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

### Matched original run (unchanged C/asm under qemu-mipsel)

Reproducible replacement probe built from read-only PS1 decomp `/home/kai-luni/git/future-cop-lapd-ps1`
at `76bbd148d7ffcbe195079bd9cd1d5aed738f094f` (using `gcc-2.7.2-cdk`, `maspsx.py`, `fix_align.py`,
`crt0.s`, and `$HOME/.local/share/qemu-user/extracted/usr/bin/qemu-mipsel`; preserved with inputs
provenance and raw stdout under git-ignored `obj/todo182-qemu/`).

Linked unchanged PS1 units: `gProcessCellCollisionPairs` (`func_800623FC`),
`gTestEntityPairCollision` (`func_800620D8`), `gTestPartPairHit` (`func_80061CAC`) with all
leaves (`gFindFirstOverlappingModelBox` `func_800618CC`, `gBoxOverlapBitmask` `func_800619C0`,
`gBuildViewMatrix` `func_80018860`, `gTransposeMatrix3x3` `func_80019470`, `gMulMatrixVector`
`func_8001A81C`, `gTransformPointQ16` `func_8001A970`, plus retail GTE asm `gGteLoadRotation`
`func_80010820` and `gGteTransformWords` `func_8001006C`), `gHandleDirectShotProjectile`
(`func_80036624`), `gHandleStrategicDroneMessage` (`func_800357C0`), `gHandleTumblingFlyer`
(`func_80032F3C`), `gEntityBaseHandler` (`func_8002AD58`), `gApplyEntityBaseDamage`
(`func_8002AA1C`), `gFlagQuartileChange` (`func_8003BA50`), and `gQuarterIndex` (`func_8003B65C`).

Declared shims/substitutions (all unreached externs are fail-traps):
- **COP2 instructions**: `qemu-mipsel` lacks PS1 GTE hardware, so `ctc2`/`mtc2`/`mfc2`/`mvmva` in
  `func_80010820` and `func_8001006C` trap on `SIGILL` into a software GTE register file
  (mirroring `tests/host/env_harness.c`; 5088 traps executed).
- **`func_800357C0` jump table**: `gHandleStrategicDroneMessage.c` compiles `label_table.2` in
  `.rdata` while referencing extern `jtbl_80011318`; the build script aliases `jtbl_80011318` to
  `label_table.2` in the generated assembly without modifying the PS1 source.
- **Inputs & flight basis**: seeded from retail `PA/CONFT.MIS` (SHA-256 `d0e32fdf...`) and
  `SLUS_007.39` (SHA-256 `892f8482...`) plus the `TurretSkyCaptainDamageTests` frame trace
  (turret 26 fires frame 10, `.NET` hits frame 21, closest approach frame 27 `octDist` 3840),
  using `ShotMotion.FlightBasis` for the bolt's 3x3 basis to avoid `func_80019904`'s `$gp+0x39C`
  small-data table, and a counter/recorder stub for `func_80069D68` (`gInterpretEntityScript`).
- **Aim-height alignment on the positive pair (`dy = -2912`)**: in the unadjusted `.NET` trace,
  `LevelSceneArmy.SyncArmySkyCaptainCandidate` publishes `drone.Body.Pos.Y` (`17833`) to `Vec5CY`
  rather than retail `obj+0x5C` (`PairCoord.Y` `15200`). Along that unadjusted trajectory
  `gTestPartPairHit` still overlaps on frames 24–31 (`0x80004000`), while
  `gTestEntityPairCollision:94` rejects `|dy| >= 2896` (`2896` at frame 24, `2912` at frame 27;
  Case U). Aligning the frame-27 bolt Y to `PairCoord.Y` (`15200`) passes both `gTestEntityPairCollision`
  and `gTestPartPairHit` across frames 22–29.

| Case (at frame 27 unless noted) | `gTestPartPairHit` | Msg 11 (`bolt` / `drone`) | Drone health / `+0x24` |
| --- | --- | --- | --- |
| U unadjusted `.NET` frame 27 (`\|dy\|=2912 >= 2896`) | `0x80004000` (bypassed by `:94`) | 0 / 0 | 750 / `0x00092348` |
| A positive, bolt first in cell (`PairCoord.Y` aligned) | `0x80004000` | 1 (`val1c=-1`) / 1 (`0x40008000`) | 650 / `0x02092348`, script 1 (`src=26`) |
| B positive, drone first in cell | `0x40008000` | 1 (`val1c=-1`) / 1 (`0x40008000`) | 650 / `0x02092348`, script 1 (`src=26`) |
| C negative control: `+0x8000` X miss | not reached | 0 / 0 | 750 / `0x00092348` |
| D negative control: owner gate (`drone.id14 = 26`) | not reached (`msg10` ret `0`) | 0 / 0 | 750 / `0x00092348` |
| E negative control: invulnerable (`+0x24 \|= 0x80`) | `0x80004000` | 1 (`val1c=-1`) / 1 (`0x40008000`) | 750 / `0x000923c8`, script 0 |
| F negative control: `.NET` hit frame 21 (coarse pass, part miss) | `0x00000000` | 0 / 0 | 750 / `0x00092348` |
| G positive: local player id match in `func_800357C0` | `0x80004000` | 1 / 1 | 650 / `0x02092348`, `D_8009FA94->unkE0=5` |
| H positive: three contacts | `0x80004000` | 3 / 3 | 750 → 450 |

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
- Impact behavior (source-verified; live audio/video not claimed from source):
  - `gFireEntityWeapon.c:202–203,341,414–449` and `EnemyWeaponFire.cs:62,77,188,250–267`:
    `flagC8` starts at `0` (`EnemyWeaponFire.cs:62`, `flagC8 = false`) and is only set to
    `s2->unk1A != 0` (`s2.W1A != 0`, impact column 43) in `case 12` (tracer beam,
    `gFireEntityWeapon.c:341`, `EnemyWeaponFire.cs:188`), which gates
    `gSpawnTypeAtOwner(..., s2->unk1A, ..., 0x800)` at `gFireEntityWeapon.c:444–449`
    (`EnemyWeaponFire.cs:263–267`). Type 2 takes `default:` (`gFireEntityWeapon.c:414–417`), so
    type 2 never opens `flagC8`; it only opens `s7` (`s2->unk1B != 0`, on-fire muzzle column 220,
    `gFireEntityWeapon.c:202,431–442`, `EnemyWeaponFire.cs:77,250–262`).
  - `gHandleDirectShotProjectile.c:144–157`: on message 11, a non-mode-`0x15` projectile (`mode == 2`)
    sets `self->val1c = -1` and returns `0` without spawning an impact effect or playing audio.
  - HP (`+0x1C`) and damaged flag (`+0x24` bit `0x02000000`) are updated independently in
    `gApplyEntityBaseDamage.c:100–103` (`EntityLifecycle.ApplyBaseDamage`);
    `TurretSkyCaptainDamageTests.cs:100–102` asserts `target.Health == 650`,
    `(short)drone.Body.F1C == 650`, and `(target.Flags & LiveEntity.DamagedFlag) != 0`, while
    `OwnTurretShotInFlightDoesNotDamageAGroundedCorpse` (`:145–148`) asserts `!sky.Visible`,
    `target.PairCoord == null`, `target.Health == 750`, and `(target.Flags & LiveEntity.DamagedFlag) == 0`.

## Acceptance

- Identify the map, turret record/type and team, weapon, and target state. Record whether the shot was fired, whether contact was accepted, and Sky Captain's health before and after the shot in both versions. — Done above: fired yes in both; contact accepted in retail (probe Cases A/B with `PairCoord.Y` alignment; unadjusted `.NET` trajectory hits coarse `0x400` in port at frame 21 vs `|dy| >= 2896` slab gate at `:94` on frames 24–31 in retail) and in the port after the fix, not before; health 750 → 650 in both.
- If the port diverges, cover the corrected behavior with a regression test that fires through the production turret update and asserts the resulting health; do not inject the hit directly. Include a miss or rejection control. If the behavior already matches the original in the reported case, document the evidence instead of changing damage rules. — Done: `TurretSkyCaptainDamageTests` (2 passed, 0 failed, 0 skipped with `FC_REQUIRE_RETAIL=1`).

## Open

- A pure geometric miss could not be arranged through the production path: the drone's pair
  volume (radius 10736 plus the bolt's 1024) is large against the slot range and the bolt leash
  (both 6144 << 4), and the turret aims at the drone. The rejection control therefore uses the
  grounded corpse; retail's miss (probe Case C), owner gate (Case D), `+0x24` `0x80` guard
  (Case E), and frame-21 part-miss (Case F) are covered by the original-side probe only.
- `LevelEnemyFire` still accepts a contact on the coarse pair gate alone
  (`EntityPairCollision.ReachesPartTest`) and gives its bolt a 0x400/0x400/0x400 coordinate, while
  retail runs the two-sided part test (`gTestPartPairHit`, models 56 and 14 both carry parts) and
  the bolt's own 3DBB radius 280 << 4 (`H = 0`). Additionally, `LevelSceneArmy.SyncArmySkyCaptainCandidate`
  publishes `drone.Body.Pos` rather than `PairCoord` (`obj+0x5C`) into `Vec5C`, shifting the port's
  turret aim ~2633 units higher in Y on the `TurretSkyCaptainDamageTests` frame. These pre-existing
  port behaviors are not changed here.
- The exact playtest occurrence (map, turret, moment) remains unidentified; the resolved scenario
  is record 26 on CONFT, the candidate named in this todo (not equated with Kai's unrecorded live playtest).
