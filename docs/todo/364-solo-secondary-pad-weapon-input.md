## Problem

A solo frame drops every button supplied for the second controller before the translator can merge its three permitted weapon actions into player one's controls. This is a defect at the frame input boundary, not a request for a second player or a new device backend.

## Evidence

- PS1 `b0b3084d`: `tests/host/leaf_more_harness.c:705-716`, `test_input`, `@leaf 800576A8` (`gTranslatePadButtons` / `func_800576A8`) distinguishes two independent ports from solo `(0, 0x8E080000) -> 0x05400000`. `src/game/platform/gTranslatePadButtons.c:101-112` reads the second word only for one player.
- Under `src/game/boot-frontend/`, `gStepGameplayFrameTime.c:97` calls `gUpdateMappedPadWords.c:32-33` for both ports. `gMapPadButtons.c:48-80` polls the port (the call at `0x8001E62C` preserves a0; `gPollPadButtons.c:68-74`) and maps through the profile initialized by `gInitPadMapping.c:35-54`. In screen state 4, `src/game/gameplay-ai/gUpdatePlayerEntity.c:256-259,289-290` translates before `gWeaponSlotInput.c:55-80` in boot-frontend.
- Port `f5a7e9bf`: `tools/FcMainMenu/MenuFlow.cs:1583-1584,1632-1657` replaces the second input with `None` when `Level.SecondPlayer` is null. `src/FutureCop.Game/Mech/MechInput.cs:41-45,85-114,137-141` already implements the mapping and merge. `src/FutureCop.View/LevelWeapons.cs:496` feeds `src/FutureCop.Game/WeaponInput.cs:82-91`. The desktop call at `tools/FcMainMenu/Program.cs:147` and `tools/FcMainMenu.Tizen/TvLevelControl.cs:250` do not supply a second external pad; the finding concerns the existing input API.
- `git grep -inE '0x8e080000|0x05400000|externalButtons2|solo.*second pad|second pad.*solo' -- tests` returns no matches. `tests/golden/mech-input.vectors:33-37` covers helper merging, not the upstream discard. `tests/FutureCop.Assets.Tests/MenuFlowControllerPresetTests.cs:108-113` supplies P1 only; `AnimationStreamCueOwnerTests.cs:320-359` supplies P2 in split play.

## Task

Retain the second supplied button set through the normal per-port refresh in solo gameplay. Keep the existing translation and weapon phase logic authoritative. Do not bind new keys, mix analog motion, or change split-frame ownership.

## Acceptance

- Run `leaf_more_test.sh`. Load a firing-enabled solo level with default maps, a live walker and no P2. Through `MenuFlow.Advance`, supply neutral P1 and digital P2 Square + Cross + Circle + Down + Start. Verify mapped word `0x8E080000` and P1 translated word `0x05400000` before any action masking. Neither Down nor Start transfers.
- Check the three actions separately, release on the next frame and preserve concurrent P1 input. With a ready, stocked primary, P2 Square alone must reach P1's real slot-0 update and consume ammo. With two players, it must not fire P1; with no secondary input solo behavior must be unchanged. Do not set `HeldPadWord` in the fixture.
- Demonstrate red on the original discard, restore the fix byte-for-byte and rebuild green. Report host input availability separately from the frame test; do not claim a hardware playtest.
