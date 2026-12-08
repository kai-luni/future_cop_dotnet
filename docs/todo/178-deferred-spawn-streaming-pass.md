## Problem

`gSpawnTypeAtOwner` parks a deferred spawn request instead of creating the object, and retail then
materialises or retires it from a per-tick proximity pass. The port parks the request and never
runs that pass, so every cell whose flags say `(flags & 5) == 4` produces a permanent no-op: the
object neither appears when a player walks close nor disappears when the player leaves.

## Evidence

- C: `src/game/gameplay-ai/gStreamDeferredSpawns.c:132` (`func_8003FF7C`) takes the ground anchor
  of view 0 and, when `gPlayerCount >= 2`, of view 1 (`:140-145`); for each `D_8009F30C` node it
  reads the cell from `gSpawnRecordMap[node->arg08][node->type]` (`:151`), frees a node whose
  instance id no longer matches (`:155-166`), measures the owner `+0x50` position (or the
  `+0x18` record's position when its flags carry 4, or the definition position) against the anchor
  and treats `gVectorLength3D <= 0x1FFFF` as in range (`:170-183`), then retires live nodes that
  left range (`:202-203`, `gRetireDeferredNodes` `func_8003FE90`) and builds dormant ones that
  entered it (`:206-207`, `gSpawnDeferredNode` `func_8003FE0C`). The per-tick caller is
  `src/game/boot-frontend/gRunEntityWorldTick.c:107`, guarded by a non-empty list.
- C host: `tests/host/leaf_follow_a_harness.c:740`, marker `@leaf 8003FE90`, pins the retire half
  (unlink across the seven buckets, then notify). `tests/host/leaf_hw_free_b_harness.c:1189`
  (`@leaf 8003FD74`) pins the producer that todo 174 delivered. There is **no** `@leaf 8003FF7C`
  and no `@leaf 8003FE0C` in `tests/host`, so the range test and the instantiate half must be
  taken from `gStreamDeferredSpawns.c` and `gSpawnDeferredNode.c` directly.
- Port: `src/FutureCop.Game/MapObjectRegistry.cs:1830` appends to `_deferredSpawnRequests`, exposed
  read-only at `:870`; the list is cleared at `:1300` and never walked for spawning. The port
  instead runs a single first pass at the request
  (`SpawnAtOwnerOutcome.Streamed`, `src/FutureCop.Game/SpawnTableFactory.cs:21`), and the class
  comment states the omission literally: "the later despawn and respawn of a live node whose owner
  leaves and re-enters range are not modelled" (`SpawnTableFactory.cs:63`).
- Not a duplicate of the open PR #55 task 174: its abstract limits the change to the request order
  and says it "does not add a queue consumer or change the separate streaming path".

## Task

Add the streaming pass over the parked requests: per tick, resolve each request's cell, pick the
owner position (instance, else the flag-4 record position, else the definition position), compare
it against the view anchors with the `0x1FFFF` limit including the second anchor at two players,
retire live nodes that left range and instantiate dormant ones that entered it, and drop a node
whose instance id no longer matches. Keep the existing single first pass so the current call sites
keep working.

## Acceptance

- Port the `@leaf 8003FE90` retire vectors and add the range cases derived from
  `gStreamDeferredSpawns.c:170-183`: in range at exactly `0x1FFFF`, out of range one unit beyond,
  second anchor rescuing a node the first rejected, and the stale-instance unlink.
- Drive it through the production scene tick: request a flag-4 cell, step once outside the range
  (no object), step again inside it (object created, `DeferredSpawnRequests` still lists the node),
  then step out again (object retired, node unlinked). The base fails the second and third step.
