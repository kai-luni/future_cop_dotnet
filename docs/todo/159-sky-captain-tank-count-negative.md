## Problem

In Precinct Assault the Sky Captain's tank counter on the HUD sometimes shows a negative value.
Retail keeps that counter as the Sky Captain's tank stock, so it should never go below zero.

## Evidence

- Playtest by Kai, 2026-12-06, at PR #53 head `a79339b811e1ca3f8bd1e118754683cb9d93f4d2`
  (merged as `e7bfee7`). Mode: Precinct Assault. The map and timing were not recorded, and the
  issue was intermittent.
- HUD: `LevelScene.ScoreSession` (`src/FutureCop.View/LevelScene.cs:1859-1860`) shows
  `Count3 = GameSession[29]` (`+0x74`, `RpnsScriptVm.cs:103`) and `Count4 = GameSession[30]`
  (`+0x78`, `:106`) without any clamp.
- Retail uses one store: `D_8009FA94` is `gGameSession` in `gInterpretEntityScript.c:13` and
  also the strategy glob in `gInitStrategicDrone.c:90`. Native code writes `+0x74/+0x78`
  directly:
  - `gInitStrategicDrone.c:223,226,230,232`: `unk74 = v`, `unk78 = 10 - v` (or both 0)
    from `unk4C`.
  - `gUpdateDroneStrategy` (doc block `gUpdateDroneStrategy.c:322,337-338`): every build order
    adds the bought batch to `f74` (tanks) or `f78` (helicopters).
- The scripts only decrement. In all five PA missions (CONFT, HK, JOKE, OVMP, SLIM), the five
  team-2 type-5 Csac spawners carry script slot 1 `#25 op21 #31 op21 #29 op25`
  (`GameSession[25]++`, `[31]++`, `[29]--`). The five team-2 type-9 spawners carry the same
  script with `[30]--`. No PA script increments `[29]` or `[30]`. For example, CONFT Csac
  77/204/154/172/185 point at RPNS pool offset 1554, and Csac 33/99 point at 1186.
- Port: the glob is a separate `DroneStrategy.Glob`. `LevelSceneSkyCaptain.cs:501-502`
  initializes `Economy.F74/F78`, `DroneStrategy.cs:476,583,638` (`F74 +=`) and `:497,522,600`
  (`F78 +=`) add purchases. However, `PurchasePadSystem.SyncFromEconomy` and `SyncToEconomy`
  (`PurchasePadSystem.cs:767,794`) skip indices 27..30. The comment at `:765` says they "stay
  owned by the RPNS scripts", which contradicts the C code above. As a result:
  1. `GameSession[29]` and `[30]` never receive the initial stock or the purchases, and each tank
     or helicopter death script pushes them further below zero. This is the reported symptom.
  2. `Economy.F74/F78` never see the script decrements, so the Sky Captain's caps
     (`0x14 - F74`, `F74 >= 12`, `F78 < 10`) drift and his buying diverges from retail. This
     effect is latent and has not been playtested.
- A Nova scratch probe (not committed) ran at round head `8af2c66` on CONFT, using solo frames
  with the CSAC spawner enabled. Csac 77 spawned seven team-2 tanks (frames 95..1313), and
  `GameSession[29]` stayed 0 throughout. The sync brackets around entity scripts and Cfun timers
  already exist at `LevelScene.cs:1066/1070` and `:1461/1499`.
- Ruled out (round 2026-12-07): the empty CSAC hook `CsacUnitSpawner.cs:585` and the empty
  pre/post-spawn scripts (Codex: 111 CONFT CSAC headers with empty inline scripts). The port's
  op 21/25/29 cases match `gInterpretEntityScript.c`.

## Task

1. Make `GameSession[29]/[30]` and `DroneStrategy.Glob.F74/F78` behave as the single retail
   store. Minimal fix: copy indices 29/30 in both sync directions and correct the comment at
   `:765`. Map each write to the C lines above.
2. Indices 27/28 (P1) are written by purchase-pad scripts. Audit them the same way before you
   touch them.
3. Do not clamp the HUD value. Retail has no clamp, so a clamp would hide the defect.

## Acceptance

- A production-path scene test (PA mission, CSAC spawner and Sky Captain enabled) asserts that
  `GameSession[29] == Economy.F74` after initialization and after a build-order purchase. It also
  checks that destroying a team-2 tank through the retire path lowers both by 1 and never below
  0. Use the same check for `[30]/F78` if a helicopter is practical. The test fails when the
  sync is reverted.
- Each script and native write site is mapped to its C line in the code or the PR.
- The full retail suite is green. A Precinct Assault playtest shows a non-negative counter that
  rises when the Sky Captain buys tanks.
