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

## Parity audit

- **.NET vs PS1 — missing particle-to-light lifecycle.** `BeamGeometry.cs:508,602-641,644-656` reads the flags and advances/spawns the ribbon; that lifecycle does not acquire or update a light. Retail tests `flags8E & 2` at `gInitEmitterParticle.c:270-271`, updates/releases in `gRunPolygonPass.c:283-287`, and releases on emitter cleanup (`gInitEmitterParticle.c:375`). The ribbon can already be visible without this lighting effect.
- **Resolution.** Port acquisition, per-particle position/colour/radius updates and cleanup through a light owner handle, respecting allocation failure. Check the real scene lighting consumer separately; if missing, track renderer integration separately rather than calling a light-list entry a visible fix.
- **Reuse.** The original C leaves are already covered: `leaf_gameplay_harness.c:1558` (`800752E0`), `leaf_hw_free_b_harness.c:1873` (`800753D0`), `leaf_century_b_harness.c:352` (`80075478`). Transfer the axis swap, size threshold, RGB/radius and release/no-op cases. `muzzle-draw.vectors` remains the ribbon packet baseline, not a light oracle.
- **New tests.** Fire the shipped MG in the scene, observe the acquired light follow position/size/colour as the particle ages, then observe release on particle expiry and emitter teardown. Add an otherwise identical clear-flag case and a full-pool control. Only claim visible lighting if a real scene render reacts to the light.

## Acceptance

- Retail proof with file and line for the light spawn, its update and its release.
- The port creates the same light for the same emitter record and removes it on the same condition,
  verified on the production path (emitter spawned by a shot, light observed through the scene state).
- Regression test fails if the light spawn is removed.
