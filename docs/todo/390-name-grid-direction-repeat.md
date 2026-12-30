## Problem

With a setup name cell open, one Down press followed by held frames should keep stepping the glyph. The host steps it on key events but does not schedule the retail repeats. Holding Right must not keep moving the cursor in this editor.

## Evidence

- PS1 `b0b3084d`: `src/game/boot-frontend/gSetupFrontEndMenus.c:162-177` binds the mission-select descriptors' +0x1C to `gMenuReadyToAdvancePredicate` (`src/game/boot-frontend/gMenuReadyToAdvancePredicate.c:29-55`, `func_8007B0D4`). The result is a direction mask, not a generic permission to proceed. `src/game/boot-frontend/gUpdateAndDrawFrontEndMenu.c:154-157,219-228,276-305` tracks holds by port and direction, using mask 2 vertically and 1 horizontally. `src/game/gpu-2d-hud/gHandleNameEntryGrid.c:94-148` consumes the actions.
- `src/game/boot-frontend/gCheckMenuDirectionRepeat.c:35-51` and `src/game/boot-frontend/gResetMenuDirectionHoldTicks.c:31-41` implement timing and reset. `tests/host/leaf_hundred_a_harness.c:969-991,1010-1030`, `test_menu_navigation`, `@leaf 800785F8` and `@leaf 80082D30`; `tests/host/leaf_fewmore_a_harness.c:305-329`, `test_menu_loadout`, `@leaf 8007B0D4`.
- Port `53e9b96e`: `tools/FcMainMenu/Program.cs:151,636-645` feeds frames and key edges. `tools/FcMainMenu/MenuFlow.cs:535-550,705,763-779,1511-1516,1766-1785` dispatches setup actions, stores held gameplay keys and advances the front-end clock without repeating the edit action. `src/FutureCop.Game/FrontEndPanelService.cs:131-156` offers reset callbacks on activation/pop.
- `git grep -nE 'gCheckMenuDirectionRepeat|80082D30|gResetMenuDirectionHoldTicks|800785F8|gMenuReadyToAdvancePredicate|8007B0D4' -- tests` exits 1. `tests/FutureCop.Assets.Tests/NameEntrySessionTests.cs:33-74` sends separate key events. `tests/FutureCop.Assets.Tests/FrontEndPanelServiceTests.cs:38` logs the reset callback, not the timer contents.

## Task

Drive setup-name repeats from `FrameTickCounter` and actual press/release state, through the same glyph actions as a fresh edge. Map the host's per-player rows to descriptor indices. Preserve the host focus-release guard and suppress duplicate OS repeats. Exclude password/profile input, text rendering and gameplay controls.

## Acceptance

- Transfer tick 100: at 280 no repeat, at 281 fire once and store 131. Missing callback, zero timestamp or wrong mask must not repeat. With edit depth nonzero, ordinary selection 1 returns 2; mode 2 requires index 2 for P1 and 5 for P2. Zero depth fails independently per player. Activation and successful pop reset all eight holds.
- Open solo setup as in the session test, clear the cells, then give one Down edge at a nonzero tick. Check the displayed A, no second step through 180 elapsed ticks, B at the first eligible five-tick frame (185) and C after another 35. Release stops repeats. Holding Right moves once only. Repeat for the second player's editor without changing P1. Do not fake the frame clock by repeatedly calling `HandleKey`.
- Changing the threshold to 180 or dropping the reset must fail. Restore exactly, rebuild and rerun. Check the visible cell and cursor on the interactive setup panel.
