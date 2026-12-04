## Status: IN_PROGRESS (batch/b2-delivery) — port landed, CI regression open

## What landed

- `TilePattern.StepMapTileAnimations` (src/FutureCop.Render/TilePattern.cs): the `D_800A2730` counter
  half of `gStepMapTileAnimations` (`func_80063568`, asm 8006387C-800639A0). Gated on the SLFX flag
  `[0x201]` (= `D_800A2931`); step = trunc((dt + `[0x200]`) / 4); every counter that goes negative
  reloads from `func_80019668() & 0x3F + 0x40` (stored in the reload plane) and continues at twice
  that. Byte `[0x200]` keeps `step & 3`, which is what the retail code stores, not the remainder.
  The entry-list half (`D_8009FA04`) is not ported (texture animation records).
- `LevelScene`: `_tilePatternSource` is the 0x202-byte table, its flag is latched from
  `TileDefinitions.SlfxFlag` at load (gInitMapTables zeroes the rest), and `AdvanceSoloFrame` ticks
  it right after the `:181` map-zone pass (80027178 order) from the mission PRNG. `Ramp` is still
  rebuilt only through the existing tileset-change points in `Render` plus the constructor priming;
  both doc comments now say exactly that.
- Tests: `StepMapTileAnimations_MatchesCCounterLoop` (independent C model, flag off, first reload,
  plain decrement, single forced underflow, the `step & 3` store);
  `ProductionLevelScene_Mode1Mission_RampFollowsTheSteppedCounterTable` (CW/M2C.MIS, definition
  `0x10009102`, goes non-flat and keeps moving on the production path);
  `ProductionLevelScene_FillsRampFromTileDefinitions` now fails when the disc is absent under
  `FC_REQUIRE_RETAIL`.

## Verification

- `FC_REQUIRE_RETAIL=1 ... dotnet test`: 4193 passed / 0 failed / 0 skipped (baseline 4191 + 2).
- Mutation: with the `AdvanceSoloFrame` step removed, the M2C test fails with "the mode-1 ramp never
  left the flat base >> shift value"; restored afterwards.
- Disc missing under `FC_REQUIRE_RETAIL=1`: both production tests fail instead of passing silently.

## Note

Retail's own blend mirrors a freshly reloaded counter to 0 (`v = 2p - v`), so the first frames of a
mode-1 mission show the flat `base >> shift` ramp and it only takes shape after the counters pass
their reload values; the port reproduces that.

## Problem

Todo 129 ported `gBuildTilePattern` correctly and rebuilds `Ramp` on tileset change, but the mode-1
source table is never filled: `_tilePatternSource` stays a zeroed `byte[0x200]`. Shipped missions
that use mode 1 therefore get a flat ramp where retail animates the tiles. The doc comment
nevertheless claims `Ramp` is filled as in retail.

## Evidence

- Retail: `D_800A2730` is the counter/reload table which `gStepMapTileAnimations` (`func_80063568`)
  randomises and ticks every frame while `D_800A2931` (= `D_800A2730 + 0x201`) is set.
  `gParseMapSectionChunks.c:111-113` sets that flag for every SLFX definition whose top nibble is 1.
- Port: `src/FutureCop.View/LevelScene.cs` around `:2196` declares `_tilePatternSource = new
  byte[0x200]` and never writes it. Mode 1 in `TilePattern.BuildTilePattern` blends `2 * p - v`
  against that source, so with zeros it yields a flat `base >> shift`.
- Measured by the independent reviewer: shipped mode-1 definitions exist in `OV.MIS`, `OVMP.MIS`,
  `M2C.MIS` (`0x10009102`), `M3B.MIS`, `M4A1.MIS` and `UN.MIS`, all with `SlfxFlag = 1`. Example
  flat value: `0x91`.
- The doc comment at `LevelScene.cs` around `:2196` claims retail parity that the code does not
  have.
- Second defect, same commit: `TilePatternTests.cs:173-176`
  `ProductionLevelScene_FillsRampFromTileDefinitions` is a plain `[Fact]` with
  `if (mission == null) return;`, so it passes silently when the disc is missing — including under
  `FC_REQUIRE_RETAIL`.

## Task

1. Port `gStepMapTileAnimations` (`func_80063568`) and the `D_800A2730` table so the mode-1 source
   is produced: initialise it from the mission data and tick it per frame while the SLFX flag is
   set.
2. Wire it into the same rebuild point that already fills `Ramp`, so a mission with mode-1
   definitions produces a moving ramp.
3. Correct the doc comment so it does not claim retail parity until that is true.
4. Make the disc-dependent test fail instead of returning when retail data is required but absent.

## Acceptance

- A shipped mode-1 mission (`M2C.MIS` or `M4A1.MIS`) produces a non-flat, frame-varying ramp on the
  production path, with the test failing when the animation step is removed.
- The disc-dependent test can no longer pass silently without data.
- Full `.NET` retail suite green.

## Reopened 2026-12-04

The port itself is verified against the C and stays (`TilePattern.StepMapTileAnimations`,
LevelScene wiring, table flag latch). But the delivery broke CI: run 47278527728 failed on
`TilePatternTests.ProductionLevelScene_FillsRampFromTileDefinitions` with
`Failed: 1, Passed: 1566, Skipped: 360`.

Cause: the hand-rolled guard

```
string? mission = LevelSceneRetirementTests.FindMission();
if (mission is null)
    Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
Assert.NotNull(mission);
```

does not skip. In asset-free CI `FC_REQUIRE_RETAIL` is unset, so the env var is null,
`Assert.NotEqual("1", null)` passes and `Assert.NotNull(mission)` throws. The repo already has the
correct mechanism next door: `ConftFactAttribute` (`LevelSceneRetirementTests.cs:251-259`) and
`RetailFactAttribute` (`TextureGoldenTests.cs:96-104`) set `Skip` when the data is absent **and**
`FC_REQUIRE_RETAIL != 1`, and run — failing loudly — when it is `1`. That is the rule the todo
asked for; breaking asset-free CI is not part of it.

Open: `ProductionLevelScene_FillsRampFromTileDefinitions`,
`ProductionLevelScene_Mode1Mission_RampFollowsTheSteppedCounterTable` and every disc-dependent test
touched in this batch must use the attribute pattern, verified in all three data scenarios
(asset-free / disc present / `FC_REQUIRE_RETAIL=1` with the disc missing).
