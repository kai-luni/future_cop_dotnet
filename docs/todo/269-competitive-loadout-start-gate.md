## Status

Partial: the live two-player descriptor is initialized and both players' Ready
and focus inputs reach `gFinalizeMissionLoadout` through `MenuFlow`. The live
CONFT regression covers each confirmation order, waiting, cancellation, six
session values, return mode and a single start. Removing descriptor +5
initialization changes the first confirmation from Loadout to Scene (1 failed).
After restoring the source byte-identically, the focused tests pass.

## Implementation

The descriptor setup follows `gSetupFrontEndMenus.c:225-231`; Ready handling,
return mode and the clamp/copy follow `gFinalizeMissionLoadout.c:56-113`.
The host now displays both players' selections and accepts Enter and H as the
prototype's distinct confirmations. The original `leaf_ai_r4_test.sh` passed
163 checks, including 37 for `gFinalizeMissionLoadout`; the shared original C
precinct-assault vectors passed 65 cases and the port vector test passed.

## Open

A live over-limit selection for CONFT has not been demonstrated. The live test
compares all six outputs to the clamp formula but its selections are in range:
omitting `ClampLoadoutSelections(1)` from the callback leaves that test green
(1 passed), so the test does not prove actual final clamping. The shared C and
port vectors separately exercise clamping, but that does not prove the live
producer can reach it. Identify a genuine retail FE path which exposes an
out-of-range selection and prove the clamp mutation red, or establish and
review the reachability limitation before closing this todo.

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
