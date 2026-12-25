Status: OPEN — pkg 1226 delivered (pkg/1226; task/1226-91: two-listener split-pan tests and the bank-link settled negative); the Open items below stay open.

## Problem

Flying the mech in hover form is silent. Retail loops an engine sound that changes with
the hover state; the port computes the loop id and calls a hook nobody listens to.

## Evidence

- Retail: `gTickHoverPhysics.c:234` drives `gSetEntityLoopingSound` (`func_800471C4`) with
  the hover loop ids `0x28`/`0x29`/`0x2A` depending on drive/lift state.
- Port: `MechHover.cs:61` and `MechPlayer.cs:83` call `SetLoopingSound`
  (`MechWorld.cs:179-185`, with track `0xFF` meaning stop). Before the fix,
  `git grep -n "LoopingSound\s*=" -- src tools` showed no production assignment, only tests.
- Retail: `gSetEntityLoopingSound` (`src/game/platform/gSetEntityLoopingSound.c`) returns for an
  unchanged track, stops the stream's handle, records the track, returns for `0xFF`, otherwise
  calls `func_80046E88(track, 0, 0, -1, handle, object)`: the loop is resolved in D_800A1830
  and, at position (0, 0), plays at full SE volume, centered.

## Task

1. Add a sustained looping voice to the mixer (start/update/stop, volume from the current
   hover state).
2. Assign `world.LoopingSound` in the production wiring of the level scene, mapping
   track `0xFF` to stop.

## Parity audit

- **.NET vs PS1 — wiring present; window audibility unverified.** `LevelScene.cs:3336-3341`
  (`AttachWalker`) forwards track changes to `SfxMixer.SetEntityLoop` with the owner's +0xC1
  byte as `ownerMode`; `HoverEngineAudioTests` exercises the scene/mixer. This supersedes the
  earlier missing-hook evidence. The retail references remain `gTickHoverPhysics.c:234` and
  `gSetEntityLoopingSound` (`800471C4`).
- **Resolution.** No new implementation justified. In the actual FcMainMenu window check idle,
  drive, lift and stop after returning to walker; if PCM is present but inaudible, inspect host
  output rather than changing hover timing.
- **Reuse.** `leaf_spu_r3_harness.c:433` gives same-track/no-op and `0xFF` stop semantics. Keep
  `MechLoopingSoundParityTests` and `HoverEngineAudioTests` for routing and PCM.
- **New tests.** No new automated case until the window check identifies a gap; record host,
  mission and the four observed states. Do not equate mixer PCM with an audible device result.

## Acceptance

- Hover idle, drive and lift each audibly loop and the loop stops on the form change in
  `tools/FcMainMenu`.
- Regression test asserts the start/stop calls for the three hover states; full retail
  suite green.

## Status

### Status (2026-12-21, base b0779b5, task/1225-91)

**Open: audible window playtest and full retail suite remain outstanding.** Re-verified at base
`b0779b5ad6e2a8275ba3c07bfaad3d35d57106ce`, branch `task/1225-91`; delivery `95c12ae` is an
ancestor. The test project build with `-m:1 --no-incremental` succeeded (exit 0, 27 warnings,
0 errors). With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files` and
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the following classes were run separately
using `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1
--filter "FullyQualifiedName~<Class>"`, each exit code captured on the line after the command:

| Class | Failed | Passed | Skipped | Exit |
| --- | --- | --- | --- | --- |
| `MechLoopingSoundParityTests` | 0 | 5 | 0 | 0 |
| `SoundVoicePoolTests` | 0 | 28 | 0 | 0 |
| `MechHoverFormPlatformTests` | 0 | 17 | 0 | 0 |

The lead's triage found the `## Implementation` text stale: it claimed the 2P split pan was out
of scope and the voice was released/re-allocated on each change. Verified against the code at
this base — both claims are wrong. `SoundMixer.SetEntityLoop` is now
`src/FutureCop.Audio/SoundMixer.cs:1122-1157`: it keys a sample on or off the **retained**
D_800A1810[stream] handle voice (the class-2 voice `gInitSoundPools.c:97-101` reserves per
stream), takes an `ownerMode` parameter (the owner's signed +0xC1 byte) that pans the loop via
`SpatialSound.ComputeOrigin` (`SoundMixer.cs:1124-1125`), and `0xFF` keys the handle off while
retaining the voice (`:1132-1136`). `LevelScene.AttachWalker` now passes `ownerMode` from the
owner resolved via the stream slot (`src/FutureCop.View/LevelScene.cs:3336-3341`). The 2P split
pan is therefore **in scope** at the origin-mix level, not out of scope. The `## Implementation`
section below has been rewritten to match.

Citations re-pinned at this base (old -> new):

| Citation | Old (stale) | New (base b0779b5) |
| --- | --- | --- |
| `MechHover.cs` call | `:61` | `:61` (unchanged) |
| `MechPlayer.cs` `0xFF` call | `:83` | `:83` (unchanged) |
| `MechWorld.SetLoopingSound` | `:142-147` | `:179-185` |
| `MechWorld` equal-track compare | `:144` | `:181` |
| `LevelScene.EnableMechMovement` | `:447-450` | `:509-520` |
| `LevelScene.AttachWalker` | `:3015` | `:3294-3296` |
| non-zero-port reject | `:3018`/`:3023` | `:3299` |
| replaced-walker `0xFF` stop | `:3020`/`:3025` | `:3301` |
| `LoopingSound` attach | `:3037`/`:3042` | `:3336-3341` |
| `SoundMixer.SetEntityLoop` | `:1058-1098` | `:1122-1157` |
| mixer equal-track gain | `:1067-1071` | removed (suppressed in `MechWorld.cs:181`) |
| mixer release on track change | `:1072` | removed (retained handle voice) |
| mixer `0xFF` return | `:1074` | `:1132-1136` |
| mixer voice alloc/start | `:1081-1096` | `:1139-1156` (on retained handle) |
| weapon-loop expiry | `:1227-1242` | `:1287-1302` |
| `HoverEngineAudioTests.cs` | `:8-81` | `:8-85` |
| `Program.cs` `LevelAudio.TryStart` | `:335-354` | `:377-398` |
| `Program.cs` `pw-play` start | `:341`/`:344` | `:383`/`:386` |
| `Program.cs` `WriteLoop` | `:363-380` | `:405-420` |
| `Program.cs` scene-entry `SfxMixer` assign | `:65` | `:93` |

Retail citations re-checked against the evidence repo at `76bbd14`:
`gTickHoverPhysics.c:234` (`src/game/gameplay-ai/gTickHoverPhysics.c`),
`gSetEntityLoopingSound.c:52-65` (equal-track return `:53-55`, playing stop `:56-59`, track
record `:60`, `0xFF` return `:61-63`, play `:64-65`), `leaf_spu_r3_harness.c:433`,
`gComputeSpatialSoundAttenuation.c:69-87` (the (0,0) origin mix with the `extra->data->mode`
pan switch; the older `:53-70` citation was wrong — that range is the doc comment),
`gInitSoundPools.c:97-101`, `gPlaySoundIdOnVoice.c:66-85`, `gQueueVoiceChannelRelease.c:29-30`
and `gPlayNextBankSample.c:56-68` all hold.

Witness mutation: removed only the `LoopingSound` attach at `LevelScene.cs:3336-3341` (the
level-wiring `SetEntityLoop` call), rebuilt with `--no-incremental -m:1` (exit 0), and ran
`HoverEngineAudioTests` (the covering test for the scene wiring): Failed 1 / Passed 0 /
Skipped 0, Total 1, exit 1. `SceneMixesIdleDriveAndLiftUntilTheWalkerMorphFinishes` failed at
`HoverEngineAudioTests.cs:80` (`Assert.Contains()` failure — the mixed PCM is all zeros because
no loop hook reaches the mixer). SHA-256 of `src/FutureCop.View/LevelScene.cs`, before ->
mutant -> after `git checkout --` restore:
`49614711e7c098e7f1cec0fff7134a86f0218b251f8804554b2c644c25997aea` ->
`8b28e86ac46c06a3edbdd1507ab591e3ed5e3e74e5895220c1b313a0444e9a36` ->
`49614711e7c098e7f1cec0fff7134a86f0218b251f8804554b2c644c25997aea` (byte-identical restore,
proven by the pair). Forced rebuild `--no-incremental` exit 0, then green again:
`HoverEngineAudioTests` 0/1/0 exit 0, `MechLoopingSoundParityTests` 0/5/0 exit 0,
`SoundVoicePoolTests` 0/28/0 exit 0, `MechHoverFormPlatformTests` 0/17/0 exit 0.
`MechLoopingSoundParityTests` attaches its own recorder to `MechWorld.LoopingSound` and does
not exercise the scene wiring, so it stays green under this mutation; the covering test for
the level wiring is `HoverEngineAudioTests`. No other historical mutation was retested. No
full retail suite or window/audio-device playtest was run here; the integrated-head full
suite is lead-owned.

### Prior status at 4a190bb1

**Open: audible window playtest and full retail suite remain outstanding.** Re-verified at base
`4a190bb1b1a9cc3c43110d746c24c04f0d130178`, branch `task/1222-91`; delivery `95c12ae` is an
ancestor (`git merge-base --is-ancestor 95c12ae HEAD`, exit 0). The test project build with
`-m:1` succeeded (exit 0, 27 warnings, 0 errors). With `FC_REQUIRE_RETAIL=1`,
`FC_RETAIL_DISC=$PWD/build/disc/files` and `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`,
the following classes were run separately using `dotnet test
tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter
"FullyQualifiedName~<Class>"`, each exit code captured on the line after the command:

| Class | Failed | Passed | Skipped | Exit |
| --- | --- | --- | --- | --- |
| `HoverEngineAudioTests` | 0 | 1 | 0 | 0 |
| `MechLoopingSoundParityTests` | 0 | 5 | 0 | 0 |
| `SoundVoicePoolTests` | 0 | 28 | 0 | 0 |

Citations re-pinned at this base (the tree moved since `7bcba6b1`): `MechHover.cs:32-61` (call
`:61`), `MechPlayer.cs:68-83` (`0xFF` call `:83`) and `MechWorld.cs:142-147` (equal-track
compare `:144`) are unchanged. `LevelScene.cs` gained 5 lines: `EnableMechMovement` is still
`:447-450`, but `AttachWalker` moved `:3015` -> `:3020`, the non-zero-port reject `:3018` ->
`:3023`, the replaced-walker `0xFF` stop `:3020` -> `:3025` and the `LoopingSound` attach
`:3037` -> `:3042`. `SoundMixer.cs` is unchanged: `SetEntityLoop` `:1058-1098` (equal-track gain
`:1067-1071`, release on track change `:1072`, `0xFF` return `:1074`, voice alloc/start
`:1081-1096`) and the weapon-loop expiry `:1227-1242`. `HoverEngineAudioTests.cs` now runs
`:8-81` with the scene test at `:11-80` and the active-voice assert at `:62` (older `:10-77`
stale). `tools/FcMainMenu/Program.cs` changed its boot-movie block (now `:24-48`): the
`BootMovieAudio` `pw-play` start is `:158`/`:161`, `LevelAudio` is `:320` with `TryStart`
`:335-354` (`pw-play` at `:341`/`:344`), `WriteLoop` `:363-380` and the scene-entry `SfxMixer`
assign `:65` (older `:52-61,331-340,359-370` stale). The five parity cases record notifications
at the `MechWorld` seam; they do not exercise scene wiring or raw SPU callbacks. The CONFT scene
test reaches idle, drive, lift and reverse morph through production frame updates; its asserted
PCM matches a reference mixer, survives 31 timer ticks without same-track restart, and becomes
silent after the reverse morph. This is not an audible device check. The retail citations were
re-checked against the evidence repo at `76bbd14`: `gTickHoverPhysics.c:234`,
`gSetEntityLoopingSound.c:52-64` and `leaf_spu_r3_harness.c:433` all still hold.

Witness: removed only the `LoopingSound` attach at `LevelScene.cs:3042`, rebuilt with
`--no-incremental -m:1` (exit 0), and ran `HoverEngineAudioTests`: Failed 1 / Passed 0 /
Skipped 0, exit 1. `SceneMixesIdleDriveAndLiftUntilTheWalkerMorphFinishes` failed at
`HoverEngineAudioTests.cs:62` (active-voice count expected 1, actual 0). SHA-256 of
`src/FutureCop.View/LevelScene.cs`, before -> mutant -> after `git checkout --` restore:
`ea008e5c2017157a5e65b1ecc71744e929330402103de5c5cf4b8245b483b76b` ->
`2b02b3855e873619069779326e61a791ccd086051ca2ac10b0245f0ddb83f834` ->
`ea008e5c2017157a5e65b1ecc71744e929330402103de5c5cf4b8245b483b76b` (byte-identical restore,
proven by the pair). Forced rebuild `--no-incremental` exit 0, then all three filters green
again: `HoverEngineAudioTests` 1/1, `MechLoopingSoundParityTests` 5/5, `SoundVoicePoolTests`
28/28, each exit 0. The other historical mutations, including the surviving same-track gain
mutation, were not retested. No full retail suite or window/audio-device playtest was run here;
the integrated-head full suite is lead-owned. Existing prior-base suite counts are history, not
current evidence.

### Prior status at 7bcba6b1

**Open: audible window playtest and full retail suite remain outstanding.** Re-verified at base
`7bcba6b137c1bcf2be8a763082ce01bca64359d2`, branch `task/1219-91`; delivery `95c12ae` is an
ancestor (merge-base check exit 0). Production and test paths still match the earlier account.
The test project build with `-m:1` succeeded (exit 0, 27 warnings, 0 errors). With
`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files` and
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the following classes were run separately
using `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1
--filter "FullyQualifiedName~<Class>"`:

| Class | Failed | Passed | Skipped | Exit |
| --- | --- | --- | --- | --- |
| `HoverEngineAudioTests` | 0 | 1 | 0 | 0 |
| `MechLoopingSoundParityTests` | 0 | 5 | 0 | 0 |
| `SoundVoicePoolTests` | 0 | 28 | 0 | 0 |

Current citations: `MechHover.cs:32-61`, `MechPlayer.cs:68-83`,
`MechWorld.cs:142-147`, `LevelScene.cs:447-450,3015-3020,3037`,
`SoundMixer.cs:1058-1098,1227-1242`, `HoverEngineAudioTests.cs:10-77` and
`tools/FcMainMenu/Program.cs:52-61,331-340,359-370`. The five parity cases record
notifications at the `MechWorld` seam; they do not exercise scene wiring or raw SPU callbacks.
The CONFT scene test reaches idle, drive, lift and reverse morph through production frame updates;
its asserted PCM matches a reference mixer, survives 31 timer ticks without same-track restart,
and becomes silent after the reverse morph. This is not an audible device check.

Witness: removed only the `AttachWalker` assignment at `LevelScene.cs:3037`, rebuilt with
`--no-incremental -m:1` (exit 0), and ran `HoverEngineAudioTests`: Failed 1 / Passed 0 /
Skipped 0, exit 1. `SceneMixesIdleDriveAndLiftUntilTheWalkerMorphFinishes` failed at
`HoverEngineAudioTests.cs:62` (active-voice count expected 1, actual 0). After `git checkout --`
restoration, SHA-256 before and after both equalled
`77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6` (mutant
`52937d3abea199876d3ac2c5c32cf516f51ef57454828fcdadbe25340b978a5a`); forced rebuild
exit 0 and the affected filter returned Failed 0 / Passed 1 / Skipped 0, exit 0.
The other historical mutations, including the surviving same-track gain mutation, were not
retested. No full retail suite or window/audio-device playtest was run here; the integrated-head
full suite is lead-owned. Existing prior-base suite counts are history, not current evidence.

### Prior status at b4207f1a

**Open; only the audible window check is outstanding.** Re-verified at base
`b4207f1a9496e15ad40f157aca92b670111e00ef` (branch task/1218-91v): the delivery commit `95c12ae`
is an ancestor of this base (`git merge-base --is-ancestor 95c12ae HEAD`, exit 0) and every
production symbol and test class this file names exists. Line citations drifted as the sources
grew; re-pinned at this base:

- `MechHover.cs:61` and `MechPlayer.cs:83` call `world.SetLoopingSound` (the older citation
  `MechHover.cs:62` is stale by one line).
- `MechWorld.SetLoopingSound` is `src/FutureCop.Game/Mech/MechWorld.cs:142-147`, equal-track
  compare at `:144` (older `108-123` / `122-126` stale).
- `LevelScene.EnableMechMovement` (`src/FutureCop.View/LevelScene.cs:447`) calls `AttachWalker`
  (`:450`); `AttachWalker` is at `:3015`, rejects a non-zero port at `:3018` (older `:2510`
  stale), stops a replaced walker with `0xFF` at `:3020`, and assigns
  `LoopingSound = (stream, track) => SfxMixer?.SetEntityLoop(stream, (byte)track)` at `:3037`
  (older `:2339` stale).
- `SoundMixer.SetEntityLoop` is `src/FutureCop.Audio/SoundMixer.cs:1058-1098`: equal-track gain
  update `:1067-1071`, release on track change `:1072`, `0xFF` return `:1074`, voice
  alloc/start `:1081-1096` (older `902-906` / `907-931` / `909` stale); the weapon-loop expiry
  is now `:1227-1242` (older `1066-1077` stale).

Filtered evidence re-measured at this base with `FC_REQUIRE_RETAIL=1`,
`FC_RETAIL_DISC=$PWD/build/disc/files` and `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`:
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` (0 errors,
exit 0), then per class `dotnet test <csproj> --no-build -m:1 --filter
FullyQualifiedName~<Class>`:

| Class | Failed | Passed | Skipped | Exit |
| --- | --- | --- | --- | --- |
| `HoverEngineAudioTests` | 0 | 1 | 0 | 0 |
| `MechLoopingSoundParityTests` | 0 | 5 | 0 | 0 |
| `SoundVoicePoolTests` | 0 | 28 | 0 | 0 |

The hover six (`HoverEngineAudioTests` plus the five `MechLoopingSoundParityTests`) pass 6/6, as
claimed at `a5971b4`. The full retail suite was NOT run at this base (filtered classes only);
the `a5971b4` full-suite counts (Assets 4947/0/0, Gpu 144/0/0) are prior-base history, not
re-measured here.

Mutation witness re-applied at this base (the first of the four mutations quoted at `a5971b4`):
dropping the `LoopingSound = ...` assignment in `AttachWalker` (`LevelScene.cs:3037`). sha256 of
`src/FutureCop.View/LevelScene.cs`, before -> mutated -> after restore:

`77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6` ->
`397d39b32e91a0054b3a387448ae30aa893b806e7550d7104e9469c610f64149` ->
`77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6`

(byte-identical restore, proven by the pair above). RED: after a `--no-incremental` rebuild,
`HoverEngineAudioTests` measured Failed 1 / Passed 0 / Total 1, exit 1 —
`SceneMixesIdleDriveAndLiftUntilTheWalkerMorphFinishes` fails with
`Assert.Equal() Failure: Expected: 1, Actual: 0` (the active-voice count), matching the older
claim. `MechLoopingSoundParityTests` stays green 5/5 under this mutation because it attaches its
own recorder to `MechWorld.LoopingSound` rather than the scene wiring, so the six tests together
still measure Failed 1 / Passed 5, as the old table claimed. GREEN after restore: file touched,
`--no-incremental` rebuild, then `HoverEngineAudioTests` 1/1, `MechLoopingSoundParityTests` 5/5
and `SoundVoicePoolTests` 28/28, all exit 0. The worktree carries no mutation residue.

The other three mutations quoted at `a5971b4` (voice start dropped, voice kept on `0xFF`,
weapon-loop timing) were NOT re-applied at this base, and the sha256 prefixes of the old
`a5971b4` table (LevelScene `c18dbe6a...`, SoundMixer `b68767b0...`) are stale here — the
sources have changed since (see the re-pinned citations above); the current `LevelScene.cs`
hash is `77d4e4dc...` as measured above.

In-game checklist (`tools/FcMainMenu` with the retail disc):

1. Precinct Assault 1P (menu entry 3), map CONFT (`PA/CONFT.MIS`, the proving-test mission).
2. Transform to hover: press both Shift keys together (the L1+R1 chord).
3. Idle, hands off: a steady engine loop must be audible (track `0x28`).
4. Hold Up arrow (drive): the loop must switch to the drive engine sound (`0x29`) and keep
   looping without restarting while held.
5. Hold Z (Square, lift): the loop must switch to the lift sound (`0x2A`).
6. Release all keys: back to the idle loop.
7. Both Shift keys again: the engine loop must stop when the reverse morph to walker
   finishes, leaving silence (no lingering loop).
8. If PCM is present but inaudible, inspect the host output (`pw-play`/PipeWire), not the
   hover timing.

## Implementation

- `SoundMixer.SetEntityLoop` (`src/FutureCop.Audio/SoundMixer.cs:1122-1157`): keys a sample on
  or off the **retained** D_800A1810[stream] handle voice — the class-2 voice
  `gInitSoundPools.c:97-101` reserves per stream at pool init. Both retail loop starters
  (`func_800471C4 gSetEntityLoopingSound` and the `func_80047088 :87` start) reach
  `func_80046E88` with the stream's own handle, so no voice is allocated or released here
  (`gPlaySoundIdOnVoice.c:66-73` takes the handle != 0 path; asm 80047160-8004716C,
  8004724C-80047258). `0xFF` queues the channel key-off through `func_800243F8`
  (`gQueueVoiceChannelRelease.c:29-30`) and retains the handle voice (`SoundMixer.cs:1132-1136`);
  a start re-submits the bank sample on it (`gPlayNextBankSample.c:56-68`,
  `SoundMixer.cs:1150-1156`). The `ownerMode` parameter (`SoundMixer.cs:1122`) is the owning
  entity's signed data +0xC1 byte, which `func_80046E88` forwards as the object argument: the
  (0, 0) origin mix of `gComputeSpatialSoundAttenuation.c:69-87` pans the loop by that byte in
  a stereo two-listener frame (`SpatialSound.ComputeOrigin`, `SoundMixer.cs:1124-1125`). Null
  keeps the explicit `pan` (default `0x40`, centered). Same-track calls are suppressed one layer
  earlier, in `MechWorld.SetLoopingSound` (`src/FutureCop.Game/Mech/MechWorld.cs:179-185`,
  equal-track compare `:181`); the mixer has no equal-track branch. The loop voice is not a
  weapon loop (`IsPlayerWeaponLoop` stays false), so it survives the 30-tick weapon refresh
  timeout (`SoundMixer.cs:1287-1302`).
- `LevelScene.AttachWalker` (`src/FutureCop.View/LevelScene.cs:3294-3341`): rejects a non-zero
  port (`:3299`), stops the stream of a replaced walker with `0xFF` (`:3301`), and assigns
  `world.LoopingSound` (`:3336-3341`) which resolves the owner from the stream slot (the
  entity's own `object->info->stream` byte, i.e. its D_8009FA58 port) and forwards `ownerMode`
  (the owner's +0xC1 byte, `PlayerEntityOf(stream).SlotC1`) to `SfxMixer.SetEntityLoop`, so the
  (0, 0) origin mix pans the loop by that byte (`gComputeSpatialSoundAttenuation.c:69-87`).
  `FcMainMenu` assigns `LevelAudio.Mixer` to `LevelScene.SfxMixer` on scene entry
  (`tools/FcMainMenu/Program.cs:93`), and `LevelAudio` writes the mixer output to `pw-play`
  (`Program.cs:377-398`, `pw-play` start `:383`/`:386`, `WriteLoop` `:405-420`).

### Transition semantics, re-checked against the C

Reference paths are in `/home/kai-luni/git/future-cop-lapd-ps1` at `76bbd14`.

- **Same track is not a restart.** `gSetEntityLoopingSound` returns before any stop or start
  when `track == stream->track` (`src/game/platform/gSetEntityLoopingSound.c:53-55`). The port
  suppresses that call one layer earlier, in `MechWorld.SetLoopingSound`
  (`src/FutureCop.Game/Mech/MechWorld.cs:179-185`: the same compare against
  `LoopingTracks[stream]`, the port's `D_800A1810[stream].track`, at `:181`). The mixer's
  `SetEntityLoop` has no equal-track branch; it always re-submits the bank sample on the
  retained handle when called.
- **A track change re-keys the retained handle.** Retail stops the bound handle, records the
  track, then starts the new loop on the stream's voice (`gSetEntityLoopingSound.c:56-65`). The
  port finds the retained handle voice by `EntityLoopStream` (`SoundMixer.cs:1130`), re-submits
  the new bank sample on it from position 0 (`:1150-1153`) and records the new track
  (`:1155-1156`); no voice is allocated or released. The stop-before-start order matches: the
  C's `func_800243F8(stream->handle)` (`:57`) queues the channel key-off before
  `gPlaySoundIdOnVoice` re-submits on the same handle (`:64`).
- **`0xFF` stops.** Retail stops the bound handle and records `0xFF` without starting anything
  (`gSetEntityLoopingSound.c:56-63`); the port sets `EntityLoopPlaying = false` and
  `EntityLoopTrack = 0xFF` on the retained handle voice and returns (`SoundMixer.cs:1132-1136`);
  the record stays in `MechWorld.LoopingTracks`, so a repeated `0xFF` is silent, exactly as the
  C's unchanged-track early return makes it.
- **The retained handle voice matches retail's reserved stream voice.** Retail's
  `stream->handle` is one dedicated class-2 voice allocated once at pool init
  (`gInitSoundPools.c:97-101` -> `gAllocReservedStreamVoice.c`,
  `gAllocPrioritySoundVoice(0x7F, 0xA, 2, 0xFF)`), so it is in neither the bank list nor the
  priority list, and `gPlaySoundIdOnVoice` reuses it instead of allocating
  (`gPlaySoundIdOnVoice.c:70-76`). The port models this as a voice with `EntityLoopStream` set
  (allocated once, `SoundMixer.cs:352`), `TicksRemaining = -1` and `IsPlayerWeaponLoop = false`,
  which the weapon-loop expiry (`SoundMixer.cs:1287-1302`) and both steal paths skip
  (`SoundVoicePoolTests`, `ClassZeroBankHeadWithoutAnOwnerChannelIsNotStolen`). The port links
  the voice into the entry's bank (retail's reserved voice is in no bank) — an inert
  bookkeeping difference here, not changed. Measured on `PA/CONFT.MIS`, the hover tracks own
  their banks outright — `0x28` -> bank `0x13`, `0x29` -> `0x14`, `0x2A` -> `0x15`, cap 2 each,
  and no effect, high-table or other weapon-state entry shares them — so the bank occupancy can
  neither block nor evict the loop.
- **The owner-mode pan is now wired.** The (0, 0) origin mix of
  `gComputeSpatialSoundAttenuation.c:69-87` switches on `extra->data->mode` (the owner's +0xC1
  byte) when `gSoundSpatialMode == 2` and `gSoundModeFlag != 0`: mode 0 pans full left (0),
  mode 1 full right (127), anything else centered (64). The port forwards this as `ownerMode`
  through `LevelScene.AttachWalker` (`LevelScene.cs:3336-3341`) into
  `SpatialSound.ComputeOrigin` (`SoundMixer.cs:1124-1125`). The older claim that the 2P split
  pan stayed out of scope because `AttachWalker` rejects a non-zero port is superseded: the
  origin-mix pan by owner mode is implemented; what remains unexercised is a true two-listener
  split-pan frame (two active viewports), which `AttachWalker`'s port-0 reject (`:3299`) still
  prevents in the current scene wiring.

## Open

- Kai's in-game window playtest remains outstanding: hear idle (`0x28`), drive (`0x29`),
  lift (`0x2A`), return to idle, and stop on reverse morph in `tools/FcMainMenu` with the retail
  disc. Record host, mission and observations using the checklist in the prior status sections
  above. Mixer PCM is not speaker output; `LevelAudio` invokes `pw-play`
  (`Program.cs:377-398`, start at `:383`/`:386`). No audible playtest was observed during this
  re-verification at `b0779b5`.
- Full retail suite green remains to be verified on the integrated delivery head by the lead;
  this re-verification ran only the filtered classes. The earlier full-suite counts are history.
- Residual unproven claims, recorded here instead of asserted: (a) a true two-listener
  split-pan frame (two active viewports) is not exercised — `AttachWalker` rejects a non-zero
  port (`LevelScene.cs:3299`), so only the single-listener origin-mix pan by `ownerMode` is
  wired and tested; (b) the five `MechLoopingSoundParityTests` cases use their own recorder at
  the `MechWorld` seam and do not prove scene wiring or raw SPU callbacks — the scene wiring is
  covered only by `HoverEngineAudioTests`; (c) the other historical mutations (voice start
  dropped, voice kept on `0xFF`, weapon-loop timing, same-track gain) were not re-tested at this
  base; (d) the bank-link bookkeeping difference (the port links the retained handle voice into
  the entry's bank; retail's reserved voice is in no bank) remains as described under
  `## Implementation` and is untested for audible effect.
