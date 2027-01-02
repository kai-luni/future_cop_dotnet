## Problem

In a two-player match, Start on pad two cannot open just the second map. Both HUDs read the first player's map switch. The map belongs to a player; suspending the world is a separate session decision.

## Evidence

- PS1 `b0b3084dbdc67f316ce746b6da90429d120397e7`: `src/game/gameplay-ai/gResetActorAndPlaceView.c:237,255-260,291` initializes each player's `+0x31C` action with mask `0x80000`, phase 2, map off and selection -1. `src/game/boot-frontend/gRunSessionFrame.c:182-212,246-252,285-289` (`func_80027510`) decodes each player's word, toggles its `+0x310` on phase 0 in state 4 with no panel, then uses distinct bits 1 and 2 to select each view. The `0x20` suspension bit is shared.
- `tests/host/leaf_final_harness.c:437-458`, `test_button_edges`, `@leaf 8005780C` (`gDecodeButtonEdge`), and `src/game/boot-frontend/gDecodeButtonEdge.c:43-55` define the phases. `src/game/gameplay-ai/gUpdatePlayerFormAndMotion.c:172-175` clears the local movement flags for the player on the map.
- Port `53e9b96eb008485dc19e452cbb73029c1f5f2f16`: `tools/FcMainMenu/MenuFlow.cs:77-82,1233-1235,1641-1654` has one latch and one map switch; the second input enters at `:1683-1699`, after that decision. `:1812-1816,1881,1985` selects a player per view but shares the switch. `src/FutureCop.Game/Mech/MechInput.cs:87-97,121-126` carries Start; `src/FutureCop.Game/WeaponInput.cs:57-64` already models the edge phases.
- `git grep -nE '_radarMapVisible|_startWasDown|PlayerPanelIndex' -- tests` has no matches. `tests/FutureCop.Assets.Tests/MenuFlowTests.cs:1379-1400` changes the split word and drives only the first input and default HUD. `WeaponInputHarnessTests.cs:185-235` covers the decoder, not map ownership.

## Task

Keep map action phase, selection gate and visibility per player in the two-player frame. Share the existing edge logic rather than inventing a second button policy. Evaluate both ports before any pause return, preserve the per-player eligibility checks and aggregate suspension once. Keep the solo path, map panning, option contents and cue ownership (TODO 258) separate.

## Acceptance

- Use `tests/FutureCop.Assets.Tests/SplitScreenFrameDriverTests.cs:35-57,64-74` (`StartConftLevel(3)`, `CW/FE.MIS` and `PA/CONFT.MIS`). Assert a real second player on port 1, state 4, both alive, split enabled and no open panel. Drive only `externalButtons2` through `Advance`; verify `BuildHud(0/1)` separately and check the rendered map versus ring on the correct side. No direct writes to the latches.
- Hold, release through idle, then press again. Verify one toggle per fresh press, P1 can move while P2 is on the map, the session advances, and opening P1's map does not close P2's. Repeat with ports reversed and verify a new session starts with both maps off. Preserve single-player pause coverage.
- Reconnecting both HUDs to slot zero must fail the P2-only case. Restore byte-for-byte, rebuild and rerun green. Kai's split-screen check: each controller switches only its own view.
