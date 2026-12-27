Status: PARTIAL — the directory lookup is delivered (pkg 1227) and reached from the hub Save row (pkg 1230, todo 322). Asset-free CI and Kai's save/load check stay open.

## Status (pkg 1230)

- Lookup at the shared adapter boundary: COMPLETED (pkg 1227), unchanged.
- Connected to the profile save path: COMPLETED with todo 322. `ProfileSaveSystem` calls
  `FindCardFileSlot` when a card becomes ready and through `QueueCardFileRead`/`QueueCardFileWrite`; the
  directory frames come from the ported card manager, which reads them from the card.
- Production `IProfileCardDevice`: COMPLETED, `MemoryCardManager`. The BIOS below it is the explicit
  `IMemoryCardBios`; its host implementation `MemoryCardImage` is a stand-in, not hardware parity.
- `gFindFreeCardBlockRun`, `gBuildCardFileDirectoryFrame`, `gReadCardSlotState`: ported with the save.
- Transferred round-8 cases: COMPLETED (`ProfileCardAdapterTests`).
- Asset-free CI on GitHub and Kai's save/load check: open.

The attempt notes below describe earlier bases, before a production caller existed.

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

## Attempt 2 evidence (pkg 1230; adapter parity verified, production reach OPEN)

At base `17a5de38b98870f7274b8485625debe481a47fff` the withdrawn attempt-1 examples were not used.
`gFindCardFileSlot.c` and `gParseCardDirectory.c` were re-verified at reference checkout
`b0b3084dbdc67f316ce746b6da90429d120397e7` line by line against `ProfileCardAdapter.cs`: the
usability gate (`IsCardResultUsable(1)` before any parse), the slot-0 reservation, the 15-frame parse
with the XOR-127 checksum that overwrites the type with 0x53 on mismatch, the 0xA0/0xA1/0xA3 free
state 2, the 0x51 twenty-byte filename copy, the fallback label, the state-1-only scan in slot order,
the case-sensitive NUL-terminated comparison, the first-match return and the slot-zero/miss zero
ambiguity all match. `gFindFreeCardBlockRun` was not implemented as this TODO.

The cited `leaf_queue_r8_harness.c:860` `test_80020C90` cases are transferred in
`ProfileCardAdapterTests.cs` through the real parser (the harness stubs the parser, so its synthetic
slot-0/state-2 names cannot survive it; the managed tests produce the equivalent observable sequence
from real frames): unusable card (no parse — `DirectoryReads` stays while `Checks` grows), parse
order (usability check gates the directory read), state filtering (a 0xA0 frame holding the wanted
name is skipped), first state-1 match (slot 9 before slot 15), last-slot search, miss, case-sensitive
miss and the slot-zero ambiguity (a slot-0 label match and a miss both return 0).

Production reach remains absent: a source census over `src/` and `tools/` finds no production
`IProfileCardDevice` implementation, no `ProfileCardAdapter`/`FindCardFileSlot` caller outside the
adapter itself, and the hub Save row is unimplemented. No card backend or profile writer was
fabricated; the smallest remaining seam is a production `IProfileCardDevice` plus the save/profile
flow of TODO 322.

Worker-reported mutation proof (not Nova-reproduced; forced `--no-incremental` rebuilds): baseline
`ProfileCardAdapter.cs` sha256 `326b253babfe4f68eee03b3cb35318f4aaa7267fb5dbbf48ce90cd258cde38f7`;
mutating the lookup arm `_state[i] == 1` to `_state[i] == 0` (sha256
`f5a439a8a6136b9caf63a2025103863a3826fe824c5b345664abef7d6fedf143`) turned `ProfileCardAdapterTests`
RED (4 failed, 1 passed — the encoder test does not use the lookup); restoring byte-identically
(sha256 back to `326b253b…38f7`) and force-rebuilding turned it GREEN (5 passed, 0 failed, 0
skipped).

Worker-reported original QEMU at `b0b3084` (not Nova-reproduced): `leaf_queue_r8` 21/21 functions,
425 checks, exit 0 (including `func_80020C90` 18 checks and `func_800822CC` 10); `leaf_res_r4` 5/5,
158 checks, exit 0; `leaf_hw_free_a` 25/25, 374 checks, exit 0.

Suite verification (Nova independently observed serial forced-build Retail runs, replacing the
earlier erroneous worker nine-failure baseline claim):
- Base `17a5de38b98870f7274b8485625debe481a47fff`: Assets 6399 passed / 0 failed / 0 skipped,
  GPU 179 passed / 0 failed / 0 skipped; all build and test exits 0
  (`/home/kai-luni/.hermes/cache/scratch/pkg-next/full-17a5de3-baseline.log`).
- Delivery `ef03403b5b021911c410d52db52b7d8d83bb09d9`: Assets 6415 passed / 0 failed / 0 skipped,
  GPU 179 passed / 0 failed / 0 skipped, focused 61 passed / 0 failed / 0 skipped; all build and
  test exits 0 (`/home/kai-luni/.hermes/cache/scratch/pkg-next/full-ef03403-delivery.log`).

Bounded expert correction increment (`70fabdf3199cfeb93d56da5b932100c67633b903` on
`task/1230-360-expert-fix`; TODO 340 remains OPEN/BLOCKED with no `ProfileCardAdapter.cs` or
card-backend changes): serial forced-build Retail Assets 6416 passed / 0 failed / 0 skipped, GPU
179 passed / 0 failed / 0 skipped, focused 62 passed / 0 failed / 0 skipped, all exits 0.
Asset-free CI, production `IProfileCardDevice`/save-flow reach, and Kai's save/load gameplay check
remain open.
