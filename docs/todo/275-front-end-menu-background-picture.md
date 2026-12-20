## Status (2026-12-20)

Re-verified at base `87727b4efbb3f2eccd36a5d46d38321bb657c2e1` on branch `task/1220-275`.
With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"` and
`FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`, `dotnet build
tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` exited 0 (27 warnings, 0 errors).
The todo names one test class; the `FullyQualifiedName~FrontEndBackdropPictureTests` filter
(`dotnet test ... --no-build -m:1`) exited 0 (Failed 0, Passed 13, Skipped 0). The launcher build
(`dotnet build tools/FcMainMenu/FcMainMenu.csproj -m:1`) exited 0 (0 warnings, 0 errors,
incremental); it was built only, not changed.

The quoted two-pass mutation at `src/FutureCop.Assets/FrontEndBackdrop.cs:162`, changing
`int passCount = twoPass ? 2 : 1;` to `int passCount = 1;`, was rebuilt with `--no-incremental`
(exit 0, 27 warnings, 0 errors). The same retail-required filter exited 1 (Failed 9, Passed 4,
Skipped 0): `PlanSlicesMatchesRetailPassOrderAndVramCoordinates`, the seven
`TwoPassComposeAppliesBaseThenOverlayAndRequestedModulation` theory cases (descriptors 2, 3, 4,
5, 7, 8, 9) and `RetailTwoPassDescriptorsComposeOverBaseBlocksFromFeMis` failed. Restored with
`git checkout --`; the source SHA-256 before and after restoration was
`4351c6096cbeb43a369728315a3aa9aa2928f1902906945a054d9c794b3b0a6e` in both cases (mutated state
`5a87ffe7306f2e278c520b911ade98e2a332a37c8ce2cf0d101ba65fc60184c4`). After restoration, forced
rebuild (exit 0, 27 warnings, 0 errors) and the same filter exited 0 (Failed 0, Passed 13,
Skipped 0); git status was clean. The separate draw-suppression mutation was not re-run here.

All citations were re-pinned against this head and none drifted: `git diff --stat` of the three
port files between the previous base `57aec56` and this head is empty, and every cited line was
re-read. Production symbols remain at `FrontEndBackdrop.cs:110,152,224,238,252,359,370` with the
mutation statement at `:162`; launcher wiring at `tools/FcMainMenu/Program.cs:17,109,519-530,687-703`
with the `DrawPanel` flat fill at `:702-703`; the test class and retail checks at
`tests/FutureCop.Assets.Tests/FrontEndBackdropPictureTests.cs:16,51,338,347`. PS1 C citations
spot-checked read-only in the reference repo all match: `gUpdateAndDrawFrontEndMenu.c:371`,
`gSetupFrontEndMenus.c:156-159,173,220,227,233`, `gInitMenuDescriptor.c:62`,
`gActivateMenuPanel.c:82-85`, `gComposeScreenSlices.c:66,71,105,112,118,120,157`,
`gDecodeMdecFrameToVram.c:142-147`, `gMovieSetScaleMode.c:27-37` and `asm/us/main.s:122589,132425,
162122-162140`. No visual or device playtest, full retail suite, or asset-free suite was run in
this re-verification; the unfiltered full suite stays with the integration owner.

## Status (2026-12-18)

Re-verified at base `57aec567601781c6632155bc98def38c4e918e5c`. With
`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"` and
`FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`, the Assets test project build exited 0
(24 warnings, 0 errors), and the `FullyQualifiedName~FrontEndBackdropPictureTests` filter exited 0
(Failed 0, Passed 13, Skipped 0). The launcher build exited 0 (3 warnings, 0 errors); the earlier
incremental build's zero-warning count is not this build's count.

The quoted two-pass mutation at `src/FutureCop.Assets/FrontEndBackdrop.cs:162`, changing
`int passCount = twoPass ? 2 : 1;` to `int passCount = 1;`, was rebuilt with `--no-incremental`
(exit 0, 27 warnings, 0 errors). The same retail-required filter exited 1 (Failed 9, Passed 4,
Skipped 0): the planner, seven synthetic theory cases and one retail test failed. The older wording
"all 9 two-pass cases" is stale as a case breakdown: the retail test loops over descriptors, rather
than being seven separately reported cases. The source SHA-256 before and after restoration was
`4351c6096cbeb43a369728315a3aa9aa2928f1902906945a054d9c794b3b0a6e` in both cases. After
restoration, touch and forced rebuild (exit 0, 27 warnings, 0 errors), the same filter exited 0
(Failed 0, Passed 13, Skipped 0). The separate draw-suppression mutation was not re-run here.

The cited production symbols remain at `FrontEndBackdrop.cs:110,152,224,238,252,359,370`,
launcher wiring at `tools/FcMainMenu/Program.cs:17,109,519-530,687-703`, and the test class and
retail checks at `tests/FutureCop.Assets.Tests/FrontEndBackdropPictureTests.cs:16,51,338,347`.
The retail menu call remains at `gUpdateAndDrawFrontEndMenu.c:371`; descriptor setup and activation
remain at `gSetupFrontEndMenus.c:156-159` and `gActivateMenuPanel.c:82-85`, with pass logic at
`gComposeScreenSlices.c:71-118`. The older `gDescriptorTable[idx].b` citation at
`gComposeScreenSlices.c:120` is stale in spelling: the source now says
`gDescriptorTable[gOverlayDelay].b`, with `gOverlayDelay = val` at line 66. No visual or device
playtest, full retail suite, or asset-free suite was run in this re-verification.

## Status

Re-verified at base `4288017201550d4a61e2808069977284fcbe415a`: retail-required backdrop filter
exited 0 (Failed 0, Passed 13, Skipped 0); the incremental launcher build exited 0 (0 warnings,
0 errors). Suppressing the backdrop draw and forcing one pass each produced Failed 9, Passed 4,
Skipped 0; after each byte-identical restore and rebuild, the retail filter returned 0/13/0.
The same-worktree filter without fixture environment variables failed 3/10/0 on fixture paths;
a separate asset-free copy returned 0/10/3. The launcher wires the backdrop only for its main menu;
other menu panels remain flat. Full retail and asset-free suites were not rerun at this base.
Kai's visual check of the launcher main menu against retail remains open.

## Problem

The menu in `tools/FcMainMenu` showed only text on a flat colour; retail's front-end draws a background
picture behind the menus. Reported by Kai, 2026-12-15: "background picture in the menu missing?".

## Evidence (pinned draw)

- Retail per-frame menu draw: `gUpdateAndDrawFrontEndMenu` (`func_80078DD0`,
  `src/game/boot-frontend/gUpdateAndDrawFrontEndMenu.c:371` `func_800826A0();`, jal at
  `asm/us/main.s:122589` address `0x80079CA8`). `func_800826A0` (`asm/us/main.s:132416-132424`, 3 loads
  of `D_8009F874`/`D_8009F875`) falls through into `gComposeScreenSlices` (`func_800826AC`,
  `asm/us/main.s:132425`, `src/game/gpu-2d-hud/gComposeScreenSlices.c`).
- Backdrop index: `gActivateMenuPanel.c:82-85` copies descriptor +3 into `D_8009F875` (gMenuBackdropIndex)
  and +4 into `D_8009F876` (upload flag); `gSetupFrontEndMenus.c:156-159` sets the main descriptor
  `D_800A3808` (`gMenuDescriptor`) unk03 = 1, and `gInitMenuDescriptor.c:62` sets unk04 = 0. So the
  main menu composes descriptor 1 with upload mode 0.
- Descriptor 1 of `D_8009B32C` (`asm/us/main.s:162122-162140`, retail `0x8009B338`): word 0 =
  `0x01000002` (count 2, two-pass 0, dim flag 1), block ids 3 and 4 (`+4` = 3, `+8` = 4).
- `gComposeScreenSlices.c:91-114` uploads block 3 through `func_800861E4` at VRAM `(0x140, 0)` and block 4
  at `(0x140, 0x100)`; `gComposeScreenSlices.c:120-157` emits two 160x240 textured sprites at `(0,0)` and
  `(0xA0,0)` with tpages `0x105`/`0x115`, modulation `0x60` (dim flag 1; `0x80` otherwise).
- Blocks: `CW/FE.MIS` streamed `Cmdc` records (record tag offsets: block 3 at `0xFCE8` = 64744, block 4 at
  `0x13A9C` = 80540); each payload is `func_800861E4`'s input (u16 width 160, u16 height 256, then the
  `func_80089BBC` block stream). Mode 0 selects `gMovieSetScaleMode(0)`
  (`gDecodeMdecFrameToVram.c:142-147`, `gMovieSetScaleMode.c:27-37`) and
  `gMdecStartDecode(..., 2)` sets MDEC command bit 27 (15-bit output) and bit 25 (mask bit 0x8000,
  `asm/us/main.s:155996-156022`).

- Two-pass descriptors (`a != 0`, indices 2, 3, 4, 5, 7, 8, 9 of `D_8009B32C`, e.g. 1P/2P loadout
  `unk03 = 2/4`, 2P mission select `unk03 = 3`, transition `unk03 = 5` in `gSetupFrontEndMenus.c:173,220,227,233`;
  all with `unk04 = 0` from `gInitMenuDescriptor.c:62`): `gComposeScreenSlices.c:71-118`
  (`asm/us/main.s:132454-132559`) runs pass 0 on descriptor 1 (`h[0] = 1`, blocks 3 and 4 at VRAM
  `(0x140, 0)` and `(0x140, 0x100)`), then pass 1 on `idx` (`h[5] = idx`) overlaying non-zero 128x144
  inset blocks at VRAM `(0x140 + 0x20, 0x31)` (left half, `h[6] = 0x20, h[8] = 0x31`) and
  `(0x140, 0x100 + 0x31)` (right half, `r[6] = 0, h[9] = 0x31`), uploading each pass only when its
  available non-zero slot count equals `tab[e].n` (`gComposeScreenSlices.c:105`). Both passes use
  `gScreenUploadFlag` (mode 0), and the two 160x240 sprites take their modulation (`0x60` if `b != 0`,
  `0x80` otherwise) from `gDescriptorTable[idx].b` (`gComposeScreenSlices.c:120`).

## Implementation

- `src/FutureCop.Assets/FrontEndBackdrop.cs:110-126`: `Descriptors` = `D_8009B32C` verbatim;
  `PlanSlices` (`:152-217`)
  implements the exact retail pass schedule, `n == tab[e].n` availability check, and VRAM/screen
  coordinates for both single-pass (`a == 0`) and two-pass (`a != 0`, pass 0 = descriptor 1, pass 1 =
  inset overlay at `(32, 49)` / `(160, 49)`) descriptors; `Compose` (`:252-288`) and
  `FromMis`/`TryLoad` (`:224-246`) reuse
  `MisFile.ReassembleStreamedPayload` + `WveVlcTable.BuildDefault()` + `WveBlockDecoder` +
  `MdecFrameDecoder` (mode 0 masked 15-bit texels), compose the 320x240 screen in retail pass order,
  and apply `gDescriptorTable[idx].b ? 0x60 : 0x80` modulation; `RenderMenuFrame` (`:359-371`) fills flat
  `0x10182e` then draws the backdrop doubled to 640x480.
- `tools/FcMainMenu/Program.cs:10-17,109,518-532,687-690`: loads the backdrop from the validated `FE.MIS`
  and draws it through `MenuWindow.Draw` -> `DrawMenuBackground` -> `FrontEndBackdrop.RenderMenuFrame`;
  the flat fill remains the no-archive fallback. This wiring is for `MenuScreen.Main` only;
  `DrawPanel` (`:702-703`) still uses a flat fill, including for the other retail two-pass screens.
- `tests/FutureCop.Assets.Tests/FrontEndBackdropPictureTests.cs:51-100,157-176,179-240,242-335,338-424`:
  asset-free `[Fact]`/`[Theory]` tests
  pin all 14 entries of `Descriptors` against the shipped 168-byte `D_8009B32C` table, verify
  `PlanSlices` pass order/VRAM coordinates/partial-block skipping, and verify full-frame two-pass
  composition and requested-descriptor modulation (`0x80` vs `0x60`) across all 7 two-pass descriptors
  plus the null/missing-archive path; `[RetailFact]` tests verify `SLUS_007.39` `0x8BB2C`, the main-menu
  640x480 frame against blocks 3/4, and all 7 two-pass descriptors (2, 3, 4, 5, 7, 8, 9) against
  independently decoded `CW/FE.MIS` blocks.

## Verification

- Re-verification at base `4288017201550d4a61e2808069977284fcbe415a` used
  `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` (exit 0,
  27 warnings, 0 errors), followed by the filter
  `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~FrontEndBackdropPictureTests"`.
  With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"` and
  `FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`, exit 0: Failed 0, Passed 13, Skipped 0.
  Without those variables in this worktree, exit 1: Failed 3, Passed 10, Skipped 0; the retail
  attribute found a disc, but the three tests resolved their relative paths under the test-output
  directory instead of the worktree. An asset-free scratch copy with variables unset returned exit 0:
  Failed 0, Passed 10, Skipped 3. These are filtered runs, not full-suite results.
- `dotnet build tools/FcMainMenu/FcMainMenu.csproj -m:1` after the test build and again after
  restoring mutations: exit 0, 0 warnings, 0 errors (incremental).
- At this base, replacing `if (backdrop != null) backdrop.Draw(rgb);` by a comment, rebuilding,
  and running the same retail-required filter produced exit 1: Failed 9, Passed 4, Skipped 0;
  the main-menu test expected `(49,42,49)` and saw flat fill `(16,24,46)`. Restoring the file
  byte-identically, rebuilding and rerunning returned exit 0: Failed 0, Passed 13, Skipped 0.
- At this base, forcing `int passCount = twoPass ? 2 : 1;` to `int passCount = 1;`, rebuilding,
  and running the same retail-required filter produced exit 1: Failed 9, Passed 4, Skipped 0.
  Restoring the file byte-identically, rebuilding and rerunning returned exit 0: Failed 0,
  Passed 13, Skipped 0. For both mutations the original and restored `FrontEndBackdrop.cs`
  SHA-256 were `4351c6096cbeb43a369728315a3aa9aa2928f1902906945a054d9c794b3b0a6e`.

- Single-pass mutation (earlier, at commit `e0b932e1fb63a648c25a68b047311a91adcd73e9`):
  `if (backdrop != null) backdrop.Draw(rgb);` replaced by a comment in
  `src/FutureCop.Assets/FrontEndBackdrop.cs` (file sha256 before/after
  `6c399872cc84eed9381d2a34c8994d3a9ae279e1b21b1ebe08c670958ada6726`), rebuild, filtered run:
  `Failed: 1, Passed: 1, Skipped: 0` (expected `(49,42,49)`, actual flat fill `(16,24,46)`). Restored
  byte-identically (`sha256sum -c` OK), rebuilt, filtered: `Failed: 0, Passed: 2, Skipped: 0`.
- Two-pass mutation: `int passCount = twoPass ? 2 : 1;` mutated to `int passCount = 1;` in
  `src/FutureCop.Assets/FrontEndBackdrop.cs` (file sha256 before/after
  `4351c6096cbeb43a369728315a3aa9aa2928f1902906945a054d9c794b3b0a6e`), rebuild, filtered run:
  `Failed: 9, Passed: 4, Skipped: 0` (all 9 two-pass cases failed; single-pass/table cases stayed green).
  Restored byte-identically (`sha256sum -c` OK), rebuilt `FutureCop.Assets.Tests` and `FcMainMenu`,
  filtered run: `Failed: 0, Passed: 13, Skipped: 0`.
- Full retail suites from earlier single-pass commit: Assets `Failed: 0, Passed: 5294, Skipped: 0`; Gpu
  `Failed: 0, Passed: 144, Skipped: 0`.

## Open

- Kai's visual check of the launcher main menu against retail remains open; no window or device
  playtest was performed here. Actual device-only behavior is unverified.
- Deviation: two-pass composition is tested directly, but the launcher does not wire retail
  backdrops into other menu panels (`tools/FcMainMenu/Program.cs:115,702-703`); those panels remain
  flat, and their visual behavior against retail is unverified.
- The integration owner must verify the full retail and asset-free suites on the delivery head;
  filtered tests do not establish either full-suite result.
