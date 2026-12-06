## Problem

Todo 85 wired positional sound for weapon fire, explosions riding on the shot sound and the
elevator end sound. Three of retail's producers still have no port producer, so their sounds
never reach the mixer even though the positional path is fully working.

## Evidence

- Spawn-table creation sound: retail `src/game/gameplay-ai/gSpawnObjectFromTable.c:424,451`
  plays `object->soundId11` when it is non-zero, positionally, for the object that was just
  spawned (the comment at `:198` names the type ranges `0x3D..0x44` and the non-positional
  fallback). Port: `rg -n 'soundId11|SoundId11' --glob '*.cs' src tools` returns nothing, so
  no spawn path reads the field at all.
- Rail-mover end sound: retail `src/game/gameplay-ai/gStepMoverObject.c:222`. Port:
  `src/FutureCop.Game/RailPathMover.cs` carries no sound hook (`rg -n 'Sound'` on that file is
  empty), and it is only instantiated for type-5 rail vehicles
  (`src/FutureCop.Game/CsacUnitSpawner.cs:187`).
- Retirement horn `0x18`: retail `src/game/gameplay-ai/gSignalFirstTeamRetirement.c:45`. Port:
  the retirement signal has no sound producer (`rg -n 'Horn|horn' --glob '*.cs' src` finds no
  retirement-horn call site).
- Todo 85's `## Open` already records all three as the remaining gap after the positional
  mixer work landed; `docs/todo/85-positional-world-sfx.md` stays open for them.
- The mixer side needs nothing new: `SoundMixer.PlayPositionalEffect` and
  `LevelScene`'s `SfxMixer`/`SoundListener` wiring already exist
  (`tests/FutureCop.Assets.Tests/PositionalWorldSoundTests.cs`).

## Task

1. Read the spawn definition record's `+0x16` byte in the spawn-table constructors
   (`gInitSpawnMotionState.c:94` copies it to object `soundId11` at `+0x11`). Do not read the
   spawn record's `+0x11` flags byte. Use the retail positional/non-positional branches below.
2. Give `RailPathMover` the end-sound producer (`gStepMoverObject.c:222`) and wire it in the
   live host.
3. Emit the retirement horn `0x18` from the production retirement path.
4. Regression tests that fire each producer through the production path and assert the
   position, the resolved id and that the sound was drained by the scene's mixer — not by a
   test-only delegate.

## Acceptance

- All three producers reach the mixer on the production path; the `## Open` items of Todo 85 can
  be closed with evidence.
- Each test fails when its producer is removed.
- A record whose `soundId11` is zero emits nothing.
- Full `.NET` retail suite green.

## Open

### Exact retail branches, read from the C on 2026-12-03

**1. Spawn-table `soundId11` — NOT one branch, but a three-way split.** The todo's first framing
("port the spawn-table sound at the shot-impact spawn") is too simple.
`gSpawnObjectFromTable.c:424-478`:

```
if (object->soundId11 != 0) {
    target = object->parent1C ? ((Parent *)object->parent1C)->holder34 : 0;
    if ((type >= 0x3D && type < 0x45) || (type >= 0x64 && type < 0x77)) {
        // two-player-aware NON-positional branch
        if (gPlayerCount >= 2) { ... nearest of the two players within 0x1FFFF ... }
        else { ... single player within 0x1FFFF ... }
        // both call gPlayNonpositionalSoundEffect(soundId11, playerEntity)
    } else {
        // POSITIONAL branch
        gPlayPositionalSoundEffect(soundId11, target ? target->x : matrix.m[9],
                                           target ? target->z : matrix.m[11], -1);
    }
}
```

So for types `0x3D..0x44` and `0x64..0x76` the sound is **non-positional and player-relative**,
gated on a `0x1FFFF` squared distance to the nearest player; every other type gets the positional
call anchored on the parent's `holder34` target when present, else on the object's own matrix
translation. A port that only calls the positional path is wrong for those two type ranges, and a
port that ignores the `0x1FFFF` gate plays sounds retail drops. `gPlayerCount >= 2` here is a real
gate — note this contradicts nothing in todo 106, that one concerns the Sky Captain spend.

**2. Rail-mover end sound** — `gStepMoverObject.c:219-223`:

```
if (obj->flags & 0x400000) {
    gStopSoundChannelByIndex(obj->id, obj->sound);
    obj->flags &= ~0x400000;
    if (obj->end_sound) gPlayPositionalSoundEffect(obj->end_sound, obj->x, obj->z, -1);
}
```

Three requirements in order: the `0x400000` flag must be set, the looping channel is stopped and
the flag cleared, and only then the end sound plays (gated on it being non-zero). The port must not
play it without clearing the flag, or it repeats every frame.

**3. Retirement horn `0x18`** — `gSignalFirstTeamRetirement.c:40-46`:

```
index = *(s8 *)(unit + 0xC1);      // signed team index
if (halfword test ...) gTeamFlag[index] = 1;
if (*(u8 *)(*(u8 **)(arg0 + 0xAC) + 0xDE) == 0) {
    gPlayPositionalSoundEffect(0x18, 0, 0, -1);
}
```

The horn is gated on byte `+0xDE` of the control block being zero — the same `+0xDE` that opcode
`0x29..0x2C` writes (see todo 77). And it is played with pan/volume arguments `0, 0` and channel
`-1`, not derived from a position. Port exactly those arguments.

### Port wiring that already exists and must be reused

`src/FutureCop.Audio/SoundMixer.cs` `PlayPositionalEffect` (ports `gPlayPositionalSoundEffect`,
`func_80047284`); `LevelScene` already exposes `SfxMixer` and `SoundListener` and plays every
`OnPlaySound` request positionally with the active view as listener. `LevelSceneArmy`,
`LevelEnemyFire` and `BindElevatorSounds` show the binding pattern. There is **no** port
equivalent yet for `gPlayNonpositionalSoundEffect` on this path — the two-player branch of producer
1 needs one, or needs to be implemented in terms of the existing non-positional entry point.

### Status (task/132-codex, 2026-12-06)

**Delivered - retirement horn `0x18`** (at base `de5b5db`): non-session retirement path, covered
by `RetirementHornTests`. The `+0xDE` gate writer (opcodes `0x29..0x2C`) stays with todo 77.

**Delivered - spawn-table creation sound, on the drained gSpawnTypeAtOwner path.**
`src/FutureCop.Game/SpawnCreationSound.cs` ports `gSpawnObjectFromTable.c:424-478` (branch order
checked against the asm at `8003F078-8003F1A0`: two players play only when `dist < dist2`, then P1
within `0x1FFFF`, else P2 within `0x1FFFF`). The id is the definition's `+0x16` byte
(`gInitSpawnMotionState.c:94`; all seven constructors call `func_8003C14C`, kind `0x5E` through
`gSetupParticleEmitter.c:122`). `TypeAtOwnerSpawn.Row` carries the bank;
`LevelEnemyFire.DrainRequests` resolves the id per `(row, column)` and raises `OnSpawnCreated`;
`LevelScene.PlaySpawnCreationSound` binds it to the scene mixer (positional via `PlayWorldSound`,
player-relative via `PlayPlayerOneShot`). This covers the enemy fire tail
(`gFireEntityWeapon.c:441,448`, row 0 - e.g. the impact columns `0x29`/`0x2B` with ids 32/30 in
most missions), the player retirement debris (`gRetirePlayerUnit.c:98-99`, row 1) and the player
`0xCD` spawn. Tests: `SpawnCreationSoundTests.PlayerRetirementDebrisPlaysItsCreationSoundPositionallyAtTheDeathPosition`
(production: CONFT retire -> column 3 id `0x19` at the death x/z drained into a mixer voice,
column 9 id 0 emits nothing) plus branch-table vectors. Mutations that bite: removing the
`OnSpawnCreated` call, dropping `Row = 1` on the retirement spawn, deleting the zero-id return.

### Remaining

1. **Player-fire spawns of `LevelWeapons` play no creation sound.** `LevelWeapons.SpawnEffect`,
   `SpawnCellEvent`, `AttachPartEffect` and `AttachNearPlayerEffect` model row-1
   gSpawnTypeAtOwner calls (`gWeaponFireDispatch.c:287-297`, `gBeamPartUpdate.c:424-437`,
   `gWriteCellEventValue.c:58`, `gAttachPartEffect.c`, `gAttachNearPlayerEffect.c`) and CONFT's
   row 1 has ids on columns such as `100..115` (several in the player-relative range). The anchor
   is not settled for all of them: the `t60` block (`b = 0x64`) and the beam muzzle
   (`unk49 = 0x60`) set the `0x40` bit, so `holder34` is the arm instance (`state + 0x178 +
   offset * 76`) and the sound sits at that instance's `+0x28` translation, which the port does
   not expose as a world position. The shot-owner case anchors on the shot `+0x50` and the beam
   impact (`unk49 = 5`) on the spawn position; wire those with the arm-instance translation.
2. **Spawn creation gates around the sound are not ported.** gSpawnTypeAtOwner's `(flags & 5) == 4`
   deferral (`gSpawnTypeAtOwner.c:84-92`) and gSpawnObjectFromTable's player-distance gate
   (`gSpawnObjectFromTable.c:299-313`) suppress the object, and therefore its sound; the drain creates every recorded
   spawn. For positional ids the mixer's own `0x1FFFF` listener gate covers most of the gap. The
   recursive child chain (`gSpawnObjectFromTable.c:486-502`) is not spawned either, so child creation sounds are missing.
3. **Mover end sound (`gStepMoverObject.c:219-223`) - BLOCKED on the unported type-25 mover.**
   `gStepMoverObject` is `func_8002F30C`, reached only from `gHandleMoverEntityMsg`
   (`func_8002F7C8`, message 6, `gHandleMoverEntityMsg.c:43-46`), the type-25 handler
   (`MapObjectRegistry.cs:171` maps `25 => EntityHandlerKind.Mover`). `RailPathMover` ports the
   `func_80050D14`/`func_8005027C` path movers of type-5 rail vehicles and must not take this
   branch. The end sound needs three things the port lacks: the mover object itself
   (`gInitMoverObject`/`func_8002EED8`, `gProcessMoverCommands`/`func_8002F280`, the step and its
   draw), its loop channel (`+0x21` start sound armed by the step, started and flagged `0x400000`
   by `gCullActiveEntitiesSplit.c:148-153` via `gAllocPositionalSoundChannel`), and placement.
   `git grep -n -e func_8002F7C8 -e func_8002F30C -e func_8002EED8 -e func_8002F280
   -e gStepMoverObject -e gInitMoverObject -e gHandleMoverEntityMsg -e gProcessMoverCommands
   -- src tools` finds only comments (`CsacUnitSpawner.cs:638`, `LevelScene.cs:209`), and
   `PlacedPropGroundObjectTests.Type25Mover_IsNotRegisteredAndTakesNoLiveSlot` pins that type-25
   records are not registered (todo 123). Porting the mover is a separate subsystem; once it
   exists, its step owns the `0x400000` clear and the positional `+0xA4` end sound.
