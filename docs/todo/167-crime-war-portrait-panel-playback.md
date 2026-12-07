## Problem

Crime War portrait panels never play in game. The decode, the VRAM upload and the panel compositor
exist since todo 165 (`CanmPortraitBank`, `InGameHud.PaintPanelSprite`), but nothing queues the
streamed `CANM` frames, advances them, or calls the compositor from the frame loop. The panel
therefore stays off.

## Evidence

- C producer chain:
  - `gParseStreamedModuleChunks.c:177-186` queues at most two `CANM` chunks per portrait into
    `D_800A0C30`, sums their frame counts and sets `gBitFieldState |= 2`.
  - `gStepSynchronizedPortrait` (`func_80029748`) computes the index
    `(gFrameTime - gPortraitStartTick)/30 - 1`, resolves the chunk and stride, and calls
    `gQueueVramUpload(0, chunk + stride*index + 0x28, 0x3C0, 0x1CC, 0)` (`func_8001BBEC`, ring
    `D_800A0660`). It returns the frame switch, and it clears bit `0x20` when the bank runs out.
  - `gSubmitRenderFrame` (`func_8001B4A8`) drains the ring into `func_800861E4`.
- C callers of the compositor:
  - `gUpdateFrameCloseHud.c:47-50` (`func_800486FC`) sets `D_8009FAC8 = func_80029748(...)` and
    calls `gUpdateHudLayoutMode(0)`. It emits the solo panel only when `gHudMode2 == 2`.
  - `gUpdateHudLayoutMode` (`func_800487CC`) forces mode 2 on the frame-switch rising edge.
  - The split-screen driver `gRunSessionFrame.c:274,307` calls `func_800485AC(0/1)` directly.
- Port: `git grep -nE '80029748|8001BBEC|800487CC|8009FAB8' -- src tools` finds only comments.
  `tools/FcMainMenu/MenuFlow.cs:734,748` paints the HUD without the panel. `ScriptEventRing` already
  tracks the portrait audio bits `0x10/0x20` (`ScriptEventRing.cs:70`).
- Retail data: `CANM` exists only in the nine Crime War missions (166 chunks); there are none in the
  Precinct Assault missions.

## Task

Port the `CANM` queueing at the portrait stream request, `func_80029748` frame timing,
`func_8001BBEC`/`func_8001B4A8` upload ring and `gHudMode2` gate (`func_800487CC`/`func_800486FC`).
Wire `InGameHud.PaintPanelSprite` into the solo and split-screen frame paths with the live frame
switch and stream-preempt flag.

## Acceptance

- A Crime War scene test triggers a retail portrait. It asserts that the frame index advances every
  30 ticks, and that VRAM `(0x3C0,0x1CC)` holds the decoded frame for that index. It also asserts
  that the painted frame shows the panel while the switch is on, and that the panel disappears
  after the last frame. Each assertion cites the C line it maps to.
- Reverting the timing or the wiring fails the test. The full retail suite is green.
- In a Crime War playtest, the portrait panel animates at the bottom right when a radio message
  plays.

Related: 165 (decode and compositor, delivered).
