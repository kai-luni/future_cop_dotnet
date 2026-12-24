## Problem

The projectile flight basis uses floating-point normalization and a full-precision cross product. For a vertical axis it even invents a horizontal row where retail leaves zero. Oblique directions can also change the model transform through rounding. No particular shot miss is attributed to this.

## Evidence

- PS1 `b0b3084`, `src/game/gameplay-ai/gProjectileInit.c:241` and `src/game/gameplay-ai/gInitKind15Projectile.c:147-155` call `gBuildBasisFromAxis` (`func_800193F8`), `src/game/gpu-2d-hud/gBuildBasisFromAxis.c:52-60`: normalize `(z,0,-x)`, cross the input axis with that row, copy the axis unchanged.
- `src/game/utilities/gNormalizeVector.c:96-129` (`func_8001A180`) skips the store for zero sum. `src/game/gte/gGteCrossProduct.c:9-14,29-68` (`func_80010974`) shifts inputs by four before GTE OP and shifts MAC results back. This is a source-backed defect, not an `@leaf` claim: `git grep -i '800193F8' -- tests/host` in the reference has no match.
- Port `5dcd5de`, `src/FutureCop.Game/ShotMotion.cs:94-110` selects +X at zero horizontal length and otherwise rounds double ratios. Compare `HoverEnemyInit.BuildBasisFromAxis` in `src/FutureCop.Game/HoverEnemy.cs:218-229` and `src/FutureCop.Game/Mech/MechMath.cs:175-198,225-235`. `src/FutureCop.View/LevelScene.cs:6283-6285,6305-6306,6319-6327` consumes the fallback before spin; `src/FutureCop.View/LevelEnemyFire.cs:517` also uses it for the bolt model centre.
- `git grep -inE '800193F8|gBuildBasisFromAxis' -- tests` finds `PrecinctAssaultRoundProgressionTests.cs:325,344` and `tests/host/unit-movers/harness.c:11` / `tests/host/unit-movers/run.sh:24`, not a projectile matrix oracle. `tests/FutureCop.Assets.Tests/Kind15SpinAndOccupancyTests.cs:81-97` compares against `FlightBasis` itself.

## Task

Use the retail fixed-point basis operations for `ShotMotion.FlightBasis`, retaining the flat row order. Leave shot direction generation, trajectory, spin selection and the separate YZ basis variant alone.

## Acceptance

- For input `(0,65536,0)` require two zero rows and the unchanged third row, not `(65536,0,0)` and `(0,0,-65536)`. Keep this distinct from an all-zero launch vector, which the kind-15 initializer replaces before the call.
- Compare all nine words for signed oblique and axial inputs against the original builder with the initialized reciprocal table. Reuse the unit-movers host setup; identify the software GTE reference (`tests/host/unit-movers/harness.c:113-123`) separately from hardware. Include a direction where the old rounding changes a word.
- Capture an actual non-spinning shot's direction and compare `ShotDrawBasis` to independently derived words before the draw, not to another call to `FlightBasis`. Retain the spin override test. Restoring the float path must fail; restore byte-identically, rebuild and pass.
