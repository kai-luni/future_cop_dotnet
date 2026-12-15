## Problem

Competitive setup advances to the one-player hub on the first Ready input. A second controller never has to confirm.

## Evidence

- C `src/game/boot-frontend/gUpdateAndDrawFrontEndMenu.c:405-413` selects setup by player count. `gSetupFrontEndMenus.c:29,171-179` builds the two-player descriptor at 0x800A37D8 with byte +5 = 2. `tests/host/leaf_boot_r4_harness.c:54` (@leaf 8007B004, `gInitMissionSelectState`) covers the ready reset and setup scales, not the subsequent join. `gHandlePlayerJoinSelection.c:69-99,105-121` (8007A5F0) waits for both flags and selects the two-player Precinct hub for split play.
- `tools/FcMainMenu/MenuFlow.cs:190-196,207-211` always selects 0x800A37A8 and forces Hub1P regardless of the callback result. `src/FutureCop.Game/PrecinctAssaultFrontEnd.cs:107-109,180-214` defaults absent bytes to zero but already implements the gate.
- `git grep -niE '8007B004|Hub2PSplit' -- tests` returns no matches. `tests/golden/precinct-assault.vectors:36-40` exercises join in isolation; `tests/FutureCop.Assets.Tests/SplitScreenFrameDriverTests.cs:36-49` advances with repeated Enter, not distinct players.

## Task

Route competitive setup through the retail descriptor, player-specific input and actual join result. Keep the hub's map selection separate from setup readiness. Adapt shared launch fixtures to supply genuine confirmations, not injected ready flags.

## Acceptance

- From CW/FE.MIS, select entry 4. One player confirming twice stays in setup. Leaving Ready clears that player's latch. In either order the second distinct confirmation pushes Hub2PSplit once, clears both flags and restores both scales to 100.
- Entry 3 still reaches Hub1P with one confirmation. Prove the competitive test fails with the unconditional hub assignment restored. Do not change loadout confirmation here.
