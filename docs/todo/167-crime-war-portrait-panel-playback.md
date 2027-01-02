Status: OPEN — pkg 1227 delivered (Crime War portrait playback regression test; task/1227-167 331a477, merge a9c0c96); the Open items below stay open.

## Status (pkg 1227)

Delivered on `task/1227-167` (commit `331a477`, merge `a9c0c96`): Crime War portrait playback
regression test.

## Status (2026-12-21, base cd239d69c22711c6c4d7119d9b3da73d3b042e10, task/1225-167)

LANDED (todo 167 residuals: InitSoundPools fidelity and the dead mixPan). One commit on
`task/1225-167` built on base `cd239d69c22711c6c4d7119d9b3da73d3b042e10`; filtered runs only,
retail env as below.

- `SoundMixer.InitSoundPools` (`src/FutureCop.Audio/SoundMixer.cs:345-374`) no longer delegates to
  `StopAll()` (gSoundHaltAllVoices). Retail `gInitSoundPools.c:72-104` calls no tracked stop -
  `func_80023E84` is called only by `gSoundHaltAllVoices.c:70` - so a re-init never raises
  `TrackedVoiceStopped` and leaves the tracked handle state and deadline untouched. The re-link now
  clears the port's active lists directly (`_voices`/`_priorityList`/`_bankLists`, the list heads of
  `gInitSoundPools.c:74-87`), resets the positional channels to their boot state (the
  `gInitSoundChannelList` call at `gInitSoundPools.c:89`) and clears `HalfVolumeLimit`
  unconditionally (`:365`, `gInitSoundPools.c:103` `gVolumeLimitSelector = 0`) instead of the
  flag18-conditional clear of `gStopTrackedSoundVoice.c:62-64` that the old `StopAll` ->
  `StopTrackedSoundVoiceLocked(mark: true)` path performed. The two D_800A1810 stream handles are
  still re-reserved (`gInitSoundPools.c:97-101`), and `InitSoundState` still clears
  `StreamAudioFlag` after the pools call, matching the `gInitSoundState.c` order. The movie stop
  that came along with the `StopAll` delegation is gone too - `gInitSoundPools` calls no
  `func_80024630`.
- Dead local dropped: `mixPan` in `SoundMixer.StartTrackedSoundVoice`
  (`src/FutureCop.Audio/SoundMixer.cs:1688-1706`); the CS0219 warning is gone (build warnings
  27 -> 26). The C branch it mirrored writes `mix[1] = 0x40` (`gStartTrackedSoundVoice.c:62`) and
  forwards `mix[0]`/`mix[1]` to `params.volume`/`params.pan` (`:66-67`) for
  `gAllocateSoundChannelVoice` (`:68`), which the port does not model, so the pan local was
  genuinely unread; only the `gComputeTrackedVoiceVolume()` call (`:61`) stays, for its
  `D_8009F738` side effect (`func_800452D4`).
- New regression `SoundInitStateTests.InitSoundState_DoesNotStopALiveTrackedVoiceAndClearsTheVolumeLimit`
  (`tests/FutureCop.Assets.Tests/SoundInitStateTests.cs:74-92`): acquires and starts a live tracked
  voice through the production entries, re-runs `InitSoundState()`, and asserts the
  `TrackedVoiceStopped` mark count stays 0, `HalfVolumeLimit` clears and the handle state is
  untouched. No existing pin encoded the old behaviour, so no pin was re-derived: the
  `ActiveVoiceCount == 2` re-init pin of
  `InitSoundState_ReproducesTheSixCallSequenceAndTheThreeFlags` still holds because the pool
  re-link and the handle re-reservation are unchanged in net effect.
- Filtered runs at this base (test-project build exit 0, 26 warnings, 0 errors; `FC_REQUIRE_RETAIL=1`,
  `FC_RETAIL_DISC=$PWD/build/disc/files`, `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`; each
  `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter`,
  unpiped; Failed/Passed/Skipped, rc 0 everywhere): SoundInitStateTests 0/12/0, SoundVoicePoolTests
  0/28/0, PortraitStopLatchTests 0/4/0, PortraitPlaybackResidualTests 0/2/0, PortraitPlaybackTests
  0/8/0, AnimationStreamCueOwnerTests 0/9/0 (63 passed total). `dotnet build
  tests/FutureCop.Gpu.Tests/FutureCop.Gpu.Tests.csproj -m:1 --no-incremental` exit 0 (3 warnings,
  0 errors).
- Mutation witness (the restored old tracked-stop delegation): `StopAll();` re-added as the first
  statement of `InitSoundPools`. After a forced
  `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental`
  (exit 0): `FullyQualifiedName~SoundInitStateTests` rc 1, 1 failed / 11 passed / 0 skipped - the
  new test red on `Assert.Equal(0, marks)` (expected 0, actual 1: the restored `StopAll` reached
  `StopTrackedSoundVoiceLocked(mark: true)` and raised `TrackedVoiceStopped`). Restored
  byte-identically: SHA-256 before and after both
  `bd9757b81f05c6d864d74c4e60475c2a759fca3489f461a15c9d994a12a1aeee`; after the same forced
  rebuild all six filters re-run green (rc 0, counts above).
- Citation pass: every C line cited above was re-checked read-only against
  `/home/kai-luni/git/future-cop-lapd-ps1` at this base (`gInitSoundPools.c:72-104` with the
  unconditional `:103` and no `func_80023E84` anywhere in the file; `gSoundHaltAllVoices.c:70`;
  `gStartTrackedSoundVoice.c:61-62,66-68`; `gStopTrackedSoundVoice.c:62-64`).

## Status (2026-12-21, base 7cb60d6, task/1224-167b)

LANDED (second worker attempt; the first attempt left the worktree mid-mutation-proof with its
witness mutation still in `SoundMixer.UpdateTrackedSoundVoice` - reverted here before delivery).
One commit on `task/1224-167b` built on base `7cb60d6`; filtered runs only, retail env as below.

- VAGB SPU accounting and upload ported: `SoundMixer.UploadCvkSpuData` (`gUploadCvkSpuDataAndWait`,
  `func_80023CA4`, `gUploadCvkSpuDataAndWait.c:37-59`: SPU base required `:42`, mode-1 cursor reset
  `:43`, 64-byte rounding `:44`, cursor advance `:54`) and `PortraitPlayback.VagbArm` (parser VAGB arm
  `gParseStreamedModuleChunks.c:158-176`: flag `0x01` `:159`, upload `:160`, index-1 reset `:161`,
  `((size + 0x27) >> 6) << 6` `:162`, last-block completion `:163-173`). `AudioByteCount` now has a
  production writer.
- VAGM sound side ported: `SoundMixer.StartVagmAudioStream` (`gStartVagmAudioStream.c:46-71`),
  `InitializeVagmAudioStream` (`gInitializeVagmAudioStream.c:51-89`), `QueueVagmBlock` (parser VAGM
  arm `gParseStreamedModuleChunks.c:134-157`); the reader words (`unk0C`/`unk20`/`unk08`) live in
  `PortraitPlayback.StartVagmAudioStream` / `VagmArm`.
- Tracked portrait voice ported: `SoundMixer.AcquireTrackedSoundVoice`
  (`gAcquireTrackedSoundVoice.c:56-85`), `StartTrackedSoundVoice` (`gStartTrackedSoundVoice.c:45-80`),
  `UpdateTrackedSoundVoice` (`gUpdateTrackedSoundVoice.c:65-91`), `StopTrackedSoundVoiceLocked`
  (`gStopTrackedSoundVoice.c:55-69`); `LevelScene.WirePortraitAudio` binds `PortraitPlayback.StartVoice`
  to the mixer and the mixer's `TrackedVoiceStopped` to `ScriptEventRing.MarkPortraitVoiceStopped`.
  The `0x10` latch now clears on real voice completion (deadline expiry `gUpdateTrackedSoundVoice.c:69-74`
  -> `gStopTrackedSoundVoice` tail -> `gMarkPortraitVoiceStopped.c:35-37`); the port no longer releases
  the latch itself at bank end.
- Stream-39 attribution resolved from the original read callback (`gCompleteModuleBufferRead`,
  `func_80028918`, `gCompleteModuleBufferRead.c:94-104`: the first `RVWS`-headed buffer is parsed, the
  second is recycled unparsed and stops the read) and the shipped disc: on CW/M2C.MIS the id-39 read
  delivers only `[0x342000, 0x348000)` - one VAGB block at `0x342024` (size `0x4618`, index 1 of 1),
  no CANM. The CANM pair at `0x3C0024`/`0x3C6000` belongs to the id-55 read `[0x3C0000, 0x3D2000)`.
  Attribution old -> new: stream 39 -> stream 55. The same correction moved the test stream ids:
  first CANM pair `0x01` -> `0x03` (read `[0x1F8000, 0x20A000)`), second pair `0x04` -> `0x0B`
  (`[0x23A000, 0x24C000)`), latch-test id `0x2A` -> `0x03`.
- Numeric pins moved (all caused by the VAGB arm setting flag bit `0x01` before the upload check,
  `gParseStreamedModuleChunks.c:159`): ring flags `0x36` -> `0x37` (PortraitStopLatchTests x2,
  RepeatedPortraitRequestTests x2), `0x0E` -> `0x0F` (PortraitStopLatchTests x2,
  RepeatedPortraitRequestTests x1), `0x40` -> `0x41` (ScriptEventRingTests x3), release-state string
  `"1:40:0:0"` -> `"1:41:0:0"`; PortraitPlaybackResidualTests: `ChunkCount` 2 -> 0, `AudioByteCount`
  0 -> `0x4600`, flags `0x36` -> `0x15`, `FrameSwitch` true -> false (the id-39 message is audio-only
  in retail). No golden or split digest moved: `LevelSceneRasterGoldenTests` 49/49 green, frame-0
  digests unmoved.
- Negative verdicts with disc evidence (census of the nine Crime War missions, 582 tTOS stream reads):
  no read range contains a VAGM block, so `VagmArm` is unreachable from shipped data; every shipped
  read stops at an `RVWS` boundary, so the read callback's terminal-position stop
  (`gCompleteModuleBufferRead.c:82-92`) is unreachable from shipped data; `D_800A1800` never leaves -1
  in the port, so the flag18 mix arm (`func_800450A4`) stays unreachable; `gGameSuspended` has no port
  writer.
- Filtered runs at this base (test-project build exit 0, 27 warnings, 0 errors; `FC_REQUIRE_RETAIL=1`,
  `FC_RETAIL_DISC=$PWD/build/disc/files`, `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`; each
  `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter`,
  unpiped; Failed/Passed/Skipped, rc 0 everywhere): PortraitPlayback 0/10/0, PortraitStopLatchTests
  0/4/0, RepeatedPortraitRequestTests 0/3/0, RetailSound 0/10/0, ScriptEventRingTests 0/18/0,
  SplitScreenViewTests 0/20/0, CrimeWar 0/24/0, SoundBankRoutingTests 0/2/0, MovieAudioTests 0/10/0,
  FrontEndMissionMovieTests 0/4/0, MenuFlowTests 0/76/0, LevelSceneRasterGoldenTests 0/49/0,
  PortraitPanel 0/5/0 (235 passed total).
- Mutation witness (the latch clear on voice completion): `SoundMixer.UpdateTrackedSoundVoice`
  deadline arm `StopTrackedSoundVoiceLocked(mark: true)` -> `mark: false`. After a forced
  `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental`
  (exit 0): RetailSound rc 1, 1 failed / 9 passed / 0 skipped
  (`TrackedVoiceStartsOnAcquireAndEndsOnItsOwnDeadline`); PortraitPlayback rc 1, 3 failed / 7 passed
  (`ShippedZoneRequest_PinsChunkSourceAndCompletionClose`,
  `PortraitStreamId_IsLatchedOnEveryFrameClose_BeforeTheStepGates`, `TwoSuccessivePortraitsBothPlay`);
  RepeatedPortraitRequestTests rc 1, 2 failed / 1 passed. Restored byte-identically: SHA-256 before
  and after both `e63ab9a92a27204eeea58d5b56e37543b3d3fa038f5d2b0f91c9f089ea93cbd3`; after the same
  forced rebuild all filters re-run green (rc 0).
- Citation pass: every `file:line` citation the change adds was re-checked against the C at
  `/home/kai-luni/git/future-cop-lapd-ps1` and corrected where the first attempt had drifted (e.g.
  the VAGB arm is `gParseStreamedModuleChunks.c:158-176`, the upload rounding
  `gUploadCvkSpuDataAndWait.c:44`, the VAGM start guards `gStartVagmAudioStream.c:58-59`).

## Status (2026-12-20)

PARTIAL - re-verified at base `4a190bb1b1a9cc3c43110d746c24c04f0d130178` (branch `task/1222-167`,
docs-only; filtered runs only, no full suite and no playtest). This block replaces the earlier
2026-12-20 record at base `87727b4`; that record's witness line (`LevelScene.cs:1821`) and SHA-256
pair (`77d4e4dc...c1a6`, the same 1 failed / 7 passed red) stay historical - see the drift note
below. The delivered code and tests cited below exist at this base: `PortraitPlayback`
(`src/FutureCop.View/PortraitPlayback.cs`: `FrameTicks = 30` at `:39`, `ServiceChunks` at `:177`,
`PortraitStreamId` at `:87`), `CanmPortraitBank` (`src/FutureCop.Assets/CanmPortraitBank.cs:101`),
`VramUploadRing.cs` and `HudLayoutMode.cs` (`src/FutureCop.View/`), the frame close and panel paint
(`LevelScene.cs:1798,1823,1837`, `PaintPortraitPanel` at `:2998-3013`, `StreamPreemptFlag` at
`:2933`), the `MenuFlow` painter calls (`tools/FcMainMenu/MenuFlow.cs:1499,1506`) and the stop
latch (`src/FutureCop.Game/ScriptEventRing.cs:284-296`). All three named test classes live in
`tests/FutureCop.Assets.Tests/` (`PortraitPlaybackTests.cs:17`, `PortraitPlaybackResidualTests.cs:8`,
`PortraitStopLatchTests.cs:18`).

Retail-required filtered runs at this base (test-project build exit 0, 27 warnings, 0 errors;
`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`; each run
`dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter`;
counts are Failed/Passed/Skipped):

| `FullyQualifiedName~` filter | exit | F / P / S |
| --- | --- | --- |
| `PortraitPlaybackTests` | 0 | 0 / 8 / 0 |
| `PortraitPlaybackResidualTests` | 0 | 0 / 1 / 0 |
| `PortraitStopLatchTests` | 0 | 0 / 4 / 0 |

Witness mutation, the split-drain arm this todo quotes: `LevelScene.cs:1826` (the `:313` arm)
`if (_subScreenActive == 0) portrait.Submit(Vram);` changed to `== 2`. After a forced
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-incremental -m:1`
(exit 0, 27 warnings, 0 errors), `FullyQualifiedName~PortraitPlaybackTests` went red: exit 1,
1 failed / 7 passed / 0 skipped, the failing test
`SplitScreenParityOne_DrainsAtSubScreenOneEndSoTheHalvesDiffer` - the same red the package-1220
record below claims. The file was restored byte-identically (`git checkout --`); SHA-256 before
and after are both `ea008e5c2017157a5e65b1ecc71744e929330402103de5c5cf4b8245b483b76b`. After the
same forced rebuild (exit 0) all three filters were re-run green on the restored tree: exit 0,
0 / 8 / 0, 0 / 1 / 0, 0 / 4 / 0. `src/` and `tests/` are byte-identical to the base (`git status`
clean at commit time).

Citation drift re-pinned at this base: the only change to any cited file since the previous base
`87727b4` is commit `861a0e9`, a doc-comment fix that replaced one line at
`LevelScene.cs:1706` with six, so every `LevelScene.cs` citation from `:1706` on moves +5: the
`ServiceChunks` call `:1793`->`:1798`, the split `:308` step `:1818`->`:1823`, the witness `:313`
arm `:1821`->`:1826`, the solo step `:1832`->`:1837`, `StreamPreemptFlag` `:2928`->`:2933` and
`PaintPortraitPanel` `:2993-3008`->`:2998-3013`; the file now hashes `ea008e5c...b76b` (was
`77d4e4dc...c1a6`). `git log 87727b4..HEAD` on the cited paths shows only `861a0e9` (on
`LevelScene.cs`), so the `PortraitPlayback.cs`, `CanmPortraitBank.cs`, `ScriptEventRing.cs`,
`MenuFlow.cs`, `VramUploadRing.cs`, `HudLayoutMode.cs` and test-file citations hold as written.
`tools/FcMainMenu/Program.cs`, `LevelWeapons.cs` and `LevelEnemyFire.cs` also changed since the
older base but are not cited by this todo. The `LevelScene.cs` line citations in the older
sections below (Evidence, Implementation, the package-1219/1220 measurements, the 2026-12-18
Status) are historical to their own bases and drifted +5 with the same file. C citations
spot-checked read-only in the PS1 reference and holding:
`gStepSynchronizedPortrait.c:52,53-54,62,66-67,68-72,73-74,75-82,83-84`,
`gSubmitRenderFrame.c:331,332-344,346-357,362`, `gRunSessionFrame.c:274-275,307-308,313`,
`gEndSubScreenFrame.c:47-53`, `gParseStreamedModuleChunks.c:177-186,188-190,193`,
`gUpdateFrameCloseHud.c:47-51`. Open-section claims re-checked at this base and holding: no
production-path writer to `StreamPreemptFlag` (declaration `:2933` and the two paint reads
`:3005,3011` only), `StartVoice` unbound and `AudioByteCount` without a production writer, the
bank-end self-release at `PortraitPlayback.cs:240-250` and the two guarded out-of-contract reads
(documented at `PortraitPlayback.cs:267-269`). The full-suite and older mutation counts below are
historical, not re-measured at this base. Remaining open items are in `## Open`.

## Status (2026-12-18)

PARTIAL - re-verified at base `57aec567601781c6632155bc98def38c4e918e5c` (branch `task/1222-167v`,
docs-only; filtered runs only, no full suite and no playtest). The delivered code and tests cited
below exist at this base: `PortraitPlayback` (`src/FutureCop.View/PortraitPlayback.cs`: `FrameTicks
= 30` at `:39`, `ServiceChunks` at `:177`, `PortraitStreamId` at `:87`), `CanmPortraitBank`
(`src/FutureCop.Assets/CanmPortraitBank.cs:101`), `VramUploadRing.cs` and `HudLayoutMode.cs`
(`src/FutureCop.View/`), the frame close and panel paint (`LevelScene.cs:1793,1818,1832,2993-3007`,
`StreamPreemptFlag` at `:2928`), the `MenuFlow` painter calls
(`tools/FcMainMenu/MenuFlow.cs:1494,1501`) and the stop latch
(`src/FutureCop.Game/ScriptEventRing.cs:284-296`). All three named test classes live in
`tests/FutureCop.Assets.Tests/` (`PortraitPlaybackTests.cs:17`, `PortraitPlaybackResidualTests.cs:8`,
`PortraitStopLatchTests.cs:18`).

Retail-required filtered runs at this base (test-project build exit 0, 27 warnings, 0 errors;
`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`; each run
`dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter`;
counts are Failed/Passed/Skipped):

| `FullyQualifiedName~` filter | exit | F / P / S |
| --- | --- | --- |
| `PortraitPlaybackTests` | 0 | 0 / 8 / 0 |
| `PortraitPlaybackResidualTests` | 0 | 0 / 1 / 0 |
| `PortraitStopLatchTests` | 0 | 0 / 4 / 0 |

Witness mutation, the split-drain arm this todo quotes: `LevelScene.cs:1821` (the `:313` arm)
`if (_subScreenActive == 0) portrait.Submit(Vram);` changed to `== 2`. After a forced
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental`
(exit 0), `FullyQualifiedName~PortraitPlaybackTests` went red: exit 1, 1 failed / 7 passed /
0 skipped, the failing test `SplitScreenParityOne_DrainsAtSubScreenOneEndSoTheHalvesDiffer` - the
same red count the package-1220 record below claims. The file was restored byte-identically
(`git checkout --`); SHA-256 before and after are both
`77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6`. After `touch` and the same
forced rebuild (exit 0) the filter returned exit 0, 0 failed / 8 passed / 0 skipped. `src/` and
`tests/` are byte-identical to the base (`git status` clean at commit time).

Stale citations re-pinned at this base: the package-1220 mutation record cites `LevelScene.cs`
SHA-256 `948544df56f4b30fb0c1b20199a628db5053d76348744b7a4238acb51cce5799` before/after; at this
base the file hashes `77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6` (it changed
since that record), but the mutated line is still `:1821` and the same mutation reproduces the same
1 failed / 7 passed red, so only the hash pair was stale, not the claim. `ScriptEventRing.cs` now
lives at `src/FutureCop.Game/ScriptEventRing.cs` (the Evidence section cites it without a project;
the flag byte `:52-56,268-271` and the stop body `:284-296` are unchanged there), and
`CanmPortraitBank.cs` is `src/FutureCop.Assets/CanmPortraitBank.cs`. The `LevelScene.cs:1793-1834`,
`:2993-3007` and `MenuFlow.cs:1486-1502` citations still hold. The full-suite and older mutation
counts below are historical, not re-measured at this base. Remaining open items are in `## Open`.

## Status

PARTIAL - re-verified at package head `c3a2d63b98be7ee4eeb3ccd6a13ad0f6f9066b5c`. The panel
playback, requested-id `CANM` selection and split-frame parity/drains are delivered. Retail-required
filtered runs passed: `PortraitPlaybackTests` 8/8, `PortraitPlaybackResidualTests` 1/1 and
`PortraitStopLatchTests` 4/4 (each exit 0, 0 failed, 0 skipped). The named playback test injects a
request into the ring; the residual test separately exercises a shipped zone's request producer.

At this head, changing `FrameTicks` from 30 to 15 made `PortraitPlaybackTests` fail 1/pass 7
(exit 1); removing the solo compositor call made it fail 3/pass 5 (exit 1). Each source file was
restored byte-identically and forcibly rebuilt; the class passed 8/8 after each restore. These
filtered runs do not establish a full-suite result at this head. Still open: VAGB/SPU completion
accounting, VAGM audio (no SPU port), and Kai's Crime War playtest. Asynchronous retail block arrival
frames and all shipped scripts' stream IDs are also not established; see "Assumptions and open items".

## Problem

Crime War portrait panels never played in game before the delivery. The decode, the VRAM upload and
panel compositor existed since todo 165 (`CanmPortraitBank`, `InGameHud.PaintPanelSprite`), but
nothing queued the streamed `CANM` frames, advanced them, or called the compositor from the frame
loop. The panel therefore stayed off.

## Evidence

- C producer chain:
  - `gParseStreamedModuleChunks.c:177-186` queues at most two `CANM` chunks per portrait into
    `D_800A0C30`, sums their frame counts and sets `gBitFieldState |= 2`.
  - `gStepSynchronizedPortrait.c:59-84` (`func_80029748`) computes the index
    `(gFrameTime - gPortraitStartTick)/30 - 1`, resolves the chunk and stride, and calls
    `gQueueVramUpload(0, chunk + stride*index + 0x28, 0x3C0, 0x1CC, 0)` (`func_8001BBEC`, ring
    `D_800A0660`). It returns the frame switch, and it clears bit `0x20` when the bank runs out.
  - `gSubmitRenderFrame.c:331-357` (`func_8001B4A8`) drains the ring into `func_800861E4`.
- C callers of the compositor:
  - `gUpdateFrameCloseHud.c:47-50` (`func_800486FC`) sets `D_8009FAC8 = func_80029748(...)` and
    calls `gUpdateHudLayoutMode(0)`. It emits the solo panel only when `gHudMode2 == 2`.
  - `gUpdateHudLayoutMode.c:34-62` (`func_800487CC`) forces mode 2 on the frame-switch rising edge.
  - The split-screen driver `gRunSessionFrame.c:274,307` calls `func_800485AC(0/1)` directly.
- Port at `c3a2d63`: `LevelScene.cs:1793-1834` services the stream and steps the panel;
  `LevelScene.cs:2993-3007` paints it and `tools/FcMainMenu/MenuFlow.cs:1486-1502` calls the painter.
  `ScriptEventRing.cs:52-56,268-271` holds the shared flag byte and clears its `0x10` voice latch.
- Retail data: `CANM` exists only in the nine Crime War missions (166 chunks); there are none in the
  Precinct Assault missions.

## Task

Port the `CANM` queueing at the portrait stream request, `func_80029748` frame timing,
`func_8001BBEC`/`func_8001B4A8` upload ring and `gHudMode2` gate (`func_800487CC`/`func_800486FC`).
Wire `InGameHud.PaintPanelSprite` into the solo and split-screen frame paths with the live frame
switch and stream-preempt flag.

## Acceptance

- A Crime War scene test triggers a retail portrait. It asserts that the frame index advances every
  30 ticks, and that VRAM `(0x3C0,0x1CC)` holds the decoded frame for that index. It also asserts
  that the painted frame shows the panel while the switch is on, and that the panel disappears
  after the last frame. Each assertion cites the C line it maps to.
- Reverting the timing or the wiring fails the test. The full retail suite is green.
- In a Crime War playtest, the portrait panel animates at the bottom right when a radio message
  plays.

Related: 165 (decode and compositor, delivered).

## Implementation

DELIVERED on `task/t167` (commit `2929731`). The panel now plays on the port's own frame loop; the
decode and the compositor of todo 165 are unchanged.

- `src/FutureCop.View/PortraitPlayback.cs`: the animation half of the release queue `D_800A0C30`
  (`gParseStreamedModuleChunks.c:177-186`: at most two chunks, `Flags |= 2`, the frame sum of `+0x12`
  reset for the first chunk and grown by each chunk's `+0x16`) and `func_80029748`
  (`gStepSynchronizedPortrait.c:45-88`) step by step: the `0x04`/`0x08` gates (`:53-54`), the
  sound-start latch with the start tick one frame back (`:55-61`), the `0x02` gate (`:62`), the index
  `(gFrameTime - gPortraitStartTick)/30 - 1` (`:66-67`), the expiry that clears `0x20` and sets `0x08`
  (`:68-72`), the `current` compare (`:73-74`), the chunk walk of `:75-82` and the
  `gQueueVramUpload(0, chunk, 0x3C0, 0x1CC, 0)` of `:83-84`. `Reset` is `gInitModuleStream.c:130-133`
  (`0xFF` in `current`).
- **Corrected in the PR 60 review - the queue no longer wedges after the first portrait.**
  `Step` latches `0x30` at `:56` and only `gMarkPortraitVoiceStopped` (`gMarkPortraitVoiceStopped.c:33-38`)
  clears the `0x10` half of it, while `gServiceStreamRequestQueue.c:81` refuses every request
  under `Flags & 0x70`. The port has no tracked voice, so nothing cleared `0x10`: after one
  portrait the flags stayed at `0x16`/`0x36` for good and the next request was never served.
  `PortraitPlayback.Step` now performs the release itself at the bank end while `StartVoice` is
  unbound (`MarkVoiceStopped`: `0x10` cleared, `0x08` set when the pre-clear value lacked `0x20`).
- **Corrected in the PR 60 review - the start runs the retail queue flush.**
  `gServiceStreamRequestQueue.c:114-118` latches the id at `:114` and then calls `func_80029520`,
  i.e. `gFlushDeferredAssetReleases`, which zeroes `+0x11` (chunk count) and `+0x12` (frame sum) and
  writes `0xFF` into `+0x13` (`current`) at `gFlushDeferredAssetReleases.c:57-59`.
  `PortraitPlayback.StartStream` now does those three writes, so a later portrait is not refused by
  `gParseStreamedModuleChunks.c:177` and does not replay the first one's chunks.
- `src/FutureCop.View/VramUploadRing.cs`: `func_8001BBEC` (`gQueueVramUpload.c:46-62`, four 20-byte
  entries written at :53-57, write index wraps at four at :59-61) and the MDEC arm of
  `func_8001B4A8` (`gSubmitRenderFrame.c:331-357`: reclaim of the `unk4` release word at :332-344,
  then `func_800861E4` on every queued entry at :346-357; the `0x14`-slot LoadImage queue the
  earlier note cited as :302-330 is a different ring). `CanmPortraitBank.UploadFrame` gained the
  destination-rectangle overload the drained entry needs.
- `src/FutureCop.View/HudLayoutMode.cs`: `func_80048790` (`gCheckHudLayoutNeedsAdvance.c:33-47`) and
  `func_800487CC` (`gUpdateHudLayoutMode.c:34-62`), mode 2 forced on the frame-switch rising edge and
  cycled off by the advance probe once the switch falls.
- `LevelScene`: the frame close of `AdvanceFrame` (both frame paths) runs
  `gUpdateFrameCloseHud.c:47-51` - step, `func_800487CC(0)`, and the `mode == 2 && one player` gate.
  `PaintPortraitPanel(rgb, subScreen)` drains the ring (the sub-screen submission of `func_8001B4A8`)
  and calls `InGameHud.PaintPanelSprite` with the previous close's retained `FrameSwitch` and solo gate,
  its drained portrait texels, and the live `StreamPreemptFlag` (`D_8009F9B0`): one player goes through
  the `func_800486FC:49-51` gate, the split frame emits per sub-screen like
  `gRunSessionFrame.c:274,307`. `MenuFlow.RenderScene` calls it.
- `tests/FutureCop.Assets.Tests/PortraitPlaybackTests.cs`: `CrimeWarPortrait_PlaysEveryThirtyTicks_FromTheRequestRingToThePanel`
  (M2C: request through the ring, index 0 at the start tick and still 0 at tick 30, 1 at 31, the second
  chunk at index 15, VRAM `(0x3C0,0x1CC)` equal to the decoded frame per texel, the painted panel per
  pixel, and the panel gone in the frame after the bank ends), `PortraitPanel_IsSuppressedWhileTheStreamIsPreempted`,
  `SplitScreenFrame_PaintsHalfThePortraitPerSubScreen` and, added by the PR 60 review,
  `TwoSuccessivePortraitsBothPlay` (two successive requests: the second start drops the first
  portrait's queue - chunk count 0, frame sum 0, `current` `0xFF` - then queues the next two chunks
  in file order and plays them from index 0 to the end).
- Mutations, one at a time, restored byte-identically (`sha256sum` of both files before and after):
  `FrameTicks = 15` -> `CrimeWarPortrait_...` red; the frame-close step removed -> all three tests red.
  3/3 green restored, full retail suite `4569 passed, 0 failed, 0 skipped` (exit 0).
- Mutations of the PR 60 review, one at a time and restored byte-identically: the bank-end voice
  release removed -> `TwoSuccessivePortraitsBothPlay` red; the whole `StartStream` reset removed ->
  same test red; only the `FrameTotal` write removed -> same test red (that one survived before).
- `task/1215-167`, commit `366441b`: the last open portrait-playback item of the delivery, the
  preemption latch, is covered at both production stop sites instead of only the script-event one,
  and the drain phase is settled in the remarks instead of left as a "one frame early" note. The
  clear itself was already in place (`2c61b0f`): the stop runs `MarkPortraitVoiceStopped` between the
  release hook and the flag read (`ScriptEventRing.cs:284-295`, the order of
  `gStopPortraitStreamAndVoice.c:41-45` -> `gStopTrackedSoundVoice.c:68` ->
  `gMarkPortraitVoiceStopped.c:35-37`), so a preempted portrait leaves `0x0E` and the `0x70` gate of
  `gServiceStreamRequestQueue.c:81` reopens. New test
  `PortraitStopLatchTests.EntityRequestPreemption_ClearsTheLatch_AndIsServed` drives
  `gQueueEntityStreamRequest.c:74-79` on CW/M2C. Mutation of this branch, restored
  byte-identically (`sha256sum` `0d0bd966ab578f2d18fdcf1a0aed8f74789b36ac
  7d7c63217a1aa1d4bcce543c` before and after): `MarkPortraitVoiceStopped();` removed
  from the stop body -> `PortraitStopLatchTests` `3 failed, 1 passed` (exit 1) on the rebuilt run,
  full class `4/4` green after the restore. Full retail runs after the change: Assets
  `4948 passed, 0 failed, 0 skipped` (exit 0), Gpu `144 passed, 0 failed, 0 skipped` (exit 0),
  `dotnet build tools/FcMainMenu/FcMainMenu.csproj` exit 0.
- `task/1218-167`: the out parameter of `func_80029748`. `gUpdateFrameCloseHud.c:6` declares
  `D_8009F9B4` as the buffer the step writes its stream id into, and `:47` passes exactly that global
  as the argument of `func_80029748`, so `*out = gOutStreamId` (`gStepSynchronizedPortrait.c:52`,
  ahead of the `0x04`/`0x08` gates of `:53-54`) latches the id on every frame close - also on the
  closes whose step returns early. The port had no counterpart for the word at all.
  `PortraitPlayback.PortraitStreamId` now carries it; the frame close of `LevelScene.AdvanceFrame`
  already calls the step (`LevelScene.cs:1818,1832`), so nothing else had to be wired, and the value is
  observable to the future kind-`0x22` step, which compares it at `gStepPortraitScreen.c:43`. The word
  is BSS and outside the reset list of `gInitModuleStream.c:135-147`, which is why the property starts
  at 0 while `gOutStreamId` starts at `-1` (`:141`). New test
  `PortraitPlaybackTests.PortraitStreamId_IsLatchedOnEveryFrameClose_BeforeTheStepGates` runs the real
  CW/M2C frame path: the request frame with the `:53` gate closed, the animation frame, and the bank
  end that leaves `0x08` set so `:54` returns. Mutations, one at a time and restored byte-identically
  (`sha256sum` `269e5ee99f4730d5bc3c7433e8f205b217b6294f4f8c19960d8f1eec7f4028c3` before and after
  both): the `:52` write removed -> the new test red (`1 failed, 6 passed`, exit 1); the write moved
  behind both gates -> same test red; the class back to `7/7` green after the restore.

### Package 1219 measurement (`task/1219-167`)

- `PortraitPlaybackResidualTests.ShippedZoneRequest_PinsChunkSourceAndCompletionClose` starts a real
  CW/M2C scene and places its real player in shipped map zone 377. The zone's RPNS bytes at `0x2CE`
  are `A7 0C 00`; the box test executes the script (`gTestMapZoneTrigger.c:84-108`) and op 12 appends
  the request (`gInterpretEntityScript.c:317-319`). No stream state or event is injected. After the
  first 5-tick solo frame the port services id 39, flags are `0x40`, deadline 3005 and chunk count 0;
  after the second 5-tick frame it queues offsets 2064420 and 2088960, clears the deadline, ends with
  flags `0x36`, frame 0 and frame switch on. `LevelScene.cs:1793-1794,1832,1932-1945` explains this
  ordering; the flag bits after stepping also reflect `gStepSynchronizedPortrait.c:52-62`. The voice
  callback remains unbound and `AudioByteCount` remains 0 in this port path. These are measured port
  values, not a claim of retail chunk attribution or matching upload latency.
- Two targeted mutations of `PortraitPlayback.ServiceChunks`, each restored byte-identically (SHA-256
  `269e5ee99f4730d5bc3c7433e8f205b217b6294f4f8c19960d8f1eec7f4028c3`): disabling delivery produced
  `1 failed, 0 passed` (expected two chunks, got zero); disabling only completion produced
  `1 failed, 0 passed` (expected deadline 0, got 3005). The rebuilt filtered test passed `1/1` after
  each restore. No production change or SPU port was made.

### Package 1220 measurement (`task/1220-167`)

- **Chunk source from the requested stream id.** `CanmPortraitBank.ModuleStreamBase` reads the
  mission header's `CTRL` value at file offset `+0x14` (the C `gParseStreamedModuleChunks.c:126-131`
  arm writes `state->c = *(s32 *)(chunk + 0x14)` when the initial rate is `0xFFFF`,
  `gInitModuleStream.c:172`); `FindStreamTable` locates the mission's `tTOS` record through the
  `func_80019C38` tag/id contract (`p + 0xC` payload); `SelectStream` computes
  `base + entry[id].unk04` (`gServiceStreamRequestQueue.c:125-130`) and walks 0x6000-byte blocks,
  advancing by chunk size (`gParseStreamedModuleChunks.c:193`), stopping a block at `FILL`
  (`:188-190`) and accepting at most two `CANM` chunks (`:177-186`). `PortraitPlayback.ServiceChunks`
  now uses that selection instead of a file-order cursor, and still leaves a mission with no
  selected `CANM` chunk on the deadline path (PA missions carry a `tTOS` table but no `CANM`).
- **Retail attribution established from the source and disc:** On CW/M2C the `CTRL` header value is
  `0x1E6000`; the single `tTOS` record has id 1, size `0x2BC` (57 entries), entry 39 is `0x15C000`
  so the read starts at `0x342000`; the first two `CANM` chunks met from there are at `0x3C0024` and
  `0x3C6000`. The shipped map-zone 377 script (`A7 0C 00`, push 39) therefore selects that pair in
  the port instead of file-order chunks `2064420`/`2088960`. A census of the nine Crime War missions
  found one id-1 `tTOS` record each (entries 37..134, sizes `0x1CC..0x658`) and all 166 `CANM`
  chunks partition into the table's start offsets; the allocation is data-derived, not a runtime
  trace. **Not established:** the real per-frame arrival order of the module blocks (the port still
  loads the image whole and completes on the next close), VAGB/SPU timing, and which ids the
  remaining shipped scripts emit beyond the tested zone/id pairs; no runtime trace on the retail
  console or emulator was taken.
- `PortraitPlaybackResidualTests.ShippedZoneRequest_PinsChunkSourceAndCompletionClose` (real map
  zone 377) now expects offsets `3932196`/`3956736` (`0x3C0024`/`0x3C6000`), and
  `PortraitPlaybackTests.TwoSuccessivePortraitsBothPlay` uses tTOS id 1 then id 4 (first pair then
  second pair). `PortraitPlaybackTests` request constant is id 1 for the first pair.
- **Split-screen drain asymmetry.** `LevelScene.AdvanceFrame` keeps the `gSubScreenActive` parity
  (`gEndSubScreenFrame.c:47-53`): a solo frame toggles it once; a split frame mirrors
  `gRunSessionFrame.c:274-275,307-313` - sub-screen 0's end runs before the `:308` close-step and
  sub-screen 1's end after it. At each end, `func_8001B4A8(0)` drains the upload ring only when
  `gSubScreenActive == 0` or `gPlayerCount == 1` (`gSubmitRenderFrame.c:331-357`), then toggles the
  parity. The two sub-screens capture their VRAM snapshot after their own end's drain (the draw is
  inside `func_8001B4A8` at `gSubmitRenderFrame.c:346-362`), so parity 0 drains both faces before the
  step (same previous frame) and parity 1 leaves sub-screen 0 on the previous decoded frame while
  sub-screen 1 drains the frame the same close step queued. `PaintPortraitPanel` no longer drains
  at paint for split frames; solo keeps the documented frame-end paint drain.
- New regression `PortraitPlaybackTests.SplitScreenParityOne_DrainsAtSubScreenOneEndSoTheHalvesDiffer`
  enters a split frame with parity 1 (odd solo frame count before `EnableSecondPlayer`) and asserts
  VRAM holds frame 1 while sub-screen 0 shows frame 0 and sub-screen 1 shows frame 1.
- **Mutation proofs**, one at a time, files restored byte-identically by SHA-256 and rebuilt without
  `--no-build`:
  - `CanmPortraitBank.cs` `int start = ...` -> `int start = 0;` (before/after SHA
    `50c0f8705a91659bfbbecfb26abe2d8ee9ee8165dccf86c87da24184aa590bea`): filtered
    `PortraitPlaybackResidualTests|PortraitPlaybackTests` `2 failed, 7 passed, 0 skipped` (exit 1);
    restored `0 failed, 9 passed, 0 skipped` (exit 0).
  - `LevelScene.cs` second drain condition `== 0` -> `== 2` (before/after SHA
    `948544df56f4b30fb0c1b20199a628db5053d76348744b7a4238acb51cce5799`): filtered
    `PortraitPlaybackTests` `1 failed, 7 passed, 0 skipped` (exit 1); restored `0 failed, 8 passed,
    0 skipped` (exit 0).
  - Full retail suites on the final worktree: Assets `Passed: 5293, Failed: 0, Skipped: 0` (exit 0);
    Gpu `Passed: 144, Failed: 0, Skipped: 0` (exit 0).

### Assumptions and open items

- **Chunk source (closed on `task/1220-167`).** The requested stream id now selects the read start
  through the `CTRL` base and `tTOS` entry (`gServiceStreamRequestQueue.c:125-130`) and walks the
  module blocks for the first two `CANM` chunks (`gParseStreamedModuleChunks.c:177-186,188-195`).
  What is still not reproduced is the asynchronous block read itself: the port loads the mission
  image whole, so block completion still happens on the next close (`gParseStreamedModuleChunks.c:163-173`
  depends on the VAGB/SPU upload below). The disc/source derivation attributes the selected offsets
  for the tested ids and the nine CW tables, but not the retail runtime arrival frames or every
  script's emitted id.
- **Audio and completion (open; no SPU port).** Only a successful upload permits retail's VAGB
  accounting (`gParseStreamedModuleChunks.c:158-162`): index 1 resets the count and every successful
  block adds `((size + 0x27) >> 6) << 6`. The final block then clears the deadline, changes flags and,
  unless suspended, starts VAGM (`:163-173`). Upload itself requires an SPU base and a callback before
  timeout (`gUploadCvkSpuDataAndWait.c:37-58`); a failed upload does not perform these writes. In the
  port `ServiceChunks` instead completes immediately with the CANM pair on the next close, and the
  production path has no writer to `AudioByteCount`; the test observes zero, not retail accounting.
  `StartVoice` is unbound; the zero cannot be used as a fabricated VAGB count. Retail passes that count
  to `gAcquireTrackedSoundVoice` (`gStepSynchronizedPortrait.c:55-58`), whose CVK-enabled handle and
  allocation path also uses it as a divided delay (`gAcquireTrackedSoundVoice.c:61-80`); startup
  validates the handle, allocates an SPU-backed channel and queues it (`gStartTrackedSoundVoice.c:52-75`).
  Retail's VAGM ring, prime and initialization are in `gParseStreamedModuleChunks.c:134-155` and
  `gInitializeVagmAudioStream.c:55-84`; restart is gated at `gUpdatePortraitStream.c:44-55` and
  `gStartVagmAudioStream.c:56-69`. `SoundMixer.cs:4-10,99-114` models decoded sample voices
  and sound-id handles, not this SPU-upload completion or
  streamed buffer/handle path. Reproducing those semantics needs the missing producer and machinery,
  not just a count formula; the port releases the `0x10` latch itself at bank end while the voice
  callback is unbound (`PortraitPlayback.cs:240-250`).
- **Drain phase (split half closed on `task/1220-167`).** Retail drains the ring at the end of the
  session frame (`gRunSoloSessionFrame.c:206` `gEndSubScreenFrame` -> `func_8001B4A8(0)`, whose MDEC
  arm is `gSubmitRenderFrame.c:331-357` and which the `gPlayerCount == 1` test of `:331` always lets
  through) and reaches the frame-close hook that steps the portrait and emits the panel only
  afterwards (`gRunGameFrameLoop.c:179` `func_80027D70` -> `gUpdateFrameCloseHud.c:47,50`, drawn by
  the ordering-table submit of `gSubmitRenderFrame.c:362`). The port retains the previous close's
  switch, solo layout gate and drained portrait texels together and paints that pair one frame later;
  its solo upload-ring drain remains at frame-end paint, while the portrait step stays at frame
  close. The split asymmetry is now ported exactly as recorded under "Package 1220 measurement":
  the parity-driven drain at `gRunSessionFrame.c:275` or `:313` and per-sub-screen snapshots make
  sub-screen 0 lag sub-screen 1 by one decoded frame when the parity entering a split frame is 1.
  `PortraitPlaybackTests` use decoded per-pixel expectations for the start, frame, chunk, stop and
  parity-1 split transitions.
- **`gStreamPreemptFlag` (`D_8009F9B0`) stays without a writer on the production path - and the
  shipped data cannot reach the C writer either.** Settled on `task/1218-167` from the C and from a
  census of the disc:
  - The only raise is `gSetType34StreamState` (`func_80041DC4`, `gSetType34StreamState.c:39-43`), and
    it acts only when the passed object's kind (`obj + 0x16`, the record type) is `0x22`. Its only
    caller is `gQueueEntityStreamRequest` (`gQueueEntityStreamRequest.c:71` and `:80`), whose only
    caller is the RPNS interpreter's ops 14/15, which pass the script-owning entity `ent`
    (`gInterpretEntityScript.c:308-313`).
  - A kind-`0x22` object runs exactly two scripts in retail: the damage and retire scripts at
    `obj + 0x94`/`+0x98` (`gApplyEntityBaseDamage.c:128-130`, `gRetireEntity.c:53-55`). Its type-34 handler
    (`gHandlePortraitScreenMsg`, `func_80042330`) runs none, and the `+0x9C` script these records do
    carry is executed only for trigger/attachment owners (`gProcessTriggerEntityCommands.c:70-72`,
    kinds 14/38) and for the capture objective (`gTryCaptureObjective.c:238-239`, kind `0x24`).
  - The disc carries fifteen type-`0x22` records - OV 3 and UN 4 (all Cact) plus M4A1 8 (seven Cact
    and the Csac unit template id 443, header 0x1E7070); no other mission carries one, including every
    Precinct Assault map. Every one of them has an empty `+0x94`/`+0x98` script (`00` at the RPNS
    offsets the records name), so no kind-`0x22` owner ever queues a stream request: the flag is never
    raised in the shipped data.
  - The lower `gStepPortraitScreen` (`func_8004228C`, `gStepPortraitScreen.c:41-51`) runs from
    message 6 only while `unkA0 & 1`, a bit only the raise sets, and it clears `0x02`/`0x01`, `flags`
    bit 3 and the flag again once `gFrameSwitch` falls or `gPortraitStreamId` (the `D_8009F9B4` of
    `PortraitPlayback.PortraitStreamId`) differs from the object's `+0xA4` (`:43-47`). With no raise,
    `gInitModuleStream.c:139` is the only writer that ever runs, i.e. the flag stays 0.
  - The port therefore matches retail for every mission: the paint gate of
    `gEmitHudPanelSprite.c:69-74` (`InGameHud.PaintPanelSprite`) honours the flag, and the tests raise
    `LevelScene.StreamPreemptFlag` directly. Closing this item needs the type-34 object itself
    (`func_80042330`/`func_80041E0C`/`func_80042128`/`func_8004228C` and its spawn in the level walk,
    which would also change the runtime-id order other todos pin) - an entity workstream, not a
    portrait-stream change, and one that no shipped script would exercise.
- The port's current `MenuFlow.PaintLevelHud` paints both sub-screens in split mode
  (`MenuFlow.cs:1502-1507`); this replaces the earlier P1-only host limitation.
- Two out-of-contract reads of `func_80029748` are guarded instead of reproduced: a negative index
  (frame clock reset during playback) and an index past a shorter first chunk of an unequal pair.
- The playtest check ("the panel animates at the bottom right when a radio message plays") is not
  executed here.
- **Closed on `task/1215-167` - preemption latch.** The guarded stop does clear `0x10`:
  `ScriptEventRing.StopPortraitStreamAndVoice` (`ScriptEventRing.cs:284-296`) runs
  `MarkPortraitVoiceStopped` between the release hook and the flag read, which is the C order of
  `gStopPortraitStreamAndVoice.c:41-45` (`func_80023E84` -> `gStopTrackedSoundVoice.c:68` ->
  `gMarkPortraitVoiceStopped.c:35-37`), so the stop leaves `0x0E` on a playing portrait, never
  `0x1E`. The latch of the delivery commit was `2c61b0f` (todo 205). Production-path coverage, both
  stop sites: `PortraitStopLatchTests.InterruptedPortrait_ClearsTheLatch_AndTheQueuedMessageIsServed`
  (`gQueueScriptEvent.c:66-69`, todo 205) and
  `PortraitStopLatchTests.EntityRequestPreemption_ClearsTheLatch_AndIsServed`
  (`gQueueEntityStreamRequest.c:74-79`, this branch). Removing the `MarkPortraitVoiceStopped` call
  turns three of the four latch tests red (exit 1), so the clear is load-bearing.

## Open

- Kai's Crime War playtest (Acceptance: "the portrait panel animates at the bottom right when a
  radio message plays") is not executed in this verification; no visual or audible claim is made.
- The asynchronous retail block arrival frames are not ported: the port delivers a stream's whole
  read range at the frame close after the request and sets `ReadStopped` from the walk before the
  parser arms run, so the VAGM start at VAGB completion (`gParseStreamedModuleChunks.c:170-172`)
  arms whenever the walk stopped at an `RVWS` boundary. In retail the parser runs on buffers as they
  land and the start arms only when the read has already stopped (`gStartVagmAudioStream.c:58-59`
  requires `unk20 != 0`); that ordering is unverified. No runtime trace on retail hardware or an
  emulator was taken (device-only check, not performed here).
- **pkg-1229 re-confirmed the synchronous whole-image completion limit above and added two
  host-I/O limits.** The production `PopCompletedModuleAsset(1)` always finds an empty asset list
  because the parser queues no stream asset (`src/FutureCop.View/PortraitPlayback.cs:331-336`; C
  `src/game/memory-resources/gPopCompletedModuleAsset.c:51-70`), and the chunk arms decode from the
  pre-walked mission image rather than retained read buffers, so every parsed node is recycled
  (`PortraitPlayback.cs:341-358,382-411`; C `src/game/memory-resources/gParseStreamedModuleChunks.c`).
  The non-empty C asset-pop branch needs a queued asset and remains unproven; PR text must not claim
  that this full path is live.
- The post-completion repositioned read (`gStartVagmAudioStream.c:67-69`: `unk0C = -1`, which
  disables the read callback's `RVWS` stop, and `unk08 = unk4C + unk48 + gVagmNextChunkIndex * 0x6000`)
  is not ported; the VAGM blocks live only in that region, so the parser's VAGM arm stays unreachable
  from shipped data (census in the Status block above).
- The flag18 mix arm of `gStartTrackedSoundVoice` / `gUpdateTrackedSoundVoice` (`func_800450A4` and
  the `func_80045164` slot table) is not ported; it is unreachable while `D_800A1800` never leaves -1.
- Retail SPU upload timing and voice startup are unverified (no SPU port): the upload is modeled as
  succeeding while `gSpuBufferPtr` is present and the channel allocation as succeeding while the SPU
  base is present.
- `gStreamPreemptFlag` (`D_8009F9B0`) still has no production-path writer; settled from the C and a
  disc census that no shipped script raises it. Closing the item needs the kind-`0x22` type-34
  entity workstream, not a portrait-stream change.
- Two out-of-contract reads of `func_80029748` are guarded instead of reproduced (a negative index
  and an index past a shorter first chunk of an unequal pair) - labelled deviations from retail.
- The full retail Assets suite was not run in this verification (filtered classes only, per
  assignment); its green state at this base is unverified here - the full-suite run is lead-owned.
  Earlier full-suite counts in this file are historical.
