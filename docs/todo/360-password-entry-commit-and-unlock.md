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
