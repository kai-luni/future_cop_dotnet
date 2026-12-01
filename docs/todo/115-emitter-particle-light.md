## Problem

The retail machine-gun emitter effect spawns a dynamic light for its particles
(`gSpawnParticleLight`, the flag bit 2 of the emitter record). The port draws the ribbon but ignores that
bit, so the muzzle does not light the scene the way the original does.

## Evidence

- Found while porting the ribbon draw for todo 109: the retail MG record (row 1, column `0x4F`) carries
  flag bit 2, and `gSpawnParticleLight` is reached from the emitter path, not from the draw routine the
  ribbon port covered.
- The port's emitter setup is in `src/FutureCop.View/BeamGeometry.cs` (`EmitterEffectParams`,
  `EmitterRibbonTexture`); the particle step is `BeamGeometry.cs` `StepParticles`.
- The effect is latent: nothing in the port reads the light list for this effect yet.

## Task

Port `gSpawnParticleLight` and its consumer: which light slot it takes, how its position, radius and
colour follow the particle, and when it is released. Then decide whether the port's renderer consumes
the retail light list at all — if it does not, this todo grows into "wire the point-light list into the
scene lighting", and that part must be split out rather than smuggled into this file.

## Acceptance

- Retail proof with file and line for the light spawn, its update and its release.
- The port creates the same light for the same emitter record and removes it on the same condition,
  verified on the production path (emitter spawned by a shot, light observed through the scene state).
- Regression test fails if the light spawn is removed.
