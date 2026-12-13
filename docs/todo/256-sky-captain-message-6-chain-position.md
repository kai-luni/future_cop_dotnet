## Problem

Retail ticks the Sky Captain at its place in the entity chain. The port ticks it after every
registry entry (map objects and Csac units). A Csac unit spawned after load therefore runs its
message 6 before the Captain's in the port, but after it in retail. Today two things differ:

- what the unit reads of the Captain: the port gives it last frame's position, retail gives it this
  frame's tick;
- on the shared primary stream of todo 246, which values the two receive.

Todo 246 needs this fixed first.

## Evidence

- C: `gAllocAndLinkEntity` (`func_8004D3FC`) appends every new entity to `D_8009FA40`
  (`gAppendEntityToList.c`). `gCullActiveEntitiesSolo` builds `D_800A8F90` in chain order and
  `gBroadcastEntityMessage` (`gBroadcastEntityMessage.c:47-53`, `gRunSoloSessionFrame.c:180`) walks it
  in that order. The Captain is spawned at load from its `Cact` request (`func_800357C0` message 2,
  `gInitStrategicDrone`), so it precedes every unit a Csac spawner creates later
  (`gRunSoloSessionFrame.c:210`).
- Disc: CONFT Cact 287 (`0x18AA98`) has flags `0x92348`. Bit 3 keeps it in `D_800A8F90` every frame
  (`gCullActiveEntitiesSolo.c:142`). In CONFT, HK, JOKE, SLIM and OVMP, no draw-bearing entity request
  follows the selected Captain record: what follows is gated-out type-0x25 copies, Csac spawners,
  definition records 0x57..0x5E and the JOKE/SLIM lift 249.
- Port: `LevelScene.BroadcastMessage6` (`src/FutureCop.View/LevelScene.cs:1672-1681`) walks
  `EntityWorld`, then the whole `LiveObjectRegistry`, then `_skyCaptain.Advance`. The legacy
  `AdvanceSkyCaptain` (`:1575-1598`) ticks the Captain before the registry walk.
- Port: army units search a Captain view (`LevelSceneArmy.cs` `SyncArmySkyCaptainCandidate`). It is
  synced in `UpdatePlayerTargets` before message 6 (`LevelScene.cs:1402`), so it still holds the
  previous frame's drone position and `+0x5C` centre while the units tick.
- Draw probe (expert attempt on todo 246, base `7a26694`): with one shared stream, Captain draws and
  Csac-unit draws fall in the same message-6 frame in `SkyCaptainUnitCountTests` (frames 1137, 1740),
  `ArmyFireSoundTests` (258, 389, 455) and `EntityScriptScoringTests` (3, 109), with the units first.
  A verified, reverted fix fixed that order: `LiveObjectRegistry` keeps an append ordinal per slot; the
  scene stores `NextOrdinal` when the Captain spawns, and `BroadcastMessage(6, dt, 0, ordinal, tick)`
  runs the Captain before the first entry registered at or after that ordinal.

## Task

Tick the Captain at its `D_8009FA40` chain position on both frame drivers: after the registry entries
placed before its spawn, before every entry registered later. Make the units that tick after it in the
same frame read the Captain state of this frame's tick: refresh the army Captain view after the tick,
or read it live. Keep `EntityWorld` before the registry as it is, and label that as the remaining
storage-split deviation.

## Acceptance

- A production-path regression on CONFT spawns a Csac unit at runtime, through the spawner. In a frame
  where the Captain moves, the unit's message 6 reads the Captain position and `+0x5C` centre written
  by that frame's Captain tick. The test fails with the Captain ticked after the registry walk.
- A second regression shows the call order inside one message 6: load-placed registry entries, then
  the Captain, then the runtime-spawned unit. It fails with the old order.
- The full retail suite stays green. Any changed expectation is attributed to the moved tick, with the
  C lines above.
