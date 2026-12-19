## Problem

When a Csac tank or artillery unit fires, the muzzle flash and the bolt are drawn but
nothing is heard. Player weapon fire, the linked turret and the elevator end sound are
audible in the same level, so the positional sound path itself works.

## Evidence

- The producers are wired: `src/FutureCop.View/LevelSceneArmy.cs:97` assigns
  `world.OnPlaySound = PlayWorldSound`, and `LevelScene.cs:338-352` plays the request
  through `SfxMixer` on the active listener record. That record is the focus or player
  entity's own position and view yaw (`LevelScene.cs:296-306`,
  `gRunGameFrameLoop.c:152-165`), not the camera eye. The menu host assigns the mixer on
  scene entry (`tools/FcMainMenu/Program.cs:28`) and never overrides the listener.
- The gate is unconditional in the port: `src/FutureCop.Game/EnemyWeaponFire.cs:270`
  and `:274` play `s2.W1C` at `actor.PositionX/PositionZ` on both the `SoundTail` and
  `SoundTailOnly` paths, so a firing unit always emits one request.
- The one test that covers audibility drives a **linked turret**, not a free-standing
  Csac unit: `tests/FutureCop.Assets.Tests/PositionalWorldSoundTests.cs:346-376`
  (`TurretFirePlaysTheFireSoundPositionallyAtTheShooter`) belongs to the
  `SpawnTurretScene` fixture and asserts one `Positional` play. No test drives a
  type-5 tank or an artillery unit through `ArmySounds` and asserts a started voice.
- The attack definitions of `PA/CONFT.MIS` carry the fire sound ids
  (`AttackDefinitionLoader.cs:78`, `+0x1C`): id `3` → `0x00`, `2` → `0x4E`,
  `4` → `0x50`, `59` → `0x51`, `62` → `0x11`, `82` → `0x4E`, `288` → `0x1A`,
  `289` → `0x2D`, `290` → `0x2F`. A direct `SoundBank.FromMisFile` probe shows id
  `0x00` has **no entry** (starts no voice) while `0x1A, 0x2D, 0x2F, 0x4E, 0x50, 0x51`
  all resolve to one sample each.
- Two ways the already-correct request can still be silent:
  `src/FutureCop.Audio/SpatialSound.cs:14` gates the voice at
  `MaxAudibleDistance = 0x1FFFF` (`:88`), and the voice pool can starve while the
  player weapon loop is active. (Stale text fixed: when this todo was opened the port
  capped the pool at 16 voices and evicted only `IsOneShot` voices; todo 234, commits
  `c69d211`/`d701346`, since ported the retail 24-voice allocator of func_80046B04
  with the per-bank cap and priority steal — `SoundMixer.cs:21` `MaxVoices = 0x18`,
  `AllocPriorityVoice` `:678`.)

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
base `b4207f1a9496e15ad40f157aca92b670111e00ef` (branch `task/1218-128v`) by a docs-only
pass: no production code changed. `e11f8d4` (OnPlaySound binding), `9ce9a9f` (regression
test), `e2eb855` (type-9 hover gate fix) and `c69d211`/`d701346` (retail 24-voice pool) are
all ancestors (`git merge-base --is-ancestor`). The full asset suite was NOT run at this
base (filtered classes only, per task); the full-suite counts in earlier revisions of this
file (4972 passed at `2274245`, 5325 passed at `9508d38`) were measured at those bases and
are not re-measured here.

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

Mutation witness at this base - arm (a), drop `world.OnPlaySound = PlayWorldSound`
(`src/FutureCop.View/LevelSceneArmy.cs:101` at this base): sha256
`c15a6925c60a1f4ef45c35cf41d5a47f5b5cec1b089bc78959eff282e0af4218` (normal) ->
`86b4bda5db0e1b0fd632234cb8eb9bedec39f1c5ae48ac333f094686c08c7d5a` (mutant). After
`dotnet build ... --no-incremental -m:1`, `ArmyFireSoundTests` measured 6 failed / 2 passed
/ 0 skipped, exit 1 - the same red count claimed at bases `2274245`/`9508d38` - every
failure the `NotImplementedException` "func_80047284 positional sound (8005F6E8.c:452) is
not part of this headless port", thrown at `src/FutureCop.Game/EnemyEntities.cs:382` at
this base. The file was restored byte-identically (sha256 after restore
`c15a6925c60a1f4ef45c35cf41d5a47f5b5cec1b089bc78959eff282e0af4218`, equal to the
pre-mutation value), then touched, rebuilt `--no-incremental` and re-run green: 8 passed /
0 failed / 0 skipped, exit 0. Arms (b) (play id 0 instead of `s2.W1C`) and (c) (stub
`CsacHoverWorld.FindTargetEntity` to `null`) were NOT re-run at this base; their last
measured results (6 failed / 2 passed and 2 failed / 6 passed in `ArmyFireSoundTests`)
date from bases `2274245`/`9508d38`.

Citations re-pinned at this base (line numbers in earlier revisions are stale):
`LevelSceneArmy.cs:97` -> `:101`; `EnemyWeaponFire.cs:270`/`:274` -> `:272`/`:276`
(`env.PlaySound(s2.W1C, ...)`); `SoundMixer.cs` `AllocPriorityVoice` `:678` -> `:840`;
`tools/FcMainMenu/Program.cs:28` -> `:61` (mixer assigned on scene entry,
`flow.Level.SfxMixer = levelAudio?.Mixer`); `LevelScene.cs:319` -> `:320-321`
(`ActiveSoundListener`), `:338-352` -> `:339-352` (`PlayWorldSound`);
`CsacUnitSpawner.cs:650` -> `:815` (`FindTargetEntity`); the mutation-(a) exception
`EnemyEntities.cs:364`/`:381` -> `src/FutureCop.Game/EnemyEntities.cs:382` (the file also
moved from `FutureCop.View` to `FutureCop.Game`); the 0xFF-slot skip
`SoundMixer.cs:545-554` -> `:710-715` (`PlayPositionalCore`). Still accurate as cited:
`SpatialSound.cs:14`/`:88`/`:133` (`MaxAudibleDistance = 0x1FFFF` gates),
`SoundMixer.cs:21` (`MaxVoices = 0x18`), `SoundBank.cs:105` (id-0 gate),
`AttackDefinitionLoader.cs:78` (`+0x1C` -> `W1C`),
`PositionalWorldSoundTests.cs:346-376` (linked-turret test), `LevelScene.cs:296-306`
(`DefaultSoundListener`).

Retail silence for the `0x00` ids is verified from the C, no playtest needed:
`gResolveSoundRecordIndex.c:55,67` returns `0xFF` for id 0 (`if (id > 0)` gate, re-checked
at this base) and `gPlayPositionalSoundEffect.c:35-36` skips the play on slot `0xFF`
(re-checked); the port matches (`SoundBank.cs:105`, `SoundMixer.cs:710-715`). No mobile
CONFT record uses key 2, the only definition carrying `0x00` (disc-data trace in
Implementation; not re-measured at this base).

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
  tACT source `+0x24` (`ArmyTypeHandler.ReadDescriptor`, gInitRailMoverEntity 800378BC.c:103,
  gInitHoverEnemy 80032180.c:205, func_80060668), not a word of the `0x57..0x5E` range.
  CONFT.MIS: type-5 tanks key 1 (team 1: ids 75/87/144/173/205) and key 6 (team 2:
  77/154/172/204/185) → `+0x1C` = `0x4E`; type-28 (7/57) key 3 → `0x50`; type-9 flyers key 1/6
  → `0x4E`, the lob units (6/8) key 4 → `0x51`. Every id resolves in the mission bank. Only
  key 2 carries `0x00`; no type 5/9/0x1C record uses it.
- Distance gate re-checked against the C at `task/1215-128`: the gate matches retail and is
  refuted for engagement range. The rule is a hard cut at `0x1FFFF`, not a rolloff:
  `gComputeSpatialSoundAttenuation` (func_800458E8) returns 0 when `d0 > 0x1FFFF`
  (`gComputeSpatialSoundAttenuation.c:102`, case 1 = the solo frame) and when
  `d0 > 0x1FFFF && d1 > 0x1FFFF` (`:146`, case 2 = both live listener records).
  `0x1FFFF` is a literal in both arms - `lui`/`ori 0x1FFFF` at `0x800459EC` compared with
  `slt` at `0x800459F4` for case 1, and at `0x80045AA4` for case 2, whose `slt` at
  `0x80045AB0`/`0x80045AB8` tests `d0` and then `d1` against the same register - and is
  distinct from the `0x20000` attenuation span of the RAW macro (`:11`). The port gates the
  same value with the same strict `>`: `SpatialSound.cs:14` (`MaxAudibleDistance = 0x1FFFF`),
  `:88` (case 1) and `:133` (case 2).
- Reference point: the listener is the player/focus entity, not the camera eye.
  `gRunGameFrameLoop.c:152-165` calls `gSetPositionAngleEntry(position, gCamera + 0x7C,
  angle, slot)` with `position` = `gFocusPositions[0] + 0x50` (`:152-158`) or the player
  entity `+0x50` (`:160-163`), and `angle` = that slot's view-record word `gCamera + 0x20`.
  `gSetPositionAngleEntry` (`gSetPositionAngleEntry.c:36-40`) ignores its second argument,
  and the asm agrees: `0x80045884-0x80045898` zeroes `$a1`, and the copy loop reads only
  `$a0`'s three words. So `func_800458E8` measures against `D_800A1920[slot].position`, the
  player/focus ground position. The port already matches (`LevelScene.cs:296-306`
  `DefaultSoundListener` -> `FocusOrPlayerPosition`, `:319` `ActiveSoundListener`; the host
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
  no shipped record drives it (`LevelScene.SetCameraOverrideFocus` remarks), so it cannot
  silence a tank or lob shot today.
- Voice-pool starvation refuted for the production host: the mixer holds at most
  `MaxPlayerWeaponSlots` (3) weapon loops plus the single walker entity loop; the other voices
  are one-shots the pool evicts (`SoundMixer.PlayOneShotEntry`). Retail likewise steals only the
  head of the D_8009F744 priority list, i.e. a one-shot, when the free list is empty
  (gAllocPrioritySoundVoice.c func_80046B04). Since delivered by todo 234 (commits
  `c69d211`/`d701346`): the port now has the retail 24-voice pool (gInitSoundPools.c:74)
  with the per-bank cap and the priority-comparing steal (`SoundMixer.MaxVoices = 0x18`,
  `AllocPriorityVoice`); the earlier 16-voice/first-one-shot eviction is gone.
- Type-9 hover fire gate restored (`task/1209-128`): `gGetEntityHandlerForType.c:56-57`
  routes type 9 to `gHandleTumblingFlyer` (`gHandleTumblingFlyer.c:70-73` ->
  `gInitHoverEnemy` / `gUpdateHoverEnemy`). In `gUpdateHoverEnemy.c:182-196`, `f100`
  advances unconditionally by `dt` whenever `fFA < 2` (not gated on movement) and toggles
  between state 1 (`fFE`) and state 0 (`fFC`). However, `case 0` (`gUpdateHoverEnemy.c:211-238`)
  only stays in `fFA == 0` into the attack-scheduler tail (`gUpdateHoverEnemy.c:371-374`:
  `if (o->type == 0x25 || o->fFA == 0) gStepAttackScheduler(...)`) when `o->fC8 != 0`
  (`gUpdateHoverEnemy.c:228-237`); when `o->fC8 == 0`, `case 0` immediately resets
  `fFA = 1` and `f100 = max(0x4B0, (s16)fFE)`. `CsacHoverWorld.FindTargetEntity` in
  `src/FutureCop.Game/CsacUnitSpawner.cs` previously returned `null`, keeping `o.C8` null
  and bouncing `o.FA` back to `1` on the same tick `F100` expired. Restored
  `CsacHoverWorld.FindTargetEntity` (`gUpdateHoverEnemy.c:171-175` -> `gFindTargetEntity` via
  `EnemyAttackScheduler.FindTargetEntity` with live tracked-target refresh, `_attackOwner.Id`
  isolation, pre-fire `SyncFromHoverMover`/`SyncAttackOwner`, and `RetireAttackOwner` on
  retirement), and fixed `HoverEnemyTick.TickTargetBlock` (`src/FutureCop.Game/HoverEnemyTick.cs`)
  to clear `o.C8 = null` when `FindTargetEntity` returns `null` (`gUpdateHoverEnemy.c:171-174`).
- Regression & verification (`tests/FutureCop.Assets.Tests/ArmyFireSoundTests.cs`):
  - `FreeStandingType9LobUnitFirePlaysSound0x51PositionallyAtTheShooter` drives CONFT records
    6 (team 2) and 8 (team 1) through `LevelScene.AdvanceSoloFrame`, asserts `FA == 0` and
    `C8 != null`, one `ArmySounds` request for `0x51` at `(unit.X, unit.Z)`, and one started
    positional voice through `SfxMixer`.
  - `HoverEnemyTickClearsTrackedTargetWhenRetargetSearchReturnsNull` verifies null-retarget
    clearing of `C8`.
  - Mutation checks: stubbing `CsacHoverWorld.FindTargetEntity` back to `null` turned both
    type-9 lob cases red (2 failed, 6 passed, 0 skipped in `ArmyFireSoundTests`); omitting the
    null clear in `HoverEnemyTick.TickTargetBlock` turned
    `HoverEnemyTickClearsTrackedTargetWhenRetargetSearchReturnsNull` red (1 failed, 7 passed,
    0 skipped); both files were restored byte-identically.
  - Full `FutureCop.Assets.Tests` suite with `FC_REQUIRE_RETAIL=1` at base `2274245`:
    4972 passed, 0 failed, 0 skipped, exit 0 (Gpu 144 passed, 0 failed, 0 skipped, exit 0).

## Open

- Personal audible playtest in `tools/FcMainMenu` has not occurred (checklist in Status).
  Everything above is static evidence (C lines, disc data, headless tests through
  `SfxMixer`); the one unverified link is the real audio output of the host - that a tank or
  lob shot is actually heard and panned. At base
  `b4207f1a9496e15ad40f157aca92b670111e00ef` the four filtered classes are green and
  mutation arm (a) still bites and restores green (counts in Status), but this pass observed
  no audible result, and arms (b)/(c) and the full suite were not re-run at this base. The
  fire ids, the listener record, the `0x1FFFF` gate and the retail 24-voice pool are settled
  as static evidence.
