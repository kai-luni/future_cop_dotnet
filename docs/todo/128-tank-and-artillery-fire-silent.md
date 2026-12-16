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

Code acceptance met; only Kai's personal playtest remains (checklist below). Re-verified
at base `2274245` on `task/1215-128`: the `OnPlaySound` binding of `e11f8d4` (todo 85/86),
the regression test of `9ce9a9f`, the type-9 hover gate fix of `e2eb855` (`task/1209-128`)
and the retail 24-voice pool of todo 234 (`c69d211`/`d701346`) are all ancestors,
`ArmyFireSoundTests` is 8/8 green, and the three mutations below each turn it red. Every
mutation was restored byte-identically (`sha256sum` identical before and after), rebuilt and
re-run green in between (`dotnet test ... --filter
"FullyQualifiedName~ArmyFireSoundTests"`):

| mutation | file (sha256 normal -> mutant) | result |
| --- | --- | --- |
| (a) drop `world.OnPlaySound = PlayWorldSound` (`LevelSceneArmy.cs:97`) | `LevelSceneArmy.cs` `1e4411072e1f7d4b8556977c1fbec68c31e8204e87541bdfa7c2dfd033ce0815` -> `add3f6c738d018addc2e5ecf9accbfe98a5f2050615763aad9af287a88e47fc3` | 6 failed / 2 passed / 0 skipped: `NotImplementedException` "func_80047284 positional sound (8005F6E8.c:452) is not part of this headless port" at `EnemyEntities.cs:364` |
| (b) play id 0 instead of `s2.W1C` (`EnemyWeaponFire.cs:270` and `:274`) | `EnemyWeaponFire.cs` `8fa8d6f9d214a7705805b018368d1b1aab8a1936e07f0b0e0a9ef1efda22248f` -> `dd247c3b72e096a8ebd53b2c2b8fa740973a05aa4394016ea2e9e1720a91dcf5` | 6 failed / 2 passed / 0 skipped: "unit 6/7/8/77 never played its fire sound 0x51/0x50/0x4E" |
| (c) stub `CsacHoverWorld.FindTargetEntity` back to `null` (`CsacUnitSpawner.cs:650`) | `CsacUnitSpawner.cs` `a99d2d260d51b98d2f0b6a6201483ebb31b62fd294a355ed1ed762cced93834b` -> `f156c2f4156ed02b2bd4224a241e33c2e2db24992ac8b72db9194dc94cab75de` | 2 failed / 6 passed / 0 skipped: both type-9 lob rows (records 6 and 8) "never played its fire sound 0x51" |

Restored files re-run 8/8 green after each rebuild. Full suites at base `2274245` with
`FC_REQUIRE_RETAIL=1`: `FutureCop.Assets.Tests` 4972 passed / 0 failed / 0 skipped,
exit 0; `FutureCop.Gpu.Tests` 144 passed / 0 failed / 0 skipped, exit 0. No production
code changed by this verification pass.

Retail silence for the `0x00` ids is verified from the C, no playtest needed:
`gResolveSoundRecordIndex.c:55,67` returns `0xFF` for id 0 (`if (id > 0)` gate) and
`gPlayPositionalSoundEffect.c:35-36` skips the play on slot `0xFF`; the port matches
(`SoundBank.cs:105`, `SoundMixer.cs:545-554`). No mobile CONFT record uses key 2, the
only definition carrying `0x00`.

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

Re-verified 2026-12-16 at base `9508d38` (`task/1221-128`), re-verification worker, no
production change: the rerun reproduces the earlier evidence. `e11f8d4`, `9ce9a9f`,
`e2eb855`, `c69d211` and `d701346` are all still ancestors. `ArmyFireSoundTests` 8 passed
/ 0 failed / 0 skipped, exit 0; `SplitWorldSoundTests` + `CameraOverrideFocusTests` 17
passed / 0 failed / 0 skipped, exit 0. Mutations re-run and restored byte-identically
(`sha256sum` equal before and after, rebuild + filtered rerun green in between):
(a) drop `world.OnPlaySound = PlayWorldSound` (`LevelSceneArmy.cs`) `c15a6925c60a1f4e
f45c35cf41d5a47f5b5cec1b089bc78959eff282e0af4218` -> `c503d51057f62f4e12ddf69b7c82cc3
a5ed4246b3c5fd4e849bb0677a8bf0cff`, 6 failed / 2 passed / 0 skipped (same
`NotImplementedException` func_80047284, now at `EnemyEntities.cs:381`);
(c) stub `CsacHoverWorld.FindTargetEntity` to `null` (`CsacUnitSpawner.cs`)
`e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76` ->
`1ce98cbc0adcd9aee33730caf71999492141e09a22e44739e326f9f789401414`, 2 failed / 6
passed / 0 skipped (records 6 and 8, "never played its fire sound 0x51"). Full
`FutureCop.Assets.Tests` suite with `FC_REQUIRE_RETAIL=1`: 5325 passed / 0 failed / 0
skipped, exit 0. Code acceptance still holds; only Kai's personal playtest remains.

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
  lob shot is actually heard and panned. The fire ids, the listener record, the `0x1FFFF`
  gate and the retail 24-voice pool are settled.
