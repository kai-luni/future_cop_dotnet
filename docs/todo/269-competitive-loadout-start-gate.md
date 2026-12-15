## Problem

The competitive loadout can launch CONFT with only one player's approval. The port has the two-player callback but the live descriptor lacks the byte that enables it.

## Evidence

- C `src/game/boot-frontend/gHandleProfileListItem.c:185-189` selects the two-player loadout. `gSetupFrontEndMenus.c:36,225-231` sets byte +5 of 0x800A3658 to 2. `src/game/gameplay-ai/gFinalizeMissionLoadout.c:56-113` and `tests/host/leaf_ai_r4_harness.c:296,315-329` (@leaf 8007E3EC, `gFinalizeMissionLoadout`) distinguish hover cancellation, waiting and final clamp/copy.
- `tools/FcMainMenu/MenuFlow.cs:239-244,248-265` accepts the descriptor address but calls only action 3 for item zero. `src/FutureCop.Game/PrecinctAssaultFrontEnd.cs:107-109,383-407` reads zero for missing bytes and then bypasses both-ready handling.
- `git grep -niE '8007E3EC|Loadout2P' -- tests` is empty. `tests/golden/precinct-assault.vectors:81-83` manually supplies `menu_05=2`; `tests/FutureCop.Assets.Tests/SplitScreenFrameDriverTests.cs:42-49` expects one Enter at loadout to start the scene.

## Task

Initialize the live loadout descriptor and route each player's Ready and focus changes through the existing callback. Start only on a completed transition. Update launch helpers to use actual inputs. This gate begins after map selection, not at player setup.

## Acceptance

- Navigate entry 4 to CONFT with retail FE and mission fixtures. First confirmation, including a repeat from the same player, leaves the scene unopened and session loadout uncommitted. Moving off Ready cancels just that player's approval and resets its scale.
- Two distinct approvals in either order commit all six clamped values, set return mode 2 and start once. Entry 3 remains single-confirm. Removing descriptor initialization must break the waiting assertion; do not seed menu bytes in the test.
