## Status

IN_PROGRESS (task/1216-266): opcode dispatch and loaded-slot mutation are implemented and covered by `RpnsPathNodeBlockedTests`; the load timing criterion remains open.

## Open

The scene pre-scans and publishes all archive Cnet networks before the actor request walk. Retail `gParseStreamedModuleChunks.c:105-120` runs header scripts during parsing and queues completed assets; `gLoadQueuedAssets.c:103-149,191-215` publishes networks only after parsing when requests are drained. Inline load scripts may therefore see future or not-yet-drained slots in the port. Exact queue timing, Cnet load gates and dependent mover resolution remain to be implemented and tested before closure.

## Problem

Opcode 59 consumes three operands but never updates the path node consulted by rail movement. This is a latent interpreter difference; no shipped mission symptom is claimed.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c` (`func_80069D68`), 392-394 dispatch `gSetPathNodeBlocked(c,b,a)` without pushing. Lines 178-194 pop operands; 408-415 implement push and return.
- PS1 `src/game/boot-frontend/gSetPathNodeBlocked.c:34-60` selects by load slot (`src/game/memory-resources/gLoadPathNodePositions.c:97-99`). `tests/host/leaf_more_harness.c:894-909` (`@leaf 8004F0F0`) covers bit preservation and bounds. Port `LevelScene.cs:769` loads networks; `src/FutureCop.Game/CsacUnitSpawner.cs:1047-1053` indexes by resource ID. `RailPathMover.cs:355-359,752` already changes and reads the blocked bit via mover commands, not this script route.
- At base `641a7172`, port `src/FutureCop.View/LevelScene.cs:706,1292-1300` ran entity scripts through `src/FutureCop.Game/RpnsScriptVm.cs:266,287-305`; operands were popped before dispatch and opcode 59 fell through without pushing. `RpnsPathNodeBlockedTests` now exercises the bound scene VM and live mover; the queue-timing gap above remains.
- `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:32,84` executes shared vectors. `git grep -niE '8181813b00' -- tests/golden/rpns-purchase.vectors` returns no matches for these encodings. This does not exclude other bytecode. The C probes below used the port's `tests/host/rpns-purchase/harness.c:158-184` with the original interpreter under QEMU, not a standalone VM leaf.

## Task

Resolve the retail load slot to the live network, not an assumed equal resource ID. Set bit 1 for mode 1 and clear it for mode 0 on the selected entry. Preserve all other bits.

## Acceptance

- `8181813b00` returns the untouched stack sentinel 1 under C; `harness.c:85` stubs the side effect, so return alone is insufficient. Transfer the real leaf cases with distinct slot and resource ID: 0xa5 becomes 0xa7 then 0xa5 on clear; modes 2 and 0x100 and invalid slots do nothing.
- Drive the VM after loading the network and show that the mover reads the changed node, not a copied flag. Verify unrelated nodes remain untouched.
- Exercise the production interpreter, not a helper in isolation. Restoring the default fall-through must fail the regression.
