## Problem

The enabled 2 PLAYER COOPERATIVE item falls through to “Not implemented” rather than initializing Crime War. This task ends at the setup handoff, not a playable campaign.

## Evidence

- Retail SLUS_007.39 has callback 0x8007A450 at 0x8009BC18. C `src/game/gameplay-ai/gSelectCrimeWar2P.c:44-65` and `tests/host/leaf_hw_free_a_harness.c:965` (@leaf 8007A450, `gSelectCrimeWar2P`) reset progress before the list callback, then request transition 4 with a one-shot rules movie. `src/game/boot-frontend/gUpdateAndDrawFrontEndMenu.c:401-404` routes that transition by player count.
- `src/FutureCop.Game/MainMenu.cs:8-12` enables index 1. `tools/FcMainMenu/MenuFlow.cs:178-199` handles only 3 and 4. `src/FutureCop.Game/PrecinctAssaultFrontEnd.cs:115-123,160-176` has the Crime War list builder but a Precinct-specific selector and briefing latch.
- `git grep -niE '8007A450|SelectCrimeWar2P\(' -- tests` returns no matches. `tests/golden/precinct-assault.vectors:21-22` starts at list setup; `HudLiveFeedTests.cs:194` cites the mode, not the menu action.

## Task

Port the guarded cooperative selector and consume its transition in MenuFlow. Reuse SetupCrimeWarMissionList (800776B8). Keep the rules latch separate from MultiBrf. Do not substitute a Precinct mission, implement movie decoding or claim downstream campaign support.

## Acceptance

- With CW/FE.MIS, Down then Enter from the initial selection reaches cooperative setup with players 2, split 0 and the Crime War list. Verify transition 4 at dispatch, both menu mode resets and progress reset before list setup; preserve the unlock-all override.
- The first request names `cwrules.wve` (retail executable string); re-entry clears the pending movie without requesting it again. A non-3 selector leaves state unchanged. Exercise the live menu and show the old index filter fails the test.

## Status

PARTIAL (`task/1219-270`, extended by `task/1220-270`) - every Acceptance bullet of the handoff is proven by a test on the
production path, and the two `## Open` items are settled where the C reaches: the hub list selection
starts the selected Crime War mission through the module loader (the "CW" directory of
func_800833A8, not the Precinct Assault "PA" one), the hub list body draws the state markers, the level
badge and the progress bar of func_8007B460, and the progress window growth of func_800782EC is
reachable from a started Crime War mission. `task/1220-270` adds the two-player *frame*: a started
cooperative mission now presents the one shared view of its `+0x5C == 0` session instead of the
Precinct Assault split sub-screens. Still open: the front-end movie player (so `cwrules.wve` is
requested and reported, never played), four Crime War levels whose first walker actor `LevelScene`
rejects, and Kai's playtest bullet (see `## Open`).

## Implementation

- `src/FutureCop.Game/PrecinctAssaultFrontEnd.cs`: `SelectCrimeWar2P` (func_8007A450,
  `gSelectCrimeWar2P.c:44-65`, asm/main.s:123149-123183) — `action != 3` returns before any store;
  then `SavedCrimeWarProgress = 0`, `Session.Players = 2`, `Session.Split = 0`,
  `gAudioOptionsMenuMode` (0x800A377D) and `gCrimeWarHubMenuInputMode` (0x800A386D) are cleared,
  `CrimeWarProgress = 0` runs **before** `SetupCrimeWarMissionList` (func_800776B8,
  `gSetupCrimeWarMissionList.c:44-52`, which re-applies the unlock-all override), then
  `DeferredTransition = 4` and the one-shot `PendingMovie` from the new latch
  `CrimeWarRulesShown` (D_8009F3E7 gLayoutPointerFlagB, distinct from D_8009F3E6
  gLayoutPointerFlagA used for MultiBrf). `CrimeWarRulesMovieName = "cwrules.wve"` is D_80012088
  (verified in the disc image: file offset 0x2888).
- `tools/FcMainMenu/MenuFlow.cs`: main-menu accept covers entries 1/3/4, entry 1 dispatches
  `SelectCrimeWar2P(3)`; the pending movie is reported before the transition switch
  (gUpdateAndDrawFrontEndMenu.c:366-379, no decoder ported); transition 4 or 5 activates the
  player-setup descriptor of the session's player count (+0x0C, :401-404 / :405-413) with item
  mode 2 registered for two players (gSetupFrontEndMenus.c:171-179).
- `tests/FutureCop.Assets.Tests/MenuFlowTests.cs`: `NonConfirmSelectorLeavesCrimeWarStateUnchanged`,
  `ConfirmSelectorDispatchesTransitionFourAndRequestsTheRulesMovieOnce`,
  `CrimeWarRulesLatchIsSeparateFromThePrecinctAssaultBriefingLatch`,
  `UnlockAllFlagOutranksTheCrimeWarProgressReset`,
  `CooperativeEntryReachesTwoPlayerCrimeWarSetupFromTheLiveMenu`,
  `CooperativeReEntryDoesNotRequestTheRulesMovieAgain`. The two live tests drive `MenuFlow` with
  the real X11 keycodes against `build/disc/files/CW/FE.MIS`.
- `tools/FcMainMenu/MenuFlow.cs` (`MenuScreen.Hub` body of `Panel`): the list body is read from the
  active list table instead of `PrecinctAssaultMissionList`. func_8007B460 draws rows
  `i = D_8009F881 .. (sbyte)(D_8009F882 - D_8009F881 + 1) - 1` over `D_8009F884`, each row the record
  `D_8009B4E4[D_8009F884[i]]` whose name text id is the half-word at +0x10
  (`gDrawProfileSlotList.c:131-138,154,217`; `gDrawGameHubMenu.c:95-96` draws that list beside the
  board). `gSelectCrimeWar2P` bound `D_8009B724` through func_800776B8, so a Crime War session lists
  m2c/m3a/m3b/ov/m1a1/un/lax1/m4a1 in table order - one open row while `D_8009F3C0` is 0, all eight
  with it (`gSetupCrimeWarMissionList.c:41-52`). A window index outside the bound table is skipped
  rather than naming a record the list never held.
- `tools/FcMainMenu/MenuFlow.cs` (`HubRows`): the command rows follow the open descriptor instead of
  the session's player count. `D_800A3898` is the only hub registered with four rows
  (`D_8009BDB8`, `gSetupFrontEndMenus.c:188`); `D_800A3868` (six, `D_8009BD10`, `:180`) and
  `D_800A38C8` (six, `D_8009BE28`, `:195`) both carry six, and the text ids of `D_8009BD10` are the
  six of `D_8009BE28`, so a two-player Crime War session no longer drops Save and Password and its
  item 1 still opens the audio panel (`D_800A3778` at +0x08, `D_8009BD34`).
- `tests/FutureCop.Assets.Tests/MenuFlowTests.cs` (panel round):
  `CooperativeHubBodyIsTheCrimeWarListOverItsProgressWindow`,
  `UnlockAllOverrideListsEveryCrimeWarEntryInTableOrder`,
  `CooperativeHubKeepsTheSixCrimeWarCommandRows`,
  `SplitPrecinctAssaultHubKeepsTheFourCommandRows`. The helper `CooperativeHub()` drives the live menu
  (Down, Enter -> `gSelectCrimeWar2P`, P1 Enter + P2 H -> `D_800A3868`) with the real X11 keycodes and
  needs no disc: the archive path is a nonexistent one and the label resolver falls back to the
  record names, so these four are plain `[Fact]`s.

Measured mutations (each restored byte-identically, sha256 checked, rebuilt and re-run green:
`--filter "…~Cooperative|~CrimeWar|~NonConfirmSelector|~ConfirmSelector|~UnlockAllFlag"` gives
7 passed / 0 failed before and after, the seventh match being the existing
`PortraitPlaybackTests.CrimeWarPortrait_PlaysEveryThirtyTicks_FromTheRequestRingToThePanel`):

| mutation | result |
| --- | --- |
| `Menu.SelectedIndex is 1 or 3 or 4` → `is 3 or 4` (old filter) | 2 failed / 5 passed |
| `pa.DeferredTransition is 4 or 5` → `== 5` (transition 4 unhandled) | 2 failed / 5 passed |
| rules latch guard `if (CrimeWarRulesShown == 0)` removed | 2 failed / 5 passed |
| `if (action != 3) return;` removed from the selector | 1 failed / 6 passed |
| `CrimeWarProgress = 0;` removed before `SetupCrimeWarMissionList()` | 1 failed / 6 passed |

Measured mutations of the panel round (filter on the four tests above, 4 passed / 0 failed before and
after each restore, sha256 of `MenuFlow.cs` `1570e23c…401912` unchanged):

| mutation | result |
| --- | --- |
| `MissionList(pa.ListTable)` → `PrecinctAssaultMissionList` (old table) | 2 failed / 2 passed |
| window bound `pa.ListMax - pa.ListMin + 1` → `pa.ListCount` (old bound) | 1 failed / 3 passed |
| `HubRows` keyed on `Session.Players == 2` (old keying) | 1 failed / 3 passed |

Full suites at that head: Assets 5204 / 0 / 0 exit 0, Gpu 144 / 0 / 0 exit 0, `FcMainMenu` builds
with 0 warnings / 0 errors.

### `task/1219-270`: the Crime War mission start and the list body

- `tools/FcMainMenu/MenuFlow.cs` (`Hub` accept): a non-split confirm of the level list leaves
  `gDeferredTransition = 1` with the row's briefing movie instead of pushing a loadout panel
  (`gHandleProfileListItem.c:192-195`), so the accept now runs the driver's transition 1
  (`gUpdateAndDrawFrontEndMenu.c:384-400`): `+0x5C` (stage) is 0, so :393-399 activates the loadout
  descriptor of the session's player count (D_800A3658 for two players) and :376-382 plays/reports the
  row's movie. The panel switch itself is the new `EnterLoadout`, shared with the push branch
  (`gHandleProfileListItem.c:184-188`).
- `tools/FcMainMenu/MenuFlow.cs` (`MissionPath`, `_crimeWarDir`): the module name decides the directory
  exactly as func_800833A8 does - the five D_8009C1CC names get "PA", every other module "CW"
  (`gResolveModulePrefix.c:49-63`, `ModulePath.Prefix` of `name + ".mis"` after `gGameMain.c:150-152`)
  - and func_80024E3C concatenates prefix and name (`gStartModuleByName.c:59-66`). The "CW" directory
  is the front-end archive's own directory, so the eight D_8009B724 missions start from `CW/<name>.MIS`
  instead of loading the Precinct Assault "PA" path of the same name.
- `tools/FcMainMenu/MenuFlow.cs` (`SlotListRow`, new): the list body of func_8007B460 for one row -
  the name text id at +0x10 (:154), the state marker 0x5226 on the cursor row of row 0 while +0x5C == 1
  and the state is not 0xA (:161-166), the cleared marker 0xC8A when the row is below the progress
  counter or the state is 0xA in the one-player split layout (:157-160,169-181), the `%d` level badge
  clamp(state + 1, 1, 0xA) of D_8009F484 (:196-209) and the bar sprite of +0x12/+0x14 at +0x16/+0x18
  (:190-194,210-212,215). Only the cursor row reaches the marker code (:140-148,184-187). The text panel
  names the bar's sprite id and spells the badge out because a text row has no sprite position; a Crime
  War session (+0x5C == 0) draws names and bars only, like retail.
- `src/FutureCop.Game/PrecinctAssaultFrontEnd.cs`: `ListProgress` is `gCrimeWarProgress[gMissionListMode]`
  (D_8009F458/D_8009F459 indexed by D_8009F889, `gDrawProfileSlotList.c:157,190`), `PendingScreenState`
  is D_8009F9A8, and `ResumeFrontEndForReturnMode` ports func_800782EC's Crime War branch
  (`gResumeFrontEndForReturnMode.c:65-83`); `MenuFlow.LeaveScene` runs it where gSetupFrontEndMenus does
  (`gSetupFrontEndMenus.c:276`). Modes 2/3 of that function are not ported.
- `tests/FutureCop.Assets.Tests/CrimeWarEntryTests.cs` (new, 6 tests): the handoff through the live menu
  down to the level start (asset-free path assertion + the retail start of `CW/M2C.MIS` and of the
  second row `CW/M3B.MIS`), the two split-layout list bodies (marker 0x5226 with badge 1 and bar
  +0x14; unlock-all marker 0xC8A with badge 10 and bar +0x12), the progress window growth after leaving
  the started mission (counter 1, cursor 1, window 1, D_8009FA10 = 1, and the body's completed row 0 bar
  +0x12 against the new cursor row) and the guard that a Precinct Assault return mode 2 leaves the split
  window alone. `tests/FutureCop.Assets.Tests/MenuFlowTests.cs`: the two existing Crime War body tests
  now expect the bar field.

Measured mutations of this round (filter `~CrimeWarEntryTests|~Cooperative|~UnlockAllOverride|~HubBody`:
11 passed / 0 failed before and after each restore; `sha256sum` of `MenuFlow.cs`
`c3243eb3...c18072` and of `PrecinctAssaultFrontEnd.cs` `729c264c...7519b6f` unchanged, rebuilt each
time without `--no-build`):

| mutation | result |
| --- | --- |
| `MissionPath` directory always `_missionDir` (old level start) | 3 failed / 8 passed |
| `else if (pa.DeferredTransition == 1)` → `== 99` (old hub accept) | 3 failed / 8 passed |
| `FrontEnd.ResumeFrontEndForReturnMode();` commented out in `LeaveScene` | 1 failed / 10 passed |
| bar/marker progress source `pa.ListProgress` → `0` | 2 failed / 9 passed |
| `row += $" level {level}";` removed (badge arm) | 2 failed / 9 passed |
| `row += " " + label(0x5226, ...)` removed (marker arm) | 1 failed / 10 passed |
| `twoPlayerLayout && state == 0xA` → `state == 0x9` | 1 failed / 10 passed |
| `if (ReturnMode != 1) return;` removed (mode guard) | 1 failed / 10 passed |

Full suites at this head: Assets 5250 / 0 / 0 exit 0, Gpu 144 / 0 / 0 exit 0, `FcMainMenu` builds with
0 warnings / 0 errors. No golden vector was re-pinned.

### `task/1220-270`: the single-view two-player frame

- `tools/FcMainMenu/MenuFlow.cs` (`SplitView`, new): the view layout of a two-player frame follows
  `gGameSession->unk5C` (`D_8009FA94` + 0x5C), not the joined player count. It is 1 in Precinct Assault
  (`gSelectPrecinctAssault1P.c:57`, `gSelectPrecinctAssault2P.c:52`) and 0 in Crime War
  (`gSelectCrimeWar2P.c:54`), which is the same word the hub uses to pick the no-split two-player
  descriptor `D_800A3868` instead of `D_800A3898` (`gSetupFrontEndMenus.c:180-188`). `RenderLevelViews`
  therefore runs `Level.RenderSplit(Camera, SecondCamera)` only for `+0x5C == 1` and the one shared
  full-width view (`LevelScene.Render`, OFX 0xA0, 0x140 columns) for `+0x5C == 0`; the split
  sub-screens are the two draw areas of `gSubmitRenderFrame.c:251-289` that the split frame opens with
  its two `gEndSubScreenFrame` calls (`gRunSessionFrame.c:275,313`).
- `tools/FcMainMenu/MenuFlow.cs` (`Advance`): every two-player session still drives
  `Level.AdvanceSplitFrame`, i.e. both game records are stepped and both pad words decoded
  (`gRunSessionFrame.c:184-187`); the simulation block `:216-231` carries no `+0x5C` term, only the
  pause/map gate `:207,211` and the pause sound `:327` read the session word. The old code named that
  variable `split` although it only meant "a second player joined".
- `tools/FcMainMenu/MenuFlow.cs` (`PaintLevelHud`, unchanged): `gDrawInGameHud` has no `+0x5C` layout
  branch - its only read of the session word is the score-block return at `:213`, already modelled -
  so both game records keep drawing their own slot's HUD (`gDrawInGameHud.c:207,210,229`), and the
  port keeps `HudViewport.For(side)` for both passes.
- `tests/FutureCop.Assets.Tests/CrimeWarSingleViewFrameTests.cs` (new, 2 `[RetailFact]`s): the
  production path main menu Down -> cooperative setup -> non-split hub -> row 0 -> loadout ->
  `CW/M2C.MIS` -> three `Advance` frames -> `RenderScene`. `StartedCooperativeMission…` asserts
  players 2 / split 0 / second player joined, then that both `RenderSplit` pass records stay null
  (no sub-screen pass) while the shared view drew (`VisibleCells > 0`, `TilePackets > 0`, a non-black
  frame). `SplitSessionWordKeepsTheTwoSubScreenPasses` renders the identical frame with the session
  word set to 1 and gets both pass records back, so the gate reads `+0x5C` and not the player count.

Full suites at this head: Assets 5302 / 0 / 0 exit 0 (the two new tests included), Gpu 144 / 0 / 0 exit
0; no golden vector was re-pinned.

Measured mutation (old player-count gate `Level!.SecondPlayer is not null` as the render condition;
`sha256sum` of `MenuFlow.cs` `bcdde39e…e491c57b` before and after, rebuilt without `--no-build` each
time): filter `FullyQualifiedName~CrimeWarSingleViewFrameTests` gives 2 passed / 0 failed before, **1
failed / 1 passed** with the mutation (`Assert.Null() Failure: Value is not null` on
`LastSplitPasses[0]`), and 2 passed / 0 failed after the byte-identical restore. Precinct Assault
split-screen tests (`SplitScreenViewTests`, `SplitScreenFrameDriverTests`, `SplitSinkTests`,
`HudLiveFeedTests`' two-player cases) stay green unchanged; no golden vector was re-pinned.

## Open

- The two-player Crime War *frame* is now single-view (`task/1220-270`, see `## Implementation`), but
  nothing of the campaign beyond that frame is claimed: objectives, mission flow,
  `gPlayCrimeWarMissionMovies` and the radar's other-side record of `gDrawRadarMarkers.c:114` (ported in
  todo 96) stay outside this entry. The frame's own pause/map path
  (`gRunSessionFrame.c:207,211,327`) and the per-view text banner (`:249-260,286-297`) are not part of
  the port's scene path.
- Four of the eight Crime War levels (`m3a`, `ov`, `m1a1`, `m4a1`; measured with `LevelScene` +
  `EnableMechMovement`) stop on `InvalidDataException: Actor N has no supported WALK spawn record`;
  `m2c`, `m3b`, `un` and `lax1` start. That is a spawn-table gap of the level loader, not of this
  entry path (the resolved file is `CW/<name>.MIS` in every case).
- Kai's playtest bullet of the original Acceptance (a human confirming 2 PLAYER COOPERATIVE in-game)
  is not a code deliverable and stays unproven here.
- `cwrules.wve` is requested (reported on stdout) but never decoded/played; movie playback is
  unported for every front-end movie, not just this one. Only the `WVE` demuxer and the `MDEC` frame
  decoder exist (`src/FutureCop.Assets/WveMovieReader.cs`, `MdecFrameDecoder.cs`); the timed player,
  its audio stream and the front-end movie screen of `gPlayCrimeWarMissionMovies` are not ported.
