Status: OPEN — pkg 1227 delivered (ProfileCardAdapter.cs memory-card directory slot lookup with 114 lines of tests; task/1227-340b b1e540f, merge c8085fd); the Acceptance items not named above stay open.

## Status (pkg 1227)

Delivered on `task/1227-340b` (commit `b1e540f`, merge `c8085fd`): `ProfileCardAdapter.cs` —
memory-card directory slot lookup (`gFindCardFileSlot.c:45-67`, `func_80020C90`), 114 lines of
tests.

Residual: the port has no save-profile UI/writer (`gSaveSelectedProfileToCard` path), so the adapter
is not reachable from a production save flow yet. Any Task or Acceptance item not named above stays
open.

## Problem

The save/profile path lacks retail's memory-card directory slot scan. Name entry and profile-image glyph encoding are owned by todo 322; this entry covers only the card directory boundary.

## Evidence

- Audit base: `8e01ee034052e67ad08fae648d2911ea24845d9c`. `func_80020C90|gFindCardFileSlot` returns no managed matches. Todo 322 Open already records that save-to-card and profile consumers are not ported.
- Retail: `src/game/platform/gFindCardFileSlot.c:45-67` checks card usability, parses the directory, scans 16 state-1 entries and returns the first case-sensitive name match or zero (also a valid slot index). Callers identified in the source comments are the card read, write and profile-transfer UI paths.
- C test: `tests/host/leaf_queue_r8_harness.c:860`, `test_80020C90`, including unusable card, directory state/order, miss and slot-zero cases. Existing `NameEntryGlyphs` is unrelated to card directory lookup.

## Task

Implement this lookup at the save/card adapter boundary and connect it to the profile save path coordinated with todo 322. Preserve directory parse order, state filtering, case-sensitive comparison, first-match behavior and the slot-zero/miss ambiguity. Share the adapter with todo 322's profile encoder work; keep name-grid editing, glyph encoding and other todo-322 consumers out of scope.

## Acceptance

- Transfer the cited round-8 QEMU cases to the managed production path, preserving the original inputs, state transitions, ordering, signed arithmetic and boundary/negative cases. Expectations derived from the C must identify that evidence; do not bless the current port output as a golden.
- Prove each new regression by disabling or mutating the implementing arm, rebuilding to RED, then restoring byte-identically and rebuilding GREEN. Run the applicable full Retail Assets/Gpu suites at the delivery SHA and report Passed/Failed/Skipped; asset-free CI is separate.
- Keep external hardware callees as explicit adapters. Do not claim native PS1 hardware parity from recording stand-ins, and do not replace the production path with a test-only model.

## Attempt 1 evidence (pkg 1230; still open)

At base `c3804359649309bfbf7005b15a18ded4a6fb616d`, the requested acceptance needs clarification before implementation. `gFindCardFileSlot.c:51-67` searches for an existing state-1 **filename**, not a free slot; slot zero and a miss both return zero. `gQueueCardFileWrite.c:85-95` calls that lookup first and calls the distinct `gFindFreeCardBlockRun.c:35-72` on a miss. The real directory parser reserves slot 0 as state 1 and parses 15 frames for slots 1–15 (`gParseCardDirectory.c:69-115`); checksum failure sets the type to 0x53 and uses the occupied fallback, rather than rejecting the entire directory. The brief's occupied slots 0 and 2 / first free slot 1 scenario therefore belongs to the free-block allocator, not the filename lookup. A missing or truncated managed frame buffer can still be rejected at the managed hardware boundary; blanket rejection of a checksum-invalid entry would differ from retail.

The adapter has no production `IProfileCardDevice` implementation or caller at this base; the hub's Save row is unimplemented. The original save path builds and checksums a full profile image before queueing a transfer (`gSaveSelectedProfileToCard.c:103-175`), so no card writer or profile record was invented. Reference checkout `b0b3084dbdc67f316ce746b6da90429d120397e7`: QEMU `leaf_res_r4` 158/158, `leaf_queue_r8` 425/425 (including 18 `func_80020C90` and 10 `func_800822CC` checks), `leaf_hw_free_a` 374/374 (including 8 `func_80020E68` checks); all exit 0. These C harness fixtures do not establish managed production reach. Focused retail baseline `ProfileCardAdapterTests|NameEntrySessionTests|CodeDisplayScreenProductionTests`: 33 passed, 0 failed, 0 skipped, exit 0.

No implementation or mutation proof was performed. Clarify the intended allocation acceptance and the production card backend with the lead. Full retail/asset-free suites and Kai's save/load gameplay check remain pending for an eventual implementation.
