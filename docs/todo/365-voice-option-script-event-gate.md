## Problem

Turning the voice option down to zero should prevent a script from enqueueing a voice event. The level always tests the boot volume instead. A muted stream can therefore still enter the request queue; silencing the final audio samples would not correct that state change.

## Evidence

- PS1 `b0b3084d`, under `src/game/platform/`: `gInitSoundState.c:50` sets the initial `0x40`; `gHandleMusicPreviewMenu.c:92-114` adjusts row 3. `gGetVoiceVolume.c:26-29` reads `D_8009F338` (`func_800452C8`). `tests/host/leaf_century_c_harness.c:138-143`, `test_register_state_accessors`, `@leaf 800452C8`, reads back `0x55` then zero.
- `src/game/gameplay-ai/gInterpretEntityScript.c:314-319` dispatches opcodes 13 and 12. In `src/game/boot-frontend/`, `gAppendScriptEvent.c:50-62` and `gQueueScriptEvent.c:58-85` require screen < 5 and nonzero voice before any ring write or preemption. See `tests/host/leaf_century_d_harness.c:320-345` (`test_ring_and_lookup`, `@leaf 800298EC`, `gAppendScriptEvent`) and `tests/host/leaf_ui_r4_harness.c:448-462` (`test_80029974`, `@leaf 80029974` at line 317, `gQueueScriptEvent`), including the muted busy case.
- Port `f5a7e9bf`: `tools/FcMainMenu/MenuFlow.cs:285-311,1170-1187` owns the option and creates the scene. The desktop replaces the mixer at `tools/FcMainMenu/Program.cs:83-93`. `src/FutureCop.View/LevelScene.cs:1162-1166,2205-2207` binds a constant `ScriptVoiceVolume = 0x40`. Both `src/FutureCop.Game/RpnsScriptVm.cs:387-392` calls reach the existing guards at `src/FutureCop.Game/ScriptEventRing.cs:158,179`.
- `git grep -nE 'ScriptVoiceVolume|VolumeWord\(3\)|SetVoiceVolume\(0\)' -- tests` returns no matches. Under `tests/FutureCop.Assets.Tests/`, `HubAudioOptionRowsTests.cs:118-142` checks the option, `ScriptEventRingTests.cs:30-86` injects the probe, and `PortraitPlaybackResidualTests.cs:23-59` triggers event 39 at default volume. These are separate checks.
- Retail `CW/M2C.MIS` (5,627,904 bytes): zone 377 uses RPNS offset `0x2CE`, bytes `A7 0C 00` at file offset `0x336` (push 39, append, return). The RVWS header at `0x342000` names `1_05_11.stream`.

## Task

Carry the accepted voice word through level creation and bind the scene's existing event probe to it, including the no-audio-device path. Preserve the boot default when no settings were supplied. Do not change ring policy, save formats, mixer scaling or TODO 167's stream playback.

## Acceptance

- Run `leaf_century_c_test.sh`, `leaf_century_d_test.sh` and `leaf_ui_r4_test.sh`. Use the real hub audio controls and accepted exit, then load M2C through the Crime War route (`CrimeWarEntryTests.cs:115-130`). Verify the selected word survives front-end mixer disposal. Repeat with the menu's mixer-free option storage.
- In fresh scenes at volume 0 and 1, move the live player into zone 377 and advance the normal frame. Prove the zone fired in both runs. At zero, no event 39, request or stream start; at one, exactly one event 39 and the normal stream request. Observe the event callback and request state, not just the drained ring count. Retain the muted opcode-13 busy-ring no-latch/no-stop control. Do not replace the scene's probe or inject an event.
- Reverting the binding to `0x40` must fail the mute case; restore byte-for-byte and rebuild green. Kai can compare the same trigger with voice off and on; no portrait image is expected from this audio-only stream.

## Attempt 1 findings (blocked on LevelScene.cs ownership)

Attempt 1 (branch `task/1230-364-365`, base `c3804359649309bfbf7005b15a18ded4a6fb616d`) verified
the C evidence and the retail bytes but made **no production or test change**: the required seam
lies entirely inside `src/FutureCop.View/LevelScene.cs`, which the pkg-1230 coordination assigns
to the active TODOs 357-358 worker ("do not edit LevelScene.cs; report BLOCKED with the exact
needed change"). The exact needed change is recorded below so the owner or a later attempt can
apply it without re-derivation.

### C evidence verified (reference `b0b3084dbdc67f316ce746b6da90429d120397e7`, read-only)

- `gGetVoiceVolume.c:26-29` returns `gVoiceVolumeBase` (D_8009F338); `gAppendScriptEvent.c:50-62`
  and `gQueueScriptEvent.c:58-85` both gate on screen < 5 and nonzero voice before any ring write,
  latch or stop, exactly as the port's `ScriptEventRing.Append`/`Queue` guards model.
- Leaf suites run with `OUT` redirected outside the reference tree: `leaf_century_c_test.sh` 27
  functions / 55 checks PASS (incl. `func_800452C8` reading back `0x55` then zero,
  `leaf_century_c_harness.c:138-143`), `leaf_century_d_test.sh` 18 / 111 PASS (incl.
  `func_800298EC` `gAppendScriptEvent`), `leaf_ui_r4_test.sh` 5 / 163 PASS (incl. `func_80029974`
  `gQueueScriptEvent` with the muted `SILENT_VOICE` busy-ring cases, `leaf_ui_r4_harness.c:448-462`).
- Retail `CW/M2C.MIS` re-measured: 5,627,904 bytes; file offset `0x336` holds `A7 0C 00` (push 39,
  append, return) for zone 377's RPNS offset `0x2CE`; the RVWS header at `0x342000` names
  `1_05_11.stream`.

### Exact needed change (not applied)

1. `src/FutureCop.View/LevelScene.cs:2306` - replace `private const int ScriptVoiceVolume = 0x40;`
   with a carried word (constructor parameter or settable property) that defaults to `0x40` when no
   settings were supplied.
2. `src/FutureCop.View/LevelScene.cs:1167-1169` - bind the `ScriptEventRing` voice provider to that
   carried word instead of the constant.
3. `tools/FcMainMenu/MenuFlow.cs:1219` - pass the accepted voice word (`VolumeWord(3)`, which
   already survives front-end mixer disposal through `_voiceVolumeWord`/`FrontEndMixer` and the
   mixer-free option storage) into the `new LevelScene(mission)` creation.

No ring policy, save format, mixer scaling or TODO 167 playback change is needed; the guards at
`src/FutureCop.Game/ScriptEventRing.cs:158,179` already implement the C behavior and only wait for
a non-constant voice word. The acceptance tests (fresh scenes at volume 0 and 1 through the Crime
War M2C route, zone 377, event-39/request observation, muted opcode-13 busy-ring control, and the
`0x40`-constant mutation proof) are specified above but were not implemented, because they would be
red without the LevelScene seam.

## Status

Scope bound (docs-only correction on top of `baeaea1`): the evidence below records a bounded first
hub-to-level increment - the accepted voice word carried from the hub audio panel into the first
level creation and its script-event gate. It is not full TODO closure: the Open items below remain
open, the TODO 365 implementation attempt budget is exhausted and is not reset by this correction,
and no lifecycle redesign is authorized or claimed.

Implemented on `task/1230-365b` at base `a60306c8a5c43f711ebc0d06824f067423be44b2`:

- `src/FutureCop.View/LevelScene.cs`: `private const int ScriptVoiceVolume = 0x40` is replaced by a
  carried word - constructor parameter `int scriptVoiceVolume = 0x40` (the gInitSoundState.c:50 boot
  default for every existing `new LevelScene(mission)` caller) stored in the public get-only property
  `ScriptVoiceVolume`; the `ScriptEventRing` voice probe in `EnableObjectives` reads that property, so
  the gate sees the word the module loaded with, like the single C global D_8009F338
  (gGetVoiceVolume.c:26-29 reads it live at every producer call).
- `tools/FcMainMenu/MenuFlow.cs` `StartScene`: `new LevelScene(mission, VolumeWord(3))` carries the
  accepted option word into level creation while the front-end mixer is still attached - the host stops
  (MenuAudio.Dispose runs `sfxMixer.StopAll()`) and detaches it only on SceneEntered (Program.cs) - and
  a mixer-free host reaches the same word through the VolumeWord fallback of the flow's own option
  storage. VolumeWord/SetVolumeWord storage, ring policy, mixer scaling, save format and TODO 167
  playback are unchanged; no disposed mixer is read.
- New `tests/FutureCop.Assets.Tests/VoiceOptionScriptEventGateTests.cs` (5 RetailFacts) drives the real
  producer-to-consumer path: the cooperative hub's audio rows (gHandleMusicPreviewMenu.c:92-116) stepped
  with the left key, the accepted exit (Escape; gExitOptionsRestoreSound.c:53-56 keeps the words), the
  Crime War list route into CW/M2C.MIS, host-style front-end mixer stop + detach on SceneEntered, then
  the shipped zone 377 (RPNS offset 0x2CE, bytes A7 0C 00 at file offset 0x336) with the live player
  moved into the box and normal split frames advanced. No event, request, latch or zone state is
  injected; the event-39 callback and request state are observed on the firing frame, not on a drained
  count. The muted opcode-13 busy-ring no-latch/no-stop control stays in ScriptEventRingTests,
  untouched and green.

Acceptance evidence:

1. Hub controls + accepted exit + Crime War route at voice 0 and 1, mixer-backed and mixer-free:
   PARTIAL for the bounded seam. Real hub controls, accepted exit, Crime War route and the carried
   word are COMPLETED: the created LevelScene carries exactly the accepted word (asserted on
   `ScriptVoiceVolume`) after the front-end mixer was stopped and detached, and the mixer-free runs
   carry the fallback-storage word the same way. Real front-end disposal/process lifetime
   (`MenuAudio.Dispose`/`pw-play`) is PARTIAL/OPEN as detailed in Open item 1.
2. Zone 377 fired in every run (`zone.LastFire` triggered). At voice 0: no event-39 callback,
   OutStreamId stays -1, ring count/flags/deadline/latch stay 0, no VAGM call gate, no tracked voice,
   no audio bytes - on the firing frame and the next. At voice 1: exactly one event 39, OutStreamId 39,
   flags 0x40, deadline tick + 0xBB8, then the normal delivery (0x4600 audio bytes, flags 0x15, VAGM
   call gate 3, tracked voice playing) and no second event after walking the player out. COMPLETED.
3. RED first: with only the test file added against the unchanged constant binding, both voice-0 mute
   cases failed (`Assert.Empty()` observed `[39]`) while the three nonzero-word controls passed
   (2 failed / 3 passed of 5); GREEN after the fix (5/5). Targeted mutation restoring `() => 0x40` at
   the scene binding with a forced `dotnet build --no-incremental`: mute regression RED (2 failed /
   3 passed); byte-identical restore verified by SHA-256 (pre/restored
   `36f2a967e504e4b1670cf904754f927891a4280fc4fdb1733fdafa5a9ca273e0`, mutant
   `2d0573df7b43050e6e36d424e700bee3b81cee1900604a41845e924b638b358d`), forced rebuild GREEN (5/5).
   COMPLETED.
4. C leaf suites at reference `b0b3084dbdc67f316ce746b6da90429d120397e7` (read-only, OUT redirected
   outside the reference, exit 0 each): `leaf_century_c_test.sh` 27 functions / 55 checks PASS
   (func_800452C8 2 checks), `leaf_century_d_test.sh` 18 / 111 PASS (func_800298EC 8 checks),
   `leaf_ui_r4_test.sh` 5 / 163 PASS (func_80029974 90 checks, including the muted SILENT_VOICE
   busy-ring cases). C-only results, not port executions. Full Retail and asset-free suite counts at
   the delivery HEAD are recorded in the delivery commit message.

Open:

1. Real `MenuAudio.Dispose`/`pw-play` remains unexercised; only the mixer side is mirrored. The desktop
   host starts pw-play in `MenuAudio.TryStart` (`tools/FcMainMenu/Program.cs:299-302`) and
   `MenuAudio.Dispose` runs `sfxMixer?.StopAll()` before killing the process
   (`tools/FcMainMenu/Program.cs:366-374`); the tests mirror `frontEndMixer.StopAll()`
   (`tests/FutureCop.Assets.Tests/VoiceOptionScriptEventGateTests.cs:83`) and the FrontEndMixer detach
   on SceneEntered (`tools/FcMainMenu/Program.cs:84-87`) at the MenuFlow seam, never the real pw-play
   process. Kai's gameplay/listening comparison (the same trigger with voice off and on) remains open
   and is not claimed here; no portrait image is expected from this audio-only stream.
2. The mixer-backed first muted round now loads at voice 0, but the PA round-reload discontinuity is
   newly observable. `FinishResults` -> `StartScene` (`tools/FcMainMenu/MenuFlow.cs:1188-1211,1251-1267`)
   runs with `FrontEndMixer` already null (detached on SceneEntered, `Program.cs:84-87`), so
   `VolumeWord(3)` (`MenuFlow.cs:313-318`) reads the unchanged fallback storage `_voiceVolumeWord`
   (`MenuFlow.cs:305,316`; `SetVolumeWord` at `MenuFlow.cs:320-336` writes the attached mixer, not the
   fallback) and `new LevelScene(mission, VolumeWord(3))` (`MenuFlow.cs:1267`) loads the next round at
   the 0x40 boot default. Original `gFinishScreenModule.c:115-121` (state_9 selects the reload) and the
   `gGameMain.c` module loop (`for(;;)` at :246 rerunning `gRunScreenModule(gFrontEndModuleName, 0)` at
   :263) do not reinitialize sound - `gInitSoundState` is reached only from boot
   `gInitCvkStreamSubsystem.c:110`. The wrong reload gate value already existed at base `a60306c`; the
   candidate changes an already-wrong path, and the mixer-backed fallback-storage defect predates 365.
   The reviewer scratch probe (deleg_43439857) passed 1/0 and restored the probed file byte-identically
   (SHA-256 `03df382c5db6b03ae15791d60b9d73182ac2f9eca5f033e3416b91b3d54eaead`), but it did NOT fire a
   specific PA script event after reload - post-reload event behavior is not proven. Pre-existing
   storage contract, unchanged by this task; outside this TODO's acceptance, flagged for the menu owner.
3. Desktop `Program.SceneLeft` recreates `MenuAudio`/`SoundMixer` and `InitSoundState` resets the voice
   word to 0x40; this host behavior predates 365 and differs from retail. `SceneLeft` reruns
   `MenuAudio.TryStart` (`tools/FcMainMenu/Program.cs:97-102`), which constructs
   `new SoundMixer(bank, MenuMusic.SampleRate)` (`Program.cs:292`); the `SoundMixer` constructor runs
   `InitSoundState()` (`src/FutureCop.Audio/SoundMixer.cs:405-412`), which resets the voice word via
   `SetVoiceVolume(0x40)` (`SoundMixer.cs:386-397`, :393). `Program.cs` and `SoundMixer.cs` are
   unchanged by `873eaed`/`baeaea1`. Retail differs: `gInitSoundState` (`gInitSoundState.c:44-53`,
   voice 0x40 at :50) is boot initialization reached from `gInitCvkStreamSubsystem.c:110`, not a module
   return, and the original reload path (`gFinishScreenModule.c:115-121` -> `gGameMain.c:246-263`) does
   not re-run it.
4. `LevelScene.ScriptVoiceVolume` is a load-time snapshot, while retail reads a live global. The port
   binds the ring probe to the carried word fixed at construction
   (`src/FutureCop.View/LevelScene.cs:1169-1171`, property :2315, constructor parameter :5036-5038),
   while retail `gGetVoiceVolume` reads `D_8009F338` live at every producer call
   (`gGetVoiceVolume.c:26-29`) and the in-scene options panel can change it:
   `gDrawOptionsSubPanel.c:268-270` (`gSetVoiceVolume(gGetVoiceVolume() + delta)`) reached from
   `gRunSoloSessionFrame.c:186-187` -> `gRunMapScreenOnScratch` -> `gUpdateMapScreenView.c:249-251`.
   Port `SetVoiceVolume` callers are `SoundMixer.InitSoundState`'s own `SetVoiceVolume(0x40)`
   (`src/FutureCop.Audio/SoundMixer.cs:393`), the front-end audio panel `MenuFlow.cs:331`, and tests.
   Outside SoundMixer initialization and tests, the only production caller found is the front-end
   MenuFlow audio panel at `MenuFlow.cs:331`; no reachable in-scene option writer was found.
   Recorded as a limitation for future in-scene options, not a demonstrated new regression.
5. The mixer-free zone tests still attach a level `SoundMixer` to observe the stream start:
   `EnterZone377` creates `var mixer = new SoundMixer(); level.SfxMixer = mixer;`
   (`tests/FutureCop.Assets.Tests/VoiceOptionScriptEventGateTests.cs:140-141`), used by the mixer-free
   runs as well (`MixerFreeVoiceZero_MutesShippedZone377ScriptEvent` :258,
   `MixerFreeVoiceOne_StartsShippedZone377Stream` :284). They prove front-end mixer-free option
   storage, not a completely audio-device-free level.

## Review

- `deleg_261b1a39` (read-only safe-partial review at `baeaea1`): verdict **SAFE_BOUNDED_PARTIAL** - no
  blocking divergence found in the bounded first hub-to-level path; hub handoff/disposal acceptance
  classified PARTIAL, with real `MenuAudio.Dispose`/`pw-play` UNEXERCISED and Kai listening OPEN
  explicitly retained.
- `deleg_43439857` (bounded follow-up on the same candidate): classified the PA round-reload lifecycle
  as **PRE_EXISTING_NOT_A_365_REGRESSION**, with the qualification that the candidate newly makes the
  first mixer-backed muted round obey mute and then reloads at 0x40 (the wrong reload gate value
  already existed at base `a60306c`; the fallback-storage defect predates 365) - recorded under Open
  item 2. Its scratch probe passed 1/0 and restored the probed file byte-identically but did not fire
  a specific PA script event after reload; the remaining lifecycle observations are recorded under
  Open items 3-5.
- Both reviews are explicitly **NON-INDEPENDENT ROUTE / AUTHOR-FREE CODEX REVIEW**: the reviewers
  authored none of `873eaed`/`baeaea1`, but this is not the configured independent FCPR review and
  confers no merge permission or independent approval. The authorized AGY route `deleg_6ef64518`
  produced no verdict (individual quota reached).
