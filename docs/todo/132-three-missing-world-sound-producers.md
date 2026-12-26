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

1. Read the spawn record's `+0x11` byte in the port's spawn-table path and emit its creation
   sound positionally at the spawned object when it is non-zero, with retail's type ranges for
   the non-positional fallback. Do not hard-code a sound id: take it from the record.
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
