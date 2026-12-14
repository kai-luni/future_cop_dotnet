## Problem

Retail rescales five signed 16-bit fields of every cached weapon definition at load time; the
port's weapon registry reads the raw file words. `gRegistryLoad` (func_8006A918) copies the
0x44-byte tACT record into D_800A3340 and runs `gScaleRegistryObjectFields` (func_8006A898) on
both fire halves (`gRegistryLoad.c:85-86`); that function rescales the cadence pair and calls
`gScaleDefinitionSubrecordFields` (func_800607B8) on the descriptor subrecord at half + 0x0C.
`WeaponCatalog.ReadHalf` (`src/FutureCop.Game/WeaponCatalog.cs:234-260`) keeps every file word,
and `LevelWeapons.ReadHalfWord` reads the kind-0xF lifetime raw from the file.

Todo 114's expert (package 1213, branch `task/1213-114x`, commits b5bac8d / aaee0ae / f2cb3c4 -
not on base 1873c7a) ported only the +0x12 /300 rule for the kind-7 lob actions 4/0x14
(`ShotDefinition.RegistrySpeedWord`). Still unported:

- +0x08 / +0x0A (cadence reload and gap, `<<12 /218`): every player weapon refires far too fast.
  The mortar (id 0x20) reloads after 32 ticks (6.4 frames) instead of 601 (about 2 s); the dome
  (id 0x05) spends ammo every tick instead of every 18; beams, attach and cell-event weapons use
  the same words.
- +0x12 (`/300`) for the direct-shot mover, the action-2 lead solver and the action-9 jitter lob:
  direct shots step about 300x too fast (id 0x10: 8192 << 4 instead of 27 << 4), the lead aim
  marches with the raw word, and the jitter lob solves its launch with the raw word.
- +0x14 (`<<8 /300` when non-zero): the alternate-speed selector and acceleration word of the
  direct-shot mover are raw (id 0x10 half a: 122 instead of 104).
- +0x18 (kind-0xF lifetime, `<<12 /218`): the static projectile (id 0x22) retires after 80 ticks
  (16 frames) instead of 1503 (about 5 s); the jitter lob (id 0x24) after 48 ticks (with its
  +0..48% jitter at most 71 ticks, about 15 frames) instead of 901 (at most 1337, about 4.5 s).

The jitter lob's speed and lifetime must be ported together: on `task/1213-114x`, scaling only
its solver speed retired the shot after about 15 frames because the lifetime stayed raw, so
action 9 keeps the file speed word there, labelled a known divergence in `LevelWeapons`.

## Evidence

Load-time chain (original C, read-only repo; asm cross-checked in `build/us/main_extra.s`):

- `gRegistryLoad.c:83-86`: memcpy of data + 0x10 for 0x44 bytes, then func_8006A898 on
  `gVmRecordObjects + index * 84` (half a = record + 0x04) and `+ 0x20` (half b = record + 0x24).
  Asm 0x8006AA44-0x8006AA5C. Only payload-type-0x63 records reach this loader
  (`gLoadActorChunk` / func_8004D6D4:118-119); the AI attack table (type 0x62) is scaled by
  func_80060838 instead.
- `gScaleRegistryObjectFields.c:42-44` (func_8006A898, asm 0x8006A898-0x8006A914): calls
  func_800607B8 on `object->sub` (half + 0x0C, asm `addiu $a0,$s0,0xC` at 0x8006A8AC), then
  `unk0A = (unk0A << 12) / 218` (:43, asm store 0x8006A8E8) and
  `unk08 = (unk08 << 12) / 218` (:44, asm store 0x8006A900).
- `gScaleDefinitionSubrecordFields.c:33-37` (func_800607B8, asm 0x800607B8-0x80060834):
  `sub.unk06 /= 300` (:33, asm 0x800607BC-0x800607E8, magic 0x1B4E81B5, `sra 5` + sign fix),
  `if (sub.unk08 != 0) sub.unk08 = (sub.unk08 << 8) / 300` (:34-36, asm 0x800607EC-0x80060804,
  `beqz` skip at 0x800607E4), `sub.unk0C = (sub.unk0C << 12) / 218` (:37, asm
  0x80060808-0x80060834, magic 0x964FDA6D, hi + value then `sra 7` + sign fix). All fields are
  s16, sign-extended before the 32-bit shift; every division truncates toward zero.

Field table (offsets relative to the fire half, def + n; both halves of every cached record):

| def | rule | C source | port consumers on base 1873c7a | compensates? |
| --- | --- | --- | --- | --- |
| +0x08 | `(x << 12) / 218` | gScaleRegistryObjectFields.c:44 | `ReloadTicks` (WeaponCatalog.cs:256) -> `WeaponCadence.From` (WeaponTrigger.cs:36) -> `WeaponTrigger.TryFire` (:98) via LevelWeapons.cs:412 (fire) and :1066 (beam); WireframeScene.cs:327-332 (viewer). C: gWeaponSlotUpdate.c:211 (`ctl->unk78 += e->unk08`) | no |
| +0x0A | `(x << 12) / 218` | gScaleRegistryObjectFields.c:43 | `GapTicks` (WeaponCatalog.cs:257) -> same cadence path (WeaponTrigger.cs:102); dome spend interval: LevelWeapons.cs:510 (`block.Interval = half.GapTicks`) -> :562 (`NextSpend`). C: gWeaponSlotUpdate.c:213; dome `e->value = extra->value` (gWeaponEffectUpdate.c:76, Extra.value = def + 0x0A at :10), period used at gUpdateDomeFieldEffect.c:289 | no |
| +0x12 | `x / 300` | gScaleDefinitionSubrecordFields.c:33 | `SpeedWord` (WeaponCatalog.cs:248): `StepWord` (:59) -> Shot.cs:65 (initial unk84) and ShotMotion.cs:47 (viewer); Shot.cs:66/:142 (unkD4 limit, `AdvanceSpeed`, `DecaySpeed`); ShotSpawn.cs:62-64/:84 (`Compose`); lob solver LevelWeapons.cs:751 (actions 9/4/0x14 - 4/0x14 scaled on task/1213-114x via `RegistrySpeedWord`, action 9 raw); lead solver LevelWeapons.cs:1190 (action 2). C: gSpawnDirectShot.c:92-99 (unk48/unk2C), gProjectileInit.c:198-200, gGuidedProjectileUpdate.c:441-446/:450; gSpawnLobShot.c:113; gWeaponFireDispatch.c:199-203 (lead, unshifted; gSolveLeadDirection.c:68 `step = arg2 << 6`) and :242 (jitter); gSpawnJitterProjectile.c:185 (action 8, unshifted) | only actions 4/0x14 on the expert branch; nothing on the base |
| +0x14 | `x != 0 ? (x << 8) / 300 : 0` | gScaleDefinitionSubrecordFields.c:34-36 | `AltSpeed` (WeaponCatalog.cs:249): `StepWord` selector (:59), Shot.cs:67/:142 (accel word unkD2), ShotSpawn.cs:63-64/:85. C: gSpawnDirectShot.c:94-99 (selector + unk4A), gProjectileInit.c:200, gGuidedProjectileUpdate.c:442-446 | no |
| +0x18 | `(x << 12) / 218` | gScaleDefinitionSubrecordFields.c:37 | not in `ShotDefinition`; `LevelWeapons.ReadHalfWord(half, 0x18)` (:761, :779-780) -> `Kind15Motion.Remaining` (:773), countdown :973-974; jitter randomisation :764. C: gSpawnStaticProjectile.c:139 (`args.unk40 = obj->unk0C`), gSpawnJitterProjectile.c:174-175 (`v + v * (rand & 0x1F) / 64`), countdown gStepProjectileMotion.c:267-268 | no |

Not rescaled at load: the burst byte +0x06, +0x0C (ObjWord00), +0x0E (damage, `<< 4` at spawn),
+0x10 (proximity), +0x16 (arc, `<< 4` at spawn - gSpawnLobShot.c:98, gSpawnJitterProjectile.c:163),
and the bytes +0x1A/+0x1B/+0x1C. No port consumer compensates for the missing load scaling: the
mover's `/16` accel step (ShotMotion.AdvanceSpeed) and the kind-0xF step `Fmul(velocity, delta * 218)`
(LevelWeapons.cs:940) are the C's own runtime rules (gGuidedProjectileUpdate.c:445,
gStepProjectileMotion.c:264), not load compensation.

The AI attack table already applies the identical rules: `AttackDefinitionLoader.cs:70-74/:86`
(func_80060838 -> func_800607B8) scales W08/W0A/W12/W14 of D_800A2300, and
`LevelEnemyFire.cs:468-469` consumes the scaled W12/W14. The gap is the player weapon registry
(func_8006A918) and the raw +0x18 file read. `AttackDefinitionLoader` does not expose +0x18 and no
AI consumer of it was found (LevelEnemyFire is direct-shot only).

Shipped examples, read from the retail disc (`build/disc/files/PA/CONFT.MIS`, record offsets from
todo 97; scaled values recomputed with truncating signed division):

- id 0x20 mortar, rec 0x17C2C8, actions 4/0x14: speed 4096 -> 13, reload 32 -> 601 (half b
  16 -> 300), gap 32 -> 601 (half b 16 -> 300), alt 0, arc 0xC00 unchanged.
- id 0x24 jitter lob, rec 0x17C658, action 9: speed 4096 -> 13, lifetime 48 -> 901 (jitter max
  901 + 901 * 31 / 64 = 1337 ticks; raw max 71 ticks = 14.2 frames, the ~15-frame retirement the
  expert measured), reload 16 -> 300, alt 4096 -> 3495 (the jitter spawner never reads obj + 0x08).
- id 0x22 static, rec 0x17C490, action 5: lifetime 80 -> 1503, speed 4096 -> 13, reload 16 -> 300.
- id 0x10, rec 0x17BE54, actions 3/0x12: speed 8192 -> 27, alt 122 -> 104 (half b 204 -> 174),
  reload 8 -> 150 (half b 12 -> 225).
- id 0x13, rec 0x17C01C, action 2: speed 10240 -> 34, alt 40 -> 34, reload 24 -> 450,
  gap -2 -> -37 (half b -1 -> -18) - the negative burst credit survives the scaling.
- id 0x05 dome, rec 0x17BD70, action 0x0D: reload 1 -> 18, gap 1 -> 18 (the spend interval).
- id 0x03 beam, rec 0x17BC8C, action 0x0B: reload 1 -> 18; id 0x02 half b gap 1 -> 18.

Existing expectations that pin raw words (each encodes this divergence; a change needs the C line
that proves the new value, per the package rules):

- `WeaponCatalogTests.ParsesHalfFromRecordAndModelFromResourceList` asserts the synthetic raw
  passthrough (SpeedWord 8192, AltSpeed 122, StepWord 8192 << 1).
- `SkyCaptainRadialDamageTests` pins `FlightStep = 0x10000` = StepWord of slot 0x22 half B
  (speed 4096, alt 0) and builds its one-tick flight on it; scaled, the step is 13 << 4 = 208.
- `Kind15ProximityTests` / `PlayerLockAndWeaponActionTests` (todo 97) pin the id 0x24 jitter flight
  and the id 0x22 static retirement; the lifetime scaling moves both.
- `GrenadeSlot3Tests` / `LobAndBeamTests` are already reworked for actions 4/0x14 on
  `task/1213-114x`; 254 builds on that delivery.
- `ShotSpawnTests` (golden `shot.vectors`, C harness `tests/host/shot_test.sh`) drives the ORIGINAL
  func_8005E47C with descriptor words directly: the scaling belongs to the registry load
  (func_8006A918), not to the spawner. `ShotSpawn.Compose` must keep reading the words it is given,
  so the harness parity stays intact when the definition it receives is already scaled.

## Task

Port the load-time scaling into the registry read path (`WeaponCatalog.ReadHalf` /
`BuildRegistry`, the func_8006A918 copy) and feed every consumer the scaled words:

1. Apply the five rules exactly: sign-extend the s16, shift in 32 bits, truncating signed
   division, the zero guard on +0x14, and the C order (subrecord first, then +0x0A, then +0x08).
   One scaling implementation per table - do not double-scale the AI table, which already scales
   itself (func_80060838).
2. Reconcile with todo 114's delivery: `ShotDefinition.RegistrySpeedWord` divides `SpeedWord` by
   300 at the consumer. If `ReadHalf` stores the scaled word instead, retire or redefine that
   property and its call sites so no field is scaled twice, and keep the file word available where
   a test or the scanner needs it. Decide explicitly whether the `Parse` scanner's eligibility
   filter (WeaponCatalog.cs:159) tests file or scaled words - retail caches every 0x63 record
   unconditionally; the filter is a port convenience.
3. Cadence (+0x08/+0x0A): `WeaponCadence.From` and the dome `block.Interval` read the scaled words;
   the trigger arithmetic itself stays unchanged.
4. Direct shots (+0x12/+0x14): `StepWord`, the Shot limit/accel words and `ShotSpawn.Compose`
   consume the scaled definition; the lead solver (LevelWeapons.cs:1190) passes the scaled +0x12.
5. Kind-0xF (+0x18): replace the raw `ReadHalfWord(half, 0x18)` with the scaled lifetime for
   actions 5 and 9, keeping the jitter randomisation order (scale first, then
   `v + v * (rand & 0x1F) / 64`, gSpawnJitterProjectile.c:174-175).
6. Port the action-9 jitter solver speed and its lifetime in ONE change and remove the
   known-divergence comment in `LevelWeapons`; re-anchor the moved todo-97 expectations with C
   citations and list every changed expectation in the delivery report.

## Acceptance

- Per-field production-path regressions: for each of +0x08, +0x0A, +0x12, +0x14 and +0x18, a test
  drives the real consumer from a shipped CONFT record through the production path (pad ->
  `LevelScene.AdvanceSoloFrame` -> `LevelWeapons`: the trigger timer for the cadence pair, the
  shot flight/acceleration for the direct-shot pair, the action-2 lock aim for the lead word, the
  kind-0xF countdown for the lifetime) and pins the scaled value. Each regression is red with the
  scaling removed or a targeted mutation, green after restore and rebuild.
- The jitter lob (id 0x24) speed and lifetime are ported together: one change scales both, its
  flight pins the scaled solver speed and the scaled-plus-jitter lifetime, the known-divergence
  label is gone, and no intermediate state ships that scales only one of the two.
- The scaling rules themselves are pinned against the C (harness or machine-code golden in the
  style of `LobAndBeamTests`), including the negative gap (-2 -> -37), the zero-alt guard and
  truncation toward zero; the `shot.vectors` spawner harness stays green unchanged.
- Every changed existing expectation encodes exactly this divergence and cites the C line proving
  the new value; no assertion is weakened to make a run pass.
- Full retail Assets suite green on the delivery SHA (0 failed, 0 skipped); asset-free CI green.

## Resolution

- `src/FutureCop.Game/WeaponCatalog.cs`: one scaling implementation per table, in the C order of
  `gScaleRegistryObjectFields` (subrecord first, then +0x0A, then +0x08). `ScaleSpeedWord` is
  `(s16)word / 300` (gScaleDefinitionSubrecordFields.c:33), `ScaleAltSpeedWord` the zero-guarded
  `(word << 8) / 300` (:34-36) and `ScaleTimerWord` the shared `(word << 12) / 218` of +0x18 (:37)
  and the cadence pair (gScaleRegistryObjectFields.c:43-44); each result is stored back into the
  s16 field, so the truncation is the C's. `ReadHalf` applies them to both fire halves of every
  cached record, the only loader path that reaches func_8006A898 (payload type 0x63,
  func_8004D6D4:118-119); `AttackDefinitionLoader` keeps its own scaling of the AI table and is
  not touched. `ShotDefinition` gains `Lifetime` (scaled +0x18) and loses `RegistrySpeedWord`:
  `SpeedWord` is now the registry copy, so no field is scaled twice. The `Parse` eligibility filter
  still tests the file word of +0x12, because the load rule rounds small speeds down to zero and
  retail caches every 0x63 record unconditionally.
- `src/FutureCop.View/LevelWeapons.cs`: the lob solver reads `half.SpeedWord` for actions 4/0x14 and
  action 9 alike, the kind-0xF lifetime comes from `half.Lifetime` with the jitter randomisation
  after the scaling (gSpawnJitterProjectile.c:174-175), the action-2 lead march passes the scaled
  word, and the known-divergence comment of todo 114 is gone. `Kind15Remaining` exposes the live
  countdown for the regressions. `src/FutureCop.Game/LobMotion.cs` doc points at `SpeedWord`.
- `src/FutureCop.View/WireframeScene.cs`, `tools/FcModelViewer/Program.cs`: the viewer's shot slow
  motion follows the words - `ShotSlowMotion` 300 -> 1 (retail time, a 4Da flight is 331 ticks
  instead of 8), applied as the same divisor.
- `tests/FutureCop.Assets.Tests/WeaponRegistryScalingTests.cs`: the five rules pinned against the C
  asm addresses through synthetic 0x63 records (truncation toward zero, the zero-alt guard, the
  s16 overflow of `(32767 << 12) / 218`, the negative gap -2 -> -37) and the shipped CONFT words of
  0x20, 0x24, 0x22, 0x10, 0x13 and 0x05. Production regressions through pad ->
  `LevelScene.AdvanceSoloFrame` -> `LevelWeapons`: `MortarReloadTimerIsTheScaledDef08Word` (0x20,
  timer 601 and the 121st-frame refire), `DomeSpendIntervalIsTheScaledDef0AWord` (0x05, interval
  18), `RocketMoverStartsWithTheScaledSpeedPair` (0x10, scale 54 -> clamp 27 << 4), the lead word in
  `RocketSlotHitTests` (0x13, step 34), `StaticLobLifetimeIsTheScaledDef18Word` (0x22, 1503) and
  `JitterLobScalesItsSpeedAndLifetimeTogether` (0x24, 13 << 4 launch and 901 + 901 * 31 / 64 = 1337).
- Changed existing expectations, each for exactly this divergence: `WeaponCatalogTests`
  `ParsesHalfFromRecordAndModelFromResourceList` (8192/122 -> 27/104, `StepWord` 8192 << 1 ->
  27 << 1) and `ReadsTheFireDefinitionsOfTheRetailMission` (8192 -> 27, 10240 -> 34);
  `ShotSceneTests.AutoFireUsesTheWeaponCadence` (reload 8 -> 150, fire frames 0,2,4.. ->
  0,30,60) and `ShotsContributeFacesInWireframeAndTexturedRendering` (pins `ShotSlowMotion` so the
  draw-path test no longer depends on the frame time); `SkyCaptainRadialDamageTests`,
  `Kind15ProximityTests`, `CadenceTests`, `GrenadeSlot3Tests`, `LobAndBeamTests`,
  `LockedBeamBranchTests` and the other cadence/flight suites follow the same scaled words.
  `ShotSpawn.Compose` is unchanged and `tests/golden/shot.vectors` with it: the scaling belongs to
  the registry load, not to the spawner.
- RED shown by replacing the three scalers with identity: every per-field regression above fails,
  including `RocketSlotHitTests` and the two `WeaponCatalogTests`; restored and rebuilt, the same
  filter runs 63/63 green.

## Open

- Action 8 also consumes the scaled +0x12 (gSpawnJitterProjectile.c:185 scales the launch vector
  by `o->unk06` when the lob flag is clear), but no shipped CONFT registry half uses action 8 and
  the port does not dispatch it - latent, no production consumer to regress.
- The dome interval's C chain past `e->value` (gWeaponEffectUpdate.c:76) into the effect period
  (+0x10, used at gUpdateDomeFieldEffect.c:289) was not traced stamp by stamp; the port's
  `DomeBlock.Interval` mapping (LevelWeapons.cs:510) is the existing documented seam. Scaling the
  word changes its value, not that mapping.
- Whether retail's `break 7` lob-solver trap can still be reached by any shipped record after the
  full scaling lands stays open here, carried from todo 114 (closed in package 1214 after Kai
  playtested PR #68 at 53152aa): with the registry speed it is reachable only for an aim point a
  few planar units from the muzzle (machine code: angle 208, planar length 2 -> `break 7`). The
  port's `LobMotion.Divu` returns LO = 0xFFFFFFFF for a zero divisor where retail locks up in the
  BIOS; that deviation is kept on purpose and labelled in code. 254 does not change the solver or
  its labelled deviation.
