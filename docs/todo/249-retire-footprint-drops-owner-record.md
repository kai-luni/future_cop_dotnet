## Problem

When an entity retires with its footprint spawn, retail forwards a small record built from a type-2 owner
(a projectile) to every slot-type spawn. The port computes the owner but discards it and spawns with
`arg2 = 0`.

## Evidence

- C: `src/game/boot-frontend/gRetireEntityBase.c:107-133` (`func_8002A810`): it looks up the source unit
  (`gFindUnitById(unk8C & 0x3FFFFFFF)`); for a type-2 owner it fills `local` with `+0x49 = 2`,
  `+0x04/+0x08/+0x0C` = owner `+0x78/+0x7C/+0x80` and `+0x40` = owner `+0x1A`, and passes `&local` as
  `arg2` of `gSpawnEntitySlotTypes(..., (unk19 >> 3) & 0x1E, 2)`.
- `src/game/gameplay-ai/gSpawnEntitySlotTypes.c:80-101` (`func_8003B898`) forwards `arg2` to
  `gSpawnTypeAtOwner` (`func_800402DC`), which hands it to `gCreateModelNode` as `parent` and to
  `gSpawnObjectFromTable` (`func_8003E984`) as `arg3`. There it reaches `gBuildNodePlacement`
  (`gSpawnObjectFromTable.c:296`; record branch `gBuildNodePlacement.c:192-230`) and the object's init
  callback `func24(0, object, arg3, 0)` (`gSpawnObjectFromTable.c:383`).
- Port: `src/FutureCop.Game/EntityLifecycle.cs:299-307` computes `record` for a `DispatchType == 2` owner and
  passes it to `OnRetireFootprint`; `src/FutureCop.View/LevelScene.cs:638` discards it
  (`(entity, _, mask) => ...`), and `src/FutureCop.Game/MapObjectRegistry.cs:1828-1834` documents that the
  record block is not ported and passes `0`.
- Tests: `EntityLifecycleTests.cs:208,236` observe the owner only at the hook;
  `RetirementChainHookTests.cs:227` calls the overload without a record. C host:
  `tests/host/outpost-retirement/harness.c:59` declares `gSpawnEntitySlotTypes` with the record argument.

## Task

Build the retail record from the type-2 owner and pass it through `SpawnEntitySlotTypes` and
`TrySpawnAtOwner` to the placement and init consumers. Leave the mask and mode unchanged.

## Acceptance

- A production retire of an entity killed by a type-2 owner delivers a record whose `+0x49`, position words
  and `+0x40` equal the owner fields; a non-type-2 or missing owner delivers none.
- Regression fails when the hook discards the record again; full retail suite green.

## Open

- Which spawned handlers read the record in `func24` is not enumerated; the visible effect is unmeasured.
