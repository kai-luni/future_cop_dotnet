Status: OPEN — pkg 1227 delivered (ProfileCardAdapter.cs memory-card directory slot lookup with 114 lines of tests; pkg 1227; task/1227-340b b1e540f, merge c8085fd); the Acceptance items not named above stay open.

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
