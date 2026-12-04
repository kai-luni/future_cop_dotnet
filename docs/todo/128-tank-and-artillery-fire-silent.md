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

## Open

- The Csac unit record → attack definition key mapping was not traced; the
  `0x57..0x5E` spawn-record scan found no word that matches an attack definition id,
  so the indirection runs through a table that was not located.
- Whether retail itself is silent for the `0x00` ids is unverified: the C plays the
  word unconditionally (`8005F6E8.c:451-453`), so a `0x00` there also resolves to the
  `0xFF` slot and starts no voice.
