## Problem

Deferred Cact scene nodes expose a voice ID, but the live cell-window pass does not assign or refresh a positional voice for them. The existing positional mixer producers do not implement this per-node lifetime.

## Evidence

- C: `src/game/renderer-scene/gDrawCellWindowModels.c:236-237` calls `gAssignSceneSoundVoice` for an eligible node. `src/game/boot-frontend/gAssignSceneSoundVoice.c:55-100` (`func_8008363C`) chooses the lowest free slot on successful allocation, stores timer 300, and refreshes an assigned slot to 900 with a position update only when node `+0x56` is set. `tests/host/leaf_core_harness.c:245-335` (`@leaf 8008363C`) pins success, a full mask, failure and refresh behavior.
- Port: `src/FutureCop.Game/MapObjectRegistry.cs:719-726` documents the decoded `SceneProp.Voice` and records in CONFT with a voice ID. `src/FutureCop.View/LevelScene.cs:2554-2571` visits the visible nodes but only queues models. `tests/FutureCop.Assets.Tests/DeferredScenePropTests.cs` covers the visual path. Todo 132's listed producers are spawn-definition, rail-mover and retirement sounds, not deferred Cact node voice slots.

## Task

Connect the qualifying Cact cell-window path to a scene-owned voice assignment and refresh using the existing positional audio route. Preserve the retail owner key, allocation and refresh rules; verify the timer consumer when deciding how a slot becomes available again. Keep other producers and SPU emulation out of scope.

## Acceptance

- Use the live scene path with a voice-bearing retail record. Assert the sample request carries its authored ID and position, repeat visits refresh the same owner without reallocating, and a node outside the eligible window does not request or refresh a voice.
- Pin allocation rejection, lowest-free-slot selection, 300/900 tick behavior, position-update guard and expiry/reuse. Report mixer evidence separately from an audible playtest.
