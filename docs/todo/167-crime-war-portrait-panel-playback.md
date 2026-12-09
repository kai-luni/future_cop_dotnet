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

## Implementation

DELIVERED on `task/t167` (commit `2929731`). The panel now plays on the port's own frame loop; the
decode and the compositor of todo 165 are unchanged.

- `src/FutureCop.View/PortraitPlayback.cs`: the animation half of the release queue `D_800A0C30`
  (`gParseStreamedModuleChunks.c:177-186`: at most two chunks, `Flags |= 2`, the frame sum of `+0x12`
  reset for the first chunk and grown by each chunk's `+0x16`) and `func_80029748`
  (`gStepSynchronizedPortrait.c:45-88`) step by step: the `0x04`/`0x08` gates (`:53-54`), the
  sound-start latch with the start tick one frame back (`:55-61`), the `0x02` gate (`:62`), the index
  `(gFrameTime - gPortraitStartTick)/30 - 1` (`:66-67`), the expiry that clears `0x20` and sets `0x08`
  (`:68-72`), the `current` compare (`:73-74`), the chunk walk of `:75-82` and the
  `gQueueVramUpload(0, chunk, 0x3C0, 0x1CC, 0)` of `:83-84`. `Reset` is `gInitModuleStream.c:130-133`
  (`0xFF` in `current`).
- **Corrected in the PR 60 review - the queue no longer wedges after the first portrait.**
  `Step` latches `0x30` at `:56` and only `gMarkPortraitVoiceStopped` (`gMarkPortraitVoiceStopped.c:33-38`)
  clears the `0x10` half of it, while `gServiceStreamRequestQueue.c:81` refuses every request
  under `Flags & 0x70`. The port has no tracked voice, so nothing cleared `0x10`: after one
  portrait the flags stayed at `0x16`/`0x36` for good and the next request was never served.
  `PortraitPlayback.Step` now performs the release itself at the bank end while `StartVoice` is
  unbound (`MarkVoiceStopped`: `0x10` cleared, `0x08` set when the pre-clear value lacked `0x20`).
- **Corrected in the PR 60 review - the start runs the retail queue flush.**
  `gServiceStreamRequestQueue.c:114-118` latches the id at `:114` and then calls `func_80029520`,
  i.e. `gFlushDeferredAssetReleases`, which zeroes `+0x11` (chunk count) and `+0x12` (frame sum) and
  writes `0xFF` into `+0x13` (`current`) at `gFlushDeferredAssetReleases.c:57-59`.
  `PortraitPlayback.StartStream` now does those three writes, so a later portrait is not refused by
  `gParseStreamedModuleChunks.c:177` and does not replay the first one's chunks.
- `src/FutureCop.View/VramUploadRing.cs`: `func_8001BBEC` (`gQueueVramUpload.c:46-62`, four 20-byte
  entries written at :53-57, write index wraps at four at :59-61) and the MDEC arm of
  `func_8001B4A8` (`gSubmitRenderFrame.c:331-357`: reclaim of the `unk4` release word at :332-344,
  then `func_800861E4` on every queued entry at :346-357; the `0x14`-slot LoadImage queue the
  earlier note cited as :302-330 is a different ring). `CanmPortraitBank.UploadFrame` gained the
  destination-rectangle overload the drained entry needs.
- `src/FutureCop.View/HudLayoutMode.cs`: `func_80048790` (`gCheckHudLayoutNeedsAdvance.c:33-47`) and
  `func_800487CC` (`gUpdateHudLayoutMode.c:34-62`), mode 2 forced on the frame-switch rising edge and
  cycled off by the advance probe once the switch falls.
- `LevelScene`: the frame close of `AdvanceFrame` (both frame paths) runs
  `gUpdateFrameCloseHud.c:47-51` - step, `func_800487CC(0)`, and the `mode == 2 && one player` gate.
  `PaintPortraitPanel(rgb, subScreen)` drains the ring (the sub-screen submission of `func_8001B4A8`)
  and calls `InGameHud.PaintPanelSprite` with the live `FrameSwitch` (`D_8009FAC8`) and
  `StreamPreemptFlag` (`D_8009F9B0`): one player goes through the `func_800486FC:49-51` gate, the split
  frame emits per sub-screen like `gRunSessionFrame.c:274,307`. `MenuFlow.RenderScene` calls it.
- `tests/../PortraitPlaybackTests.cs`: `CrimeWarPortrait_PlaysEveryThirtyTicks_FromTheRequestRingToThePanel`
  (M2C: request through the ring, index 0 at the start tick and still 0 at tick 30, 1 at 31, the second
  chunk at index 15, VRAM `(0x3C0,0x1CC)` equal to the decoded frame per texel, the painted panel per
  pixel, and the panel gone in the frame the bank ends), `PortraitPanel_IsSuppressedWhileTheStreamIsPreempted`,
  `SplitScreenFrame_PaintsHalfThePortraitPerSubScreen` and, added by the PR 60 review,
  `TwoSuccessivePortraitsBothPlay` (two successive requests: the second start drops the first
  portrait's queue - chunk count 0, frame sum 0, `current` `0xFF` - then queues the next two chunks
  in file order and plays them from index 0 to the end).
- Mutations, one at a time, restored byte-identically (`sha256sum` of both files before and after):
  `FrameTicks = 15` -> `CrimeWarPortrait_...` red; the frame-close step removed -> all three tests red.
  3/3 green restored, full retail suite `4569 passed, 0 failed, 0 skipped` (exit 0).
- Mutations of the PR 60 review, one at a time and restored byte-identically: the bank-end voice
  release removed -> `TwoSuccessivePortraitsBothPlay` red; the whole `StartStream` reset removed ->
  same test red; only the `FrameTotal` write removed -> same test red (that one survived before).

### Assumptions and open items

- **Chunk source.** The port loads a mission image whole and has no module streamer, so the chunks of a
  requested stream are the mission's next `CANM` chunks in file order, delivered at the frame close
  after the request while the `0x40` load bit is set (`PortraitPlayback.ServiceChunks`). The retail
  attribution of a chunk to one stream id is therefore not modelled, and the test's stream value only
  reaches `gOutStreamId`.
- **Audio.** No SPU upload exists, so the block completion of `gParseStreamedModuleChunks.c:164-169` is
  applied with the chunk delivery instead of when `gUploadCvkSpuDataAndWait` returns; `StartVoice`
  (`gAcquireTrackedSoundVoice`/`gStartTrackedSoundVoice`) and the VAGM stream stay unbound.
- **Drain phase.** Retail drains the ring in the next frame's sub-screen submission; the port drains it
  in `PaintPortraitPanel` of the same frame, so a frame is visible one frame earlier. The order inside
  the frame (submission before the HUD) is retail's.
- **`gStreamPreemptFlag` (`D_8009F9B0`) has no writer**: `func_80041DC4` needs a kind-`0x22` entity
  handler and `func_8004228C` its message path, neither of which is ported. The paint honours the flag
  and the test raises it directly.
- The port draws P1's view only, so `MenuFlow` paints sub-screen 0; P2's half is reachable through
  `PaintPortraitPanel(rgb, 1)` for the host that ever renders it.
- Two out-of-contract reads of `func_80029748` are guarded instead of reproduced: a negative index
  (frame clock reset during playback) and an index past a shorter first chunk of an unequal pair.
- The playtest check ("the panel animates at the bottom right when a radio message plays") is not
  executed here.
- A preemption *during* a portrait still cannot clear the `0x10` latch: the guarded stop
  (`gStopPortraitStreamAndVoice.c:40-45`) rewrites only `0x20`/`0x08`, and the `0x10` clear lives in
  the `ReleaseTrackedVoice` hook (`gStopPortraitStreamAndVoice.c:41` -> `func_80023E84` ->
  `gMarkPortraitVoiceStopped`), which the port leaves unbound. The stop therefore leaves `0x1E`, and
  the request queue is only reopened when the `0xBB8` deadline ends the stream. Not part of the
  reported wedge (a portrait that ends normally now releases its own latch) and left open rather
  than invented.
