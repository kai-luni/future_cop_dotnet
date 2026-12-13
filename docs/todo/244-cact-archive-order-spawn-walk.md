## Problem

The scene load spawns the `Cact` actors in two passes: all linked props (kinds 6, 8, 30, 33, 36)
first, then all animated type-11 actors. Retail's `gLoadActorChunk` (func_8004D6D4) walks the mis
record list once, in archive order, and spawns each record as it reaches it. Wherever an animated
type-11 record precedes a linked-prop record in the archive, the port therefore assigns different
runtime ids, appends the entities to `D_8009FA40` in a different order, and - because both handlers
share the mission's random generator - delivers message 6 in a different order.

## Evidence

- Original: `gLoadActorChunk.c:157-164` is one record - it resolves the resource type
  (`gGetEntityHandlerForType`, func_8002AE54), then `gSpawnQueuedEntityAndGetId(defp)`
  (`gSpawnQueuedEntityAndGetId` func_8004D4D4) spawns that record alone. The walk over the records is
  the chunk-list loop of func_80024EC8 (`asm/us/main.s:25324-25661`), which calls it once per chunk in
  list order; there is no second pass over the archive and no per-kind ordering.
- Runtime id: `gSpawnQueuedEntity` (`gSpawnQueuedEntity.c:57`) assigns `entity->id =
  ++gEntityIdCounter` (D_8009F7A0) as each record spawns, and appends it to D_8009FA40 at `:59`, so id
  order equals archive order.
- Original message-6 order: `gRunSessionFrame.c:228` runs `gBroadcastEntityMessage(6, gFrameDelta, 0)`
  over that list, so the shared random generator (`func_80019668`) is drawn in list order by the prop
  ticks (the type-6 search timer and the type-11 actors' handlers).
- Port, two passes in the scene load (`src/FutureCop.View/LevelScene.cs:863-888`):
  `CactLinkedPropLoader.LoadFromRecords` (kinds 6, 8, 30, 33, 36) runs first, then
  `CactType11Loader.LoadFromRecords` (animated type-11) - both before
  `ObjectRegistry.FinishLevelLoad()` at `:889`.
- Port id and list order come from `EntityWorld.Spawn` inside each loader
  (`src/FutureCop.Game/CactLinkedPropLoader.cs:366-396`, `src/FutureCop.Game/CactType11Entity.cs:195-207`),
  so the second pass appends after every linked prop regardless of archive position.
- Reviewer census (PR #67, reported, not re-run here): linked-prop records follow animated type-11
  records in CW/M2C (38), CW/M3B (1) and CW/OV (89). In the other missions the two passes still
  yield the archive's relative record order, so the relative order of their ids already matches;
  the absolute id values differ from retail anyway. That census decides how much shipped data the
  divergence touches; the deliverer should re-derive it from the archive rather than trust this line.

## Task

Replace the two passes with one archive-order walk: a single loop over the mission records that
dispatches each `Cact` record to its handler by type - the linked-prop kinds to
`CactLinkedPropLoader`'s per-record spawn, the animated type-11 records to
`CactType11Loader`'s - so each record is spawned, ided and appended as the archive reaches it, like
`gLoadActorChunk` inside the func_80024EC8 walk. Keep clip-less static signs on their existing path,
keep the map-occupancy queueing and the inline-load-script filter of both loaders, and do not change
either loader's per-record behaviour.

## Acceptance

- Loading CW/M2C (or another mission of the reviewer census) through the production scene load yields
  `EntityWorld` ids and list order equal to the archive order of the `Cact` records, verified against
  the record list of the same file - red while the two-pass order stands.
- A mission whose records interleave the other way (no type-11 record ahead of a linked prop) keeps
  its current ids, so the change is provably order-preserving there.
- The `CactLinkedPropEntity` and `CactType11Entity` populations are unchanged (same records, same
  count, same placements).
- Mutation: spawning the type-11 records in a second pass again turns the order regression red.
- Full retail Assets and Gpu suites green, 0 failed, 0 skipped.
