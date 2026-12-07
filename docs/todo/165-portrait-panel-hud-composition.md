## Problem

The normal HUD paint path does not compose the PS1 portrait panel sprite. This is the visual consumer of an available portrait frame, not the portrait queue, its audio, or the objective label.

## Evidence

- C: `src/game/boot-frontend/gUpdateFrameCloseHud.c:47-50` sets the frame switch from `func_80029748`; `src/game/boot-frontend/gRunSessionFrame.c:274,307` calls the panel emitter. `src/game/gpu-2d-hud/gEmitHudPanelSprite.c:60-122` (`func_800485AC`) gates on a nonzero frame switch and no stream preemption. `tests/host/leaf_engage_harness.c:457-529` (`@leaf 800485AC`) pins both gates, the solo rectangle `(0xF4,0xB2,0x40,0x30)` and the split-screen variants.
- .NET: `tools/FcMainMenu/MenuFlow.cs:734,748` calls `src/FutureCop.View/InGameHud.cs:88`; `src/FutureCop.View/LevelScene.cs:1282-1313` advances the stream request state, not a decoded portrait surface. `git grep -nE 'EmitHudPanelSprite|800485AC|E100011F' -- src tools tests` is empty.

## Task

Trace the retail portrait image that reaches texture page `0x11F`, then port the solo compositing step and its two gates at the HUD boundary. Use genuine decoded frame data; do not treat a request, a busy flag or an audio-only track as a frame. Keep the decoder, audio and split-screen support out of this task; document the frame producer dependency if the live path cannot supply one yet.

## Acceptance

- Exercise `InGameHud.Paint` with a decoded retail portrait frame and assert the resulting RGB pixels at and outside the authored panel rectangle, using source UV `(0,0xCC)` as the retail mapping. A debug placeholder, a draw count or checking only the gate is not proof.
- With the same frame available, show the frame-switch-off and stream-preempted cases leave the panel region unchanged. Cite `func_800485AC`; distinguish compositor parity from working in-game portrait playback.
