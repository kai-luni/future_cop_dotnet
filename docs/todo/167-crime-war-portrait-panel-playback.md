## Status

PARTIAL (`task/1218-167`) - the panel delivery of `2929731` is unchanged. The `0x10` voice latch
clears on the guarded stop through both production stop sites (`gQueueScriptEvent.c:66-69` and
`gQueueEntityStreamRequest.c:79`), the one-frame drain-phase difference is settled against the C
instead of being papered over, and the out parameter of `func_80029748` (`D_8009F9B4`,
`gStepSynchronizedPortrait.c:52`), which had no port at all, is in place with a production-path test.
The `gStreamPreemptFlag` writer of `D_8009F9B0` is settled as unreachable in the shipped data and the
port's paint gate is shown to match retail for every mission; what a port would have to add first is
the type-34 object itself. Still open: the Crime War playtest and the SPU/VAGM stream - see
"Assumptions and open items".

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
  and calls `InGameHud.PaintPanelSprite` with the previous close's retained `FrameSwitch` and solo gate,
  its drained portrait texels, and the live `StreamPreemptFlag` (`D_8009F9B0`): one player goes through
  the `func_800486FC:49-51` gate, the split frame emits per sub-screen like
  `gRunSessionFrame.c:274,307`. `MenuFlow.RenderScene` calls it.
- `tests/../PortraitPlaybackTests.cs`: `CrimeWarPortrait_PlaysEveryThirtyTicks_FromTheRequestRingToThePanel`
  (M2C: request through the ring, index 0 at the start tick and still 0 at tick 30, 1 at 31, the second
  chunk at index 15, VRAM `(0x3C0,0x1CC)` equal to the decoded frame per texel, the painted panel per
  pixel, and the panel gone in the frame after the bank ends), `PortraitPanel_IsSuppressedWhileTheStreamIsPreempted`,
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
- `task/1215-167`, commit `366441b`: the last open portrait-playback item of the delivery, the
  preemption latch, is covered at both production stop sites instead of only the script-event one,
  and the drain phase is settled in the remarks instead of left as a "one frame early" note. The
  clear itself was already in place (`2c61b0f`): the stop runs `MarkPortraitVoiceStopped` between the
  release hook and the flag read (`ScriptEventRing.cs:284-295`, the order of
  `gStopPortraitStreamAndVoice.c:41-45` -> `gStopTrackedSoundVoice.c:68` ->
  `gMarkPortraitVoiceStopped.c:35-37`), so a preempted portrait leaves `0x0E` and the `0x70` gate of
  `gServiceStreamRequestQueue.c:81` reopens. New test
  `PortraitStopLatchTests.EntityRequestPreemption_ClearsTheLatch_AndIsServed` drives
  `gQueueEntityStreamRequest.c:74-79` on CW/M2C. Mutation of this branch, restored
  byte-identically (`sha256sum` `0d0bd966ab578f2d18fdcf1a0aed8f74789b36ac
  7d7c63217a1aa1d4bcce543c` before and after): `MarkPortraitVoiceStopped();` removed
  from the stop body -> `PortraitStopLatchTests` `3 failed, 1 passed` (exit 1) on the rebuilt run,
  full class `4/4` green after the restore. Full retail runs after the change: Assets
  `4948 passed, 0 failed, 0 skipped` (exit 0), Gpu `144 passed, 0 failed, 0 skipped` (exit 0),
  `dotnet build tools/FcMainMenu/FcMainMenu.csproj` exit 0.
- `task/1218-167`: the out parameter of `func_80029748`. `gUpdateFrameCloseHud.c:6` declares
  `D_8009F9B4` as the buffer the step writes its stream id into, and `:47` passes exactly that global
  as the argument of `func_80029748`, so `*out = gOutStreamId` (`gStepSynchronizedPortrait.c:52`,
  ahead of the `0x04`/`0x08` gates of `:53-54`) latches the id on every frame close - also on the
  closes whose step returns early. The port had no counterpart for the word at all.
  `PortraitPlayback.PortraitStreamId` now carries it; the frame close of `LevelScene.AdvanceFrame`
  already calls the step (`LevelScene.cs:1724`), so nothing else had to be wired, and the value is
  observable to the future kind-`0x22` step, which compares it at `gStepPortraitScreen.c:43`. The word
  is BSS and outside the reset list of `gInitModuleStream.c:135-147`, which is why the property starts
  at 0 while `gOutStreamId` starts at `-1` (`:141`). New test
  `PortraitPlaybackTests.PortraitStreamId_IsLatchedOnEveryFrameClose_BeforeTheStepGates` runs the real
  CW/M2C frame path: the request frame with the `:53` gate closed, the animation frame, and the bank
  end that leaves `0x08` set so `:54` returns. Mutations, one at a time and restored byte-identically
  (`sha256sum` `269e5ee99f4730d5bc3c7433e8f205b217b6294f4f8c19960d8f1eec7f4028c3` before and after
  both): the `:52` write removed -> the new test red (`1 failed, 6 passed`, exit 1); the write moved
  behind both gates -> same test red; the class back to `7/7` green after the restore.

### Assumptions and open items

- **Chunk source.** The port loads a mission image whole and has no module streamer, so the chunks of a
  requested stream are the mission's next `CANM` chunks in file order, delivered at the frame close
  after the request while the `0x40` load bit is set (`PortraitPlayback.ServiceChunks`). The retail
  attribution of a chunk to one stream id is therefore not modelled, and the test's stream value only
  reaches `gOutStreamId`.
- **Audio (still not attempted).** No SPU upload exists, so the block completion of
  `gParseStreamedModuleChunks.c:163-176` is applied with the chunk delivery instead of when
  `gUploadCvkSpuDataAndWait` (`func_80023CA4`, the `VAGB` arm of `:158-162`) returns. What the
  companion voice would need beyond that: the tracked-voice handle of `gAcquireTrackedSoundVoice`
  (`func_80024064`: `gAllocPrioritySoundVoice`, `gBindSoundVoiceHandle`, `gIsTrackedSoundPlaying`,
  `gStopTrackedSoundVoice`), the start of `gStartTrackedSoundVoice` (`func_80023F08`:
  `gValidateSoundVoiceHandle`, `gComputeTrackedVoiceVolume`, `gComputeTrackedSoundMix`,
  `gAllocateSoundChannelVoice`, `gQueueSoundChannelStarts`, `gUpdateSoundVoiceMix`), and for the VAGM
  stream the buffer list `D_800A0B70` of `gStartVagmAudioStream` (`func_8002A16C`), which only
  `gInitializeVagmAudioStream` (`func_800244A4`) arms from the parser's VAGM arm
  (`gParseStreamedModuleChunks.c:134-157`, ring `D_800A0C50`) plus the CD/XA read rings. None of it
  exists in the port: `FutureCop.Audio` carries the 24-voice software mixer of
  `func_80046B04`/`func_80046E88` over decoded `Cvkb` samples, not an SPU or a streamed buffer list.
  So `PortraitPlayback.StartVoice`, the byte count `D_800A0C44` (`AudioByteCount`, written by the
  `other->size` accounting of `:159-162`) and the restart of `gUpdatePortraitStream.c:51-56` stay
  unbound, and the port keeps releasing the `0x10` latch itself at the bank end
  (`PortraitPlayback.Step`).
- **Drain phase.** Retail drains the ring at the end of the session frame
  (`gRunSoloSessionFrame.c:206` `gEndSubScreenFrame` -> `func_8001B4A8(0)`, whose MDEC arm is
  `gSubmitRenderFrame.c:331-357` and which the `gPlayerCount == 1` test of `:331` always lets
  through) and reaches the frame-close hook that steps the portrait and emits the panel only
  afterwards (`gRunGameFrameLoop.c:179` `func_80027D70` -> `gUpdateFrameCloseHud.c:47,50`, drawn by
  the ordering-table submit of `gSubmitRenderFrame.c:362` on the next frame). The port now retains the
  previous close's switch, solo layout gate and drained portrait texels together and paints that pair
  one frame later. The upload-ring drain remains in the frame-end paint, while the portrait step stays
  at frame close. `PortraitPlaybackTests` use decoded per-pixel expectations for the start, frame and
  chunk transitions and the stop. Retail's split frame is asymmetric on top of that: sub-screen 0 is
  emitted before the `gRunSessionFrame.c:308` step and ended at `:275`; the port retains one pair for
  both halves, so the retail split timing difference remains open.
- **`gStreamPreemptFlag` (`D_8009F9B0`) stays without a writer on the production path - and the
  shipped data cannot reach the C writer either.** Settled on `task/1218-167` from the C and from a
  census of the disc:
  - The only raise is `gSetType34StreamState` (`func_80041DC4`, `gSetType34StreamState.c:39-43`), and
    it acts only when the passed object's kind (`obj + 0x16`, the record type) is `0x22`. Its only
    caller is `gQueueEntityStreamRequest` (`gQueueEntityStreamRequest.c:71` and `:80`), whose only
    caller is the RPNS interpreter's ops 14/15, which pass the script-owning entity `ent`
    (`gInterpretEntityScript.c:308-313`).
  - A kind-`0x22` object runs exactly two scripts in retail: the damage and retire scripts at
    `obj + 0x94`/`+0x98` (`8002AA1C.c:128-130`, `8004D958.c:53-55`). Its type-34 handler
    (`gHandlePortraitScreenMsg`, `func_80042330`) runs none, and the `+0x9C` script these records do
    carry is executed only for trigger/attachment owners (`gProcessTriggerEntityCommands.c:70-72`,
    kinds 14/38) and for the capture objective (`gTryCaptureObjective.c:238-239`, kind `0x24`).
  - The disc carries fifteen type-`0x22` records - OV 3 and UN 4 (all Cact) plus M4A1 8 (seven Cact
    and the Csac unit template id 443, header 0x1E7070); no other mission carries one, including every
    Precinct Assault map. Every one of them has an empty `+0x94`/`+0x98` script (`00` at the RPNS
    offsets the records name), so no kind-`0x22` owner ever queues a stream request: the flag is never
    raised in the shipped data.
  - The lower `gStepPortraitScreen` (`func_8004228C`, `gStepPortraitScreen.c:41-51`) runs from
    message 6 only while `unkA0 & 1`, a bit only the raise sets, and it clears `0x02`/`0x01`, `flags`
    bit 3 and the flag again once `gFrameSwitch` falls or `gPortraitStreamId` (the `D_8009F9B4` of
    `PortraitPlayback.PortraitStreamId`) differs from the object's `+0xA4` (`:43-47`). With no raise,
    `gInitModuleStream.c:139` is the only writer that ever runs, i.e. the flag stays 0.
  - The port therefore matches retail for every mission: the paint gate of
    `gEmitHudPanelSprite.c:69-74` (`InGameHud.PaintPanelSprite`) honours the flag, and the tests raise
    `LevelScene.StreamPreemptFlag` directly. Closing this item needs the type-34 object itself
    (`func_80042330`/`func_80041E0C`/`func_80042128`/`func_8004228C` and its spawn in the level walk,
    which would also change the runtime-id order other todos pin) - an entity workstream, not a
    portrait-stream change, and one that no shipped script would exercise.
- The port draws P1's view only, so `MenuFlow` paints sub-screen 0; P2's half is reachable through
  `PaintPortraitPanel(rgb, 1)` for the host that ever renders it.
- Two out-of-contract reads of `func_80029748` are guarded instead of reproduced: a negative index
  (frame clock reset during playback) and an index past a shorter first chunk of an unequal pair.
- The playtest check ("the panel animates at the bottom right when a radio message plays") is not
  executed here.
- **Closed on `task/1215-167` - preemption latch.** The guarded stop does clear `0x10`:
  `ScriptEventRing.StopPortraitStreamAndVoice` (`ScriptEventRing.cs:284-296`) runs
  `MarkPortraitVoiceStopped` between the release hook and the flag read, which is the C order of
  `gStopPortraitStreamAndVoice.c:41-45` (`func_80023E84` -> `gStopTrackedSoundVoice.c:68` ->
  `gMarkPortraitVoiceStopped.c:35-37`), so the stop leaves `0x0E` on a playing portrait, never
  `0x1E`. The latch of the delivery commit was `2c61b0f` (todo 205). Production-path coverage, both
  stop sites: `PortraitStopLatchTests.InterruptedPortrait_ClearsTheLatch_AndTheQueuedMessageIsServed`
  (`gQueueScriptEvent.c:66-69`, todo 205) and
  `PortraitStopLatchTests.EntityRequestPreemption_ClearsTheLatch_AndIsServed`
  (`gQueueEntityStreamRequest.c:74-79`, this branch). Removing the `MarkPortraitVoiceStopped` call
  turns three of the four latch tests red (exit 1), so the clear is load-bearing.

