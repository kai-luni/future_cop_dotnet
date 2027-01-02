## Problem

The hub's audio panel cycles through three volume controls. It cannot select the retail stereo switch, so Left and Right cannot change the live stereo mode or its label there.

## Evidence

- PS1 `b0b3084d`: `src/game/boot-frontend/gSetupFrontEndMenus.c:52,210-217` binds six items at `D_8009BA38`. In `SLUS_007.39` (589,824 bytes), item 4 starts at `0x8009BAA8` and its +4 handler word at `0x8009BAAC` is `0x8007D27C`. `src/game/boot-frontend/gUpdateAndDrawFrontEndMenu.c:298-305` sends actions 2/1 for Left/Right. The separate preview callback `src/game/platform/gHandleMusicPreviewMenu.c:86-116` changes volumes only on 1..3.
- `src/game/boot-frontend/gInitOptionsScreen.c:57-65` seeds the label. `src/game/boot-frontend/gToggleSoundEnable.c:85-97` (`func_8007D27C`) plays the cue, toggles the stereo word, then reads it back. `tests/host/leaf_systems_harness.c:1856-1927`, `ls_test_sound_toggle`, `@leaf 8007D27C` checks both directions, ignored actions and call order.
- Port `53e9b96e`: `tools/FcMainMenu/MenuFlow.cs:639-659,1039-1051,1381-1390` cycles modulo three and builds only volume entries. `tools/FcMainMenu/Program.cs:77,103` binds the mixer and menu cue. `src/FutureCop.Audio/SoundMixer.cs:288,304-305,487` already stores the mode and uses it for spatial mixing.
- `git grep -nE 'gToggleSoundEnable|8007D27C|0x100E\b|0x1018\b' -- tests` exits 1. `tests/FutureCop.Assets.Tests/HubAudioOptionRowsTests.cs:45-100,110-135` exercises the volume rows; `tests/FutureCop.Assets.Tests/RetailSoundTests.cs:230` sets mono directly. PR #97 at `2d6d24d9`, `tools/FcMainMenu/MenuFlow.cs:518-532,899-907`, adds profile state and a controller row, still skipping item 4.

## Task

Make item 4 selectable, draw its current retail text and route its horizontal actions to the existing stereo state. Reuse the profile/mixer binding if present; keep the adjacent controller action, volume preview and existing exit policy separate. This is not a master mute or a new saved setting.

## Acceptance

- Enter through the real hub with a mixer. From volume row 3, Down reaches item 4. Entry shows `0x100E` for stereo, `0x1018` otherwise. Left from stereo changes to mono and Right returns to stereo, with the displayed label following the resulting mode and all three volumes unchanged. Verify the panel with FE.MIS text, not a hard-coded English substitute.
- For each action 1/2, observe exactly one `(0x47,0)` cue before changing the mode, then use the fresh getter for the label. Actions 0/3 do not toggle or emit that change cue. Report the C mock's noncanonical `2 XOR 1` input separately from the Boolean mixer.
- With the same mixer, a loaded effect, spatial mode 2 and owner mode 1, check `PlayEffectForOwner` after each toggle: pan 64 in mono, 127 in stereo (`src/game/platform/gComputeSpatialSoundAttenuation.c:69-86`, `src/FutureCop.Audio/SpatialSound.cs:161-174`). Do not set stereo directly between input and playback.
- Skipping row 4 or showing the pre-toggle label must fail. Restore byte-for-byte, rebuild and rerun. Check both labels interactively without changing the existing preview tests' volume guarantees.
