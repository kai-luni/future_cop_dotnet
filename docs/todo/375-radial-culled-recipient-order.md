Status: OPEN — radial player delivery and player-lob deferred timing are implemented, but culled-table ordering and capacity parity remain unproven and are not implemented.

## Problem

The port's world-level radial pass now reaches players, but its recipient sequence is not the single culled entity table used by retail. This can change which receivers get message 9 and the order of script and hit side effects.

## Evidence

- `gCullActiveEntitiesSolo.c:113-118,142-143,169-181` and `gCullActiveEntitiesSplit.c` walk the world chain and construct a capacity-limited active table; `gApplyRadialContactDamage.c:185-240` walks that table in order.
- `EntityWorld.CullActive` walks `_units`, which excludes the player and companion. `RadialContactDamage.ApplyWorld` walks `world.Active`, then `RadialPlayerSlots`, then `ExtraRadialRecipients`. Players therefore run after every regular active unit instead of their real chain position; the separate player walk also does not reproduce the table's distance, capacity and snapshot admission. Player companions receive message 9 as a no-op (`gHandleCompanionMessage.c`), but their table membership and ordering can affect capacity.
- `BaseEntityShotQueryTests.SchedulerFiredEnemyLobDamagesPlayerAtCOracleFalloff` proves one scheduler-fired M3A lob reaches the player for the QEMU-derived falloff 116. It does not prove split-screen admission, capacity, or receiver ordering. No shipped effect from the ordering gap has yet been demonstrated.

## Task

Trace solo and split culling through each production radial caller, including player, companion and strategic drone positions in the actual entity chain. Preserve the retail snapshot, membership, capacity and callback order without duplicate delivery or invented records.

## Acceptance

- Demonstrate producer/cull/consumer reach with real mission fixtures and C/disc-derived order and boundary expectations for solo and split, including relevant active-table capacity and flags.
- Mutation-prove each new production decision: forced rebuild RED, byte-identical restoration, forced rebuild GREEN; run the applicable Retail suite and separate asset-free CI.
- Identify any visible effect and obtain the appropriate gameplay check; do not infer it solely from a synthetic listener.
