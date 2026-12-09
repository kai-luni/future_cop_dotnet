## Problem

`gPrependSpawnNodeByKind` (`func_8003B44C`) is the last step of the deferred-spawn tick: every live
node of `D_8009F314` is prepended into one of the seven `D_800A1070` lists, chosen by the node's
definition kind (0x5D→0, 0x59→1, 0x5C→2, 0x5E→3, 0x5A→4, 0x57→5, 0x58→6), with the caller's index
as the fallback for an unrecognised kind. The port has both halves
(`DeferredSpawnStreaming.BucketForKind` and `PrependSpawnNodeByKind`,
`src/FutureCop.Game/DeferredSpawnStreaming.cs:160-192`) and wires them into
`MapObjectRegistry.DrainPendingSpawns` (`src/FutureCop.Game/MapObjectRegistry.cs:2037-2046`). Tests
already cover several known kinds through streaming, but do not pin the full mapping or an
unrecognized definition kind falling back to the caller's index.

## Evidence

- C: `src/game/boot-frontend/gPrependSpawnNodeByKind.c:38-52`: `node->next = 0` first, then the
  seven-case switch, then `node->next = gListHeads[index]; gListHeads[index] = node;`.
- C host: `tests/host/leaf_final_harness.c:166-190`, marker `@leaf 8003B44C`, run by
  `tests/host/leaf_final_test.sh` (unit list contains `8003B44C`). Pinned: each of the seven kinds
  links to the old head of its own list and only that head changes; an unknown kind with
  `index 6` falls back to head 6 and keeps the older order; prepending to an empty list clears the
  node's stale link.
- Port gap: `git grep -nE '8003B44C|PrependSpawnNodeByKind|BucketForKind' -- tests` prints nothing
  and exits 1. `tests/FutureCop.Assets.Tests/DeferredSpawnStreamingTests.cs:145-180,238-245,282-289,348-358`
  already checks which buckets known kinds enter through streaming. The direct retirement vectors
  at `:79-121` prefill bucket heads. Neither set tests prepending ahead of an occupied bucket, a
  caller-supplied fallback for unknown kinds, or same-bucket order preservation.
- Note for the implementer: the port throws `ArgumentException` when the bucket array is not
  `BucketCount` long (`DeferredSpawnStreaming.cs:183-184`) and returns early on a null node; neither
  is in the C, which performs no bounds check and dereferences unconditionally. The test must not
  turn those guards into parity claims.

## Task

Transfer the occupied-list, fallback and stale-link cases from the harness, citing `@leaf 8003B44C`,
`tests/host/leaf_final_test.sh` and `gPrependSpawnNodeByKind.c:38-52`. Keep the existing retail
streaming test as the production-path check; do not add a second end-to-end assertion for the
same `0x5E` → 3 route.

## Acceptance

- When the caller supplies a different fallback index, a known kind still prepends to its own
  occupied bucket, links to the old head, and leaves the other heads untouched. Use all seven
  pairs from the C harness to pin this behavior.
- An unrecognized kind with `fallbackIndex = 6` becomes the new head of bucket 6 without losing or
  reordering the two older nodes. For an empty destination, an incoming stale `Next` is cleared.
- Mutating prepend to overwrite the old head or replacing the unknown-kind fallback with
  hard-coded bucket 0 fails. The existing production test still drains `0x5E` into bucket 3.
