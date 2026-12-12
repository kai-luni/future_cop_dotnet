## Problem

Immediate periodic emitters retain the row marker but lose the low byte of the selected spawn cell. This is a state discrepancy, not a claim about a visible particle change. The row **is** arg4; do not introduce a separate selector.

## Evidence

- C: `src/game/gameplay-ai/gSpawnObjectFromTable.c:286,348-350` (func_8003E984) selects `[arg4][type]`, applies the attributes and then sets bit 1 for row 1. `src/game/gameplay-ai/gApplySpawnTypeFlags.c:4-11,38-44` (func_8003B3F8) masks the column to eight bits and ORs the cell's first byte into object +0x10 only for a present record.
- `tests/host/leaf_hundred_a_test.sh`, `leaf_hundred_a_harness.c:552-563` (@leaf 8003B3F8) distinguishes row mismatch, low-byte OR and replacement.
- Port: `src/FutureCop.Game/SpawnTableFactory.cs:180-196,240-248,282-298` reads cell flags for admission but only ORs 2 for row 1 on the allocated emitter. Compare the deferred flags in `src/FutureCop.Game/MapObjectRegistry.cs:2137-2146`.
- `git grep -nE '8003B3F8|gApplySpawnTypeFlags|Flags10' -- tests` is empty. `PeriodicParticleEmitterTests.cs:374` supplies a factory fixture; `SpawnCycleFlagTests.cs:51` checks the grid, not the created emitter byte. PR #62 changes owner handling in this factory; reconcile that change without altering it.

## Task

Merge the selected cell's low byte into the newly allocated kind-0x5E emitter before the row marker. Keep admission, allocation and deferred scheduling unchanged. Preserve existing bits and the original symbol mapping.

## Acceptance

- Transfer the leaf vectors: column 0x1FF selects 255, a record only in the other row leaves 0x15 alone, and a present cell with 0x998877A2 yields 0xB7 without changing adjacent bytes. Distinguish the C grid word from the port's narrower cell representation.
- Drive `SpawnTypeAtOwner` with an authored valid emitter in range and cell byte 0x01 (immediate path). Starting from cleared flags, inspect the returned emitter: row 0 yields 1, row 1 yields 3. Missing records still create nothing. Dropping the merge or losing the row marker must fail.
