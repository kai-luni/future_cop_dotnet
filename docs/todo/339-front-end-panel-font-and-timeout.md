Status: OPEN — pkg 1227 delivered (FrontEndFonts.cs, panel service, mode/title routers, depth clear per gActivateMenuPanel.c:67-68; MenuScreen.Title deliberately not added; task/1227-339b, merge 7fd40cb); the Acceptance items not named above stay open.

## Status (pkg 1227)

Delivered on `task/1227-339b` (merge `7fd40cb`): `FrontEndFonts.cs`, panel service, mode/title
routers; depth clear per `gActivateMenuPanel.c:67-68` (`list_confirm_conft` golden depth 1 -> 0).
`MenuScreen.Title` was deliberately not added. Any Task or Acceptance item not named above stays
open.

Note (review correction): the mode-2 record scan (`gResumeFrontEndForReturnMode.c:84-101`) is
unported — the `ResumeFrontEndForReturnMode` doc comment in `PrecinctAssaultFrontEnd.cs` says so (no
host path writes those records).

## Problem

The front end has menu navigation and backdrop state, but not retail's complete panel replacement/pop lifecycle, mode-based panel router, per-panel font switching or title-screen timeout. Round-8 tests pin transitions that the current host flow approximates differently.

## Evidence

- Audit base: `8e01ee034052e67ad08fae648d2911ea24845d9c`. `func_80048E28`, `func_800788B4`, `func_80078210`, `func_800778E4` have no managed matches; `func_80078740|gPopMenuPanel` occurs only in a comment. `func_80078650|gActivateMenuPanel` has backdrop/push-state references but no complete lifecycle port. `PrecinctAssaultFrontEnd.PushedMenus` records pushes but is not the full retail lifecycle.
- Retail: `gSelectFontBank.c:38-54` (`func_80048E28`; range rejection without writes, selection and reload), `gSyncMenuFontBank.c:30-46` (`func_800788B4`; signed panel `+8` and cached-index gate), `gActivateMenuPanel.c:56-86` (`func_80078650`) and `gPopMenuPanel.c:36-60` (`func_80078740`; panel state/order), `gRouteFrontEndModeMenu.c:50-72` (`func_80078210`; 1P/2P and split routing plus ready/audio flags), and `gUpdateTitleScreenTimeout.c:37-49` (`func_800778E4`; phase gate, idle deadline `+0x2328`, strict expiry, activation/confirm/font order).
- C tests: `tests/host/leaf_queue_r8_harness.c:647` (`test_80048E28`), `:666` (`test_800788B4`), `:685` (`test_80078650`), `:738` (`test_80078740`), `:789` (`test_80078210`), `:817` (`test_800778E4`). Existing `FrontEndBackdropPictureTests` cover backdrop selection only.

## Task

Port a reusable panel-stack/font service and the mode/title routers, then route `MenuFlow` and `PrecinctAssaultFrontEnd` through them without discarding existing host-only input conveniences unless retail requires otherwise. Transfer valid/invalid font indices, unchanged signed indices, push/replace/pop order, all player/split routes, phase and strict-deadline boundaries. Coordinate screen-state routing with todo 312 rather than duplicating it.

## Acceptance

- Transfer the cited round-8 QEMU cases to the managed production path, preserving the original inputs, state transitions, ordering, signed arithmetic and boundary/negative cases. Expectations derived from the C must identify that evidence; do not bless the current port output as a golden.
- Prove each new regression by disabling or mutating the implementing arm, rebuilding to RED, then restoring byte-identically and rebuilding GREEN. Run the applicable full Retail Assets/Gpu suites at the delivery SHA and report Passed/Failed/Skipped; asset-free CI is separate.
- Keep external hardware callees as explicit adapters. Do not claim native PS1 hardware parity from recording stand-ins, and do not replace the production path with a test-only model.
