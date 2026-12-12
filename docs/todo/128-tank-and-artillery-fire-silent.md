IN_PROGRESS (task/1205-128)

## Problem

When a Csac tank or artillery unit fires, the muzzle flash and the bolt are drawn but
nothing is heard. Player weapon fire, the linked turret and the elevator end sound are
audible in the same level, so the positional sound path itself works.

## Evidence

- The producers are wired: `src/FutureCop.View/LevelSceneArmy.cs:94` assigns
  `world.OnPlaySound = PlayWorldSound`, and `LevelScene.cs:169-175` plays the request
  through `SfxMixer` with the active view as listener. The menu host assigns the mixer
  on scene entry (`tools/FcMainMenu/Program.cs:28`).
- The gate is unconditional in the port: `src/FutureCop.Game/EnemyWeaponFire.cs:270`
  and `:274` play `s2.W1C` at `actor.PositionX/PositionZ` on both the `SoundTail` and
  `SoundTailOnly` paths, so a firing unit always emits one request.
- The one test that covers audibility drives a **linked turret**, not a free-standing
  Csac unit: `tests/FutureCop.Assets.Tests/PositionalWorldSoundTests.cs:324-354`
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
  `src/FutureCop.Audio/SpatialSound.cs:13` gates the voice at
  `MaxAudibleDistance = 0x1FFFF` (`:81`), and `src/FutureCop.Audio/SoundMixer.cs:14`
  caps the pool at `MaxVoices = 16`, where `:203-208` evicts only a voice that is
  `IsOneShot` — the player weapon loop is not, so a held trigger can starve the pool.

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
- Distance gate refuted for engagement range: the slot's acquisition box is `Field0C << 4`
  (6144 → 98304 world units for every mobile record) against `MaxAudibleDistance` 0x1FFFF
  measured from the listener. The listener is the camera eye (retail gCamera via
  gSetPositionAngleEntry func_80045884; port `LevelScene.DefaultSoundListener`). With the
  default `LevelCamera` distance 0x1C00 model units the eye sits ~0x1C000 world units from the
  mech, so a unit firing at the player from the far side of the camera can exceed the gate.
  That is the retail rule, not a port gap; no change made.
- Voice-pool starvation refuted for the production host: the mixer holds at most
  `MaxPlayerWeaponSlots` (3) weapon loops plus the single walker entity loop; the other voices
  are one-shots the pool evicts (`SoundMixer.PlayOneShotEntry`). Retail likewise steals only the
  head of the D_8009F744 priority list, i.e. a one-shot, when the free list is empty
  (gAllocPrioritySoundVoice.c func_80046B04). Observation, not fixed: retail's pool is 24
  voices (gInitSoundPools.c:74) and compares priorities on the steal; the port caps at 16 and
  evicts the first one-shot.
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
  - Full `FutureCop.Assets.Tests` suite with `FC_REQUIRE_RETAIL=1`: 4651 passed, 0 failed, 0 skipped.

## Open

- Personal audible playtest in `tools/FcMainMenu` has not occurred.
- Whether retail itself is silent for the `0x00` ids is unverified: the C plays the
  word unconditionally (`8005F6E8.c:451-453`), so a `0x00` there also resolves to the
  `0xFF` slot and starts no voice.
