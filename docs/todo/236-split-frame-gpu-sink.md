## Problem

The two-player split frame renders only into the software `Rgb` buffer. With a primitive sink
attached (the GPU and Tizen path) `RenderSplit` throws, and the Tizen level session renders a single
view. A two-player session therefore has no split view on the GPU path.

## Evidence

- Original: `gRunSessionFrame.c:236-251,274-289` run one region pass per player.
  `gSubmitRenderFrame.c:251-264` builds a per-pass draw area (`[0, 0xA0)` or `[0xA0, 0x140)`, height
  0xF0).
- Port:
  - `LevelScene.RenderSplit` throws when `Sink is not null`
    (`src/FutureCop.View/LevelScene.cs:3386-3387`; remark `:3375-3376` "The GPU sink path draws one
    view only").
  - `tools/FcMainMenu.Tizen/GpuLevelSession.cs:222` calls `scene.Render` only.
  - `IPrimitiveSink` (`src/FutureCop.View/IPrimitiveSink.cs:25-44`) has no draw-area or offset command.
  - The point-tile Sink branch has no pass clip (`LevelSceneParticles.cs:324-338`).

## Task

Give the sink stream a per-pass draw area/offset matching `gSubmitRenderFrame.c:251-264`. Run both
split passes through the sink and have the GL renderer scissor each pass. Keep the solo stream
byte-identical.

## Acceptance

- A recording-sink test of a CONFT two-player `RenderSplit` with a sink attached does not throw.
- It emits both passes' primitives inside their own draw area, matching the software split frame's
  per-pass primitive counts.
- The GL renderer applies the scissor (renderer unit test).
- The solo stream is unchanged.
- Mutation: dropping the per-pass area command turns it red.
- Assets and Gpu suites green.
- No device/TV claim; the Tizen window check is a separate playtest.
