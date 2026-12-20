## Problem

During the Precinct Assault playtest, turret fire appeared not to damage Sky Captain. It is not yet known whether the shots missed, a valid contact did not change health, or the feedback was misleading. This is not a confirmed regression.

## Status

PARTIAL (re-verified on `task/1219-182` at base `7bcba6b137c1bcf2be8a763082ce01bca64359d2`). Candidate membership, pair-centre aim, the pair/part gate, committed-frame bounds and the Sky Captain animation track remain present; the six filtered classes below pass. The PR #55 playtest occurrence remains unidentified; no live visual/audio check or new original-side QEMU replay was performed. The full Retail suite is reserved for the integrated head, not run here.

- **Current port citations:** `src/FutureCop.View/LevelEnemyFire.cs:495-518,522-582` advances shots and dispatches contacts, including `ExtraRadialRecipients` at `:551` and the pair/part gates at `:536-538,563-564`. `src/FutureCop.View/LevelScene.cs:669-670,772-773` registers the Captain as an extra target/recipient, and `:3571-3592` supplies the player frame-bound pair and runs enemy fire. `src/FutureCop.View/LevelSceneArmy.cs:228-269` publishes the Captain's body position and `PairCoord` as the attack candidate; `src/FutureCop.Game/EnemyWeaponFire.cs:112-118,176,188,226-244,252-269` aims the type-2 lead at that centre, traces from the muzzle, spawns the direct shot and gates impact/muzzle effects. `src/FutureCop.Game/EntityLifecycle.cs:22-38,50-58,257-281` binds frame bounds and applies the damage/flag. `src/FutureCop.View/LevelSceneSkyCaptain.cs:479-485,1115-1120,1175-1191,1211-1221` installs/advances the track and refreshes the pair and stored coordinates. Other live-frame producers remain at `src/FutureCop.Game/CsacUnitSpawner.cs:301-310,1008-1010`, `CactLinkedPropLoader.cs:54,103`, `CactType11Entity.cs:53,141`, and `ResupplyActorEntity.cs:382`.
- **Current test citations:** `tests/FutureCop.Assets.Tests/TurretFireDeliveryTests.cs:40,94-120`, `TurretTargetingTests.cs:85-109`, `TurretSkyCaptainDamageTests.cs:85-98,101-156,178-216,219-262,287-323`, `TurretSkyCaptainFrameRecordTests.cs:42-58,70-98,111-133,143-179,190-220`, and `SkyCaptainAnimationTrackTests.cs:37-68,79-122,132-151`. The frame-99/100 QEMU claim at `TurretSkyCaptainDamageTests.cs:85-98` is historical, not a new original-side replay. The referenced C# files above are unchanged from `b4207f1a`, although other tests and golden vectors changed since then; the historical citations below retain their original context. The original clip gate is `gInitHoverEnemy.c:273-275` (spot-checked), not the older `:279-281` citation.
- **Filtered Retail tests:** exported `PATH=/home/kai-luni/.dotnet:$PATH`, `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`, and `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`; `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` exited 0 (27 warnings). Each class was run separately using `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~<Class>"`:
  - `TurretFireDeliveryTests`: exit 0, Failed 0 / Passed 1 / Skipped 0.
  - `TurretTargetingTests`: exit 0, Failed 0 / Passed 6 / Skipped 0.
  - `TurretSkyCaptainDamageTests`: exit 0, Failed 0 / Passed 4 / Skipped 0.
  - `LevelSceneRetirementTests`: exit 0, Failed 0 / Passed 5 / Skipped 0.
  - `TurretSkyCaptainFrameRecordTests`: exit 0, Failed 0 / Passed 5 / Skipped 0.
  - `SkyCaptainAnimationTrackTests`: exit 0, Failed 0 / Passed 3 / Skipped 0.
- **Witness at this base:** temporarily changed the animation gate at `LevelSceneSkyCaptain.cs:479` to `if (false && ModelSource?.Invoke(ModelId) is { } model && model.AnimationClips.Count > 0)`; forced `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-incremental -m:1` exited 0. The `SkyCaptainAnimationTrackTests` filter exited 1, Failed 2 / Passed 1 / Skipped 0: `JokeCaptainFrameAndBoundsFollowTheAdvancingTrack` and `CaptainInstallsTheClipTrackOnlyWhereTheModelCarriesOne` failed on null animations. After `git checkout -- src/FutureCop.View/LevelSceneSkyCaptain.cs`, SHA-256 before and after matched `52ea6e762a6823731390a8a931d065a7edba4424aa0f7e613946e0ba1cc02d0c` (mutant `180e93c077c28567c0e90123c1a2f6bd71768380dd2b0d0d77eebb14d059e60f`); forced rebuild exited 0 and the same filter exited 0, Failed 0 / Passed 3 / Skipped 0.

### Historical status at `b4207f1a`

PARTIAL (re-verified at base `b4207f1a9496e15ad40f157aca92b670111e00ef`; prior work on `task/1215-182`, `task/1218-182`, `task/1219-182`) — the candidate-membership fix, aim-centre fix, part-pair gate, committed-frame bounds, and Sky Captain `+0x120` animation track are all present and passing across the six named test classes at `b4207f1a`. The live PR #55 playtest occurrence remains unidentified, and no new QEMU original-side run or full-suite run was executed in this re-verification.

- **Delivered at `b4207f1a`:**
  - Candidate membership (`b2f46ec`): `LevelEnemyFire.DeliverContacts` (`src/FutureCop.View/LevelEnemyFire.cs:522-582`) iterates `active.Concat(world.ExtraRadialRecipients)` (`:551`).
  - Aim centre and part-pair gate (#183: `d38c232` aim, `7726333` contact, `b239997` player pair): `SkyCaptainTarget.PairCoord` (`src/FutureCop.View/LevelSceneSkyCaptain.cs:1175-1191`) supplies the transformed `obj+0x5C` pair centre, and `DeliverContacts` runs `EntityPairCollision.ReachesPartTest` and `EntityPairCollision.PartHitMask` (`LevelEnemyFire.cs:536-538,563-564`). On the post-todo-246 primary-random trajectory, `TurretSkyCaptainDamageTests` pins coarse-gate-only frame `99` (part mask `0`) and first contact at frame `100` (`750 → 650`), matching the recorded todo-260 QEMU replay cited in `TurretSkyCaptainDamageTests.cs:85-98`.
  - Committed-frame bounds (`task/1218-182`): `CollisionCoord.FromModel` (`src/FutureCop.Game/EntityLifecycle.cs:22-38`) binds radius, height, and width from the committed frame record via `FromFrameBounds` (`:50-58`, matching `gSetModelFrame.c:70-76`).
  - Sky Captain `+0x120` animation track (`task/1219-182`): `SkyCaptainSystem.CompleteSpawn` (`src/FutureCop.View/LevelSceneSkyCaptain.cs:479-485`) installs `UnitAnimation` behind `ModelSource?.Invoke(ModelId)` having `AnimationClips.Count > 0` (`gInitHoverEnemy.c:273-275`), `AdvanceAnimation` (`:1115-1120`) updates `o.F12C`, and `SkyCaptainTarget.RefreshCoord` (`:1211-1221`) updates `Coord` from the committed frame record. Only `PA/JOKE.MIS` record 164 (model 63) carries an AnmD clip table among the five PA Captains.
- **Re-measured filtered test runs at `b4207f1a`** (`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1`, then `dotnet test --no-build -m:1 --filter FullyQualifiedName~<Class>` with `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`, `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`):
  - `TurretFireDeliveryTests`: exit `0` — Failed: `0`, Passed: `1`, Skipped: `0` (Total: `1`)
  - `TurretTargetingTests`: exit `0` — Failed: `0`, Passed: `6`, Skipped: `0` (Total: `6`)
  - `TurretSkyCaptainDamageTests`: exit `0` — Failed: `0`, Passed: `4`, Skipped: `0` (Total: `4`)
  - `LevelSceneRetirementTests`: exit `0` — Failed: `0`, Passed: `5`, Skipped: `0` (Total: `5`)
  - `TurretSkyCaptainFrameRecordTests`: exit `0` — Failed: `0`, Passed: `5`, Skipped: `0` (Total: `5`)
  - `SkyCaptainAnimationTrackTests`: exit `0` — Failed: `0`, Passed: `3`, Skipped: `0` (Total: `3`)
- **Mutation witness at `b4207f1a`** (quoted arm 1 on `src/FutureCop.View/LevelSceneSkyCaptain.cs:479`):
  - Pre-mutation SHA-256: `52ea6e762a6823731390a8a931d065a7edba4424aa0f7e613946e0ba1cc02d0c`.
  - Temporary mutation: changed `if (ModelSource?.Invoke(ModelId) is { } model && model.AnimationClips.Count > 0)` to `if (false && ModelSource?.Invoke(ModelId) is { } model && model.AnimationClips.Count > 0)` (mutated SHA-256: `180e93c077c28567c0e90123c1a2f6bd71768380dd2b0d0d77eebb14d059e60f`), rebuilt with `dotnet build ... -m:1 --no-incremental --no-restore`, ran `SkyCaptainAnimationTrackTests`: exit `1` — Failed: `2` (`JokeCaptainFrameAndBoundsFollowTheAdvancingTrack`, `CaptainInstallsTheClipTrackOnlyWhereTheModelCarriesOne`), Passed: `1` (`ConftCaptainInstallsNoTrackAndKeepsTheFirstRecord`), Skipped: `0`.
  - Restored byte-identically with `git checkout -- src/FutureCop.View/LevelSceneSkyCaptain.cs` (post-restore SHA-256: `52ea6e762a6823731390a8a931d065a7edba4424aa0f7e613946e0ba1cc02d0c`), touched file, rebuilt with `--no-incremental --no-restore`, re-ran `SkyCaptainAnimationTrackTests`: exit `0` — Failed: `0`, Passed: `3`, Skipped: `0`.
- **Surviving and re-pinned citations at `b4207f1a`** (earlier sections below preserve historical line numbers; current positions):
  - Surviving C#: `LevelEnemyFire.cs:506-582` (`DeliverContacts` `:522-582`, `ExtraRadialRecipients` `:551`); `EntityLifecycle.cs:22-58`; `EnemyWeaponFire.cs:62,77,176,188,229` (tail `:252-269`, shifted from `:250-267`); `CactLinkedPropLoader.cs:54,103`; `CactType11Entity.cs:53,141`; `TurretTargetingTests.cs:85`; `TurretFireDeliveryTests.cs:40,94-120`; `TurretSkyCaptainDamageTests.cs:85-98,101-156` (grounded-corpse test assertions moved from `:145-148` to `:259-262`); `TurretSkyCaptainFrameRecordTests.cs:42-221`; `SkyCaptainAnimationTrackTests.cs:37-153`.
  - Re-pinned C# (shifted in earlier sections): `LevelScene.cs:398,576` → `LevelScene.cs:669-670` (`ExtraHitTargets`) and `:772-773` (`ExtraRadialRecipients`); `LevelScene.cs:3396-3408` → `LevelScene.cs:3582-3589`; `LevelSceneSkyCaptain.cs:1103-1126` → `:479-485` (`CompleteSpawn` anim gate), `:1115-1120` (`AdvanceAnimation`), `:1175-1191` (`PairCoord`), `:1211-1221` (`RefreshCoord`); `CsacUnitSpawner.cs:288-292` → `:301-310`; `CsacUnitSpawner.cs:911` → `:1008`; `ResupplyActorEntity.cs:330` → `:382`.
  - Re-pinned PS1 C: `gInitHoverEnemy.c:279-281` cited in older sections is stale (`gInitHoverEnemy.c` has 278 lines; the `obj->unk28->unk10 != 0` `gSetAnimClipTable` gate is at `gInitHoverEnemy.c:273-275`). `gUpdateHoverEnemy.c:381-384` is `:382-384`. `gSetModelFrame.c:70-76`, `gUpdateHoverEnemy.c:162-165`, `gAdvanceAnimTrack.c:110-112`, `gFindTargetEntity.c:156-158`, `gCheckTargetRangeAndCone.c:76-83`, `gProcessCellCollisionPairs.c:48-52`, `gTestEntityPairCollision.c:91-100`, `gHandleDirectShotProjectile.c:127-157`, and `gApplyEntityBaseDamage.c:87-103` match.

## Evidence

- Kai reported the symptom while discussing the playtest of PR #55 (`d980510f`). The exact build that showed the symptom, map, turret type and location, shot path, and before/after health were not recorded.
- `TurretFireDeliveryTests.cs:33-40,92-107` verifies that CONFT type-8 turret record 26 targets Sky Captain and fires from its live muzzle; it does not assert a hit or a health change. `TurretTargetingTests.cs:85-109` checks damage to the player walker, a different target. Delivered Todo 59 (PR #32) covers Sky Captain radial damage, not this turret-to-target path. Todo 120 tracks turret appearance and activation, not damage from a firing turret.
- Port entry points: `LevelEnemyFire.cs:495-518,522-582` advances shots and dispatches direct-shot contact; `LevelSceneSkyCaptain.cs:1175-1191` provides Sky Captain's moving collision center. PS1 starting points: `gFireEntityWeapon.c:414–416` for direct-shot spawn and `gHandleDirectShotProjectile.c:127–156` for pair gating and contact. Select the actual weapon path from the retail record before interpreting either code path.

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
Captain's target block is deliberately kept outside that list (`LevelScene.cs:669-670,772-773`) in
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
  - `gFireEntityWeapon.c:202–203,341,414–449` and `EnemyWeaponFire.cs:62,77,188,252-269`:
    `flagC8` starts at `0` (`EnemyWeaponFire.cs:62`, `flagC8 = false`) and is only set to
    `s2->unk1A != 0` (`s2.W1A != 0`, impact column 43) in `case 12` (tracer beam,
    `gFireEntityWeapon.c:341`, `EnemyWeaponFire.cs:188`), which gates
    `gSpawnTypeAtOwner(..., s2->unk1A, ..., 0x800)` at `gFireEntityWeapon.c:444–449`
    (`EnemyWeaponFire.cs:265-269`). Type 2 takes `default:` (`gFireEntityWeapon.c:414–417`), so
    type 2 never opens `flagC8`; it only opens `s7` (`s2->unk1B != 0`, on-fire muzzle column 220,
    `gFireEntityWeapon.c:202,431–442`, `EnemyWeaponFire.cs:77,252-264`).
  - `gHandleDirectShotProjectile.c:144–157`: on message 11, a non-mode-`0x15` projectile (`mode == 2`)
    sets `self->val1c = -1` and returns `0` without spawning an impact effect or playing audio.
  - HP (`+0x1C`) and damaged flag (`+0x24` bit `0x02000000`) are updated independently in
    `gApplyEntityBaseDamage.c:100–103` (`EntityLifecycle.ApplyBaseDamage`);
    `TurretSkyCaptainDamageTests.cs:143-155` asserts `target.Health == 650`,
    `(short)drone.Body.F1C == 650`, and `(target.Flags & LiveEntity.DamagedFlag) != 0`, while
    `OwnTurretShotInFlightDoesNotDamageAGroundedCorpse` (`:244-262`) asserts `!sky.Visible`,
    `target.PairCoord == null`, health remains at its pre-corpse value, and `(target.Flags & LiveEntity.DamagedFlag) == 0`.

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
  replay, accepted, 750 → 650. Met on the historical #183 replay: port contact frame 176,
  750 → 650; original on that unadjusted trajectory rejects 175 and accepts 176–184, 750 → 650.
  The later frame-100 port trajectory was replayed by todo 260 (`obj/todo260-qemu`, unchanged PS1
  units at 76bbd148, `ALL_CASES_PASS`): frame 99 coarse with part mask 0 and no message 11 (750),
  frame 100 mask `0x80004000`, message 11, 750 → 650.
- If the port diverges, cover the corrected behavior with a regression test that fires through the
  production turret update and asserts the resulting health; do not inject the hit directly. Include
  a miss or rejection control. — Met: `TurretSkyCaptainDamageTests` (positive 750 → 650 RED without
  `b2f46ec`; grounded-corpse rejection control; since #183 also
  `OwnTurretShotThatPassesTheCoarseGateBetweenTheDronePartsDoesNotDamageIt` as the part-miss
  control). The #183 trajectory parity was pinned at frames 175/176; the current production test
  pins the later trajectory's coarse-only frame 99 and contact frame 100.

## Further measurements at `22742456` (todo 182)

- **Frame bounds.** `gUpdateHoverEnemy.c:162–165` advances and commits the animation and
  `gSetModelFrame.c:68–76` replaces the model-instance radius, height and width on a frame
  change. CONFT drone model 56 frame 0 is `10736/181/646` (radius/height/width); the value
  `7840/103/479` recorded here as "frame 1" is the second 3DBB part's only record, not a frame (see
  the part-major layout of the next section). Thus current-frame bounds are required in general,
  but a frame-1 drone contact has not been demonstrated. Do not generalize frame-0 behavior to it.
- Repeated the record-26 production-frame test on this base (only record 26 spawned; drone pinned
  `0x8000` ahead of its muzzle each frame). Its shot flew from frame 10; for every observed shot
  sample through frame 99 the drone animation frame was 0, so old and current-record boxes were
  both `10736/181/646`. The logged decisions (old/current) were:

  | Port loop frame | Drone frame; R/H/W, old = current | Coarse gate / part mask | Health |
  | --- | --- | --- | --- |
  | 10–66 | 0; `10736/181/646` | false / `0` | 750 |
  | 67–73 | not logged by the single-shot sampler | not measured | 750 |
  | 74–76 | 0; `10736/181/646` | true / `0` | 750 |
  | 77–97 | 0; `10736/181/646` | false / `0` | 750 |
  | 98–99 | 0; `10736/181/646` | true / `0` | 750 |
  | 100 | 0; `10736/181/646` | production contact accepted | 650 |

  There is no bounds-dependent change on this sampled trajectory. This is the current port test,
  not the earlier QEMU frame-176 trajectory and not a live-playtest identification.
- As a second instance, spawned CONFT Csac record 33, model 22, via its normal burst command.
  Model frames 0, 1 and 2 all contain `8592/107/526`; over 1000 ticks frames 0, 1 and 2 were
  observed and the returned and current-record triples agreed. This is a negative for this model,
  not proof for all animated instances. The general frame-record gap remains open.
- **Drone attack view.** All three CONFT drone slots use search mode 1, class 4, value 1;
  their weapon types are 3, 4 and 12. `gFindTargetEntity.c:145–158` performs no seeker-`+0x5C`
  LOS ray for mode 1, and `gCheckTargetRangeAndCone.c:76–83` uses the two `+0x50` positions.
  Therefore changing the seeker's `Vec5C` to its pair centre cannot change *these mode-1 search
  results*. The target's `+0x5C` is nevertheless used by `gFireEntityWeapon.c:230–233,264–266`.
  In a controlled scene, pinning the drone near the live walker and advancing the scene exercised
  all three slots against player record 12 and recorded a type-4 lob and type-12 tracer. At each
  slot's production fire callback, the mode-1 search rerun with the same actor, candidates and slot
  parameters selected id 12 both with actor `Vec5C` unchanged and with the computed pair centre:
  types 3/4 body `(601632,12936,739062)`, pair `(598720,11840,741056)`; type 12 body
  `(600952,16677,739514)`, pair `(598032,15584,741504)`. The cached production slot targets were
  also id 12. The differential rerun is supplemental port evidence, not original execution or
  proof of mode-3 behavior.
- The fire ray was a separate source-level gap at `22742456`: `gFireEntityWeapon.c:191,328,398`
  traces from the transformed **muzzle**, not either the body position or its pair centre.
  At that base `EnemyWeaponFire` passed only `(actor,target)` to `OnTraceMapRay`, and the Sky Captain
  map binding traced from `actor.Vec5C`, then the body. On a controlled `AdvanceSoloFrame` sweep with
  the drone pinned relative to the player, at tick 1518 the actual type-12 ray origin was
  `(582623,17920,731891)`, muzzle `(584880,17824,728576)`, computed pair centre
  `(586128,18960,731392)`, target endpoint `(582100,7424,739062)`. The port map ray returned 0
  from the body, 0 from the computed pair centre, but 2 from the muzzle. The type-12 path sends
  the target message only on zero (`gFireEntityWeapon.c:328–335`). These alternative rays were
  evaluated by the port's map ray, not original C; the controlled positioning does not identify
  a natural retail encounter. Substituting the pair centre would not fix this example.
- The subsequent fire-ray change passes the transformed muzzle through the shared API at both
  `EnemyWeaponFire.cs:176,229`. `CaptainType12_UsesMuzzleVerdictForTargetMessage` drives the
  unmodified CONFT record-287 body slot (key 7, type 12) through `AdvanceSoloFrame`: with drone
  position and flight state pinned and the player parked around a retail wall, the first muzzle ray
  is clear and the body ray blocked. The slot acquires player 12, spawns a tracer and records the
  target message. Its next blocked tracer records no additional message. The scene callback for that
  message is a no-op, so this is dispatch evidence, not player-damage or retail-execution evidence. Reverting
  only the type-12 start to the body makes the target-message assertion fail (1 failed, 2 passed);
  reverting only the direct-shot start fails the other two tests (2 failed, 1 passed).

## Frame records and the drone view at `ca2aa8d` (todo 182)

Measurements of this round, all on the shipped disc (`build/disc/files`, read-only).

- **3DBB records are part-major, not frame-major.** The 16-byte windows the port parses are grouped
  by collision part first: `Model.CollisionPartCount` parts of `Model.CollisionPartStride / 16`
  frames each. The frame record of an instance is `frames[frame]` *within part 0* for the three
  coarse bound words (asm func_80013AF0 `lh 0x14` / `lhu 0x10` / `lhu 0x16` off the table pointer at
  model+0x34, which points 8 bytes before the window the port keeps). CONFT's drone model 56 is 2
  parts × 1 frame, so 7840/103/479 is part 1's only record, **not a frame 1**; the earlier entry in
  this file that called it "frame 1" was reading the second part.
- **Current-frame bounds delivered.** `CollisionCoord.FromModel` now takes radius/height/width from
  the record of the committed frame (`FromFrameBounds(..., record)`, gSetModelFrame.c:70-76); the
  first record stays the init value of func_80013AF0 and remains the default of `FromFrameBounds`.
  The port already encoded the same rule for the player's pair coordinate at the call site
  (`LevelScene.cs:3571-3589`); the fix generalises it to every producer that passes a live frame
  (`CsacUnitSpawner.cs:1008`, `CactLinkedPropLoader.cs:54,103`, `CactType11Entity.cs:53,141`,
  `ResupplyActorEntity.cs:382`). Full Assets suite green with the change (5230 passed, 0 failed, 0
  skipped) and Gpu green (144/0/0), so no existing fixture encoded the first record for a live frame.
- **Census of the animated models (all 15 missions, 867 models reached by a record).** 111 models
  carry an AnmD clip table with more than one frame per part; 98 of them have differing part-0
  bound triples over the frames their clips reach, so a stale first-record coordinate is a real
  divergence wherever such a model is instanced (CONFT model 15 = the player, 287 distinct triples
  over its 371 frames). Per map the only varying-bounds records are the player (type 0x01), the
  type-0x63 prop, and on JOKE the Csac army units of types 0x05/0x09/0x1C.
- **CONFT's turret/drone pair path is a negative for the frame record.** The animated Cact type-11
  actors (records 245-261 on model 28, spawned by `CactType11Loader`) hold 6 frames per part ×2
  parts and *all six* part-0 records are 6704/380/175, so the clip (AnmD type 1, 0..5, duration 20)
  never changes the coarse bounds; the second part's 6096/380/16 is not a frame of the instance.
  Csac units of CONFT reach no varying-bounds model either. `TurretSkyCaptainFrameRecordTests`
  pins both facts through `AdvanceSoloFrame` (mutation: forcing `record = 0` in `FromModel` leaves
  the type-11 and drone tests green — they are negatives — and turns
  `ModelCoordTakesTheBoundsOfTheCommittedFrame` red, 1 failed / 4 passed; mutating the drone's
  pair frame to `F12C + 1` turns `DronePairBoundsStayAtTheFirstRecordThroughTheProductionContact`
  red, 1 failed / 4 passed; both files restored byte-identically, sha256 checked).
- **Drone committed frame.** 18 type-0x25 records ship (CONFT 287/295/296/297, HK 64/31/46/66, JOKE
  164/292, OVMP 98/116/117/120, SLIM 164/347/348/349). Seventeen of their models have no AnmD clip
  table and exactly one frame per part, so gInitHoverEnemy.c:273-275 installs no `+0x120` track,
  gAdvanceAnimTrack.c:110-112 returns before the frame moves and gSetModelFrame.c:70-72 returns on
  the unchanged frame: their committed frame can only be 0. On the production record-26 contact the
  drone's `F12C` is 0 on every sampled frame and the pair coordinate stays 10736/181/646.
- **JOKE.MIS record 164 (gap at `ca2aa8d`, closed by `task/1219-182`).** Its model 63 carries an AnmD
  clip table and 7 frames per part (6 distinct triples), so retail's flyer tick does commit frames
  there, while at that base the port's `HoverEnemy.Animation` was only assigned by
  `CsacUnitSpawner.cs:301-310` and never for the Sky Captain: `AdvanceAnimation` returned early and
  `F12C` stayed 0. Retail gate for that track is gInitHoverEnemy.c:273-275 (`model+0x10 != 0`);
  see "Sky Captain animation track" below for the fix and its measurements.
- **Drone attack-world view.** All 18 records carry the same three descriptors (offsets 0x24, 0x58,
  0x68) with search byte 1, class 4 and filter value 1 - 54 slots, one distinct mode. Mode 3 is the
  only strategy that traces the seeker's `+0x5C` (gFindTargetEntity.c:156-158), so no shipped drone
  can run that ray; the port publishes the pair centre as the candidate's `+0x5C` regardless
  (`OwnTurretAimsItsDirectShotAtTheSkyCaptainPairCentre`), and the drone's own slots run mode 1,
  which reads only the `+0x50` pair in `gCheckTargetRangeAndCone.c:76-83`.

## Sky Captain animation track (todo 182, `task/1219-182`)

Closes the JOKE.MIS drone animation item of the previous round.

- **Original behaviour.** `gInitHoverEnemy.c:273-275` ends func_80032180 with
  `if (obj->unk28->unk10 != 0) gSetAnimClipTable(obj->unk28->unk10, &obj->unk120, 1, 0);` - after the
  band reciprocals (`:270-271`), before func_800331CC. `gSetAnimClipTable` (func_80044988) stores
  `clips = data + 4`, `count = data[0]`, selects clip 0 forwards (func_800448D8 direction 1) and clears
  elapsed/flags; it draws no func_80019668 value, so the four spawn draws (`gInitHoverEnemy.c:263`,
  `gInitStrategicDrone.c:198,207,217`) keep their stream position. The advance is
  `gUpdateHoverEnemy.c:162-165`: `gAdvanceAnimTrack(o, o + 0x120, dt, 0)` then
  `gSetModelFrame(o->unk28, o->unk12C)`. `+0x12C` is the track's own frame word (`+0x120 + 0x0C`), and
  `gSetModelFrame.c:70-76` rewrites radius, `+0x44` and `+0x46` from `frames[frame]` on a frame change.
- **Census of the five PA missions (live scenes, i.e. through `LevelScene`).** Only JOKE.MIS record 164
  (model 63) carries an AnmD table: one clip (start 0, end 6, duration 5) and seven 3DBB records in one
  part with six distinct triples - 14448/418/800 (frames 0 and 3), 13872/291/817 (1), 13872/290/817 (2),
  14160/345/814 (4), 13440/195/817 (5), 14144/344/814 (6). The other four Captains install nothing:
  CONFT 287 model 56, HK 64 model 57, OVMP 98 model 54, SLIM 164 model 64, each with `clips = 0` and one
  frame per part.
- **Resolution.** `src/FutureCop.View/LevelSceneSkyCaptain.cs`: `CompleteSpawn` installs the `+0x120` track
  behind the same gate (`ModelSource(modelId).AnimationClips.Count > 0`) - assigning
  `HoverEnemy.Animation` (the existing `UnitAnimation`, which `HoverEnemyTick` advances while
  `AnimCounter != 0`, the port's stand-in for the non-zero `obj->unk28->unk10`), `F12C` from the freshly
  selected clip and `AnimCounter = 1` - and `SkyCaptainTarget.RefreshCoord` now reads the committed frame
  record (`frames[obj+0x12C]`) instead of record 0, as gSetModelFrame.c:70-76 rewrites those words. The
  pair coordinate already took `obj+0x12C` from the 1218 round, so it followed with the frame.
- **Measured on the production path** (`PA/JOKE.MIS`, `EnableMechMovement` + `EnableFiring`,
  40 x `AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, ...)`): the frame word walks
  0,1,3,4,6,0,2,4,5,0,... - all seven records reached, then wrapped - and on every frame
  `F12C == Animation.Frame`, the pair and `Coord` triples equal `Triple(model, frame)`, and the pair
  centre equals `Gte.TransformWorld` of `frames[frame][0..2]` under the live body basis
  (gUpdateHoverEnemy.c:381-384). Before the fix the same run kept `Animation` null, `AnimCounter` 0,
  `F12C` 0 and 14448/418/800 on all 40 frames.
- **New regression.** `tests/FutureCop.Assets.Tests/SkyCaptainAnimationTrackTests.cs`:
  `CaptainInstallsTheClipTrackOnlyWhereTheModelCarriesOne` (five-map gate census, `[RetailFact]`),
  `JokeCaptainFrameAndBoundsFollowTheAdvancingTrack` (frame word, both bound words of pair and `Coord`,
  and the pair centre, `[RetailFact]`), `ConftCaptainInstallsNoTrackAndKeepsTheFirstRecord` (the gate's
  negative control, `[ConftFact]`).
- **Mutations** of `src/FutureCop.View/LevelSceneSkyCaptain.cs`, each restored byte-identically
  (`sha256 52ea6e762a6823731390a8a931d065a7edba4424aa0f7e613946e0ba1cc02d0c` before and after, rebuild
  without `--no-build`, filtered run of `SkyCaptainAnimationTrackTests`):
  1. `if (false && ModelSource?...)` - track start disabled: 2 failed / 1 passed (both positives red,
     the CONFT negative green).
  2. `o.F12C = anim.Frame;` removed from `AdvanceAnimation` - frame write disabled: 1 failed / 2 passed
     (`JokeCaptainFrameAndBoundsFollowTheAdvancingTrack` red).
  3. `RefreshCoord` back to record 0 (`FromFrameBounds(..., bounds)` without the record): 1 failed /
     2 passed (`Assert.Equal() Failure: Values differ` on the `Coord` triple).
  After the restore and rebuild: 3 passed. Full suites: Assets 5247 passed / 0 failed / 0 skipped,
  exit 0; Gpu 144 / 0 / 0, exit 0.

## Open

- **Unidentified live playtest occurrence:** the PR #55 (`d980510f`) symptom's build, map, turret type/location, shot path, and before/after health were never recorded; CONFT record 26 is only the candidate studied here. No playtest or visual/audio impact-feedback check was run at `7bcba6b`. Close this todo only on Kai's decision about the playtest report.
- **Unverified / not re-run at `7bcba6b`:**
  - **Original-side QEMU replays:** no new QEMU build or run was performed; the frame-99/100 original-side match rests on the recorded todo-260 result cited in `TurretSkyCaptainDamageTests.cs:85-98`. Historical probes did not execute original targeting or projectile spawn.
  - **Full test suites and unnamed test classes:** only the six filtered test classes in Status (`24` tests total) were run here. The full `FutureCop.Assets.Tests` suite, `FutureCop.Gpu.Tests`, and separate classes such as `EnemyWeaponRayMuzzleTests` (`CaptainType12_UsesMuzzleVerdictForTargetMessage`) were not run in this re-verification; older full-suite counts (`5230`, `5247`, `144`) in earlier sections are historical. Full Retail verification is lead-owned at the integrated head.
  - **Player-pair evidence limits (carried from #183, closed in package 1214):** the player pair of `DeliverContacts` (`b239997`) has no original-side QEMU run of its trajectory (the walker's basis, position, and frame fed to the retail chain were port values), the probe entered directly at `func_800623FC` (leaving the grid sweep and the player's own message-11 handler outside the probe), and the six spawn-frame fixtures have no in-flight sample.
  - **Production-path rejection cases:** a pure geometric miss (`case C`), owner gate (`case D`), and `+0x24` `0x80` ignore-hits guard (`case E`) are not arranged through the production turret-to-drone `AdvanceSoloFrame` path in `TurretSkyCaptainDamageTests` and rest on the historical original-side probe or unit-level coverage. (The between-parts coarse-pass rejection `case F` is covered in `.NET` by `OwnTurretShotThatPassesTheCoarseGateBetweenTheDronePartsDoesNotDamageIt` and the `CoarseOnlyFrame = 99` check.)
  - **Sampling gap:** the historical single-shot bounds sampler did not log frames 67-73; the sampled trajectory is not a census of those frames or all encounters.
  - **Part-major indexing in `CollisionCoord`:** `CollisionCoord.FromModel` / `FromFrameBounds` (`EntityLifecycle.cs:22-58`) reads part 0 only. The earlier census reported 0 shipped AnmD clip frames past part 0's stride (so part-0 indexing matches retail wherever clips are exercised), and per-part collision boxes are handled separately by `ModelPartCollision` (`src/FutureCop.Game/ModelPartCollision.cs`), not by this todo.

