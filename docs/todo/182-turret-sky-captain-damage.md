## Problem

During the Precinct Assault playtest, turret fire appeared not to damage Sky Captain. It is not yet known whether the shots missed, a valid contact did not change health, or the feedback was misleading. This is not a confirmed regression.

## Status

PARTIAL (task/eight-1208-182) — the membership divergence is fixed and, since #183 (d38c232 aim,
7726333 contact, b239997 player pair), the CONFT record-26 scenario matches the original on every
sampled frame; the playtest occurrence is unidentified.

- Delivered slice (candidate membership, `b2f46ec`): retail offers the Sky Captain drone (a normal
  D_800A8F90 member) to every projectile pair, but the port's enemy-shot contact pass never saw it,
  so no turret bolt could change its health. `LevelEnemyFire.DeliverContacts` now also walks
  `EntityWorld.ExtraRadialRecipients`. Damage rules are unchanged.
- Delivered by #183 (`task/eight-1208-183`; d38c232 aim, 7726333 contact, b239997 player pair;
  todo file closed in package 1214): the turret aims at the drone's `obj+0x5C` pair centre and the
  enemy-shot contact pass runs the part test with the bolt model's box after the coarse gate. On
  the unadjusted trajectory the port's first contact (frame 176) now equals the first frame the
  original pair code accepts; the original rejects frame 175 (coarse pass, part mask 0) as the
  port now does.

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

## Reconciliation of the two runs (Opus, base `bb195c8`)

Re-ran `bash obj/todo182-qemu/run_probe.sh` (exit 0, `ALL_CASES_PASS`, 5088 COP2 traps). What the
two sides actually show:

- **Fired.** The port fires (production frame, `FiredCount` rises, bolt in flight). The original
  side never executed targeting or projectile spawn: the QEMU probe starts at the pair pass with the
  bolt state copied from the `.NET` trace. "Fired" on the original side is source-derived only
  (`gFireEntityWeapon.c:241-256` type 2 → `gSpawnDirectShot`), not observed.
- **Contact, same trajectory.** On the unadjusted `.NET` trajectory the port accepts at frame 21
  (coarse `ReachesPartTest` with a 0x400 bolt box). The original rejects every sampled frame 21–39:
  frame 21 by `gTestPartPairHit` (mask 0, case F), frames 24–31 by the
  `gTestEntityPairCollision.c:94` height slab (`|dy| >= 2896`, case U at frame 27), the rest by
  the coarse gate. So **with the current port aim, the original would leave health at 750 where the
  port goes 750 → 650.**
- **The 650 positive is a different trajectory.** Cases A/B/G/H move the bolt Y by −2912 (to the
  drone's `obj+0x5C` height); they prove the original pair/damage chain accepts a turret bolt on
  the drone, not that it accepts the port's bolt.
- **Cause of the height gap (source-proven).** `gFireEntityWeapon.c:254-256` aims type 2 at
  `s1 + 0x5C` (`gSolveLeadDirection`), and the drone's `+0x5C` is the basis-transformed 3DBB frame
  centre written last in every drone tick (`gUpdateStrategicDrone.c:233` → `gUpdateHoverEnemy.c:381-384`),
  the value the port already computes as `SkyCaptainTarget.PairCoord`.
  `LevelSceneArmy.SyncArmySkyCaptainCandidate` publishes `drone.Body.Pos` (`+0x50`) as `Vec5C`.
- **Experimental aim fix (not delivered, see #183).** Publishing `PairCoord` as the candidate's
  `Vec5C` and regenerating the trace from the unchanged positive test scenario gives: first shot
  frame 10, port contact frame 175 (750 → 650). Running the original pair code on that **unadjusted**
  trajectory (private copy `obj/todo182-qemu-postfix/`, exit 0, `ALL_CASES_PASS`, 6464 COP2 traps):
  frame 175 part mask 0 (reject), frames 176–184 `0x80004000`, message 11, 750 → 650,
  `+0x24 = 0x02092348`, script 1 (src 26); frames 185+ reject. Same outcome in both, contact one
  frame earlier in the port (coarse-only gate). The patch is not committed because it turns six
  existing out-of-scope tests red; details in #183.

## Acceptance

- Identify the map, turret record/type and team, weapon, and target state. Record whether the shot
  was fired, whether contact was accepted, and Sky Captain's health before and after the shot in
  both versions. — Identified (CONFT record 26, type 8, team 1, key 3 type 2, damage 100; drone
  record 287, 750). Port: fired yes, contact accepted, 750 → 650. Original: firing not executed
  (source only); on the port's trajectory contact rejected, health 750; on a −2912 Y-adjusted
  replay, accepted, 750 → 650. Met since #183: port contact frame 176, 750 → 650; original on the
  same unadjusted trajectory rejects 175 and accepts 176–184, 750 → 650 (QEMU probe regenerated
  from the delivered port).
- If the port diverges, cover the corrected behavior with a regression test that fires through the
  production turret update and asserts the resulting health; do not inject the hit directly. Include
  a miss or rejection control. — Met: `TurretSkyCaptainDamageTests` (positive 750 → 650 RED without
  `b2f46ec`; grounded-corpse rejection control; since #183 also
  `OwnTurretShotThatPassesTheCoarseGateBetweenTheDronePartsDoesNotDamageIt` as the part-miss
  control). Since d38c232 the positive passes on the trajectory the original accepts from frame
  176 (QEMU probe, see Evidence); trajectory parity is pinned by
  `OwnTurretDirectShotDamagesTheSkyCaptainItTargets` (frames 175/176).

## Open

- Carried from #183 (closed in package 1214): the player pair of the enemy-shot contact pass is
  closed by b239997, with limits of its evidence: the walker's basis, position and frame fed to
  the retail chain are the port's (no original run of the scenario exists), the pair is entered
  directly at `func_800623FC` (the grid sweep `gSweepCollisionGridPairs` and the player's own
  message-11 handler are outside the probe), and the six spawn-frame fixtures have no in-flight
  sample.
- Carried from #183: **frame-record radius/height/width of other model instances.**
  `CollisionCoord.FromModel` binds the frame-0 triple for every member (`LiveEntity.PairCoord`,
  the Sky Captain drone, Csac units, linked props) while `gSetModelFrame.c:98-104` rewrites it
  from the current frame record on every frame change; the player pair now applies the frame
  record locally in `LevelScene`. No decision changed on the sampled player frames, and the drone
  side was not re-measured; left open rather than changing `FromModel` for every caller.
- Carried from #183: the drone's attack-world view (`LevelSceneSkyCaptain.cs`, `Vec5C = o.Pos`)
  was not changed. Its LOS endpoint is the same `+0x5C` word in the original, but the drone's own
  slots and search were not exercised against the original, so there is no evidence either way.
- A pure geometric miss could not be arranged through the production path; retail's miss (case C),
  owner gate (D), `+0x24` `0x80` guard (E), and part miss (F) are covered by the original-side
  probe only.
- The exact playtest occurrence (map, turret, moment) remains unidentified; record 26 on CONFT is
  the candidate named in this todo, not Kai's unrecorded live playtest. The CONFT scenario now
  matches in both versions; close this todo with Kai's decision on the playtest.
