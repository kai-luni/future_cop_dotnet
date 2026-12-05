## Problem

Split screen cannot be played: nothing in production attaches a second player or steps a
two-player frame. The mechanics support two players, the mission ships pads for both, and
no host code ever sets it up, so player 2's pads and score are unreachable.

## Status

Done (task/1205b-100): the live host runs the split frame of a two-player session and the
second player buys on its own pad. Port-only fallback: the two players do not collide with
each other (see Open).

## Implementation

- `LevelScene.AdvanceSplitFrame(dt, steps, flags, pad, secondFlags, secondPad)` is the
  split frame (`gRunSessionFrame.c:184-234`), the frame `gRunGameFrameLoop.c:130-135`
  selects when `D_8009FA0C != 1`. It shares the solo phase order (`AdvanceFrame`) with the
  split differences: `CullActiveSplit` (`gCullActiveEntitiesSplit`, `func_8004E248`, the
  `d > 0x21FFF` branch of `gCullActiveEntitiesSplit.c:121-135`), and the entity world tick
  steps P2's `func_800588D4` after P1's (`StepSecondPlayer`) from P2's own translated word.
- `LevelScene.EnableSecondPlayer()` attaches the mission's second type-1 record (CONFT id 16)
  as `D_8009FA58[1]` on port 1 with its own `PlayerUnit` (`gInitPlayerUnit.c:176-191`) and sets `MechWorld.Players = 2`.
- `MenuFlow`: menu entry 4 (2 PLAYER COMPETITIVE, `gSelectPrecinctAssault2P` sets
  `gGameSession->players = 2`, `gSelectPrecinctAssault2P.c:51`) reaches the loadout and
  the scene; `EnableSecondPlayer` runs when `FrontEnd.Session.Players == 2`, and every
  `MenuFlow.Advance` of the scene then decodes both controller words and calls
  `AdvanceSplitFrame`. P2's host keys on the shared keyboard: W/A/S/D D-pad, G = L1, H = R1
  (host convention; P2 has no fire keys because it has no ported weapon slots).
  `MenuFlow.Advance` also takes `externalButtons2` / `externalPad2` for a second hardware pad.
- The `NotSupportedException` guards at the head of `MechWalker.Tick` and `MechHover.Tick` are
  replaced by the documented fallback below.
- Regression test: `tests/FutureCop.Assets.Tests/SplitScreenFrameDriverTests.cs` (host keys and
  clock only). P2 is placed on the open ground 0x10000 south of map zone 109 and drives in
  with its own D-pad key; its G press spends team 2's bank by the pad price while P1's bank,
  P1's body and P1's pad stay unchanged. The 1P Sky Captain's strategy timer is parked for the
  test because it draws on the same bank (gs[26]).
- Solo parity: a SHA-256 digest over 280 solo host frames (P1 body and unit words, score,
  all VM session words, every active entity, chase camera, frame counters, camera preset) is
  identical before and after the change (`D2C5864D7C83E8053761F2D9158BD597168572F63B25E5AA678A7C9326D4FA7C`).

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

## Acceptance

- Player 2 drives onto its own pad (CONFT nodeid 16) and its score word drops while
  player 1's is unchanged; a solo run is byte-identical to today's behaviour.
- Regression test through the production frame path; full retail suite green.

## Open

- Port-only fallback, not retail parity: `func_8005220C` (`gCheckPlayerContactHits.c`) also tests
  the rival player `D_8009FA58[1 - side]` through `func_80052098` (`gResolvePlayerContactHit`:
  broad phase, `gTestPartPairHit`, `gApplyPlayerHitDamage`, `gApplyPlayerModelCollisionPush`) in
  a two-player session. None of that call chain is ported, so `MechWalker.Tick` and
  `MechHover.Tick` skip the rival test and pass `0` as the doubled-impulse argument: the two
  players pass through each other where retail would push them apart and apply contact damage.
  The per-player candidate list `D_800A8DC0` is not ported either (empty in the port).
  `func_80053730` (`gUpdateTwoPlayerSeparation`) only writes `D_8009FA64` when
  `gGameSession->unk5C == 0`; Precinct Assault runs with `+0x5C == 1` (`8006125C.c:50`), so it
  has no effect on a Precinct Assault split screen.
- Not part of the split entry: the per-player view steps of `gRunSessionFrame.c:233-260` (the
  port draws P1's view only; no second viewport, P2 HUD, P2 chase camera), P2 weapon slots,
  aim, lock-on and pickups.
- The port keeps the 1P Sky Captain in a two-player session and it draws on team 2's bank
  (`gs[26]`, P2's word). Whether retail spawns the Captain in 2P mode was not checked.
- The evidence names `gInitPrecinctAssaultMenu.c:62-71`; no file of that name exists in the
  reference checkout. The mode select itself is `gSelectPrecinctAssault2P`
  (`gSelectPrecinctAssault2P.c:51`, `mode->players = 2`).
- Entry `99` (P2 pad score reporting) and `101` (non-player capturers) overlap slightly but
  have their own acceptance.
