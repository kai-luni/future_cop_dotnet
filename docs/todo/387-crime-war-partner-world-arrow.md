## Problem

In two-player Crime War, separating the mechs should bring up a green world-space arrow pointing toward the partner. The port draws the HUD bearing line but omits the separation-driven geometry in the player draw pass.

## Evidence

- PS1 `b0b3084d`: `src/game/gameplay-ai/gSelectCrimeWar2P.c:51-54` sets two players and mode 0. `src/game/gameplay-ai/gComputeOnFootVelocityDelta.c:134` and `src/game/gameplay-ai/gBuildHoverMovementVector.c:97` call `src/game/gameplay-ai/gUpdateTwoPlayerSeparation.c:59-69` (`func_80053730`). It writes `D_8009FA64` from the other slot's XZ delta using `gApproximateLength2`. `tests/host/leaf_century_a_harness.c:750-787`, `test_80053730`, `@leaf 80053730`, covers both sides and disabled modes.
- `src/game/renderer-scene/gComputeDepthCueRange.c:28-39` (`func_800536B4`), `tests/host/leaf_a2_harness.c:482,499-509`, `t_misc`, `@leaf 800536B4`: far is zero through `0x1A000`. `src/game/gameplay-ai/gHandleCompanionMessage.c:83-88` reaches `src/game/renderer-scene/gDrawGlowDiscEffect.c:229-231,276`, then `src/game/renderer-scene/gDrawOtherPlayerArrow.c:125-251` (`func_800592D0`). The seven vertices at `0x8009AF40` are in retail `SLUS_007.39` at file offset `0x8B740` (load `0x80010000`, header `0x800`).
- Port `53e9b96e`: `tools/FcMainMenu/MenuFlow.cs:1222-1225,1700,1956` drives both players. `src/FutureCop.Game/Mech/MechWalker.cs:20,86,460-464` documents the Precinct Assault exclusion. `src/FutureCop.View/LevelScene.cs:702-705,5860-5914` has the mode and player draws. `src/FutureCop.View/InGameHud.cs:315-330` is the separate HUD feature.
- `git grep -nE 'gDrawOtherPlayerArrow|800592D0|gComputeDepthCueRange|800536B4|D_8009FA64|8009AF40' -- tests` exits 1. `tests/FutureCop.Assets.Tests/HoverAxisDeltaParityTests.cs:14` excludes the two-player step; `tests/FutureCop.Assets.Tests/CrimeWarSingleViewFrameTests.cs:87-112` verifies both viewports, not the arrow.

## Task

Carry the movement-time separation into both player draws. Use the original height adjustment, heading, frustum gate, intensity and packet order with the retail vertices and real renderer. Do not draw a HUD substitute or treat two viewports as proof of mode 1.

## Acceptance

- Transfer the leaf cases: XZ deltas `(160,0)` and `(-128,-64)` give 160 and 143; solo and mode 1 leave the word untouched. Exercise walker and hover movement. At 608 the near/far pair is `(256,0)`; at `0x1A000 + 192` it is `(44921,256)`.
- Use the live cooperative menu path and two active players. Prove no arrow at equality, then separate far enough for nonzero green intensity with the owner in view. Verify the transformed quad and three triangles, their direction when sides reverse, and rendered pixels. Cover frustum rejection and the mode-1 negative control.
- Removing the separation write or the draw call must fail the integration check. Restore byte-identically, rebuild and rerun. Record the co-op trigger for Kai's separate visual check.
