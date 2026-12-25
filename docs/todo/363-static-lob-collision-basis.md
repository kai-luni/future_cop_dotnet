## Problem

The two projectile contact paths disagree about the static lob's model basis: the enemy-fire pair pass uses the current flight basis, while the player-weapon query path forces the launch `+z` basis. The shipped static-lob models are off centre, so the two paths can test different part poses.

## Evidence

- Port: `src/FutureCop.View/LevelEnemyFire.cs:553-558` builds the enemy-fire shot coordinate from `ShotMotion.FlightBasis(new[] { shot.DirX, shot.DirY, shot.DirZ })`. `src/FutureCop.View/LevelScene.cs:4710-4719` instead gives an action-5 static lob the launch basis `FlightBasis([0, 0, 0x10000])`, with a comment that the shipped models are off centre.
- Retail: `gStepProjectileMotion.c:215-218` rebuilds the rotation matrix only for the spin-controlled kind, and the shared tail at `:262-265` derives direction from velocity. The exact basis used by the static lob's pair query and model transform is not yet pinned.
- `gInitKind15Projectile.c` is the cited initialization family, but the static lob's launch/query basis still needs a direct C/asm and shipped-model measurement.
- Accelerating enemy-bolt speed is a separate residual in TODO 362.

## Task

Pin the retail static-lob basis used for its model transform, pair query and collision coordinate, then make both port contact paths use that measured basis or record a C-proven reason for the difference. Correct the comments once the measurement settles the behaviour.

## Acceptance

- Exact C/asm and shipped-model evidence for the static-lob basis at launch, mid-flight and query time.
- The enemy-fire pair pass and player-weapon query path agree with that evidence, or the entry records a measured C-proven divergence with production reach.
- A regression test on a shipped off-centre static-lob pose with mutation proof; restore byte-identically and force a clean rebuild.
- Kai's visual/gameplay check for the static lob's collision and rendered pose.
