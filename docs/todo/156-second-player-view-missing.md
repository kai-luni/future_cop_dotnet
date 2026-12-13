## Problem

A two-player session updates both players but renders only player 1's view. Player 2 can move and buy units, but cannot see the level from their own camera. The two-player simulation from todo 100 is accepted separately; the second view is deferred to this todo.

## Evidence

- Retail `gRunSessionFrame.c:236-251,274-289` selects each player's view and draws its region pass and HUD separately.
- `src/FutureCop.View/LevelScene.cs:3456`, `RenderSplit`, runs both region passes with `gPlayerCount` 2, the OFX 0x50 projection, and sub-screen 1's draw offset +0xA0 into the draw area [0xA0, 0x140), from one simulation frame (`AdvanceSplitFrame` steps both players once).
- `tools/FcMainMenu/MenuFlow.cs:775`, `RenderLevelViews`, renders both sub-screens when `SecondPlayer` is set; `MenuFlow.cs:786`, `PaintLevelHud`, paints slot 0 into the left and slot 1 into the right half (`HudViewport.For(side)`).
- `tests/FutureCop.Assets.Tests/SplitScreenViewTests.cs` covers player 2's own view and HUD (`:123`, `:189`, `:220`, `:260`), the solo frame unchanged (`:336`), both mechs in both passes (`:959`), the other-player hide flag (`:1017`) and the sink path (`:1078`); `SplitSinkTests.cs` covers the GPU sink; `SplitScreenFrameDriverTests` drives the real menu session.

## Task

Render player 2's camera view and HUD alongside player 1's in the existing two-player host, following the retail viewport layout. Render both views from the same simulation frame without stepping either player twice.

## Acceptance

- A retail CONFT two-player session renders two visible views through the production renderer. With the players at different positions and headings, the two views follow their own players and show the corresponding HUD data.
- A regression fails if the second view is absent or reuses player 1's camera or HUD, and a solo session still renders one unchanged view. Verify the split layout in the running window.

## Status

Code acceptance met (`LevelScene.RenderSplit` / `MenuFlow.RenderLevelViews` + `PaintLevelHud`; `SplitScreenViewTests`
including `HostFrameDrawsEachPlayersOwnViewAndHud`, `SplitSinkTests`); only Kai's personal playtest remains.

Playtest checklist:
- Start `tools/FcMainMenu` on the disc fixture, press Down three times and Enter (menu entry 4, 2 PLAYER COMPETITIVE), then Enter through the loadout screen.
- Must see two sub-screens: player 1's view in x 0..0xA0 and player 2's in x 0xA0..0x140, both drawn (no blank half), each with its own HUD block, radar and armour gauge, and the portrait halves forming one panel across x 0x80..0xBF.
- Drive player 1 with the arrows: only the left half's view and HUD move. Drive player 2 with W/A/S/D (G = L1, G+H changes form): only the right half moves.
- Damage one player (walk into fire) and check that only that player's half shows the shorter armour gauge.
- Leave the scene (Escape), enter 1 PLAYER (entry 3): the solo frame must be one full-width view with one HUD, unchanged.

## Open

- Both split cameras are the port's orbit-camera approximation layered with the retail chase-camera preset, not the retail camera: followed in todo 239.
- The split layout has not been verified in the running window (window playtest pending).

## Implementation

`LevelScene.RenderSplit` renders pass 0 (`ViewPass.Player` 0, origin `MechWorld`, OFX `SplitOfx`, clip [0, 0xA0)) and pass 1 (origin player 2's position, draw offset +0xA0, clip [0xA0, 0x140)) in one frame, restores player 1's view record afterwards (`gRunSessionFrame.c:315`), hides the mech a pass does not view while that player's info +0x324 is positive (`:239-243,278-282`, `gEntityBaseHandler.c:83-87`) and opens each pass's draw area in the sink (`gSubmitRenderFrame.c:251-264`). `MenuFlow` renders and paints both halves. `HostFrameDrawsEachPlayersOwnViewAndHud` drives `MenuFlow.RenderScene` and fails if either half takes player 1's camera or player 1's HUD (mutations `RenderSplit(Camera, Camera)`, `BuildHud(0)` and `HudViewport.For(0)` in the host loop are red).
