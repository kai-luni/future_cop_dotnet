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
