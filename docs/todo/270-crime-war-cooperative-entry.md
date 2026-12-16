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
cooperative mission renders both split sub-screens by the player-count rule of
`gRunScreenModule.c:80`, and its `+0x5C == 0` mode word only drops the Precinct Assault score block
(`gDrawInGameHud.c:213`). `task/1221-270` closes the front-end movie item: the pending clip
(`cwrules.wve` of gSelectCrimeWar2P, the `brf*.wve` of a Crime War row) is now played through the
ported player with gPlayMovieClip's small layout before the transition continues
(`gUpdateAndDrawFrontEndMenu.c:376-382`), and a clip the disc does not carry fails soft. Still open:
four Crime War levels whose first walker actor `LevelScene` rejects, and Kai's playtest bullet (see
`## Open`).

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

### `task/1221-270`: the pending front-end movie

`--filter FullyQualifiedName~FrontEndMovieTests` gives 5 passed / 0 failed / 0 skipped before and after;
the `PendingMovie`-path mutation below fails 2 of them.

| mutation | result |
| --- | --- |
| `FrontEndMovies.Play(name, FrontEndMovie.SmallLayout)` → a bare `new FrontEndMoviePlay(..., null, null)` (playback arm disabled) | 2 failed / 3 passed |

`MenuFlow.cs` sha256 `db14fc3d1baf198f733504563084d44d2b1d930da2730ac9af91c4a93d54f5d0` before and
after the mutation, rebuilt without `--no-build` each time. `MenuFlowTests`, `CrimeWarEntryTests` and
`BootIntroMovieTests` stay green (83 / 0 / 0).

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

### `task/1220-270`: the two-player Crime War frame

- `tools/FcMainMenu/MenuFlow.cs` (`SplitView`): the view layout follows the player count and nothing
  else. `gPlayerCount == 2` dispatches `gRunSessionFrame` instead of `gRunSoloSessionFrame`
  (`gRunGameFrameLoop.c:130-134`), that frame runs both sub-screens unconditionally (`:236-313`), each
  sub-screen opens a 0xA0-wide draw area over the two-player geometry of
  `gSetGeomOffsetAndH((gPlayerCount == 1) ? 0xA0 : 0x50, 0x78, 0x200)` (`gRunScreenModule.c:80`,
  `gSubmitRenderFrame.c:251-290`), and `gDrawInGameHud.c:210-211` draws the centre divider for
  `gPlayerCount >= 2`. `RenderLevelViews` therefore runs `Level.RenderSplit(Camera, SecondCamera)` for
  every two-player session, Crime War included; the joined-one-player frame keeps
  `LevelScene.Render` (OFX 0xA0, 0x140 columns).
- The `+0x5C` word (`D_8009FA94` + 0x5C, `gGameSession->unk5C`) is the game-mode word, not a layout
  flag: 0 in Crime War (`gSelectCrimeWar2P.c:54`), 1 in Precinct Assault
  (`gSelectPrecinctAssault1P.c:57`, `gSelectPrecinctAssault2P.c:52`). The frame's own reads are the
  pause/map gate `gRunSessionFrame.c:207,211` (a Crime War map freezes both players together,
  `flags |= 0x20`) and the pause sound's owner `:327`; `MenuFlow.Advance` keeps
  `FrontEnd.Session.Split` for exactly those two gates (`:208`, `gApplyPlayerResupply.c:138`), never
  for the layout. `gDrawInGameHud.c:213` is the third reader - `mode != 1` returns before the score
  plates, which `HudDraw` ports as its `session.Mode != 1` gate.
- `tools/FcMainMenu/MenuFlow.cs` (`Advance`): every two-player session drives
  `Level.AdvanceSplitFrame`, i.e. both game records are stepped and both pad words decoded
  (`gRunSessionFrame.c:184-187`); the simulation block `:216-231` carries no `+0x5C` term. The old
  code named that variable `split` although it only meant "a second player joined".
- `tools/FcMainMenu/MenuFlow.cs` (`PaintLevelHud`, unchanged): `gDrawInGameHud` has no `+0x5C` layout
  branch - its only read of the session word is the score-block return at `:213`, already modelled -
  so both game records keep drawing their own slot's HUD (`gDrawInGameHud.c:207,210,229`), and the
  port keeps `HudViewport.For(side)` for both passes.
- `src/FutureCop.Assets/FrontEndMovie.cs`: gPlayMovieClip (func_80082DDC, `gPlayMovieClip.c:39-62`) —
  `Request(name, layout)` builds the "%s%s" draw of D_8009F4AC over the D_8009F3D0 prefix (layout 1:
  mode 0x26 at (0x20, 0x31) 0x100 x 0x90, `:52-55`; layouts 0/2: mode 4 at (0, 0x18) 0x140 x 0xC0,
  `:56-60`, the boot geometry) and `Play` resolves the resource in the extracted disc root
  case-insensitively, opens a `WveMoviePlayer` and presents every decoded frame through the
  `IMovieFrameSink` at the layout origin. A name the disc does not carry opens and closes the draw and
  decodes nothing (`gPlayVideoFile.c:149-153` returns 0). `FrontEndMoviePlayer` is the per-session
  instance the host wires with its window sink and movie clock; it records every request in `Plays`.
  The `IMovieVideoSurface` page bridge of `gPlayVideoFile.c:156-227,245-309` is optional: without it
  only the 0x04 page bit is dropped, because the sink paints the same rectangle the conversion masks
  out (x 0x20..0x120, y 0x31..0xC1).
- `tools/FcMainMenu/MenuFlow.cs` (`PlayPendingMovie`): both deferred-transition sites (main-menu accept
  of entry 1/3/4 and the Crime War hub confirm, `gUpdateAndDrawFrontEndMenu.c:376-382`) now play
  `FrontEnd.PendingMovie` with layout 1 through `FrontEndMovies` before the transition switch. The
  `PendingMovie`/`CrimeWarRulesShown` latch is untouched — the capture is still set once per latch, so
  re-entry plays nothing — and a host without a movie player keeps the old "Movie not yet played"
  report (which is what the asset-free hosts and `CrimeWarEntryTests` see).
- `tools/FcMainMenu/Program.cs`: the launcher attaches `FrontEndMovies` to the window's
  `WindowMovieSink` and a `StopwatchMovieClock`, with the boot sequence's Cross skip poll. The boot
  audio transport is disposed with its block, so the demux only counts the clip's audio chunks.
- `tests/FutureCop.Assets.Tests/FrontEndMovieTests.cs` (`FrontEndMovieTests`): the live menu path
  (Down, Enter against a nonexistent archive) plays `cwrules.wve` once with the small-layout draw and
  fails soft without a disc, re-entry plays nothing, the hub row confirm plays `brfm2c.wve` after it,
  the wide layouts map to the boot geometry, and a `[RetailFact]` plays the shipped `MOVIES/CWRULES.WVE`
  through the player (frames presented, one clock reset, written at (0x20, 0x31)).
- `tests/FutureCop.Assets.Tests/CrimeWarSingleViewFrameTests.cs` (`CrimeWarSplitFrameTests`, 2
  `[RetailFact]`s; the file name is the one this todo created, the class now names what it proves): the
  production path main menu Down -> cooperative setup -> non-split hub -> row 0 -> loadout ->
  `CW/M2C.MIS` -> three `Advance` frames -> `RenderScene`. `StartedCooperativeMission…` asserts players
  2 / mode word 0 / second player joined, then both `RenderSplit` pass records with the two-player
  geometry (pass 0 at OFX 0x50 over columns [0, 0xA0), pass 1 with draw offset 0xA0 over [0xA0, 0x140)),
  lit pixels in both halves of the presented frame, and the HUD gate: `ScoreSession` gives `Mode` 0 and
  `HudDraw.Draw` emits no score plate while the same block with `Mode` 1 emits plate and number
  (`gDrawInGameHud.c:213`). `ModeWordDoesNotChangeTheSubScreenPasses` flips `Session.Split` to 1 on the
  started Crime War mission and gets the identical two passes back, so the layout reads the player
  count and not the word.

Full suites at this head (measured in the rework worktree `task/1220-270fix`, base `986e2a9`): Assets
5308 / 0 / 0 exit 0 (the two new tests included), Gpu 144 / 0 / 0 exit 0; no golden vector was
re-pinned.

Measured mutation (the reverted gate `Level?.SecondPlayer is not null && FrontEnd.Session.Split != 0`
as the render condition; `sha256sum` of `MenuFlow.cs` `20507861…874389` before and after, rebuilt
without `--no-build` each time): filter `FullyQualifiedName~CrimeWarSplitFrameTests` gives 2 passed / 0
failed before, **2 failed / 0 passed** with the mutation (`Assert.NotNull() Failure: Value is null` on
`LastSplitPasses[0]` in both tests), and 2 passed / 0 failed after the byte-identical restore. Precinct
Assault split-screen tests (`SplitScreenViewTests`, `SplitScreenFrameDriverTests`, `SplitSinkTests`,
`HudLiveFeedTests`' two-player cases) stay green unchanged; no golden vector was re-pinned.

## Open

- The two-player Crime War frame is split, like Precinct Assault (`task/1220-270`, see
  `## Implementation`): the layout is chosen by the player count (`gRunScreenModule.c:80`,
  `gRunGameFrameLoop.c:130-134`), so both sub-screens of `gRunSessionFrame.c:236-313` run, while the
  `+0x5C == 0` mode word keeps only its three frame reads (the both-players pause of `:207,211`, the
  pause sound of `:327` and the score-block return of `gDrawInGameHud.c:213`). Nothing of the campaign
  beyond that frame is claimed: objectives, mission flow, `gPlayCrimeWarMissionMovies` and the radar's
  other-side record of `gDrawRadarMarkers.c:114` (ported in todo 96) stay outside this entry. The
  frame's per-view text banner (`gRunSessionFrame.c:249-260,286-297`) is not part of the port's scene
  path.
- Four of the eight Crime War levels (`m3a`, `ov`, `m1a1`, `m4a1`; measured with `LevelScene` +
  `EnableMechMovement`) stop on `InvalidDataException: Actor N has no supported WALK spawn record`;
  `m2c`, `m3b`, `un` and `lax1` start. That is a spawn-table gap of the level loader, not of this
  entry path (the resolved file is `CW/<name>.MIS` in every case).
- Kai's playtest bullet of the original Acceptance (a human confirming 2 PLAYER COOPERATIVE in-game)
  is not a code deliverable and stays unproven here.
- Front-end movie playback is wired for the two pending-movie sites of
  `gUpdateAndDrawFrontEndMenu.c:376-382` only. `gPlayMovieClip`'s remaining callers (the attract loop
  `:173`, the credits of `gResetProfileListState.c:58`, `gPlayCrimeWarMissionMovies.c:47,55`,
  `gPlayPrecinctMissionMovies.c:44,52`) and the movie *screens* those functions set up are still
  unported. Movie audio is not routed on the front-end path yet: the launcher's clock is the host
  stopwatch, so the clip's audio chunks are counted (`MoviePlaybackResult.AudioChunks`) and not mixed.
- `gPlayMovieClip`'s audio and timing guard is not ported: `gSetAudioPlaybackEnabled(0/1)`
  (`gPlayMovieClip.c:45,58`) and the `gIdleDeadline += gFrameTickCounter - start` correction
  (`:60`, with `gOverlayDelay = -1` at `:59`). Menu music can therefore continue over the clip, and
  the clip's playback time is not subtracted from any idle deadline (the port has no idle deadline).
