## Problem

An RPNS script can reach the right entity and still read -1 instead of its health, group or team. The transport delivers message 12, but the shared receiver treats it as an unknown message.

## Evidence

- PS1 `b0b3084`, `src/game/gameplay-ai/gInterpretEntityScript.c:372-378` dispatches opcode 47. `src/game/gameplay-ai/gHandleType11EntityMessages.c:91-98` falls back to `src/game/gameplay-ai/gEntityBaseHandler.c:101-102`, which calls `gQueryBaseEntityField` (`func_8002AB8C`). `src/game/gameplay-ai/gQueryBaseEntityField.c:61-64,86-94` reads signed +0x1C and unsigned +0x17/+0x18 for selectors 0/7/8.
- `tests/host/leaf_fewmore_b_harness.c:54-76`, `test_entity_query`, `@leaf 8002AB8C`: -312, 250 and 131, respectively; selector 9 returns zero. `src/game/boot-frontend/gInitEntityBase.c:118-130` seeds the fields; `src/game/boot-frontend/gDispatchQueuedEntityCommands.c:142-150` updates them.
- Port `5dcd5de`, `src/FutureCop.Game/RpnsScriptVm.cs:481-485` and `src/FutureCop.View/LevelScene.cs:1286-1294` already route the query. `src/FutureCop.Game/CactType11Entity.cs:154-167` delegates to `LiveEntity.BaseHandler`; `src/FutureCop.Game/EntityLifecycle.cs:139-151,237-249` has the fields but no case 12.
- `git grep -inE 'gQueryBaseEntityField|8002AB8C' -- tests` finds only the return-zero stub in `tests/host/outpost-retirement/harness.c:93`. `tests/FutureCop.Assets.Tests/RpnsOp47MessageQueryTests.cs:29-55,185-208` supplies answers from QueryProbe. That proves routing, not these reads.

## Task

Implement the three header reads and the unsupported-selector zero result in the base message-12 handler. Seed the live type-11 bytes at load: `src/FutureCop.Game/CactType11Entity.cs:34-40,115-119` currently stores separate read-only Team and Group values. Preserve class overrides such as `src/FutureCop.Game/CactClassFiveEntity.cs:597-601` and the -1 default for unknown messages. Leave selectors 1-5 and opcode routing unchanged.

## Acceptance

- Transfer the four host cases above to a concrete base-delegating receiver; verify no field changes. Keep selectors 1-5 outside this slice.
- Use PA/CONFT.MIS (5,013,504 bytes), type-11 actor 245 as in `tests/FutureCop.Assets.Tests/AnimatedType11ActorTests.cs:65-99`. Check initial reads against the record, move the walker close and confirm active membership. Feed 0x41/0x42/0x43 with byte values 73/250/131 through `src/FutureCop.Game/PurchasePadSystem.cs:1427-1440,1516-1525,1593-1600`; verify consumption. Run the scene's entity script with self and tag 245, checking the first match and branching on updated values. Keep the negative health vector separate: command arguments are bytes.
- Run the C suite and managed regressions. Restoring the message-12 fall-through must fail; restore the fix byte-for-byte, rebuild and pass.

## Status (2026-12-24, pkg/1228)

Open — the message-12 slice was delivered in `b626f95` (selector 0/7/8 reads, unsupported-selector
zero result, type-11 seeding; host cases transferred, mutations red and restored byte-identically,
full retail green), but the entry stays open for two residuals found by the independent final
review: (1) selectors 1-5 still answer -1 (their pre-slice value) and are tracked nowhere else;
(2) `Team18`/`Group17` are seeded only for type-11 entities and mounted children with their
carriers, so other base-delegating receivers (for example an ordinary `SpawnedCsacUnit`) answer 0
for selectors 7/8 instead of their real group/team. The reviewer's scan of the shipped scripts
found only selector 0 in use, so both residuals are latent. Next step: seed the bytes for the
remaining receivers and decide selectors 1-5 from the C.
