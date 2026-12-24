Status: OPEN — pkg 1225 delivered (pkg/1225; task/1225-275); the Open items below stay open.

## Status (2026-12-21, base b0779b5ad6e2a8275ba3c07bfaad3d35d57106ce, task/1225-275)

**Documented deviation, not a production fix.** On countdown expiry with session +0x5C = 1,
retail selects state 0xD (`gAdvanceGameplayScreenCountdown.c:60-90`). The state-0xD loop calls a
solo or split session frame before `gDrawPlayerResultsScreen` (`func_80028164`) and
`gSubmitRenderFrame(1)` (`gRunGameFrameLoop.c:126-134,170-193`). The unsuspended session updates
the world; each view runs a region/HUD pass or its map alternative and submits it
(`gRunSoloSessionFrame.c:168-206`; `gRunSessionFrame.c:216-231,236-275,283-313`). The results
routine then emits four blended tiles and text, not a front-end picture or full-screen flat fill
(`gDrawPlayerResultsScreen.c:136-139,164-176`, `gEmitTranslucentTileRect.c:44-52`,
`gEmitSolidTileRect.c:60-69`). Thus the normal region path supplies gameplay imagery behind the
results. The C does **not** establish a single frozen game frame: the update/render paths continue
in state 0xD. World mode-0 submission does not set a flip barrier; mode-1 results submission sets
it (`gEndSubScreenFrame.c:47-52`, `gSubmitRenderFrame.c:121-125,360-365`), and the callback flips
when that barrier is set and draw sync completes (`gFrameCallback.c:61-65`,
`gFlipDisplayLayer.c:39-42`), with paired draw areas (`gInitDoubleBufferedGpuEnvs.c:53-60`). No
retail capture was performed, so exact visible pixels, blend and display timing remain unverified.

Traced the actual host seam rather than assuming a missing descriptor could carry that frame:
`MenuFlow.Advance` stops accepting scene updates once the result latches (`MenuFlow.cs:1534-1537,
1644-1650`); `Program.cs:128-149` checks the new screen before drawing and routes Results only to
`PanelBackdropPresentation.Draw`. That seam passes a `FrontEndBackdrop?` resolved by a front-end
archive index (`MenuFlow.cs:26-38,1167-1187`); Results has no descriptor, and
`Program.cs:565-581,760-771` replaces the target with the flat fill before text. Even retaining
`scenePixels` is not enough: the expiry advance changes screen before `DrawScene` on that iteration,
and the seam carries neither the actual gameplay frame nor the retail blended tiles. The existing
headless presentation tests (`PanelBackdropPresentationTests.cs:11-71`) exercise setup and missing
archive, not a results framebuffer. A production-path end-of-match test exists in
`PrecinctAssaultMatchEndTests.cs:17-86,108-121`, but its staged unit and bitmap panel do not observe
this X11 draw. No synthetic frame or unproved pixel golden was introduced. On Tizen the host closes
the GL game view and renders a flat bitmap (`tools/FcMainMenu.Tizen/Program.cs:201-205,232-273`,
`BitmapPanel.cs:121-132`); no device claim is made.

Re-pinned the current Implementation launcher/flow references and corrected the compositor field
spelling in Evidence. Historical Status blocks retain their original historical line citations.
Forced Assets test build (`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj
-m:1 --no-incremental -v q`) exited 0, 27 warnings, 0 errors. With `FC_REQUIRE_RETAIL=1`,
`FC_RETAIL_DISC=$PWD/build/disc/files` and `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`,
the separate `dotnet test ... --no-build -m:1 --filter FullyQualifiedName~<class>` filters returned
Failed/Passed/Skipped and rc: `PanelBackdropPresentationTests` 0/2/0 rc 0, `MenuFlowTests` 0/76/0
rc 0, `FrontEndBackdropPictureTests` 0/13/0 rc 0, `X11MenuPanelTests` 0/4/0 rc 0, and the
additional `FrontEndBackdropPanelMappingTests` 0/18/0 rc 0 and `PrecinctAssaultMatchEndTests`
0/2/0 rc 0. These tests ran on base `b0779b5` before this documentation-only commit. No code or
digest changed; mutation witness is not applicable. No visual/device check or full suite was run.

## Status (2026-12-21, base ea8b6e612349538e25fc07ac40f86ccb820bb0e8, task/1224-275)

Extracted the panel presentation and the actual backdrop-bearing draw invocation from the launcher
into `PanelBackdropPresentation.Draw` in `tools/FcMainMenu/MenuFlow.cs`; the launcher supplies its
cached archive resolver and `window.DrawPanel` (`tools/FcMainMenu/Program.cs`). Main-menu rendering,
cache behavior and the no-archive flat fill remain unchanged. Retail evidence: menu activation copies
`unk03` to the backdrop index (`gActivateMenuPanel.c:82-85`), setup descriptors are configured in
`gSetupFrontEndMenus.c:159-227`, and the front-end loop calls the compositor
(`gUpdateAndDrawFrontEndMenu.c:371`, `gComposeScreenSlices.c:71-76,120-157`).

`PanelBackdropPresentationTests` drives actual one- and two-player setup through menu keys, supplies
retail `CW/FE.MIS` to the production presentation, and renders the backdrop received by the draw
callback; it also checks the missing-archive flat fallback. The callback is an X11-free observation
of the same draw invocation; it does not exercise X11 or the short Program.cs bridge itself. Tests
compile the existing linked `MenuFlow.cs`; no test-project link change was needed. No digest moved.

At the base, the five requested retail-required filters together passed 161/161 (Failed 0, Skipped 0,
rc 0). After restoration, the forced test-project build exited 0, and separate retail-required filters
were Failed/Passed/Skipped: picture 0/13/0, panel mapping 0/18/0, movie guard 0/5/0, menu flow
0/76/0, raster golden 0/49/0, presentation 0/2/0 (all rc 0). The non-incremental launcher build
exited 0 (3 warnings, 0 errors). With the presentation's draw argument mutated to `null`, the test
project rebuilt `--no-incremental` (rc 0) and the presentation filter returned Failed 1, Passed 1,
Skipped 0, rc 1. The restored `MenuFlow.cs` SHA-256 before and after was
`26a7ebed4ef1082777612689fb3545df428a8feaf3a295a5b6be4008e2136ed2`; the rebuilt presentation
filter then returned Failed 0, Passed 2, Skipped 0, rc 0.

## Status (2026-12-20, base 408f4a3, task/1223-275)
Delivered in pkg 1223 (task/1223-275); the residual criteria in Open remain open.

Panel wiring delivered on `task/1223-275`: the launcher now draws the retail backdrops behind the other
menu panels, not only the main menu. `MenuFlow.BackdropDescriptorFor`
(`tools/FcMainMenu/MenuFlow.cs:863-881`) maps each launcher screen to the backdrop descriptor index its
retail menu descriptor carries at +3 (unk03, copied into D_8009F875 by `gActivateMenuPanel.c:82-85`);
values from `gSetupFrontEndMenus.c:159,164,173,182,190,197,215,220,227`: Main, 1P setup, hub and audio
panels = descriptor 1, 2P setup = 3, 1P loadout = 2, 2P loadout = 4; Scene/Results/Quit = null (flat).
`tools/FcMainMenu/Program.cs:18-31,133-138,725-728` loads each picked descriptor lazily from the
validated FE.MIS (cached per descriptor, because TryLoad re-reads and decodes the archive) and
`DrawPanel` renders it through `DrawMenuBackground` -> `FrontEndBackdrop.RenderMenuFrame`; the flat fill
remains the no-archive and no-descriptor fallback, and the `MenuScreen.Main` path is unchanged. New
test class `FrontEndBackdropPanelMappingTests`
(`tests/FutureCop.Assets.Tests/FrontEndBackdropPictureTests.cs:435-550`). With `FC_REQUIRE_RETAIL=1`,
`FC_RETAIL_DISC="$PWD/build/disc/files"` and `FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`,
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental` exited 0
(26 warnings, 0 errors) and the filter `dotnet test ... --no-build -m:1 --filter
"FullyQualifiedName~FrontEndBackdropPictureTests|FullyQualifiedName~FrontEndBackdropPanelMappingTests"`
exited 0 (Failed 0, Passed 31, Skipped 0; 13 pre-existing + 18 new). The launcher build
(`dotnet build tools/FcMainMenu/FcMainMenu.csproj -m:1 --no-incremental`) exited 0 (3 warnings, 0
errors; all three pre-existing in `src/FutureCop.View/WireframeScene.cs`).

Mutation proof (each mutant rebuilt `--no-incremental` and the filter re-run; restored from saved
copies because the changes were uncommitted — `git checkout --` would have wiped them — with sha256
verified after each restore): forcing each mapping arm in `MenuFlow.cs` back to the old flat behavior
went red — Setup => null Failed 5/Passed 26, Hub => null Failed 5/26, Audio => null Failed 5/26,
Loadout => null Failed 5/26 — and a wrong descriptor (2P setup picking 2 instead of 3) went red
Failed 1/Passed 30 (the pinned theory case). The brief's Program.cs mutant (DrawPanel call forced to
`null`, the old flat fill) compiled in the launcher (exit 0) but the filter stayed green 0/31/0:
`Program.cs` is not compiled into `FutureCop.Assets.Tests`, so the DrawPanel call site itself is
covered only by the launcher build and Kai's visual check — recorded as a gap in Open. Final witness
mutation on the delivery content (Setup => null): Failed 5, Passed 26, Skipped 0; restored
byte-identically, sha256 before and after `09d37445ea754a5a4ef2491814fa9bfa844ad20b89157502513489727bd2482f`
(MenuFlow.cs), `c1d30411ebcc97676fbe05d6c5cb6ae35987977e6ebb07fca35212522af64ed7` (Program.cs),
`b1591b3a06a4cfe1bfab641174036dcf6600d6a31abe4e43f54662c6fcbf1021` (FrontEndBackdropPictureTests.cs);
after the restore, forced rebuild (exit 0, 26 warnings, 0 errors) and the same filter exited 0 (Failed 0,
Passed 31, Skipped 0); git status showed only the three intended modified files. Citation re-pin:
`gSetupFrontEndMenus.c:161` -> `:159` in the Program.cs comment and the test class doc (C refactor
392d566 moved `gMenuDescriptor.unk03 = 1;`); all other C citations spot-checked against the current
reference tree still match (`gUpdateAndDrawFrontEndMenu.c:371`, `gActivateMenuPanel.c:82-85`,
`gInitMenuDescriptor.c:62`, `gComposeScreenSlices.c:66,71,105,112,120`,
`gSetupFrontEndMenus.c:159,164,173,182,190,197,215,220,227,233`, `asm/us/main.s:122589,132425,162124`).
No visual or device playtest, full retail suite, or asset-free suite was run here; those stay with the
integration owner and Kai.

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
  `0x80` otherwise) from `gDescriptorTable[gOverlayDelay].b` (`gComposeScreenSlices.c:120`); the
  fall-through fragment loads the requested index and the cache-miss path stores it in `gOverlayDelay`
  (`asm/us/main.s:132417-132440`, `gComposeScreenSlices.c:64-66`).

## Implementation

- `src/FutureCop.Assets/FrontEndBackdrop.cs:110-126`: `Descriptors` = `D_8009B32C` verbatim;
  `PlanSlices` (`:152-217`)
  implements the exact retail pass schedule, `n == tab[e].n` availability check, and VRAM/screen
  coordinates for both single-pass (`a == 0`) and two-pass (`a != 0`, pass 0 = descriptor 1, pass 1 =
  inset overlay at `(32, 49)` / `(160, 49)`) descriptors; `Compose` (`:252-288`) and
  `FromMis`/`TryLoad` (`:224-246`) reuse
  `MisFile.ReassembleStreamedPayload` + `WveVlcTable.BuildDefault()` + `WveBlockDecoder` +
  `MdecFrameDecoder` (mode 0 masked 15-bit texels), compose the 320x240 screen in retail pass order,
  and apply `gDescriptorTable[gOverlayDelay].b ? 0x60 : 0x80` modulation; `RenderMenuFrame` (`:359-371`)
  fills flat `0x10182e` then draws the backdrop doubled to 640x480.
- `tools/FcMainMenu/Program.cs:15-31,128-149,565-582,745-771`: loads the main-menu backdrop from
  the validated `FE.MIS` and draws it through `MenuWindow.Draw` -> `DrawMenuBackground` ->
  `FrontEndBackdrop.RenderMenuFrame` (`MenuScreen.Main` unchanged); every other panel picks its
  descriptor through `MenuFlow.BackdropDescriptorFor` (`tools/FcMainMenu/MenuFlow.cs:1167-1187`, the
  retail descriptor +3/unk03 values of `gSetupFrontEndMenus.c:159,164,173,182,190,197,215,220,227`),
  loads it lazily and cached per descriptor (`Program.cs:18-31`) and passes it via
  `PanelBackdropPresentation.Draw` (`MenuFlow.cs:26-38`) to `DrawPanel` (`Program.cs:760-771`) through
  the same `DrawMenuBackground`; the flat fill remains the no-archive and no-descriptor fallback
  (Scene/Results/Quit map to null).
- `tests/FutureCop.Assets.Tests/FrontEndBackdropPictureTests.cs:159,181,251,417`: asset-free
  `[Fact]`/`[Theory]` tests pin all 14 entries of `Descriptors` against the pinned 168-byte
  `D_8009B32C` table, verify `PlanSlices` pass order/VRAM coordinates/partial-block skipping, and
  verify full-frame two-pass composition and requested-descriptor modulation (`0x80` vs `0x60`) across
  all 7 two-pass descriptors plus the null/missing-archive path; `[RetailFact]` tests (`:53,340,349`)
  verify `SLUS_007.39` `0x8BB2C`, the main-menu
  640x480 frame against blocks 3/4, and all 7 two-pass descriptors (2, 3, 4, 5, 7, 8, 9) against
  independently decoded `CW/FE.MIS` blocks. `FrontEndBackdropPanelMappingTests` (`:435-550`) pins the
  panel mapping asset-free (which descriptor each screen and player count picks, the two-pass picks,
  the null/flat screens, the missing-archive fallback) and, as `[RetailFact]`, composes every mapped
  panel descriptor from the shipped `CW/FE.MIS`, checks the rendered frame is the decoded picture and
  not the flat fill, and that the two-pass panels differ from the descriptor-1 base.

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

- Kai's visual comparison of the launcher main menu and panel backdrops (1P/2P setup, hub, audio,
  1P/2P loadout) against retail remains open; no window or device playtest was performed here.
- **Labelled results deviation:** the launcher shows a flat fill in place of the gameplay imagery
  and blended tiles described in the 2026-12-21 status trace. Reproduce and prove the retail frame,
  overlay, and page timing through an actual production results path before changing this: the
  existing `FrontEndBackdrop?` seam carries no game framebuffer, and the C does not prove the
  commonly claimed single frozen frame. The retail transition descriptor (D_800A3688, unk03 = 5,
  `gSetupFrontEndMenus.c:233`) has no launcher screen; captured movies play instead.
- The extracted backdrop-bearing draw invocation is mutation-tested; the X11 `DrawPanel` body and
  the launcher's short bridge to `PanelBackdropPresentation.Draw` are not run by these headless tests.
  Kai's visual check remains necessary.
- The integration owner must verify the full retail and asset-free suites on the delivery head;
  filtered tests do not establish either full-suite result.

## Status (2026-12-24, pkg/1228)

Open — results-backdrop question SETTLED as a documented negative (`d4cda72` observation +
`ad1c7ce` settlement). Retail draws no front-end backdrop behind results:
`gDrawPlayerResultsScreen` emits 4 translucent tiles plus control-coded text over the live world
frame, and the front-end compositor is reached only from the interactive FE loop
(`gRunInteractiveScreenLoop.c:60`). The port agrees (`BackdropDescriptorFor(Results,_)=>null`,
`MenuFlow.cs:1179-1187`). Proof level: complete C call-set enumeration at b0b3084 plus a headless
production-path pin; no pixel/page-timing capture and no native X11 bridge. Citation drift in
`ResultsTextBlock.cs` / `LevelSceneMatchResults.cs` re-pinned to b0b3084 (comment-only; full retail
at `ad1c7ce`: Assets 5791/0/0, Gpu 179/0/0). Still open: the labelled flat-fill-vs-live-gameplay
deviation (the port freezes the world in state 0xD; closing it needs the `tools/` game-framebuffer
seam), retail pixel/blend/page-timing equivalence, and Kai's visual check.
