## Problem

An accelerating enemy bolt updates its live speed word but continues to integrate position with the constant launch `Scale`, so the shipped acceleration does not change its flight. The port comment records the mismatch but no board entry owned it.

## Evidence

- Port: `src/FutureCop.View/LevelEnemyFire.cs:76-80` stores the live speed, acceleration and limit and comments that flight still uses constant `Scale`. `:545-551` advances `shot.Speed` through `ShotMotion.AdvanceSpeed`, then integrates `X/Y/Z` with `shot.DirX/Y/Z * shot.Scale`.
- Retail: `gStepProjectileMotion.c:247-265` integrates position from the velocity word and then derives `direction` and `+0x84` speed from that velocity. The exact weapon acceleration source and word that updates this velocity are not yet pinned.
- X1 counted 25 shipped direct-shot definitions with acceleration; this lead verification did not independently recount the disc records.
- The static-lob collision basis is a separate residual in TODO 363.

## Task

Pin the C source that accelerates the projectile velocity from the weapon definition, then make the enemy-fire integrator use that same velocity for position, direction and speed. Keep the launch `Scale` only where retail uses it. Exclude the static-lob query basis and player-weapon motion.

## Acceptance

- Exact C address, source line and disc definition field for the acceleration source, plus a production-path shot that visibly accelerates.
- Position, direction and speed agree with the cited retail integrator for the shipped accelerated definitions; no guessed velocity word.
- A regression test with mutation proof: restore the constant-scale integration and require RED, restore byte-identically, force a clean rebuild and require GREEN.
- Kai's gameplay check for an accelerated enemy bolt.
