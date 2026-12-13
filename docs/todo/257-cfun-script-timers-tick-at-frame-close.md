## Problem

The port steps the `Cfun` script timers inside the map-zone phase (`gRunSoloSessionFrame.c:181`).
Retail steps them at the end of the frame, after the player tick and after the registered spawners. So
a timer action takes effect earlier in the frame than retail. Its trigger and action scripts also draw
their `func_80019668` values before the player tick and the spawners instead of after them, which is
what todo 246 needs.

## Evidence

- C: `gRunSoloSessionFrame.c:209-212` runs `func_80026D1C`, `gUpdateRegisteredSpawners(gFrameDelta)`,
  `func_80026D9C(gFrameDelta)` and `gSweepRetiredEntities` in that order. `func_80026D9C`
  (`gTickScriptTimersOnScratchpad.c`) only switches to the scratchpad stack and calls
  `gTickScriptTimers` (`func_80049564`). The split frame has the same order
  (`gRunSessionFrame.c:317-320`). Those two lines are the only C call sites of `func_80026D9C`, and
  `func_80026D9C` is the only C caller of `func_80049564`.
- Port: `PurchasePadSystem.TickTimers` (`src/FutureCop.Game/PurchasePadSystem.cs:1715`) is the
  `func_80049564` port. `LevelScene.AdvancePurchasePads` calls it (`src/FutureCop.View/LevelScene.cs:1715`)
  from `RunMapZoneTriggers` (`:1410`, the `:181` phase), before `RunEntityWorldTick` (`:1421`) and
  `RunRegisteredSpawners` (`:1425`). `TickTimers` also opens with `StepPadCommandSlots`
  (`PurchasePadSystem.cs:950`), the pad-phase command-slot walk. That walk is not part of
  `func_80049564` and keeps its own position.
- Draw probe (expert attempt on todo 246, base `7a26694`, one shared stream): in the CONFT
  `LevelSceneRasterGoldenTests` replay, frames 12 and 55 take timer-script draws before that frame's
  weapon (`LevelWeapons.FireBeam`) and particle-emitter draws, the reverse of retail. In
  `RepeatedPortraitRequestTests` the frame-1 timer-script draws change the outcome of the duplicate-request
  ring test.

## Task

Run the `Cfun` timer walk (the `func_80049564` part of `TickTimers`) at the `:211` position of both frame
drivers: after `RunRegisteredSpawners`, before `SweepRetiredEntities`. Keep the score and economy syncs
around it that the timer scripts read and write. Leave `StepPadCommandSlots` and the map-zone scan in
their current phases. Map each moved call to `gRunSoloSessionFrame.c:211` / `gRunSessionFrame.c:319` in
a comment.

## Acceptance

- A production-path regression on CONFT uses a shipped `Cfun` timer whose action reaches the spawner or
  the session words, for example a queued unit purchase. The registered spawners (`:210`) of the firing
  frame do not see the action's effect yet; the next frame's spawners do. The test fails with the timers
  back in the `:181` phase.
- A frame-order regression shows that the timer walk runs after `RunRegisteredSpawners` and before
  `SweepRetiredEntities`, on the solo and the split frame.
- The full retail suite stays green. Every changed expectation is attributed to the moved phase, with
  the C lines above.
