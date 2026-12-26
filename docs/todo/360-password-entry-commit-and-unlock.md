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
