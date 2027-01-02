## Problem

Command `0x65` can disappear from a live entity's queue while its matching deferred spawn remains eligible to materialize. The entry pass reports the command but the level has no retirement consumer. The argument identifies a spawn column, not the effect's handler type.

## Evidence

- PS1 `b0b3084d`: `src/game/boot-frontend/gDispatchQueuedEntityCommands.c:176-179,212` calls `src/game/boot-frontend/gDispatchSpawnCommand.c:34-43` (`func_8003FD10`). `src/game/gameplay-ai/gRetireEntitiesByOwnerAndKind.c:64-110` (`func_8003FB90`) matches source +0x14 and effective owner across seven lists, then unlinks deferred entries by +0x04 and +0x10. `src/game/gameplay-ai/gRetireSpawnSlot.c:41-52` (`func_8003CA80`) calls message 7 before resetting fields.
- `tests/host/leaf_release_harness.c:459-568`, `test_retire_entities`, `@leaf 8003FB90`: mark versus immediate retirement, callback before frees, consecutive matches, null and detached owners. `tests/host/leaf_thirty_harness.c:616-639`, `test_spawn_retirement`, `@leaf 8003CA80`, pins the callback's view of the slot.
- Port `53e9b96e`: `src/FutureCop.View/LevelScene.cs:2202-2203,2507-2513,4456-4457` dispatches before streaming. `src/FutureCop.Game/PurchasePadSystem.cs:1664-1676` invokes `OnSpawnCommand` then removes the pair. `git grep -nE 'gRetireEntitiesByOwnerAndKind|8003FB90' -- tests` exits 1. `git grep -n OnSpawnCommand -- src tools/FcMainMenu` shows declaration, documentation and invocation, no binding. `tests/FutureCop.Assets.Tests/EntityCommandEntryPassTests.cs:296-313` records the callback only.
- `src/FutureCop.Game/MapObjectRegistry.cs:2075-2089,2235-2272,2441-2452,2468-2474` retains the live owner and separates `Column` from `Kind`. In `PA/CONFT.MIS`, Csfx at `0x61918`, tACT `0x628B0` has column `0x1F`, type `0x57`. `tests/FutureCop.Assets.Tests/DeferredSpawnStreamingTests.cs:449-475` uses this cell but retires the owner itself.

## Task

Connect `0x65` to the level's actual buckets and deferred lists. Compare the backing entity, not a freshly allocated occupancy wrapper or a reused record ID. Preserve the separate `0x64` path and the owner-wide teardown scope of TODO 313.

## Acceptance

- Use the live outpost and flag-4 descriptor setup above. Park a request through `QueueOrApplyEntityOccupancy`, keep its owner active and send `0x65,0x1F` through `SendEntityCommand`. On the next frame the pair and matching wrapper are gone from both queue views before streaming. Moving into range cannot spawn it. A different owner or column, including argument `0x57`, must not cancel it.
- Repeat after materialization. Transfer the leaf's bucket 0/6 cases: when `(+0x10 & 0x04) == 0`, set bit 0 at +0x0F; otherwise dispatch 7 against the old state and then set bit 1. Check head, consecutive interior and tail removals in order, preserving unrelated links. Exercise null-owner matching at the retirement routine, not by inventing a null command sender.
- Disabling the production binding or comparing handler type instead of column must fail. Restore exactly, rebuild and rerun; distinguish portable list effects from C allocator accounting.
