## Problem

Split screen cannot be played: nothing in production attaches a second player or steps a
two-player frame. The mechanics support two players, the mission ships pads for both, and
no host code ever sets it up, so player 2's pads and score are unreachable.

## Evidence

- Retail: the split-screen frame decodes both controller words in a loop
  (`gRunSessionFrame.c:184-187`) and drives the zone walk for both player targets
  (`:228-235`), and the mode is initialised when the split-screen option is chosen
  (`gInitPrecinctAssaultMenu.c:62-71`).
- Port: `git grep -n "AttachSecondPlayer" -- src tools` is empty - the only caller is
  `tests/FutureCop.Assets.Tests/ArmyPlayerClassTests.cs:52`; the single frame entry point
  in production is `LevelScene.AdvanceSoloFrame` (`LevelScene.cs:589`).
- The underlying machinery is present: `LevelScene.cs:759,770-790,813-830` already walk
  two player targets and `PurchasePadSystem` supports two banks.

## Task

1. Add a two-player frame entry (or a split variant) that steps both views and attaches
   the second player body with the second actor id.
2. Select it from the host when the split-screen option is active.

## Parity audit

- **.NET vs PS1 — production split-screen frame missing.** `AttachSecondPlayer` exists (`LevelScene.cs:1177-1199`), but `MenuFlow.cs:493` still calls `AdvanceSoloFrame`, and `MechWalker.cs:461` explicitly rejects the 2P collision/camera path. Retail `gRunSessionFrame.c:184-187,228-235` decodes both pads and uses the shared world/zone tail.
- **Resolution.** Use explicit session shape from mission entry, attach the real P2 record and route two independent pad streams. Port P2 collision/camera before lifting the exception; run the shared world frame once and give each viewport its own camera/HUD. Coordinate with mode-at-load (118), economy (106) and HUD (96).
- **Reuse.** `mech-input.vectors`, `precinct-assault.vectors` and `hud-radar.vectors` for their component paths; keep the two-bank `PadScoreBankTests.PadFireReportsTheTargetPlayersBank` and P2 candidate cases in `LevelSceneMapZoneTargetTests.cs:670-723`. Neither is a playable 2P frame test.
- **New tests.** Enter split mode from the real host, move P2 only, buy at P2's CONFT pad, and assert only P2's bank changes, two distinct viewports render and shared passes run once. Keep a solo replay differential to catch frame-order changes.

## Acceptance

- Player 2 drives onto its own pad (CONFT nodeid 16) and its score word drops while
  player 1's is unchanged; a solo run is byte-identical to today's behaviour.
- Regression test through the production frame path; full retail suite green.

## Open

- `MechWalker`'s tick currently throws `NotSupportedException` for the second player
  (`MechWalker.cs`, tick head) - that guard has to be lifted as part of this entry.
- Entry `99` (P2 pad score reporting) and `101` (non-player capturers) overlap slightly but
  have their own acceptance.
