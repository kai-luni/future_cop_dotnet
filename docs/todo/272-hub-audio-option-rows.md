## Problem

The one-player Precinct hub exposes map selection but no route to adjust the three retail sound levels. The mixer setters alone do not let a player change them.

## Evidence

- C `src/game/boot-frontend/gSetupFrontEndMenus.c:50,195-202,210-217` installs the one-player hub and audio descriptor. Retail SLUS_007.39 has the 0x800A3778 descriptor pointer at 0x8009BE4C in the hub table starting at 0x8009BE28.
- `src/game/platform/gHandleMusicPreviewMenu.c:77-160` and `tests/host/leaf_render_harness.c:1323-1414` (@leaf 8007CACC, `gHandleMusicPreviewMenu`) specify the state gate, volume steps and preview lifetime. `src/game/boot-frontend/gInitOptionsScreen.c:57-81` and `tests/host/leaf_boot_r4_harness.c:535` (@leaf 8007D18C, `gInitOptionsScreen`) snapshot settings on entry.
- `tools/FcMainMenu/MenuFlow.cs:14,219-247,378-381` only routes hub input to the map list or back. `tools/FcMainMenu/Program.cs:17-18` owns the front-end mixer. `src/FutureCop.Audio/SoundMixer.cs:224-233` provides the three setters. `git grep -niE '8007CACC|8007D18C|HandleMusicPreviewMenu|MenuScreen\.Options' -- tests` returns no matches; mixer initialization tests do not navigate the hub.

## Task

Expose the retail audio panel from the one-player hub. Connect its three volume rows and preview handle to the live front-end mixer. Keep the existing map route; exclude controller setup and settings persistence.

## Acceptance

- From CW/FE.MIS enter the hub and open audio settings. Check the displayed starting values against the mixer. Left/right change only the selected row by one with 0..127 saturation (1 SFX/music word, 2 VAGM, 3 voice). Check the C state gate and left priority when both flags are set.
- With the retail audio bank verify 0x4A on row 1 and 0x4B on row 3, remix without reallocating on the same row, stop before switching and stop on row 2. Check allocation failure without a stale handle. Prove the live route test fails on the map-only hub.
