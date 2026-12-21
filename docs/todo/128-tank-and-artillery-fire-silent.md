## Problem

When a Csac tank or artillery unit fires, the muzzle flash and the bolt are drawn but
nothing is heard. Player weapon fire, the linked turret and the elevator end sound are
audible in the same level, so the positional sound path itself works.

## Evidence

- The producers are wired: `src/FutureCop.View/LevelSceneArmy.cs:101` assigns
  `world.OnPlaySound = PlayWorldSound`, and `src/FutureCop.View/LevelScene.cs:354-367`
  plays the request through `SfxMixer` on the active listener record. That record is the
  focus or player entity's own position and view yaw
  (`src/FutureCop.View/LevelScene.cs:312-329`, `:335-336`;
  `gRunGameFrameLoop.c:152-165`), not the camera eye. The menu host assigns the mixer on
  scene entry (`tools/FcMainMenu/Program.cs:93`) and never overrides the listener.
- The gate is unconditional in the port: `src/FutureCop.Game/EnemyWeaponFire.cs:272`
  and `:276` play `s2.W1C` at `actor.PositionX/PositionZ` on both the `SoundTail` and
  `SoundTailOnly` paths, so a firing unit always emits one request.
- The one test that covers audibility drives a **linked turret**, not a free-standing
  Csac unit: `tests/FutureCop.Assets.Tests/PositionalWorldSoundTests.cs:349-379`
  (`TurretFirePlaysTheFireSoundPositionallyAtTheShooter`) belongs to the
  `SpawnTurretScene` fixture and asserts one `Positional` play. No test drives a
  type-5 tank or an artillery unit through `ArmySounds` and asserts a started voice.
- The attack definitions of `PA/CONFT.MIS` carry the fire sound ids
  (`src/FutureCop.Game/AttackDefinitionLoader.cs:78`, `+0x1C`): id `3` → `0x00`,
  `2` → `0x4E`, `4` → `0x50`, `59` → `0x51`, `62` → `0x11`, `82` → `0x4E`,
  `288` → `0x1A`, `289` → `0x2D`, `290` → `0x2F`. A direct `SoundBank.FromMisFile` probe
  shows id `0x00` has **no entry** (starts no voice) while `0x1A, 0x2D, 0x2F, 0x4E, 0x50,
  0x51` all resolve to one sample each.
- Two ways the already-correct request can still be silent:
  `src/FutureCop.Audio/SpatialSound.cs:14` gates the voice at
  `MaxAudibleDistance = 0x1FFFF` (`:88`), and the voice pool can starve while the
  player weapon loop is active. (Stale text fixed: when this todo was opened the port
  capped the pool at 16 voices and evicted only `IsOneShot` voices; todo 234, commits
  `c69d211`/`d701346`, since ported the retail 24-voice allocator of func_80046B04
  with the per-bank cap and priority steal — `src/FutureCop.Audio/SoundMixer.cs:23`
  `MaxVoices = 0x18`, `AllocPriorityVoice` `:917-927` / `AllocPriorityVoiceLocked`
  `:929-978`.)

## Task

1. Establish per unit class which attack definition a type-5 tank and an artillery
   unit actually fire, and whether its `+0x1C` word is one of the ids that resolve in
   the mission bank. Record the mapping in the code comment.
2. Prove or refute the two remaining causes at the production path: distance gate
   against the real engagement distances, and voice-pool starvation while the player
   weapon loop is active.
3. If the request never reaches `SfxMixer`, fix the wiring; if the id is `0x00`, mark
   the silence as retail-faithful and say so in the comment.

## Acceptance

- A tank and an artillery unit firing within engagement range are audible and panned
  by their position in `tools/FcMainMenu`.
- Regression test drives a free-standing Csac unit (not the linked-turret fixture)
  through `ArmySounds` and asserts a started positional voice, and fails when the
  `OnPlaySound` binding or the sound id is reverted.
- Full retail suite green.

## Status

Code acceptance met; only Kai's personal playtest remains (checklist below). Re-verified at
base `7bcba6b137c1bcf2be8a763082ce01bca64359d2` (branch `task/1219-128`) by a docs-only
pass: no production code changed. `e11f8d4` (OnPlaySound binding), `9ce9a9f` (regression
test), `e2eb855` (type-9 hover gate fix) and `c69d211`/`d701346` (retail 24-voice pool) are
all confirmed ancestors (`git merge-base --is-ancestor`). The full retail suite was NOT run
at this base (filtered classes only, per task); earlier full-suite counts (`4972` passed at
`2274245`, `5325` passed at `9508d38`) are historical and not re-measured here.

Filtered runs at this head (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`; `dotnet build
tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` -> 0 errors, then
`dotnet test ... --no-build -m:1 --filter "FullyQualifiedName~<class>"`):

| class | exit | failed | passed | skipped |
| --- | --- | --- | --- | --- |
| `PositionalWorldSoundTests` | 0 | 0 | 16 | 0 |
| `ArmyFireSoundTests` | 0 | 0 | 8 | 0 |
| `SplitWorldSoundTests` | 0 | 0 | 14 | 0 |
| `CameraOverrideFocusTests` | 0 | 0 | 3 | 0 |

Mutation witness at this head - arm (a), drop `world.OnPlaySound = PlayWorldSound;`
(`src/FutureCop.View/LevelSceneArmy.cs:101`): sha256
`c15a6925c60a1f4ef45c35cf41d5a47f5b5cec1b089bc78959eff282e0af4218` (normal) ->
`86b4bda5db0e1b0fd632234cb8eb9bedec39f1c5ae48ac333f094686c08c7d5a` (mutant). After
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-incremental -m:1`
(0 errors), `ArmyFireSoundTests` returned exit 1 with 6 failed / 2 passed / 0 skipped
(Total 8). Failing tests:

- `FutureCop.Assets.Tests.ArmyFireSoundTests.FreeStandingType9LobUnitFirePlaysSound0x51PositionallyAtTheShooter(recordId: 8)`
- `FutureCop.Assets.Tests.ArmyFireSoundTests.FreeStandingType9LobUnitFirePlaysSound0x51PositionallyAtTheShooter(recordId: 6)`
- `FutureCop.Assets.Tests.ArmyFireSoundTests.FreeStandingUnitFireStillStartsAVoiceWithThePlayerWeaponLoopsActive`
- `FutureCop.Assets.Tests.ArmyFireSoundTests.FreeStandingUnitFireReachesTheMixerButIsGatedBeyondTheAudibleDistance`
- `FutureCop.Assets.Tests.ArmyFireSoundTests.FreeStandingUnitFirePlaysTheFireSoundPositionallyAtTheShooter(recordId: 7)`
- `FutureCop.Assets.Tests.ArmyFireSoundTests.FreeStandingUnitFirePlaysTheFireSoundPositionallyAtTheShooter(recordId: 77)`

Every failure threw `System.NotImplementedException : EnemyWeaponFire.cs: func_80047284
positional sound (8005F6E8.c:452) is not part of this headless port` at
`src/FutureCop.Game/EnemyEntities.cs:381` (called from `src/FutureCop.Game/EnemyWeaponFire.cs:272`).
Restored with `git checkout -- src/FutureCop.View/LevelSceneArmy.cs`; sha256 after restore
`c15a6925c60a1f4ef45c35cf41d5a47f5b5cec1b089bc78959eff282e0af4218` (identical to the
pre-mutation value). Rebuilt `--no-incremental -m:1` (0 errors) and re-ran `ArmyFireSoundTests`
green: exit 0, 0 failed / 8 passed / 0 skipped. Arms (b) (play id 0 instead of `s2.W1C`)
and (c) (stub `CsacHoverWorld.FindTargetEntity` to `null`) were not re-run at this base;
their prior counts date from bases `2274245`/`9508d38`.

Citations re-pinned at `7bcba6b137c1bcf2be8a763082ce01bca64359d2`:

- `src/FutureCop.View/LevelSceneArmy.cs:101` (`world.OnPlaySound = PlayWorldSound;`)
- `src/FutureCop.View/LevelScene.cs:266` (`SetCameraOverrideFocus`), `:297-314`
  (`DefaultSoundListener` `:297-300`, `DefaultSecondSoundListener` `:302-306`,
  `FocusOrPlayerPosition` `:311-314`), `:320-321` (`ActiveSoundListener`), `:339-352`
  (`PlayWorldSound`)
- `src/FutureCop.Game/EnemyWeaponFire.cs:272` (`SoundTail`), `:276` (`SoundTailOnly`)
- `src/FutureCop.Game/EnemyEntities.cs:378-385` (`PlaySound`, `throw` at `:381`)
- `src/FutureCop.Game/CsacUnitSpawner.cs:815` (`CsacHoverWorld.FindTargetEntity`)
- `src/FutureCop.Game/HoverEnemyTick.cs:98` (`TickTargetBlock`)
- `src/FutureCop.Game/AttackDefinitionLoader.cs:78` (`W1C = data[e + 0x1C]`)
- `src/FutureCop.Audio/SpatialSound.cs:14` (`MaxAudibleDistance = 0x1FFFF`), `:88` (case 1),
  `:133` (case 2)
- `src/FutureCop.Audio/SoundBank.cs:105` (`LookupEffect` `effectId > 0` gate)
- `src/FutureCop.Audio/SoundMixer.cs:18` (`MaxPlayerWeaponSlots = 3`), `:21` (`MaxVoices = 0x18`),
  `:710-722` (`PlayPositionalCore` 0xFF-slot skip), `:841-842` (`AllocPriorityVoice`),
  `:852-903` (`AllocPriorityVoiceLocked`), `:967-974` (`PlayOneShotEntry` /
  `PlayOneShotEntryLocked`)
- `tools/FcMainMenu/Program.cs:61` (`flow.Level.SfxMixer = levelAudio?.Mixer;`)
- `tests/FutureCop.Assets.Tests/PositionalWorldSoundTests.cs:346-376`
  (`TurretFirePlaysTheFireSoundPositionallyAtTheShooter`)
- C sources spot-checked read-only in `/home/kai-luni/git/future-cop-lapd-ps1` (all match
  as cited): `gResolveSoundRecordIndex.c:55,67`, `gPlayPositionalSoundEffect.c:35-36`,
  `gRunGameFrameLoop.c:152-165`, `gSetPositionAngleEntry.c:36-40`,
  `gComputeSpatialSoundAttenuation.c:11,102,146`, `gAllocPrioritySoundVoice.c:59-107`,
  `gInitSoundPools.c:74`, `gUpdateHoverEnemy.c:171-175,182-196,211-238,371-374`,
  `gHandleTumblingFlyer.c:70-73`, `gGetEntityHandlerForType.c:56-57`,
  `gInitRailMoverEntity.c:103`, `gInitHoverEnemy.c:205`.

Retail silence for the `0x00` ids is verified from the C, no playtest needed:
`gResolveSoundRecordIndex.c:55,67` returns `0xFF` for id 0 (`if (id > 0)` gate, spot-checked)
and `gPlayPositionalSoundEffect.c:35-36` skips the play on slot `0xFF` (spot-checked); the
port matches (`src/FutureCop.Audio/SoundBank.cs:103`, `src/FutureCop.Audio/SoundMixer.cs:783-799`).
No mobile CONFT record uses key 2, the only definition carrying `0x00` (verified by
`ArmyFireSoundTests.ConftMobileUnitRecordsResolveAFireSoundIdThatStartsAVoice`).

## Status (2026-12-21, base 45ac0ed63287a8c0e3ac549b999469b4c07c3a1c, task/1225-128)

Docs-only re-verification at pkg 1225 head. No production code changed; `src/`, `tests/`,
`tools/` are byte-identical to base. All five ancestor commits (`e11f8d4`, `9ce9a9f`,
`e2eb855`, `c69d211`, `d701346`) confirmed via `git merge-base --is-ancestor`.

Filtered runs at this head (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`; `dotnet build
tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental` -> 0 errors,
then `dotnet test ... --no-build -m:1 --filter "FullyQualifiedName~<class>"` unpiped):

| class | exit | failed | passed | skipped |
| --- | --- | --- | --- | --- |
| `PositionalWorldSoundTests` | 0 | 0 | 16 | 0 |
| `ArmyFireSoundTests` | 0 | 0 | 8 | 0 |
| `SplitWorldSoundTests` | 0 | 0 | 14 | 0 |
| `CameraOverrideFocusTests` | 0 | 0 | 3 | 0 |

Mutation arm (b) — play id `0` instead of `s2.W1C` in `src/FutureCop.Game/EnemyWeaponFire.cs:272,276`:
sha256 `1044764ea078e76c185a4d1934ce93f57e60995c871689c656c7536519043eaf` (normal) ->
`ee60cef20524c51a8710ffe4b7bd0c93dc3c0645327679940c5c56852b36811b` (mutant). After
`dotnet build ... --no-incremental -m:1` (0 errors), `ArmyFireSoundTests` returned exit 1
with 6 failed / 2 passed / 0 skipped (Total 8). Failing tests:

- `FutureCop.Assets.Tests.ArmyFireSoundTests.Type28CarrierIsSilentAndItsMountedChildrenPlayTheFireSoundAtTheirPartPositions`
- `FutureCop.Assets.Tests.ArmyFireSoundTests.FreeStandingType9LobUnitFirePlaysSound0x51PositionallyAtTheShooter(recordId: 8)`
- `FutureCop.Assets.Tests.ArmyFireSoundTests.FreeStandingType9LobUnitFirePlaysSound0x51PositionallyAtTheShooter(recordId: 6)`
- `FutureCop.Assets.Tests.ArmyFireSoundTests.FreeStandingUnitFireStillStartsAVoiceWithThePlayerWeaponLoopsActive`
- `FutureCop.Assets.Tests.ArmyFireSoundTests.FreeStandingUnitFireReachesTheMixerButIsGatedBeyondTheAudibleDistance`
- `FutureCop.Assets.Tests.ArmyFireSoundTests.FreeStandingUnitFirePlaysTheFireSoundPositionallyAtTheShooter(recordId: 77)`

Restored with `git checkout -- src/FutureCop.Game/EnemyWeaponFire.cs`; sha256 after restore
`1044764ea078e76c185a4d1934ce93f57e60995c871689c656c7536519043eaf` (identical to pre-mutation).
Rebuilt `--no-incremental -m:1` (0 errors) and re-ran `ArmyFireSoundTests` green: exit 0,
0 failed / 8 passed / 0 skipped. The arm is **not inert**: the covering tests constrain the
sound id — reverting `s2.W1C` to `0` turns 6 of 8 tests red.

Mutation arm (c) — stub `CsacHoverWorld.FindTargetEntity` to `null` in
`src/FutureCop.Game/CsacUnitSpawner.cs:884`: sha256
`78042af7a1c3add8a4ac0d50bedd7b92d22213d3c0359a678ee6f2be79e524c3` (normal) ->
`9403cc1501e07628ea02d13930cf7168e2fcb91c8ca081936cbb878076f49863` (mutant). After
`dotnet build ... --no-incremental -m:1` (0 errors), `ArmyFireSoundTests` returned exit 1
with 2 failed / 6 passed / 0 skipped (Total 8). Failing tests:

- `FutureCop.Assets.Tests.ArmyFireSoundTests.FreeStandingType9LobUnitFirePlaysSound0x51PositionallyAtTheShooter(recordId: 8)`
- `FutureCop.Assets.Tests.ArmyFireSoundTests.FreeStandingType9LobUnitFirePlaysSound0x51PositionallyAtTheShooter(recordId: 6)`

Restored with `git checkout -- src/FutureCop.Game/CsacUnitSpawner.cs`; sha256 after restore
`78042af7a1c3add8a4ac0d50bedd7b92d22213d3c0359a678ee6f2be79e524c3` (identical to pre-mutation).
Rebuilt `--no-incremental -m:1` (0 errors) and re-ran `ArmyFireSoundTests` green: exit 0,
0 failed / 8 passed / 0 skipped. The arm is **not inert**: the two type-9 lob tests constrain
`FindTargetEntity` — stubbing it to `null` turns exactly those two red, matching the
historical counts from bases `2274245`/`9508d38`.

Citations re-pinned at `45ac0ed63287a8c0e3ac549b999469b4c07c3a1c` (old pin at base
`7bcba6b` -> new pin; unchanged pins omitted):

| symbol | old pin | new pin |
| --- | --- | --- |
| `LevelScene.cs` `SetCameraOverrideFocus` | `:266` | `:281` |
| `LevelScene.cs` `DefaultSoundListener` | `:297-300` | `:312-316` |
| `LevelScene.cs` `DefaultSecondSoundListener` | `:302-306` | `:318-322` |
| `LevelScene.cs` `FocusOrPlayerPosition` | `:311-314` | `:326-329` |
| `LevelScene.cs` `ActiveSoundListener` | `:320-321` | `:335-336` |
| `LevelScene.cs` `PlayWorldSound` | `:339-352` | `:354-367` |
| `CsacUnitSpawner.cs` `FindTargetEntity` | `:815` | `:884` |
| `SoundBank.cs` `LookupEffect` `effectId > 0` gate | `:105` | `:103` |
| `SoundMixer.cs` `MaxPlayerWeaponSlots = 3` | `:18` | `:20` |
| `SoundMixer.cs` `MaxVoices = 0x18` | `:21` | `:23` |
| `SoundMixer.cs` `PlayPositionalCore` 0xFF-slot skip | `:710-722` | `:783-799` |
| `SoundMixer.cs` `AllocPriorityVoice` | `:841-842` | `:917-927` |
| `SoundMixer.cs` `AllocPriorityVoiceLocked` | `:852-903` | `:929-978` |
| `SoundMixer.cs` `PlayOneShotEntry` / `PlayOneShotEntryLocked` | `:967-974` | `:1044-1067` |
| `tools/FcMainMenu/Program.cs` `SfxMixer` assignment | `:61` | `:93` |
| `PositionalWorldSoundTests.cs` `TurretFirePlaysTheFireSoundPositionallyAtTheShooter` | `:346-376` | `:349-379` |

Unchanged pins (verified at this base): `LevelSceneArmy.cs:101`, `EnemyWeaponFire.cs:272,276`,
`EnemyEntities.cs:378-385` (throw at `:381`), `HoverEnemyTick.cs:98`,
`AttackDefinitionLoader.cs:78`, `SpatialSound.cs:14,88,133`.

### Earlier status

Re-verified at base `b4207f1a9496e15ad40f157aca92b670111e00ef` (branch `task/1218-128v`) by
a docs-only pass: filtered classes passed (`PositionalWorldSoundTests` 16, `ArmyFireSoundTests` 8,
`SplitWorldSoundTests` 14, `CameraOverrideFocusTests` 3) and witness arm (a) reproduced 6
failed / 2 passed in `ArmyFireSoundTests` and restored green. Earlier full-suite runs measured
4972 passed at `2274245` and 5325 passed at `9508d38`.

In-game checklist (Kai, `tools/FcMainMenu`):

1. Launch with the retail disc fixture, enter Precinct Assault 1P, pick the **conft**
   map (CONFT.MIS) from the map list, any loadout, start the match.
2. Buy a Csac tank (type 5) and a lob artillery flyer (type 9, records 6/8) and let
   them engage enemies near the walker.
3. Every shot must be **audible and panned toward the firing unit's position** (tank
   fire id `0x4E`, heavy tank `0x50`, lob `0x51`), and must stay audible while the
   player weapon trigger is held (weapon loops active).
4. Muzzle flash and bolt already draw; the sound is the part to confirm. The gate is
   measured from the player entity's own position, not from the camera eye
   (`gRunGameFrameLoop.c:152-163`), and every in-range shot is inside it, so a silent
   in-range shot is a defect, not the distance rule.

## Implementation

- `tests/FutureCop.Assets.Tests/ArmyFireSoundTests.cs` (todo 128) drives free-standing
  Csac units through the live `ArmySounds` path (`ApplyCommandById` burst, walker at the unit,
  drone pinned like the turret fixture) and asserts a started positional voice.
- Record → definition → sound, traced on the disc data: the key is the s16 at the record's
  tACT source `+0x24` (`ArmyTypeHandler.ReadDescriptor`, `gInitRailMoverEntity.c:103`
  `800378BC`, `gInitHoverEnemy.c:205` `80032180`, `func_80060668`), not a word of the
  `0x57..0x5E` range. CONFT.MIS: type-5 tanks key 1 (team 1: ids 75/87/144/173/205) and key 6
  (team 2: 77/154/172/204/185) → `+0x1C` = `0x4E`; type-28 (7/57) key 3 → `0x50`; type-9 flyers
  key 1/6 → `0x4E`, the lob units (6/8) key 4 → `0x51`. Every id resolves in the mission bank.
  Only key 2 carries `0x00`; no type 5/9/0x1C record uses it.
- Distance gate re-checked against the C at `task/1215-128`: the gate matches retail and is
  refuted for engagement range. The rule is a hard cut at `0x1FFFF`, not a rolloff:
  `gComputeSpatialSoundAttenuation` (func_800458E8) returns 0 when `d0 > 0x1FFFF`
  (`gComputeSpatialSoundAttenuation.c:102`, case 1 = the solo frame) and when
  `d0 > 0x1FFFF && d1 > 0x1FFFF` (`:146`, case 2 = both live listener records).
  `0x1FFFF` is a literal in both arms - `lui`/`ori 0x1FFFF` at `0x800459EC` compared with
  `slt` at `0x800459F4` for case 1, and at `0x80045AA4` for case 2, whose `slt` at
  `0x80045AB0`/`0x80045AB8` tests `d0` and then `d1` against the same register - and is
  distinct from the `0x20000` attenuation span of the RAW macro (`:11`). The port gates the
  same value with the same strict `>`: `src/FutureCop.Audio/SpatialSound.cs:14`
  (`MaxAudibleDistance = 0x1FFFF`), `:88` (case 1) and `:133` (case 2).
- Reference point: the listener is the player/focus entity, not the camera eye.
  `gRunGameFrameLoop.c:152-165` calls `gSetPositionAngleEntry(position, gCamera + 0x7C,
  angle, slot)` with `position` = `gFocusPositions[0] + 0x50` (`:152-158`) or the player
  entity `+0x50` (`:160-163`), and `angle` = that slot's view-record word `gCamera + 0x20`.
  `gSetPositionAngleEntry` (`gSetPositionAngleEntry.c:36-40`) ignores its second argument,
  and the asm agrees: `0x80045884-0x80045898` zeroes `$a1`, and the copy loop reads only
  `$a0`'s three words. So `func_800458E8` measures against `D_800A1920[slot].position`, the
  player/focus ground position. The port already matches (`src/FutureCop.View/LevelScene.cs:312-329`
  `DefaultSoundListener` -> `FocusOrPlayerPosition`, `:335-336` `ActiveSoundListener`; the host
  never overrides it), and the suite pins it: `SplitWorldSoundTests`
  `RenderedSplitFrameTakesPlayerOnesListenerPositionFromThePlayerEntity` contrasts the
  player-entity leg with the drawn eye's, `CameraOverrideFocusTests`
  `FocusEntityTakesBothListenerRecordsAndTheDrawnEyeAndClearingRestoresThePlayers` pins the
  focus record of `gRunGameFrameLoop.c:152`, and `ArmyFireSoundTests`
  `FreeStandingUnitFireReachesTheMixerButIsGatedBeyondTheAudibleDistance` cuts the voice past
  the gate. The earlier text of this todo called the listener the camera eye and derived
  that "a unit firing at the player from the far side of the camera can exceed the gate";
  that was wrong and is corrected here. It cannot: re-parsing the disc image gives 24
  type-5/9/0x1C records in CONFT.MIS, every one `Field0C` = 6144 with the keys listed above,
  so the slot acquires within `0x1800 << 4 = 0x18000 = 98304` world units of its target and
  a shot fired at the player stands at most 98304 from the listener - inside the gate, at
  volume 32 of `0x7F` there (`(98304 * 0x7F) >> 17` = 95, `0x7F - 95`). Quiet but audible,
  and the boundary itself still starts a voice with its residual volume 1
  (`(0x1FFFF * 0x7F) >> 17` = 126, `0x7F - 126`;
  `SplitWorldSoundTests.NearListenerAtTheLastAudibleStepKeepsItsResidualVolume`). No
  production change; the divergence was in this document only.
- The only retail listener that is not the player is the type-80 camera-override focus
  (`gRunGameFrameLoop.c:152`), which moves the focus entity itself rather than a distant eye;
  no shipped record drives it (`LevelScene.SetCameraOverrideFocus` remarks,
  `src/FutureCop.View/LevelScene.cs:281`), so it cannot silence a tank or lob shot today.
- Voice-pool starvation refuted for the production host: the mixer holds at most
  `MaxPlayerWeaponSlots` (3) weapon loops plus the single walker entity loop; the other voices
  are one-shots the pool evicts (`SoundMixer.PlayOneShotEntry`,
  `src/FutureCop.Audio/SoundMixer.cs:1044`). Retail likewise steals only the
  head of the D_8009F744 priority list, i.e. a one-shot, when the free list is empty
  (gAllocPrioritySoundVoice.c func_80046B04). Since delivered by todo 234 (commits
  `c69d211`/`d701346`): the port now has the retail 24-voice pool (gInitSoundPools.c:74)
  with the per-bank cap and the priority-comparing steal (`SoundMixer.MaxVoices = 0x18` `:23`,
  `AllocPriorityVoice` `:917-927`); the earlier 16-voice/first-one-shot eviction is gone.
- Type-9 hover fire gate restored (`task/1209-128`): `gGetEntityHandlerForType.c:56-57`
  routes type 9 to `gHandleTumblingFlyer` (`gHandleTumblingFlyer.c:70-73` ->
  `gInitHoverEnemy` / `gUpdateHoverEnemy`). In `gUpdateHoverEnemy.c:182-196`, `f100`
  advances unconditionally by `dt` whenever `fFA < 2` (not gated on movement) and toggles
  between state 1 (`fFE`) and state 0 (`fFC`). However, `case 0` (`gUpdateHoverEnemy.c:211-238`)
  only stays in `fFA == 0` into the attack-scheduler tail (`gUpdateHoverEnemy.c:371-374`:
  `if (o->type == 0x25 || o->fFA == 0) gStepAttackScheduler(...)`) when `o->fC8 != 0`
  (`gUpdateHoverEnemy.c:228-237`); when `o->fC8 == 0`, `case 0` immediately resets
  `fFA = 1` and `f100 = max(0x4B0, (s16)fFE)`. `CsacHoverWorld.FindTargetEntity` in
  `src/FutureCop.Game/CsacUnitSpawner.cs:884` previously returned `null`, keeping `o.C8` null
  and bouncing `o.FA` back to `1` on the same tick `F100` expired. Restored
  `CsacHoverWorld.FindTargetEntity` (`gUpdateHoverEnemy.c:171-175` -> `gFindTargetEntity` via
  `EnemyAttackScheduler.FindTargetEntity` with live tracked-target refresh, `_attackOwner.Id`
  isolation, pre-fire `SyncFromHoverMover`/`SyncAttackOwner`, and `RetireAttackOwner` on
  retirement), and fixed `HoverEnemyTick.TickTargetBlock`
  (`src/FutureCop.Game/HoverEnemyTick.cs:98`) to clear `o.C8 = null` when `FindTargetEntity`
  returns `null` (`gUpdateHoverEnemy.c:171-174`).
- Regression & verification (`tests/FutureCop.Assets.Tests/ArmyFireSoundTests.cs`):
  - `FreeStandingType9LobUnitFirePlaysSound0x51PositionallyAtTheShooter` drives CONFT records
    6 (team 2) and 8 (team 1) through `LevelScene.AdvanceSoloFrame`, asserts `FA == 0` and
    `C8 != null`, one `ArmySounds` request for `0x51` at `(unit.X, unit.Z)`, and one started
    positional voice through `SfxMixer`.
  - `HoverEnemyTickClearsTrackedTargetWhenRetargetSearchReturnsNull` verifies null-retarget
    clearing of `C8`.
  - Historical mutation checks (bases `2274245`/`9508d38`): stubbing
    `CsacHoverWorld.FindTargetEntity` back to `null` turned both type-9 lob cases red (2
    failed, 6 passed, 0 skipped in `ArmyFireSoundTests`); omitting the null clear in
    `HoverEnemyTick.TickTargetBlock` turned
    `HoverEnemyTickClearsTrackedTargetWhenRetargetSearchReturnsNull` red (1 failed, 7 passed,
    0 skipped); both files were restored byte-identically.
  - Historical full `FutureCop.Assets.Tests` suite with `FC_REQUIRE_RETAIL=1` at base `2274245`:
    4972 passed, 0 failed, 0 skipped, exit 0 (Gpu 144 passed, 0 failed, 0 skipped, exit 0).

## Open

- Personal audible playtest in `tools/FcMainMenu` has not occurred (checklist in Status).
  Everything verified here is static evidence (C lines, disc data, headless tests through
  `SfxMixer`); the remaining unverified acceptance criterion is real host audio output in
  `tools/FcMainMenu` - confirming that tank and lob artillery fire within engagement range is
  actually heard and panned while player weapon loops are active.
- Full retail suite (`FutureCop.Assets.Tests` unfiltered) and asset-free CI are lead-owned;
  they were not run at base `45ac0ed63287a8c0e3ac549b999469b4c07c3a1c` (the four named
  classes passed filtered; the orchestrator runs the unfiltered suite at the integrated head).
- Settled static evidence (no longer open): fire sound ids (`0x4E`, `0x50`, `0x51`), listener
  record (`D_800A1920`), `0x1FFFF` distance gate, retail 24-voice pool (`c69d211`/`d701346`),
  and all three mutation witness arms (a) `OnPlaySound` binding, (b) sound id `s2.W1C`,
  (c) `CsacHoverWorld.FindTargetEntity` — all re-run at this base with byte-identical
  restores.
