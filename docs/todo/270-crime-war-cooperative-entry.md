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

What stays open: everything in `## Open` — the live-handoff proof gaps (transition 4 at live
dispatch, the two mode-byte resets from nonzero values, reset-before-list ordering at the
callback), the six unverified level outcomes, the unported `gPlayMovieClip` audio and timing
guards, the solo-Precinct marker/badge coverage and Kai's playtest. No cited code changed at this
base, so no gap closed.

History — previous re-verification at base `b4207f1a9496e15ad40f157aca92b670111e00ef` (kept as
record; its per-class counts and witness result were re-measured at `7bcba6b` and agree):

PARTIAL — re-verified at package base `b4207f1a9496e15ad40f157aca92b670111e00ef` (not a full
suite or playtest). `SelectCrimeWar2P` resets state and sets transition 4 and the one-shot movie
(`src/FutureCop.Game/PrecinctAssaultFrontEnd.cs:224-235`; C `gSelectCrimeWar2P.c:44-65`); the live
menu dispatches it (`tools/FcMainMenu/MenuFlow.cs:312-332`). The tests exercise the selector directly
and the live handoff, but do not establish every handoff assertion on the live path: transition 4 is
asserted before dispatch only on a direct selector call, and the confirm tests assert zero menu bytes
without first making them nonzero. The order of reset before list setup is visible in code, not
independently observed at the callback by these tests. See `## Open` for these proof gaps.

The selected `m2c` and `m3b` mission paths and progress-window return are exercised through the
menu (`CrimeWarEntryTests.cs:63-136,192-213`; `MenuFlow.cs:416-424,811-833`). The split-frame tests
start `m2c` and assert both rendered passes and the HUD score gate
(`CrimeWarSingleViewFrameTests.cs:86-165`). The pending movie sites call the player before transition
(`MenuFlow.cs:323,423,621-633`); `FrontEndMovieTests` covers both menu requests and separately decodes
the shipped rules clip, not a visual playtest. The panel describes sprite IDs in text, not the retail
sprite layout. In particular the state-marker and level-badge tests are *solo Precinct Assault*
(`CrimeWarEntryTests.cs:143-183`), not a Crime War visual result.

Filtered Retail-required results at this base (test-project build exit 0, 27 warnings; counts are
Failed/Passed/Skipped; all test exits 0):

| `FullyQualifiedName~` filter | F / P / S |
| --- | --- |
| `HudLiveFeedTests` | 0 / 11 / 0 |
| `MenuFlowTests` | 0 / 72 / 0 |
| `PortraitPlaybackTests` | 0 / 8 / 0 |
| `FrontEndMovieTests` | 0 / 5 / 0 |
| `CrimeWarEntryTests` | 0 / 6 / 0 |
| `BootIntroMovieTests` | 0 / 5 / 0 |
| `CrimeWarSplitFrameTests` | 0 / 2 / 0 |

`CrimeWarSingleViewFrameTests` is a file name, not a class: that exact filter exits 0 with **no
matching tests**, not a pass. Its class is `CrimeWarSplitFrameTests` at line 18. Each filter used
`dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter`
with `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files` and
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`.

Reproduced the `task/1220-270` split-view witness quoted below: at `MenuFlow.cs:1459`, add
`&& FrontEnd.Session.Split != 0` to `Level?.SecondPlayer is not null`. After a forced
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-incremental -m:1`
(exit 0), `FullyQualifiedName~CrimeWarSplitFrameTests` went red, exit 1, 2 failed / 0 passed /
0 skipped, both on null split-pass assertions. After byte-identical restore, touch and the same forced
build (exit 0), the filter returned exit 0, 0 failed / 2 passed / 0 skipped. `MenuFlow.cs` SHA-256
before and after restore: `6e5a87baf76d693aba36572ac30850d8badb0d7f3dffd51ed414144857b4a0eb` /
`6e5a87baf76d693aba36572ac30850d8badb0d7f3dffd51ed414144857b4a0eb`. The earlier abbreviated
`20507861…874389` is from the older rework head, not the hash at this base; its red count agrees.
Other historical mutation and full-suite counts below were not re-run here.

Citation corrections: the old Evidence is a baseline, not this head — `MenuFlow.cs:178-199` no
longer describes the accept filter (now `:312-318`), `HudLiveFeedTests.cs:194` no longer cites the
mode (see `:489-509`), and the old no-test-matches grep is stale (`MenuFlowTests.cs:95-235`). The
Implementation's early “no decoder ported” describes an earlier round; playback now exists. Current C
`gPlayMovieClip.c` ends at line 60: small geometry is `:47-50`, wide geometry `:51-55`, audio enable
and overlay/deadline are `:45,57-59`; the older `:52-55`, `:56-60` and `:58-60` citations are stale.
The old claim that the frame word has only the listed reads omits `gRunSessionFrame.c:198,247,286`;
see `## Open`.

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

### `task/1222-270`: the cooperative list marker/badge readers

- `tests/FutureCop.Assets.Tests/CrimeWarCoopListMarkerTests.cs` (new, 3 `[Fact]`s): the
  cooperative hub list body of func_8007B460 driven through the live menu and read back through
  the production `SlotListRow` (`tools/FcMainMenu/MenuFlow.cs:1015-1046`). Mode word 0 draws the
  cursor row as name and +0x14 bar only; the cleared marker 0xC8A follows the cursor below the
  progress counter with the mode word still 0 (the unlock-all override leaves progress 8 over the
  eight-row window); and setting the session words the way the Precinct Assault selectors set them
  brings the 0x5226 marker with +0x5C alone and the level badge only when +0x0C is 1 as well
  (`gDrawProfileSlotList.c:157-166,169-181,190-215`). The positive marker/badge arms are reader
  probes: no retail path draws the Crime War table with +0x5C == 1. `MenuFlowTests.cs` was not
  touched (the negative-heading start owns it) and no src/ file changed.

## Open

At base `80d9741`, the start census and live transition/reset observations are
settled as described in the latest Status. Independent mutation proof of both
the mode-byte reset witness and the ordering witness is recorded in the latest
Status (run and verified by the lead after the worker's attempt was blocked by
the approval channel), and the following items remain open:

- Ordering witness: no longer pending — recorded by the lead in the latest
  Status block (mutation moving `CrimeWarProgress = 0;` after
  `SetupCrimeWarMissionList();` at
  `src/FutureCop.Game/PrecinctAssaultFrontEnd.cs:231-232`, red exit 1 with
  1 failed / 1 passed / 0 skipped on
  `FullyQualifiedName~CooperativeLiveHandoff`, byte-identical restore, green
  rerun exit 0 with 0 failed / 2 passed / 0 skipped); the mode-byte reset
  witness is recorded there too.
- The C's layout evidence remains `gRunScreenModule.c:80` and `gRunGameFrameLoop.c:130-134`;
  `gRunSessionFrame.c:236-313` has player-pointer guards for the sub-screens, not unconditional region
  passes. Its `+0x5C` reads are not limited to the previously listed pause and sound gates: `:198`
  conditions the map-toggle sound, `:207,211` freeze both players, `:247,286` pass the mode comparison
  to the respective map screens, and `:327` picks the pause-sound owner. Separately,
  `gDrawInGameHud.c:213` returns before the score block. Whether all these mode-dependent map and
  sound behaviors match on the live Crime War path is untested by the two split-frame tests; their
  render-pass result must not be generalized to every frame reader. The demo text banners are at
  `gRunSessionFrame.c:256-260,293-297` and are not part of the port's scene path.
- The co-op list marker/badge readers are now covered on the production text-panel path by
  `CrimeWarCoopListMarkerTests` (latest Status): mode word 0 draws name and bar only, the cleared
  marker 0xC8A follows the cursor below progress with the mode word still 0, and the 0x5226 marker
  and level badge respond to the session words +0x5C and +0x0C as C
  `gDrawProfileSlotList.c:164-165,169-180,196-215` and `tools/FcMainMenu/MenuFlow.cs:1025-1045`
  gate them. The positive marker/badge arms are reader probes — no retail path draws the Crime War
  table with +0x5C == 1; in retail the marker and badge appear only under the Precinct Assault
  selectors, as `CrimeWarEntryTests.cs:143-183` checks — and the text-panel assertions are not a
  visual sprite-layout test.
- Four Crime War missions and HK fail level start as recorded in the negative-heading start report;
  that work tracked the shared negative-heading initialization divergence.
  Objectives, full mission flow, `gPlayCrimeWarMissionMovies` and radar behavior
  beyond the filtered assertions are not claimed.
- Kai's human playtest of 2 PLAYER COOPERATIVE remains unproven; no device, window or visual playtest
  was performed here. No full Retail suite or asset-free CI was run under this filtered-only assignment.
- Front-end movie playback is wired for the two pending-movie sites of
  `gUpdateAndDrawFrontEndMenu.c:376-382` only, now with the clip's audio chunks mixed through the
  session movie transport instead of only counted (latest Status). Other callers (attract loop
  `:173`, credits of `gResetProfileListState.c:58`, `gPlayCrimeWarMissionMovies.c:47,55`,
  `gPlayPrecinctMissionMovies.c:44,52`) and their movie screens remain unported. Kai's audible check
  of the mixed clip audio is still pending; no device, window or listening playtest was performed.
- The `gPlayMovieClip` audio and timing guards are ported at `MenuFlow.PlayPendingMovie`
  (audio disable/enable at `gPlayMovieClip.c:45,57`, overlay delay at `:58`, idle-deadline
  correction at `:59`; latest Status). What remains: Kai's audible check of the music halt/restart
  around a clip; the idle deadline (D_8009F870) still has no ported reader — the attract loop of
  `gUpdateAndDrawFrontEndMenu.c:166-178` with its `:166` button-change reset is unported — and
  `OverlayDelay` (D_8009F874) no ported reader (the gComposeScreenSlices slice cache); scene frames
  do not advance `FrameTickCounter` yet.
