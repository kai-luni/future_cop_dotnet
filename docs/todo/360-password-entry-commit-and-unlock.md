Status: PARTIAL — the FrontEnd password logic and playable `MenuFlow` input, render and sound wiring are delivered; `GameClock` advancement was already present and is tested. The profile-detail code display was delivered with TODO 322. Asset-free CI and Kai's desktop/TV visual and gameplay checks remain open.

## Problem

The port can pack and draw the current progress code, but the password screen has no letter entry, prompts, status text, commit or unlock behaviour. Pressing Enter changes nothing, so the save-code screen is display-only.

## Evidence

- Port: `src/FutureCop.Game/PrecinctAssaultFrontEnd.cs:231-265` registers the Password row, packs the current progress code and draws only the heading, caption and current code. Its comments record that the letter row, prompts and commit are not ported.
- Retail: `gUpdatePasswordScreen.c:127-134` is the state-0 commit path: `func_8007EA78` validates the ten letters, a zero low byte sets status text `0x3AAC` and sound `0x4C`, otherwise sound `0x4D` plays and the panel pops. `:136-178` edits the cursor/letter with sound `0x46`/`0x47`; `:179-226` draws the status text, prompts, current code and highlighted ten-letter row.
- Retail validation/unlock: `gApplyPasswordUnlocks.c:44-68` decodes `gPasswordBuffer`, checks the checksums and mutates session/unlock state. The profile-detail caller is `gDrawProfileDetailScreen.c:376-378`, which draws the code when the save-profile image carries a code; that caller depends on the unported card transfer tracked by TODO 340.
- The delivered decoder itself is complete for its verified caller; this entry excludes `gDecodeCodeDisplay` and the packer already covered by the pkg-1229 delivery.
- Not yet pinned: the exact input mapping into states 1-4, the complete checksum semantics beyond the C comments, and the profile-detail reachability once card transfer lands.

## Task

Pin the password input states and commit checksum, then port letter entry, cursor/highlight, prompts, status text, sounds, commit and `gApplyPasswordUnlocks` on the production Password row. Leave the profile-detail caller blocked on TODO 340 until card transfer provides its save-profile image.

## Acceptance

- Production-path evidence from the real Password menu through valid and invalid ten-letter codes, with exact status text, sound, checksum result and session/unlock writes.
- The existing decoder and packer remain unchanged and their pkg-1229 tests stay green.
- Regression tests with mutation proof for entry, cursor wrap, invalid checksum and successful commit; restore byte-identically and force a clean rebuild.
- Kai's visual/gameplay check on desktop and, when available, TV.

## Attempt 1 evidence (pkg 1230; still open)

At base `c3804359649309bfbf7005b15a18ded4a6fb616d`, the delegated brief asks for 15 name characters on the player-setup name grid, a decoded `COMMANDER`, exactly one card save and unlock bits `0x2B` on that name commit. That is incompatible with the retail paths: `gHandleNameEntryGrid.c:94-103` decodes **eight** name cells to the selected player's name table and clears that player's edit flag; it neither saves nor applies password unlocks. `COMMANDER` has nine characters. The separate profile-slot widget does decode eight cells and save (`gHandleProfileSlotWidget.c:199-210`); the separate password screen validates a **ten**-character buffer and pops on success (`gUpdatePasswordScreen.c:127-134`, `gApplyPasswordUnlocks.c:112-140,210-265`). Its writes target session words, flags, progress and mission records, not a single 0x2B unlock mask. `MenuFlow` at this base has no `CommitNameEdit` method: it dispatches to `HandleNameEntryGrid`. `ProfileCardAdapter` has no `Save` method and no production device caller.

Reference checkout `b0b3084dbdc67f316ce746b6da90429d120397e7`: QEMU `leaf_res_r4` 158/158 and `leaf_gameplay` 565/565 (including 59 `func_8007EA78` checks), both exit 0. The latter uses synthetic alphabets and callers; it does not establish managed production reach. Focused retail baseline `ProfileCardAdapterTests|NameEntrySessionTests|CodeDisplayScreenProductionTests`: 33 passed, 0 failed, 0 skipped, exit 0. The current password entry remains display-only.

No implementation or mutation proof was performed; ask the lead to reconcile the brief with the separate retail password and profile-save paths before proceeding. Full retail/asset-free suites and Kai's desktop/TV visual and gameplay checks remain pending for an eventual implementation.

## Attempt 2 evidence (pkg 1230; FrontEnd path delivered, host residual open)

At base `17a5de38b98870f7274b8485625debe481a47fff`, using the actual board contract (the separate
ten-letter Password screen, not the eight-cell name grid and not `ProfileCardAdapter.Save`):

- Input states pinned from the retail binary, not the decompiled C's label order: `jtbl_800121A4`
  (asm/us/main.s:2697-2703) maps dispatcher actions 0..5 to arms 0x8007F370 (draw), 0x8007F318
  (cursor++, wrap 10 to 0, sound 0x47), 0x8007F340 (cursor--, wrap below 0 to 9, sound 0x47),
  0x8007F250 (commit), 0x8007F28C (letter down, wrap 0 to 0x19, sound 0x46) and 0x8007F2D0 (letter
  up, wrap 0x1A to 0, sound 0x46); `sltiu $a0, 6` returns immediately for states of 6 and above, and
  every edit arm clears D_8009F92A while the commit arm does not. Ported as
  `HandlePasswordScreenInput` + `DrawPasswordScreen`.
- `gApplyPasswordUnlocks.c` verified line by line against `ApplyPasswordUnlocks`: the alternating
  (j - i) & 0xF / & 7 decode with stop-on-miss, the nibble field map, the all-ten promotion
  (n5 = n2 + n1 - 20, n1 = n2 = 10), CLAMPN 8/10, the three modular checksums, the flag-gated session
  (+0x8C/+0x90/+0x94 inside the f2 gate) and menu-flag writes, the +0x1F/+0x20 mission-record writes
  over D_8009B72C = 3,7,10,15,6, the PA/CW list setup with max index min(progress, 7) and the unlock
  refresh order. The commit arm matches the binary: low byte zero sets status 0x3AAC and sound 0x4C,
  otherwise sound 0x4D and the panel pop.
- `gInitModeDependentState.c` verified against `InitPasswordMenu`/`SeedPasswordLetters`: armed flag,
  pack, the alternating table seed over the byte-exact SLUS tables D_8009C1AC "STCFGMBHRJDKLNQP" /
  D_8009C1BC "EIARUYOL", scalar cursor and status clear, and the 4-way mode byte. The
  `leaf_hw_free_a_harness.c:1014-1041` vector (synthetic alphabets "ACEGIKMOQSUWYBDF"/"HJLNPRTV",
  guard byte past the tenth letter) is transferred in `SeedMatchesTheOriginalHarnessVector`.
- The state-0 draw was verified against the func_8007F1F8 disassembly: status text with palette entry
  (0x11, 0x1F, 0x0A, 0x0A) at (0xA0, 0x82), the prompt pair on bit 9 of D_8009FA60, heading 0x3A98 /
  caption 0x3AB6, func_8007F128 code display, and the ten-letter row reading font+8 as the cell width
  and font+6 as the height (gRegisterFontBank.c maxima of glyph record bytes 2/3), per-glyph advance
  from the signed byte at glyph offset +8 (gMeasureTextExtent.c), highlight word D_8009F8F8[active
  player], quad (x, 100+height+2, width, 2, 10, shade+0x80) with shade from D_8009F3F8[(clock>>4)&7],
  colour 8 vs 0xF and round-toward-zero centring. `DrawQueuesPromptsAndDrawsTheHighlightedLetterRow`
  drives it over the real CW/FE.MIS font banks.
- `leaf_gameplay_harness.c:1638-1760` pw1/pw2/pw8 accepted vectors and pw3-pw7 rejected vectors are
  transferred in `PasswordEntryScreenTests.cs` through the real FrontEnd methods; where the harness
  stubs the list setup and unlock refresh, the test comments derive the expectations from the real
  ported callees (gSetupCrimeWarMissionList.c:54-58, gUpdateMainMenuUnlocks.c:48-61) instead.
- The delivered decoder/packer are unchanged (no diff to `CodeDisplayDecoder.cs` /
  `ProgressPasswordPacker.cs`) and their tests stay green.
- Production reach: `CodeDisplayProductionCallerTests` censuses `ApplyPasswordUnlocks(` and
  `HandlePasswordScreenInput(` to `PrecinctAssaultFrontEnd.cs` only. Direct
  `PrecinctAssaultFrontEnd` methods are not the real playable `MenuFlow` host path:
  `tools/FcMainMenu/MenuFlow.cs` still prints `"Not implemented: password entry"` on accept and does
  not wire password input dispatch, letter-row/highlight/prompt/status host rendering, password SE
  playback or `GameClock` updates. The profile-detail caller stays blocked on TODO 340's card
  transfer.
- Worker-reported mutation proofs (not Nova-reproduced; forced `--no-incremental` rebuilds; baseline
  `PrecinctAssaultFrontEnd.cs` sha256
  `eed2e6b8027c0fca2bada1dce7bebb0873f5a2f0a01c453f8b5aaad0d23a0f3b`): (A) letter wrap 0x1A to 0x1B
  (sha256 `018f5b8cbe5b8b12cf8a216242f2d14cdf3ec7b5bdde3fac8f76a2b10ec3b96c`) RED 1 failed /
  15 passed (`EditStatesStepLettersAndCursorWithRetailWraps`); (B) cursor wrap 10 to 11 (sha256
  `a18c981e7daaa638013e9756838a2d3932923454befdd34e3d575f73a346eacd`) RED 1/15 (same test); (C)
  first checksum `return 0` to `return 1` (sha256
  `4be55a7898644b8f686a6c8ef026c00c2b985568d44b0575d4a4a17681371b30`) RED 2/14
  (`InvalidCommitSetsStatusAndSoundWithoutSideEffects`, `HarnessRejectedVectorsReturnZeroWithoutSideEffects`
  pw7) — an invalid code is accepted; (D) commit `return 1` to `return 0` (sha256
  `71ccfb9e46663e882a8e84d5e381515d5c88a5dd0039e8fb7634e2fa56a6c3ad`) RED 5/11
  (`ValidCommitRoundTripsThePackedProgressAndPopsThePanel`, HarnessPw1/Pw2/Pw8). Each mutation was
  reverted to the byte-identical baseline (final sha256 `eed2e6b8…0f3b` matches) and the forced
  rebuild turned the focused set GREEN (61 passed, 0 failed, 0 skipped over
  PasswordEntryScreenTests|ProfileCardAdapterTests|CodeDisplay*|NameEntrySessionTests).
- Worker-reported original QEMU at `b0b3084` (not Nova-reproduced): `leaf_gameplay` 15/15 functions,
  565 checks, exit 0 (including `func_8007EA78` 59 checks); `leaf_hw_free_a` 25/25, 374 checks,
  exit 0 (including `func_8007E7A8` 14 checks); `leaf_queue_r8` 21/21, 425 checks, exit 0;
  `leaf_res_r4` 5/5, 158 checks, exit 0.
- Suite verification (Nova independently observed serial forced-build Retail runs, replacing the
  earlier erroneous worker nine-failure baseline claim):
  - Base `17a5de38b98870f7274b8485625debe481a47fff`: Assets 6399 passed / 0 failed / 0 skipped,
    GPU 179 passed / 0 failed / 0 skipped; all build and test exits 0
    (`/home/kai-luni/.hermes/cache/scratch/pkg-next/full-17a5de3-baseline.log`).
  - Delivery `ef03403b5b021911c410d52db52b7d8d83bb09d9`: Assets 6415 passed / 0 failed / 0 skipped,
    GPU 179 passed / 0 failed / 0 skipped, focused 61 passed / 0 failed / 0 skipped; all build and
    test exits 0 (`/home/kai-luni/.hermes/cache/scratch/pkg-next/full-ef03403-delivery.log`).

## Expert correction increment (bounded partial; `task/1230-360-expert-fix`, commit `70fabdf`)

- Per-frame render accumulation fix: `tools/FcMainMenu/MenuFlow.cs` (`MenuPanel.QueuedPrompts`,
  `MenuPanel.TextPaletteEntrySets`, `PasswordScreenFrame`, `DrainAppended`) now drains only the
  prompt and text-palette entries appended by each `FrontEnd.DrawPasswordScreen(text.Draw)` frame
  call into that frame's `MenuPanel`. `PrecinctAssaultFrontEnd.DrawPasswordScreen` itself is
  unchanged, preserving direct-call event-history semantics (`PasswordEntryScreenTests` lines
  424-456) and leaving unrelated producers (`PrecinctAssaultParityTests` / `HandleProfileListItem(0)`)
  intact.
- Regression and mutation proofs (`tests/FutureCop.Assets.Tests/CodeDisplayScreenProductionTests.cs`,
  `RepeatedPasswordPanelRenderStaysBoundedWithoutClearingPriorEventHistory`, driving the real
  `MenuFlow.Panel` password render seam repeatedly across clock phases and status transitions with
  prior `LevelSelect` prompts and a sentinel palette entry):
  - RED at unmodified `ef03403` (`tools/FcMainMenu/MenuFlow.cs` sha256
    `2c1565091d3767ef6273e418ab21dd2abe5f518d84c858d9c8c38e8ab8f786cb`): 1 failed / 0 passed, exit 1
    (leaked `(0x3AA2, 0), (0x10CC, 1)` onto `FrontEnd.QueuedPrompts`).
  - Fixed `tools/FcMainMenu/MenuFlow.cs` sha256
    `93b6e0fb25cd1c6a035418705ca3a6b094003611f8dd06219669df9d14934603`.
  - Targeted mutation A (omit `list.RemoveRange(start, count)` in `DrainAppended`; sha256
    `f7b0799a5ef045f7fc52df2e7567439a000de7715ee5b5bf6a7d57777669261f`, forced `--no-incremental`
    rebuild): RED 1 failed / 61 passed / 0 skipped, exit 1.
  - Targeted mutation B (replace `list.RemoveRange(start, count)` with `list.Clear()`; sha256
    `9ed78dda6bb5d6ef6c96c439d40941f28dff5168c86822922e3078bec200862f`, forced `--no-incremental`
    rebuild): RED 1 failed / 61 passed / 0 skipped, exit 1 (wiped prior unrelated `LevelSelect`
    prompts).
  - Byte-identical restore to `93b6e0fb25cd1c6a035418705ca3a6b094003611f8dd06219669df9d14934603` +
    forced `--no-incremental` rebuild: focused GREEN 62 passed / 0 failed / 0 skipped, exit 0;
    `tools/FcMainMenu/FcMainMenu.csproj` build 0 warnings / 0 errors, exit 0.
- Full serial Retail suites at `70fabdf3199cfeb93d56da5b932100c67633b903` (forced `--no-incremental`
  builds before `--no-build` tests, `FC_REQUIRE_RETAIL=1`):
  - `FutureCop.Assets.Tests`: build exit 0, test exit 0 — 6416 passed / 0 failed / 0 skipped.
  - `FutureCop.Gpu.Tests`: build exit 0, test exit 0 — 179 passed / 0 failed / 0 skipped.
- Open at `70fabdf` (historical): real playable `MenuFlow` password input dispatch, host rendering
  of the ten-letter row / highlight quad / prompts / status palette entry, password sound playback
  on the host mixer, `GameClock` advancement on front-end frames, the profile-detail/card-transfer
  caller, asset-free CI, and Kai's desktop/TV visual and gameplay checks.

## Host wiring increment (task/1230-360-fix)

`MenuFlow` dispatches the retail actions from the playable panel, forwards the recorded item-handler
sounds to the host mixer event in dispatcher order, renders the row, quad, status and both prompt
slots, and pops only after a successful commit. `AdvanceFrontEnd` already advances the clock by five
per frame (gFrameCallback.c:57-60); it was verified, not modified. `ProfileSaveSystem.Draw` has since
been delivered by TODO 322. No decoder, packer or rumble changes were made.

`PasswordHostTests` reaches the panel through `MenuFlow.HandleKey` and checks both cursor/letter
wraps and cue IDs (gUpdateAndDrawFrontEndMenu.c:236-304, jtbl_800121A4 at asm/us/main.s:2697-2703,
gUpdatePasswordScreen.c:127-178), both commits and the real unlock/list writes
(gApplyPasswordUnlocks.c:211-265, gSetupPrecinctAssaultMissionList.c:49-58), and status palette,
row and both prompt phases (gUpdatePasswordScreen.c:179-226, gDrawSlotStatusLine.c:37-60).
The full boot-panel flat-background SHA-256 `f2f1d3c2b334ccc458edba1059b22a48aa8867349ecd7941f25b2ddbd9dd1aa6`
is independently derived by interpreting SLUS_007.39's item draw and status-line pass with FE.MIS
fonts and rasterising their packets; the reference interpreter hooks queue and quad emission and
models VRAM, not a real GPU. The earlier pkg-1229 hashes remain checked for their original code layer.

The task brief's invalid/valid cue and pop wording conflicts with retail: the zero-result failure
sets `0x3AAC`, plays `0x4C`, and stays open; success plays `0x4D` and pops (gUpdatePasswordScreen.c:127-134).
This increment follows retail, not the reversed brief. The focused host, direct-entry, code-display
and caller-census filter passed 51 / 0 failed / 0 skipped, exit 0. Seventeen targeted forced-build
mutations (direction wraps/dispatch, checksum, commit, sound forwarding, row, quad, prompts, palette
and clock) each failed one selected regression and, after byte-identical restore and forced rebuild,
passed it. Mutation details and final exact-SHA suite results are reported with the delivery;
asset-free CI and Kai's desktop/TV playtests are still required.
