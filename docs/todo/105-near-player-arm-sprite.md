## Problem

The 0x0E beam action attaches a near-player effect to the arm instance. In retail that effect is an
object-attached map-cell sprite spawned through `gAttachPartEffect` from the column-0x28 record; the port
records the spawn but draws a hard-coded pale-green marker instead of the object, so the arm flash has the
wrong shape and ignores the record's model and frame.

## Evidence

- `src/game/renderer-scene/gAttachNearPlayerEffect.c` (`func_8005BDE4`) — resolves the instance part,
  computes the attach vector and calls `gAttachPartEffect`; the object is a sprite instance bound to the arm,
  not a scene marker.
- `src/game/renderer-scene/gBeamPartUpdate.c:418-421` — the 0x0E branch that calls it.
- Port: `src/FutureCop.View/LevelWeapons.cs:549-576` spawns `WeaponEffectSpawn` with `NearPlayer = true`
  after `NearPlayerGatePasses`; `src/FutureCop.View/LevelScene.cs:2674-2696` draws every such spawn as a
  coloured line marker with the constant `NearPlayerEffectColour = { 0xC0, 0xFF, 0xC0 }`.

## Task

Build the attached sprite object: resolve the record behind the 0x0E column (shared
`FutureCop.Game/EnemySpawnTable` resolver), attach it to the arm instance with the vector `gAttachPartEffect`
uses, and draw it as a sprite with the record's model/frame while its lifetime runs.

## Acceptance

- A port test fires a shipped 0x0E def and asserts the drawn sprite model/frame from the record, not a marker
  colour.
- The attach position follows the arm instance (a test rotates the arm and the sprite position changes with
  it).
- Replacing the sprite with the constant-colour marker makes the test fail; the existing 0x0E gate test stays
  green.
