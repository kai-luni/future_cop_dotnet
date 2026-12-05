## Problem

The port computes the original button presets, but the live menu host always polls with `PadMapping.Default`. A configured mapping cannot reach the gameplay input word.

## Evidence

- C: `src/game/boot-frontend/gApplyControllerPreset.c:60-91` (`func_8007BFCC`) clamps the port and preset and updates only the selected port's 14 masks and index. `gHandleControllerSetupAction.c:50-55` applies the staged preset on confirmation. `src/game/memory-resources/gApplySavedAudioSettings.c:48-49` applies saved indices independently.
- C host: `tests/host/leaf_fewmore_a_harness.c:371-390` (`@leaf 8007BFCC`) checks both clamp boundaries and that the other port's mapping and selection stay untouched.
- Port: `src/FutureCop.Game/Mech/MechInput.cs:64-75,109-115` already has preset lookup and independent pad mapping parameters; `tools/FcMainMenu/MenuFlow.cs:484-493` passes `PadMapping.Default` before advancing the scene. `git grep -n 'PadMapping.Preset' -- src tools tests` locates the factory and direct tests in `MechHoverFormPlatformTests.cs:29-43`, but no host caller using the factory.

## Task

Keep active per-port mappings in the gameplay input host and apply a confirmed preset through a production entry point before polling. Reuse the existing mapping table and preserve the preset-0 default. Full controller-screen rendering, save-file implementation and second-player gameplay are not part of this task.

## Acceptance

- Through the host's actual preset apply and live input path, show one button maps to the original action under preset 0 and to the different original action under a nondefault preset. The base path always sends the default action.
- Assert clamp and other-port preservation against `@leaf 8007BFCC`. Changing a layout must not change raw analog axes.
