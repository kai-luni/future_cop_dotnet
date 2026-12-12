## Status: implemented on task/93-94-radar-markers; one acceptance bullet open (shipped data, see Open)

## What landed

- RPNS opcode 58 (`send command by team`): `RpnsScriptVm.cs` case 58 invokes the new
  `RpnsVmState.OnCommandByTeam` (80069D68.c:386-388 -> `gSendCommandByTeam`, func_8004DDF4);
  `EntityCommandDispatch.SendCommandByTeam` (new file `src/FutureCop.Game/Type35MarkerEntity.cs`)
  walks the entity list matching team (+0x18) and runtime id != 0 (gSendCommandByTeam.c:42-45)
  and stores the pair through `gSendEntityCommand`'s slot store (8004DA84.c:57-63) / the
  marker's own slots. Wired in `LevelScene.EnableObjectives`.
- Type-35 marker entity: `Type35MarkerEntity` (same new file) ports `gHandleType35Msg`
  (func_800426A8: msg 1 = 0xD0, msg 2 = `gInitType35Entity` func_80042504, msg 6 = attach +
  `gStepType35Commands` func_800425BC, msg 5 = `gClearPlayerInfoTarget` func_80042470),
  `PlayerInfoTargetTable` ports `gSetPlayerInfoTarget` (func_800423F0) by side, and the four
  command slots at +0x0C consume ops 0x4B (3-bit mask lane, arg >> 3) and 0x4C (colour index
  arg & 0x1F into flag byte arg >> 5, keeping the high 0xE0 bits) exactly per
  gStepType35Commands.c:56-71, compacting via `EntityCommandQueue.RemoveAt` (func_8002A5B4).
- Spawning/wiring: `LevelScene.EnableObjectives` spawns every type-35 Cact record into the
  entity world (each PA map carries exactly one: id 264 in CONFT/HK/OVMP/SLIM, 263 in JOKE,
  0x54-byte source), routes op-56-by-tag commands for the marker's record id into its slots in
  the `OnCommandByTag` wrapper, and `MenuFlow.BuildHud` feeds
  `LevelScene.RadarMarkerNodeFor(side)` into `HudPlayerBlock.RadarMarkers`, so
  `InGameHud.Markers` no longer passes `node: null`.
- Tests: `tests/FutureCop.Assets.Tests/Type35MarkerEntityTests.cs` (18 tests: init/attach by
  side/message 5, 0x4B/0x4C application and slot compaction, op 58 VM + team matching, the real
  CONFT pad script RPNS 0xf2 recolouring the real marker, scene end-to-end, live-host HUD feed,
  blip set surviving anchoring/heading/side changes). Golden vectors: three new DRAW rows with
  the CONFT marker node in `tests/golden/radar-markers.vectors` (186 cases; the C harness
  `tests/host/radar-markers/run.sh` was repointed at the decomp repo's moved unit files and
  passes 186/186 under qemu-mipsel). Full suite: 3981 passed / 0 failed / 0 skipped
  (`FC_REQUIRE_RETAIL=1 dotnet test tests/FutureCop.Assets.Tests`). Regression: removing
  `case 58` fails both op-58 tests (verified by temporarily deleting the case).

## Parity audit

- **.NET vs PS1 — implemented; remaining criterion conflicts with shipped PA scripting.** `LevelScene.cs:527-548` routes tag and team commands to the live marker. `gInterpretEntityScript.c:379-388`, `gSendCommandByTeam.c:42-45` and `gStepType35Commands.c:56-71` support the command-driven design. The existing all-map disassembly evidence below distinguishes real purchase-pad recolour from the absent post-capture marker command.
- **Resolution.** Replace the capture-recolours acceptance in the eventual closing change with the retail outcomes: pad-script recolour, capture without an implicit recolour, and op 58 only when a script actually issues it. Do not set colour straight from objective ownership.
- **Reuse.** `radar-markers.vectors` and `leaf_century_d_harness.c:591` (`800425BC`); keep `Type35MarkerEntityTests.SceneSpawnsTheMarkerAttachesItOnFrameAndRecoloursThroughTheLiveScriptPath`, `CaptureInTheSceneRunsThePostCaptureScriptWithoutTouchingTheMarkerDirectly` and both op-58 tests.
- **New tests.** No extra PA positive case is justified. If op-58 integration beyond the existing tests is required, use a real calling script from a compatible mission or a labelled synthetic fixture; never change PA retail data to manufacture a positive case.

## Acceptance

- Running a PA script recolours the marker in a script-VM test: PROVEN with the real PA script
  (CONFT RPNS 0xf2 ends with `gSendCommandByTag(264, 0x4C, 0x41)`), not with a post-capture
  script - see Open.
- A capture in the scene changes the marker colour of that outpost: OPEN - see below.
- Regression test fails when op 58 is removed; full retail suite green: PROVEN.

## Open

- Shipped-data gap, verified by disassembling every script entry of all five PA maps
  (CONFT/HK/JOKE/OVMP/SLIM): no outpost post-capture script (scripts[2], e.g. CONFT 0x63b =
  `bf 83 1e 00`, the 4-byte SFX pair P[3]=63) sends any command to the marker; the 0x4C
  colour commands live in the type-14 purchase-pad scripts (CONFT RPNS 0xf2 ends with
  `gSendCommandByTag(264, 0x4C, 0x41)`; other pad scripts use 0x42/0x61/0x62/0x81/0x82/0xA1/0xA2)
  via op 56 by tag 264/263. So the
  "capture recolours the outpost marker" bullet cannot be exercised by shipped PA data; the
  port recolours through the pad-script path, proven end-to-end in the scene test.
- No PA script uses opcode 58 at all (only CW/M4A1.MIS and CW/OV.MIS do); op 58 is implemented
  and VM-tested with synthetic scripts plus the team-matching walk, but no retail PA script
  drives it.
- There is no direct C pass from `obj+0x18` to the marker flags: the team link is entirely
  script-driven. Wiring `CaptureObjective.Team` straight into the colour index would look
  right in one mission and diverge from retail scripting elsewhere. Kept script-driven.
