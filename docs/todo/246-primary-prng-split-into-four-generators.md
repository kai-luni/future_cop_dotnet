## Problem

Retail has one primary random stream, `func_80019668`. The port keeps four independent `RetailRandom`
instances that all claim to be that stream and all start from the same default seed. Draws that retail
interleaves in one sequence are replayed separately per subsystem, so no subsystem's draw shifts the values
another subsystem receives.

## Evidence

- C: `src/game/utilities/gAdvancePrimaryPrng.c` (`func_80019668`) advances one global state table through
  one cursor (`gPrimaryPrngCursor`); its caller list includes `gUpdateChaseCamera`, `gComputeEffectEndPoint`,
  `gBeamPartUpdate`, `gSpawnSceneNode`, `gBuildNodePlacement`, `func_8003526C` and `func_80069D68`.
  C host: `tests/host/leaf_hundred_a_harness.c:89` (`@leaf 80019668`).
- Port: `RetailRandom(int seed = 0x457)` (`src/FutureCop.Game/Mech/MechWorld.cs:18`) is instantiated four
  times on the level path:
  1. `LevelScene._weaponRandom` (`src/FutureCop.View/LevelScene.cs:359`), used by the spawn factory
     (`:191`), the weapons (`:393`) and the tile animations (`:1347`);
  2. `CsacUnitSpawner.Random` (`src/FutureCop.Game/CsacUnitSpawner.cs:940`), created because
     `LevelScene.cs:694` passes no generator; used by the script VM (`:710`), the purchase pads (`:728`),
     `:854` and the army world (`src/FutureCop.View/LevelSceneArmy.cs:62`);
  3. `SkyCaptain.Random = new()` (`src/FutureCop.View/LevelSceneSkyCaptain.cs:107-108`);
  4. `MechWorld.Random` (`src/FutureCop.Game/Mech/MechWorld.cs:77`), drawn by
     `src/FutureCop.Game/Mech/MechAnimation.cs:42`.
- `LevelScene.cs:354-357` states that retail draws from one global stream and that the scene keeps one
  generator per level, which only holds for the weapon instance.
- Open PR #67 adds one more `_csacSpawner.Random.Next` site in `LevelScene.cs`; it does not change the
  instance count.

## Task

Create one primary stream per level and hand that instance to every `func_80019668` consumer above
(spawner, weapons, spawn factory, tile animations, Sky Captain, mech world). Keep the secondary stream
(`SecondaryPrng`, `func_800196C4`) separate.

## Acceptance

- All four consumers reference the same generator instance on the production level path.
- A regression through the production path shows that a draw by one consumer (for example a weapon draw)
  changes the next value another consumer (for example the CSAC spawner) receives; it fails with
  separate instances restored.
- The full retail suite stays green; golden tests whose values change are regenerated only from C/disc
  evidence, not adjusted to the new port output.
