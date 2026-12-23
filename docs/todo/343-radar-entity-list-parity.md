Status: OPEN — pkg 1227 delivered (HUD radar walk parity test and census; pkg 1227; task/1227-343b, merge fb022e6); the Acceptance items not named above stay open.

## Status (pkg 1227)

Delivered on `task/1227-343b` (merge `fb022e6`): HUD radar walk parity test and census. Any Task or
Acceptance item not named above stays open.

## Problem

The HUD draws radar entity blips, but the round-8 function walks retail's unit list with an additional geometry-pointer gate and forwards three draw arguments. The port currently builds a filtered active-list DTO, so exact list membership/order and that gate are not proven equivalent.

## Evidence

- Audit base: `8e01ee034052e67ad08fae648d2911ea24845d9c`. `src/FutureCop.View/LevelScene.cs:1735-1785` builds `RadarHudFrame.Entities` from `EntityWorld.Active`; `src/FutureCop.View/RadarMarkers.cs:261-267` filters type/flags and draws. `HudRadarDrawVectorTests.cs:12-49` pins packets from prepared DTOs, not the original list walk.
- Retail: `src/game/renderer-scene/gDrawMapRadarBlips.c:39-49` (`func_8004ED18`) walks `D_8009FA40` in list order and requires `id > 0`, `+0x23 != 0`, no `0x30` flags, and nonzero `+0x28`, then calls `gDrawRadarBlip(entity, arg1, arg2, arg3)`.
- C test: `tests/host/leaf_queue_r8_harness.c:1114`, `test_8004ED18`. The existing active-cull list and DTO are related but not evidence that the `+0x28` gate, full-list order and forwarded arguments match.

## Task

Compare and, where needed, port the exact entity-list traversal at the production HUD boundary. Preserve list order, all four gates and forwarded draw state; reuse `RadarMarkers.EmitBlip` for packet geometry. Add a production-path test that distinguishes active-cull membership from retail unit-list membership and includes null geometry. Do not reopen the already golden-tested blip packet math unless a transferred vector diverges.

## Acceptance

- Transfer the cited round-8 QEMU cases to the managed production path, preserving the original inputs, state transitions, ordering, signed arithmetic and boundary/negative cases. Expectations derived from the C must identify that evidence; do not bless the current port output as a golden.
- Prove each new regression by disabling or mutating the implementing arm, rebuilding to RED, then restoring byte-identically and rebuilding GREEN. Run the applicable full Retail Assets/Gpu suites at the delivery SHA and report Passed/Failed/Skipped; asset-free CI is separate.
- Keep external hardware callees as explicit adapters. Do not claim native PS1 hardware parity from recording stand-ins, and do not replace the production path with a test-only model.
