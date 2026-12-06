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

### Partial implementation

The non-session player retirement horn is wired to the scene mixer and covered by a production
retirement test. The DE gate is represented but its opcode writer is not wired; the gate test sets
it directly and does not prove that producer. Spawn creation sound remains unimplemented: the
object byte comes from definition +0x16, not spawn record +0x11. Rail mover remains unimplemented:
the stopped branch requires a real loop channel, flag and end-sound source; test-assigned state
would not establish the production path. Full acceptance remains open.

### C mapping discrepancy (2026-12-06)

`gStepMoverObject` is `func_8002F30C`, dispatched for message 6 by
`gHandleMoverEntityMsg.c:43-46` (`func_8002F7C8`), a scripted moving-prop
handler. `RailPathMover` instead ports the `func_80050D14` / `func_8005027C`
path-mover family (see `RailPathMover.cs:7-15` and
`gUpdatePathMoverMotion.c:18-19`). The cited end-sound branch therefore cannot
be attached to type-5 rail vehicles on this evidence. Determine the real port
and production path for `func_8002F7C8`, including the loop-channel flag writer,
before implementing the sound. Spawn creation sound also remains undelivered;
no new regression test or mixer producer has been added.
