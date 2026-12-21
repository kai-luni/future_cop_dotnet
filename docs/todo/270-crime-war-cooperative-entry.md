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
Delivered in pkg 1223 (task/1223-270); the residual criteria in Open remain open.

PARTIAL — 2026-12-20, base `d122c97`, branch `task/1223-270`: the gPlayMovieClip audio/timing
guards and the front-end clip audio mixing are ported. `tools/FcMainMenu/MenuFlow.cs` carries the
guard state and logic where the test project reaches it: `FrameTickCounter` (D_8009FA2C, :186; +5 per
front-end frame in `AdvanceFrontEnd` :1399 per gFrameCallback.c:60, and +5 per waited movie vblank via
`AdvanceMovieWaitFrame` :194), `IdleDeadline` (D_8009F870, :202), `OverlayDelay` (D_8009F874, :209,
initialized -1 like gSetupFrontEndMenus.c:153), `AudioPlaybackEnabled`/`AudioPlaybackEnabledChanged`
(:216,:223) and the new `FrameTickMovieClock` (:1643) — an IMovieAudioClock decorator that adds the
+5 on each clock `Wait()` (the demux deadline spin of gMovieStreamDemux.c:185-187 calls gVSyncWait(0)
per pass, one vblank each) and delegates the audio transport calls so the chunks keep flowing to the
mixer. `PlayPendingMovie` (:676) now runs the retail sequence of gPlayMovieClip.c:44-59 around the
clip: save the counter and `SetAudioPlaybackEnabled(false)` (:45) before the draw, play, then
`SetAudioPlaybackEnabled(true)` (:57), `OverlayDelay = -1` (:58) and `IdleDeadline += FrameTickCounter
- start` (:59), in that order; the disable halts the attached front-end mixer (`StopAll`,
gSoundHaltAllVoices(0)) and raises the event, the enable only raises it (retail restarts the stream,
not the halted effect voices). `tools/FcMainMenu/Program.cs`: the boot transport (`BootMovieAudio`,
renamed `MovieAudio` :164) now lives for the whole session instead of being disposed after the boot
block, and both the boot sequence and `flow.FrontEndMovies` play through one
`FrameTickMovieClock(flow, movieAudio.Clock)` (:55) — the front-end clips' audio chunks are mixed
through the SoundMixer voice-22/23 pw-play transport instead of only counted, and the
`StopwatchMovieClock` pacing is gone (todo 286 decision extended: without the transport the movies
are skipped, not stopwatch-paced). `MenuAudio` gained `SetPlaybackEnabled` (:309): the
`AudioPlaybackEnabledChanged` handler (:78) halts the music stream while a clip plays (silence to the
pipe, voices already stopped by MenuFlow) and resumes it at its current position after — the C
evidence (gSetAudioPlaybackEnabled.c:31-39) does not show a rewind, so none is invented. New file
`tests/FutureCop.Assets.Tests/FrontEndMovieGuardTests.cs` (class `FrontEndMovieGuardTests`, 5 tests:
3 `[Fact]`s + 2 `[RetailFact]`s) drives the live menu path: guard ordering/values around a missing
resource (disable before the draw opens, re-enable after it closes, :58/:59 still pending at the
re-enable), per-frame +5, a synthetic audio-only clip whose chunks reach a real `SoundMixer` at their
file offsets, the shipped cwrules.wve with a deterministic clock (1303 frames, 326 au00/au01 chunks,
1302 waits, idle deadline + 5 x waits, gMovieAudioStart once between the first and second present per
gMovieStreamDemux.c:178-181) and the same clip through the real mixer transport with a hot mixing
consumer (326 chunks at their retail offsets, `TotalMovieChunksReceived` 326).

Filtered Retail-required results at this base (test-project build exit 0, 26 warnings; FcMainMenu
build exit 0, 3 warnings / 0 errors; every filter ran with `FC_REQUIRE_RETAIL=1`,
`FC_RETAIL_DISC=$PWD/build/disc/files`, `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39` and
`--no-build -m:1`; counts are Failed/Passed/Skipped):

| `FullyQualifiedName~` filter | exit | F / P / S |
| --- | --- | --- |
| `FrontEndMovieGuardTests` | 0 | 0 / 5 / 0 |
| `MenuFlowTests` | 0 | 0 / 76 / 0 |
| `FrontEndMovieTests` | 0 | 0 / 5 / 0 |
| `FrontEndBackdropPictureTests` | 0 | 0 / 13 / 0 |
| `FrontEndBackdropPanelMappingTests` | 0 | 0 / 18 / 0 |
| `BootIntroMovieTests` | 0 | 0 / 5 / 0 |
| `MovieAudioTests` | 0 | 0 / 10 / 0 |

Mutation witness (each armed on `tools/FcMainMenu/MenuFlow.cs`, forced
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental` exit 0,
then `FullyQualifiedName~FrontEndMovieGuardTests` red, restored byte-identically from a pre-mutation
copy — the work was uncommitted, so `git checkout --` was not usable — sha256 before and after every
restore `5eabde51a20f1db4309a7f6cbe5f322364f2509dd0973f5204470d6105dd8761`, final rebuild exit 0 and
rerun exit 0, 0 failed / 5 passed / 0 skipped):

| mutation | red result (F / P / S) |
| --- | --- |
| `SetAudioPlaybackEnabled(false);` commented out (:45 disable) | 2 / 3 / 0 |
| `SetAudioPlaybackEnabled(true);` commented out (:57 re-enable) | 2 / 3 / 0 |
| `OverlayDelay = -1;` → `OverlayDelay = 0;` (:58) | 2 / 3 / 0 |
| `IdleDeadline += FrameTickCounter - start;` → `+= 0;` (:59) | 1 / 4 / 0 |
| `AdvanceMovieWaitFrame()` body emptied (wait-tick +5) | 1 / 4 / 0 |
| `FrameTickMovieClock.PushAudio/PushSplitAudio` delegation emptied | 3 / 2 / 0 |
| `FrameTickCounter += FrameTickStep;` removed from `AdvanceFrontEnd` | 1 / 4 / 0 |

What remains open for these guards: Kai's audible check (no device, window or listening playtest was
performed here; the mixing is proven by chunk counts and bytes, not by ear), the idle deadline still
has no ported reader (the attract loop of gUpdateAndDrawFrontEndMenu.c:166-178, including the :166
button-change reset, is unported) and `OverlayDelay` no ported reader (the gComposeScreenSlices slice
cache), and scene frames do not advance `FrameTickCounter` yet. One observation for a future task,
not changed here (src/FutureCop.Audio was out of scope): `SoundMixer.MixAdditive` advances the movie
stream's consumed-sample count per mixed output frame even when the ring is empty, so a consumer that
outpaces the demux free-runs the movie clock ahead of the frame deadlines; the launcher's pw-play
writer paces it in real time, which masks this.

PARTIAL — 2026-12-20, package base `4a190bb1b1a9cc3c43110d746c24c04f0d130178`, branch
`task/1222-270`. New file `tests/FutureCop.Assets.Tests/CrimeWarCoopListMarkerTests.cs`
(class `CrimeWarCoopListMarkerTests`, 3 `[Fact]`s) drives the Crime War 2 PLAYER COOPERATIVE
state through the live menu (Down, Enter -> `gSelectCrimeWar2P`, P1 Enter + P2 H -> hub
D_800A3868, Enter opens the list) and reads the list body back through the production
`MenuFlow.Panel` -> `SlotListRow` path against the nonexistent archive path, so the label
resolver falls back to the record names. Citation correction: the assignment named
`src/FutureCop.Game/MenuFlow.cs` around :1025-1045; the port reader is
`tools/FcMainMenu/MenuFlow.cs` `SlotListRow` :1015-1046 with the mode gates at :1025
(`twoPlayerLayout = Session.Split == 1 && Session.Players == 1`), :1031 (0x5226 gate), :1033
(state-0xA cleared arm) and :1037-1044 (badge and bar switch). C re-checked read-only:
`gDrawProfileSlotList.c:157-160,161-166,169-181,190-194,196-213,215`. No divergence from the C
was found on any probed arm, so no src/ change was made.

- `CooperativeListBodyInModeZeroDrawsNameAndBarOnly`: with the words `gSelectCrimeWar2P` set
  (+0x5C = 0, +0x0C = 2) and progress 0, the cursor row reads `> m2c bar 0x24` — no 0x5226
  marker (:164-166 needs +0x5C == 1), no 0xC8A (row not below the counter, :157-160), no level
  badge (:196-209 needs +0x5C == 1 and +0x0C == 1).
- `CooperativeListMarkerAndBadgeReadTheSessionModeWords`: the same cooperative list state read
  back after setting the session words the way the other selectors set them. +0x5C = 1 alone
  (players still 2) gives `> m2c id 0x5226 bar 0x24` — the marker gate reads +0x5C only — while
  the badge stays away; +0x0C = 1 as well gives `> m2c id 0x5226 level 1 bar 0x24`
  (clamp(state + 1, 1, 0xA) = 1, bar keeps the +0x14 sprite). No retail path draws the Crime War
  table with +0x5C == 1, so these positive arms are reader probes, not retail-reachable states.
- `CooperativeListClearedMarkerBelowProgressIgnoresTheModeWord`: the unlock-all override
  (D_8009F3C0 = 1 before the accept) leaves progress 8 over the eight-row window; the cleared
  marker 0xC8A follows the cursor with the mode word still 0 (:157-160 precedes every mode gate),
  no row draws a badge and every bar uses the +0x12 sprite.

Filtered Retail-required results at this base (test-project build exit 0, 27 warnings; every
filter ran with `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39` and `--no-build -m:1`):

| `FullyQualifiedName~` filter | exit | F / P / S |
| --- | --- | --- |
| `CrimeWarCoopListMarkerTests` | 0 | 0 / 3 / 0 |
| `CrimeWarEntryTests` | 0 | 0 / 6 / 0 |
| `CrimeWarSplitFrameTests` | 0 | 0 / 2 / 0 |

Mutation witness: dropping `pa.Session.Split == 1 &&` from the 0x5226 gate at
`tools/FcMainMenu/MenuFlow.cs:1031`, forced
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental`
(exit 0), then `FullyQualifiedName~CrimeWarCoopListMarkerTests` went red, exit 1, 2 failed /
1 passed / 0 skipped — the two mode-0 assertions fail with `> m2c id 0x5226 bar 0x24` where
`> m2c bar 0x24` was expected, while the below-progress test stays green because its cursor row
takes the :157-160 arm. `git checkout -- tools/FcMainMenu/MenuFlow.cs` restored the file
byte-identically (SHA-256 before and after:
`6e5a87baf76d693aba36572ac30850d8badb0d7f3dffd51ed414144857b4a0eb`), the forced rebuild exited 0
and the rerun exited 0, 0 failed / 3 passed / 0 skipped (`CrimeWarEntryTests` 0 / 6 / 0,
`CrimeWarSplitFrameTests` 0 / 2 / 0). No full suite, asset-free CI or playtest was run in this
assignment.

PARTIAL — 2026-12-20, package base `80d974194737fe251f2778e1af804f1bf99079d3`.
`MenuFlowTests.CooperativeLiveHandoffObservesTransitionResetsAndListOrdering`
starts both descriptor bytes and both progress bytes nonzero, drives Down and
Enter on `MenuFlow`, and observes the pending movie report before the live
transition switch. It observes transition 4, both zero mode bytes and the bound
list; both normal and unlock-all paths are checked. On unlock-all the list
setup's progress values of 8 survive the selector's prior resets, an observable
ordering witness (not a callback intercept). C `gSelectCrimeWar2P.c:44-66`,
`gSetupCrimeWarMissionList.c:39-53` and
`gUpdateAndDrawFrontEndMenu.c:374-383,401-404` establish the respective order.

A Retail-required, real-menu level-start census selected all eight unlocked
Crime War rows and confirmed both players: M2C, M3B, UN and LAX1 entered
Scene; M3A, OV, M1A1 and M4A1 remained in Loadout with `Actor <id> has no
supported WALK spawn record`. HK, tested via the two-player Precinct Assault
menu, failed likewise. The actual actor IDs, disc offsets, C spawn/form path,
and a future regression requirement are in the negative-heading start report. No retail console run is
claimed. The four passing Crime War starts also have a persistent test checking
both bodies; the failure census was diagnostic, not a green assertion that a
throw is correct.

Test-project build exited 0 (baseline had 27 warnings); Retail-required
`FullyQualifiedName~MenuFlowTests` exited 0, 0 failed / 75 passed / 0 skipped;
`FullyQualifiedName~CrimeWarEntryTests` exited 0, 0 / 6 / 0. Baseline combined
filter was 0 / 78 / 0. The mode-byte reset mutation witness was recorded by the
lead after this worker's attempt was blocked (no approval channel): commenting
out `SetMenuByte(0x800A377D, 0);   // gAudioOptionsMenuMode` at
`src/FutureCop.Game/PrecinctAssaultFrontEnd.cs:229` (in `SelectCrimeWar2P`,
before `DeferredTransition = 4` is set), forced
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1
--no-incremental` (exit 0), then `dotnet test` with `--no-build -m:1 --filter
"FullyQualifiedName~MenuFlowTests"` went red, exit 1, 2 failed / 73 passed /
0 skipped — the 'both mode bytes zero after transition 4' assertion fails in
both rows of `CooperativeLiveHandoffObservesTransitionResetsAndListOrdering`
(unlockAll False and True). `git checkout -- src/FutureCop.Game/PrecinctAssaultFrontEnd.cs`
restored the file byte-identically (SHA-256 before and after:
`729c264c42912aa65399ea2597fb21c18057b4f886a3173fc942cdc0d7519b6f`), the
non-incremental rebuild exited 0 and the rerun exited 0, 0 failed / 75 passed /
0 skipped.

The ordering mutation witness was also measured by the lead: moving
`CrimeWarProgress = 0;` to after `SetupCrimeWarMissionList();` in the same
method (`src/FutureCop.Game/PrecinctAssaultFrontEnd.cs:231-232`), forced
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1
--no-incremental` (exit 0), then `dotnet test` with `--no-build -m:1 --filter
"FullyQualifiedName~CooperativeLiveHandoff"` went red, exit 1, 1 failed /
1 passed / 0 skipped — only the unlockAll=True row of
`CooperativeLiveHandoffObservesTransitionResetsAndListOrdering` failed.
`git checkout -- src/FutureCop.Game/PrecinctAssaultFrontEnd.cs` restored the
file byte-identically (SHA-256 before and after:
`729c264c42912aa65399ea2597fb21c18057b4f886a3173fc942cdc0d7519b6f`), the
non-incremental rebuild exited 0 and the rerun exited 0, 0 failed / 2 passed /
0 skipped. This settles the ordering item that Open previously listed as
pending.
No full suite, asset-free CI or playtest was run in this assignment.

PARTIAL — re-verified at package base `7bcba6b137c1bcf2be8a763082ce01bca64359d2`, branch
`task/1219-270` (docs-only re-verification: filtered classes only, never the full suite; no
playtest). No file this todo cites changed since the previous re-verification at `b4207f1a`:
`git diff --name-only b4207f1a..HEAD` lists only the new RPNS test files
(`tests/FutureCop.Assets.Tests/Rpns*Tests.cs`), `tests/golden/rpns-extra-294..298.vectors` and
docs, and `tools/FcMainMenu/MenuFlow.cs` still hashes to the `6e5a87ba…a0eb` recorded below, so
the proof gaps and open criteria are unchanged. Test-project build exit 0, 27 warnings; every
filter below ran with `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39` and `--no-build -m:1`:

| `FullyQualifiedName~` filter | exit | F / P / S |
| --- | --- | --- |
| `HudLiveFeedTests` | 0 | 0 / 11 / 0 |
| `MenuFlowTests` | 0 | 0 / 72 / 0 |
| `PortraitPlaybackTests` | 0 | 0 / 8 / 0 |
| `FrontEndMovieTests` | 0 | 0 / 5 / 0 |
| `CrimeWarEntryTests` | 0 | 0 / 6 / 0 |
| `BootIntroMovieTests` | 0 | 0 / 5 / 0 |
| `CrimeWarSplitFrameTests` | 0 | 0 / 2 / 0 |

`FullyQualifiedName~CrimeWarSingleViewFrameTests` (the file name) still exits 0 with **no
matching tests**; the class is `CrimeWarSplitFrameTests` at `CrimeWarSingleViewFrameTests.cs:18`.

Witness re-reproduced: at `MenuFlow.cs:1459` the split gate `Level?.SecondPlayer is not null`
gained `&& FrontEnd.Session.Split != 0`; after a forced
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-incremental -m:1`
(exit 0), `FullyQualifiedName~CrimeWarSplitFrameTests` went red, exit 1, 2 failed / 0 passed /
0 skipped — `StartedCooperativeMissionRendersBothSplitSubScreens` and
`ModeWordDoesNotChangeTheSubScreenPasses`, both `Assert.NotNull() Failure: Value is null`.
`git checkout --` restored the file byte-identically (SHA-256
`6e5a87baf76d693aba36572ac30850d8badb0d7f3dffd51ed414144857b4a0eb` before and after), the forced
rebuild exited 0 and the filter returned exit 0, 0 failed / 2 passed / 0 skipped.

Citation re-pin at this head: five numbers in the history block below were off by one or covered
too little and are corrected in place — `CrimeWarEntryTests.cs:192-212` → `:192-213`,
`:138-182` → `:143-183`, `CrimeWarSingleViewFrameTests.cs:86-164` → `:86-165`,
`MenuFlowTests.cs:95-190` → `:95-235`, `MenuFlow.cs:621-630` → `:621-633`. Every other port
citation this verification relies on was re-checked against the files at this head and holds:
`PrecinctAssaultFrontEnd.cs:224-235`, `MenuFlow.cs:312-332,323,416-424,423,811-833,1025-1045,1459`,
`HudLiveFeedTests.cs:489-509`, `CrimeWarEntryTests.cs:63-136`,
`CrimeWarSingleViewFrameTests.cs:18`. C spot-checks (read-only) also hold:
`gSelectCrimeWar2P.c:44-65`, `gPlayMovieClip.c` (60 lines; `:45,47-50,51-55,57-59`),
`gRunSessionFrame.c:198,207,211,247,256-260,286,293-297,327`, `gDrawInGameHud.c:210-211,213`,
`gDrawProfileSlotList.c:164-165,169-180,196-215`, `gUpdateAndDrawFrontEndMenu.c:376-382,401-404`.

What stays open: everything in `## Open

At base `c8a6231` (task/1224-270, latest Status below) the five clock/movie
residuals are closed on the port seams inside this task's allowed paths. What
truly remains:

- Kai's human playtest and audible check of 2 PLAYER COOPERATIVE and of the
  mixed clip audio remain unproven; no device, window or listening playtest was
  performed here. The mixing is proven by chunk counts and bytes, not by ear.
- The attract-loop reader of D_8009F870 is still unported: only the
  gUpdateAndDrawFrontEndMenu.c:163-166 button-change reset is wired
  (MenuFlow.HandleKey :374, HandleKeyRelease :1405); what happens when the
  counter passes the deadline (:168-177, the attract demo / attract movie at
  :173) is not ported.
- The launcher's own backdrop cache still bypasses D_8009F874:
  tools/FcMainMenu/Program.cs keeps a per-descriptor `panelBackdrops` dictionary
  (outside this task's allowed paths), so gPlayMovieClip.c:58's
  `OverlayDelay = -1` does not invalidate it. `MenuFlow.ComposeMenuBackdrop`
  (:1187) carries the word and the gComposeScreenSlices.c:64 cache read, but no
  caller inside the allowed paths uses it yet; the tests drive it directly.
- Other movie callers remain unported: the attract-loop movie
  (gUpdateAndDrawFrontEndMenu.c:173) and the credits of
  gResetProfileListState.c:58. The two mission-movie loops are ported as
  `MenuFlow.PlayCrimeWarMissionMovies`/`PlayPrecinctMissionMovies`
  (:844/:854), but the retail main-menu item table entries 2 and 5 stay
  disabled (func_8007A168's enable is outside the allowed paths), so the tests
  drive the loops directly, the same way the selector tests drive
  gSelectCrimeWar2P.
- MovieAbortFlag fidelity note (recorded in MenuFlow.cs:812-815): the port's
  demux result covers both watched bits (Cross | Start) while the host skip
  poll only ever reports the Cross word; on the production path the two agree.
- Four Crime War missions and HK still fail level start as recorded in the
  negative-heading start report (shared negative-heading initialization
  divergence, tracked there); objectives, full mission flow and radar behavior
  beyond the filtered assertions are not claimed.
- The gRunSessionFrame mode-word readers (:198, :207, :211, :247, :286, :327)
  and the gDrawInGameHud.c:213 score-gate generalization caveat from the
  previous Status still stand; the split-frame render result must not be
  generalized to every frame reader.
- No full Retail suite, asset-free CI or playtest was run under this
  filtered-only assignment.

## Status (2026-12-21, base c8a623123969c0ef4bdc5c998f1b01417a31929c, task/1224-270)

Closed the five mission-movie / clock residuals of this todo (one commit on
`task/1224-270`; the selector, transition, census and co-op marker work from
`80d9741` is untouched):

- **SoundMixer.MixAdditive empty-ring movie-clock free-run fixed**
  (`src/FutureCop.Audio/SoundMixer.cs:1672-1681`): the consumed-sample count and
  the mixed-frame count now advance only inside the
  `movie.DecodedPosition < movie.DecodedLength` arm, i.e. only for output frames
  that actually mixed decoded samples. C: `gServiceMovieAudioIrq.c:102-106`
  writes the clock word (gMovieAudioState+0x7B24) only when the consumed-bytes
  table entry is nonzero, and an underrun uploads the embedded fallback silence
  buffer (`:91-97`) with no clock entry, so the clock holds on an empty ring;
  the old per-mixed-frame advance free-ran the clock ahead of the demux's frame
  deadlines (`gMovieStreamDemux.c:185-187`).
- **FrameTickCounter advances on scene frames** (`tools/FcMainMenu/MenuFlow.cs:1525`,
  in `Advance`): `gFrameCallback.c:60` adds 5 to D_8009FA2C on every vblank
  whatever the screen state, so a scene frame now adds `FrameTickStep` like a
  front-end frame (`:1656`) and a waited movie vblank (`:192`) do.
- **IdleDeadline button-change reset wired** (`MenuFlow.cs:374` in `HandleKey`,
  `:1405` in `HandleKeyRelease`): a front-end button change resets D_8009F870 to
  the frame counter + 9000 (`gUpdateAndDrawFrontEndMenu.c:163-166`, the
  menu-descriptor font-bank arm; the port draws no other bank), on the press and
  on the release alike because both change the polled pad word. Scene keys take
  no reset (the scene loop does not run the front-end menu update).
- **OverlayDelay slice-cache read wired** (`MenuFlow.cs:1187`,
  `ComposeMenuBackdrop`): the compositor reads the cache first - a hit
  (`gComposeScreenSlices.c:64`, cur == idx) returns the held picture without
  re-uploading the slices, a miss composes and caches the index (`:66`
  `gOverlayDelay = val`); a failed compose leaves the word untouched, and
  gPlayMovieClip.c:58's `OverlayDelay = -1` (run in `PlayMovieClip`,
  `MenuFlow.cs:799`) forces the re-compose on the next request.
- **Remaining mission-movie callers wired** (`MenuFlow.cs:799-871`): the
  gPlayMovieClip guards of `gPlayMovieClip.c:44-59` moved into a shared
  `PlayMovieClip` helper (`:799`) that also models D_8009F4E0
  (`MovieAbortFlag` `:835`: cleared at the layer open `gOpenVideoLayer.c:100`,
  set by the demux on the aborting Cross press `gMovieStreamDemux.c:107-110`);
  `PlayCrimeWarMissionMovies` (`:844`, func_80079FE0,
  `gPlayCrimeWarMissionMovies.c:37-58` over the eight D_8009B724 records' +0x08
  reel movies with layout 2, early return on the abort flag `:48-50`, then the
  D_80011E60 credits movie with layout 0 `:54-55`) and `PlayPrecinctMissionMovies`
  (`:854`, func_8007A0A4, `gPlayPrecinctMissionMovies.c:34-55` over the five
  D_8009B72C records) share `PlayMissionMovieList` (`:861`).
  `PlayPendingMovie` (`:781`) now delegates to the helper.

New tests: `FrontEndClockResidualTests` (4: scene frames advance the counter on
the live cooperative-mission path; press and release reset the idle deadline;
the slice-cache hit/miss and the clip reset invalidation on the production
compose seam; a failed compose caches nothing) and `FrontEndMissionMovieTests`
(4: both loops play every reel movie in table order then the credits with the
retail layouts; a non-3 action plays nothing; a real aborted clip - Cross polled
newly pressed at frame 4 on the shipped pom2c.wve - stops the loop and skips the
credits). `FrontEndMovieGuardTests` and `MovieAudioTests` updated for the two
pins below.

Pins moved (old -> new, with cause; no golden/split digest moved -
`LevelSceneRasterGoldenTests` 0/49/0 and `SplitScreenViewTests` 0/20/0 pass
unmodified, no `tests/golden` file changed, frame-0 digests untouched):

| pin | old | new | cause |
| --- | --- | --- | --- |
| `MovieAudioTests` empty-ring clock read after 1472 mixed frames | 1024 | 0 | the MixAdditive fix: an empty ring no longer advances the consumed count (`gServiceMovieAudioIrq.c:102-106`); `MixedOutputFrames` pin 1472 -> 0 likewise, and new positive pins added (848 ADPCM bytes -> `ScaleMovieAudioClock(848, 0, 0x800)`, 1484 mixed frames, then nothing further on an empty ring) |
| `FrontEndMovieGuardTests` deadline at the :57 re-enable, missing-resource clip | 4242 (sentinel) | 9000 | the :166 button-change reset now fires on the driving keys before the clip runs |
| `FrontEndMovieGuardTests` deadline at the re-enable and after :59, shipped clip | 100000 / 100000 + 5 x waits | counterBefore + 9000 / counterBefore + 9000 + 5 x waits | same reset; :59 still adds the waited ticks on top |

Filtered Retail-required results on the delivery code (test-project build exit 0,
26 warnings; FcMainMenu build exit 0, 3 warnings; every filter ran unpiped with
`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39` and `--no-build -m:1`; counts
are Failed/Passed/Skipped, every exit 0):

| `FullyQualifiedName~` filter | F / P / S |
| --- | --- |
| `FrontEndMovieGuardTests` | 0 / 5 / 0 |
| `FrontEndClockResidualTests` | 0 / 4 / 0 |
| `FrontEndMissionMovieTests` | 0 / 4 / 0 |
| `FrontEndMovieTests` | 0 / 5 / 0 |
| `FrontEndBackdropPictureTests` | 0 / 13 / 0 |
| `FrontEndTextTests` | 0 / 7 / 0 |
| `CrimeWarEntryTests` | 0 / 6 / 0 |
| `CrimeWarCoopListMarkerTests` | 0 / 3 / 0 |
| `CrimeWarSplitFrameTests` | 0 / 2 / 0 |
| `BootIntroMovieTests` | 0 / 5 / 0 |
| `MovieAudioTests` | 0 / 10 / 0 |
| `RetailSoundTests` | 0 / 5 / 0 |
| `MenuFlowTests` | 0 / 76 / 0 |
| `CooperativeLiveHandoff` | 0 / 2 / 0 |
| `LevelSceneRasterGoldenTests` | 0 / 49 / 0 |
| `SplitScreenViewTests` | 0 / 20 / 0 |

Mutation witness (each mutation applied to the uncommitted delivery code,
forced `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj
-m:1 --no-incremental` exit 0, filtered run unpiped red, then restored
byte-identically from a pre-mutation copy - the work was uncommitted, so
`git checkout --` was not usable - sha256 before == after every restore, final
rebuild exit 0 and every filter above re-run green):

| mutation | red result (F / P / S, rc) |
| --- | --- |
| `SoundMixer.cs`: consumed-count advance moved back out of the decoded-samples arm (the old free-run) | 1 / 9 / 0, rc 1 (`MovieAudioTests.SoundMixerAudioClockTracksMixedAudioFramesNotHostStopwatch`) |
| `MenuFlow.cs:1525`: scene-frame `FrameTickCounter += FrameTickStep;` removed | 1 / 3 / 0, rc 1 (`FrontEndClockResidualTests.SceneFramesAdvanceTheFrameTickCounter`) |
| `MenuFlow.cs:374`: `HandleKey` idle-deadline reset removed | 1 / 3 / 0, rc 1 (`FrontEndClockResidualTests.FrontEndButtonChangesResetTheIdleDeadline`) |
| `MenuFlow.cs:1189-1190`: `ComposeMenuBackdrop` cache-hit return removed | 1 / 3 / 0, rc 1 (`FrontEndClockResidualTests.MovieClipResetInvalidatesTheComposedSliceCache`) |
| `MenuFlow.cs:869`: `if (MovieAbortFlag) return;` removed from `PlayMissionMovieList` | 1 / 3 / 0, rc 1 (`FrontEndMissionMovieTests.AbortingClipStopsTheLoopAndSkipsTheCredits`) |

sha256 pairs (before == after every restore): `src/FutureCop.Audio/SoundMixer.cs`
`5d19cb2c9fdaa1b23895f17c365978d3c6198aaf97dafaa18d12ff33580daf09`;
`tools/FcMainMenu/MenuFlow.cs`
`c35ce0844de1cbb1ff6d42f9d9de38186de2d5717394459e9578a50dcf82e432`.

Citation corrections made during this pass (verified against the read-only C at
`/home/kai-luni/git/future-cop-lapd-ps1`): the fallback-silence upload of
`gServiceMovieAudioIrq.c` is `:91-97`, not `:76-83`, and the clock-word write is
`:102-106`, not `:100-105` (three comments fixed). All other citations
re-checked and hold: `gFrameCallback.c:60`, `gUpdateAndDrawFrontEndMenu.c:163-166`,
`gComposeScreenSlices.c:64,66`, `gOpenVideoLayer.c:100`,
`gMovieStreamDemux.c:107-110`, `gPlayCrimeWarMissionMovies.c:37-58`,
`gPlayPrecinctMissionMovies.c:34-55`, D_80011E60 = "credits.wve", and the reel
movie names against the disc image (`MOVIES/PO*.WVE`, `CREDITS.WVE`).
