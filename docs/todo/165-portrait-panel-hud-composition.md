## Problem

The normal HUD paint path does not compose the PS1 portrait panel sprite. This is the visual
consumer of an available portrait frame, not the portrait queue, its audio or the objective label.

## Evidence

- C compositor: `gUpdateFrameCloseHud.c:47-50` sets the frame switch `D_8009FAC8` from
  `func_80029748`, and `gRunSessionFrame.c:274,307` calls `gEmitHudPanelSprite`
  (`func_800485AC`, `gEmitHudPanelSprite.c:60-122`).
  - It returns when the frame switch is 0 or `gStreamPreemptFlag[0] != 0`.
  - Otherwise it emits tpage `0xE100011F` and SPRT `0x64` (`0x80` grey).
  - Solo geometry: `x=0xF4, y=0xB2, w=0x40, h=0x30, u=0, v=0xCC`.
  - Split-screen geometry: `w=0x20`, `x=0/0x80`, and `u=0x20` for player 1.
  - `tests/host/leaf_engage_harness.c:457-529` (`@leaf 800485AC`) pins this behavior.
- Tpage `0x11F` is 15-bit at VRAM `(0x3C0, 0x100)`, so `v=0xCC` reads `(0x3C0, 0x1CC)`.
- C frame producer (Nova trace, 2026-12-07):
  1. Data: streamed `CANM` chunks are queued into `D_800A0C30`
     (`gParseStreamedModuleChunks.c:177-186`). There are at most two per portrait, and the frame
     count is summed from chunk `+0x16`.
     - On the retail disc, `CANM` appears only in the nine Crime War missions (`CW/*.MIS`, 8..50
       chunks each), not in any PA mission.
     - A frame record starts at chunk `+0x28`, with stride `0x600`.
     - Each record is `u16 w=0x40`, `u16 h=0x30`, then an MDEC stream that starts
       `0x0420 0x3800` (e.g. `CW/M2C.MIS` @ `0x1F8024`).
  2. `gStepSynchronizedPortrait` (`func_80029748`) calculates index
     `(gFrameTime - start)/30 - 1`. On a new index it calls
     `gQueueVramUpload(0, chunk + stride*index + 0x28, 0x3C0, 0x1CC, 0)`
     (`func_8001BBEC`, 4-entry ring `D_800A0660`). Its result is the frame switch.
  3. `gSubmitRenderFrame` (`func_8001B4A8`) drains the ring into `gDecodeMdecFrameToVram`
     (`func_800861E4`):
     - Input: `u16 w`, `u16 h`, then data.
     - Mode 0 uses the static VLC tables `D_8009F948/94C`.
     - `gMovieDecodeVlcStream` is `func_80089BBC`.
  4. `gDrawPortraitScreen` (`func_80042128`, in-world comm screens) samples the same rectangle.
- Port:
  - `git grep -nE 'CANM|80029748|800861E4|8009FAC8|FrameSwitch' -- src tools tests` finds only
    comments about the audio bits (`ScriptEventRing.cs:70`, `LevelScene.cs:1277`).
  - Decoder pieces exist, but only for WVE movies: `MdecFrameDecoder` (`Decode`,
    `DecodeDecoderOutput`), `WveBlockDecoder` (`func_80089BBC`) and `WveVlcTable`
    (`func_80089A88`).
  - `tools/FcMainMenu/MenuFlow.cs:734,748` calls `InGameHud.Paint` (`InGameHud.cs:88`) without a
    panel step.
- Partial work (not merged): Codex commit `9a7102c` on `task/165-codex`
  (`~/.hermes/cache/scratch/fc-165-codex`) adds an unwired `InGameHud.Paint` overload.
  - It takes an explicit portrait VRAM, applies both gates and samples tpage `0x11F`
    `(0..0x3F, 0xCC..0xFB)`.
  - It skips texel 0 and has no test.
  - It is usable as a starting point, but check the texel-0 skip against SPRT semantics.

## Task

1. Decode one retail `CANM` frame (named CW mission and frame index) to 64×48 with the existing
   MDEC/WVE decoders. If the VLC-table question in `## Open` blocks this, record it as the blocker
   instead of substituting a non-retail image.
2. Place the frame at VRAM `(0x3C0,0x1CC)` and compose the solo panel per `func_800485AC` in the
   HUD paint path that `MenuFlow` uses. Keep split-screen, audio, in-world screens and the live
   `func_80029748` timing out of this task.

## Acceptance

- `InGameHud.Paint` with that decoded frame shows its RGB pixels inside
  `(0xF4,0xB2,0x40,0x30)` and leaves pixels outside unchanged. A debug placeholder, draw count or
  gate-only check is not proof.
- With the same frame present, the frame-switch-off and stream-preempted cases leave the panel
  region unchanged. Cite `func_800485AC`. The test fails when the compositor is reverted.
- Report compositor parity separately from in-game playback, which needs the follow-up producer
  work below and a Crime War playtest.

## Open

- Which VLC tables are in `D_8009F948/94C` when mode 0 decodes a `CANM` frame? Find the builder,
  and determine whether it is a movie's WVE table or a fixed table.
- Live playback needs a separate follow-up: parse `CANM`, port the `func_80029748` frame timing
  and port the `func_8001BBEC` upload ring.
- PA missions carry no `CANM`. Determine whether the frame switch is ever set in Precinct Assault.
