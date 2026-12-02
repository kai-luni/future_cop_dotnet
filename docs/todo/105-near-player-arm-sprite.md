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

## Parity audit

- **.NET vs PS1 — confirmed visible placeholder.** `LevelWeapons.cs:878-887` keeps the near-player gate, but `LevelScene.cs:3258-3271` paints a constant-colour marker. Retail calls `gAttachNearPlayerEffect` from `gBeamPartUpdate.c:418-421` and creates/reuses an attached effect via `gAttachPartEffect`, not a marker at a fixed world point.
- **Resolution.** Resolve the original spawn record and instantiate its sprite/part attachment, taking the pose from the live arm each frame and preserving lifetime/refresh. Share only the applicable attachment machinery with action `0x11` (Todo 97).
- **Reuse.** Keep `BeamRibbonTracerTests.Type0x0EAttachesOnlyTheNearPlayerEffectToTheArm` for the spawn gate and ID; it does not inspect the real sprite. No transferable C sprite packet vector was identified for this branch.
- **New tests.** Fire the shipped definition, observe model/frame and raster packet, rotate the arm with the shot already attached, and check transform and expiry. Replacing the sprite with the existing green marker must fail.

## Acceptance

- A port test fires a shipped 0x0E def and asserts the drawn sprite model/frame from the record, not a marker
  colour.
- The attach position follows the arm instance (a test rotates the arm and the sprite position changes with
  it).
- Replacing the sprite with the constant-colour marker makes the test fail; the existing 0x0E gate test stays
  green.
