## Problem

Flying the mech in hover form is silent. Retail loops an engine sound that changes with
the hover state; the port computes the loop id and calls a hook nobody listens to.

## Evidence

- Retail: `gTickHoverPhysics.c:234` drives `gSetEntityLoopingSound` (`func_800471C4`) with
  the hover loop ids `0x28`/`0x29`/`0x2A` depending on drive/lift state.
- Port: `MechHover.cs:61` and `MechPlayer.cs:83` call `SetLoopingSound`
  (`MechWorld.cs:142-147`, with track `0xFF` meaning stop). Before the fix,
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

- **.NET vs PS1 — wiring present; window audibility unverified.** `LevelScene.cs:3042` (`AttachWalker`) forwards track changes to `SfxMixer.SetEntityLoop`; `HoverEngineAudioTests` exercises the scene/mixer. This supersedes the earlier missing-hook evidence. The retail references remain `gTickHoverPhysics.c:234` and `gSetEntityLoopingSound` (`800471C4`).
- **Resolution.** No new implementation justified. In the actual FcMainMenu window check idle, drive, lift and stop after returning to walker; if PCM is present but inaudible, inspect host output rather than changing hover timing.
- **Reuse.** `leaf_spu_r3_harness.c:433` gives same-track/no-op and `0xFF` stop semantics. Keep `MechLoopingSoundParityTests` and `HoverEngineAudioTests` for routing and PCM.
- **New tests.** No new automated case until the window check identifies a gap; record host, mission and the four observed states. Do not equate mixer PCM with an audible device result.

## Acceptance

- Hover idle, drive and lift each audibly loop and the loop stops on the form change in
  `tools/FcMainMenu`.
- Regression test asserts the start/stop calls for the three hover states; full retail
  suite green.

## Status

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

- `SoundMixer.SetEntityLoop` (`src/FutureCop.Audio/SoundMixer.cs`): one untimed voice per
  entity stream, started from the D_800A1830 entry of the track (only when the sample loops),
  replaced on a track change, removed on `0xFF`. Same-track calls only update the gain; the
  voice is not a weapon loop, so it survives the 30-tick weapon refresh timeout.
- `LevelScene.AttachWalker` (`src/FutureCop.View/LevelScene.cs`): assigns
  `world.LoopingSound = (stream, track) => SfxMixer.SetEntityLoop(stream, (byte)track)` with
  the default full volume and center pan of `func_80046E88(track, 0, 0, ...)`, and stops the
  stream of a replaced walker with `0xFF`. `FcMainMenu` assigns `LevelAudio.Mixer` to
  `LevelScene.SfxMixer` on scene entry, steps the mixer with the level ticks and writes its
  output to `pw-play`.

### Transition semantics, re-checked against the C

Reference paths are in `/home/kai-luni/git/future-cop-lapd-ps1` at `76bbd14`.

- **Same track is not a restart.** `gSetEntityLoopingSound` returns before any stop or start
  when `track == stream->track` (`src/game/platform/gSetEntityLoopingSound.c:52-54`). The port
  suppresses that call one layer earlier, in `MechWorld.SetLoopingSound`
  (`src/FutureCop.Game/Mech/MechWorld.cs:142-147`: the same compare against
  `LoopingTracks[stream]`, the port's `D_800A1810[stream].track`), and the mixer would not
  restart either: its equal-track branch reuses the live `Sample` and returns with `Position`
  and `Step` untouched (`SoundMixer.cs:1067-1071`). Stronger than the C, which leaves the voice
  completely alone, the port re-derives the gain from the current `D_8009F330` word; the value
  is identical unless the front end moved the volume between two calls.
- **A track change replaces.** Retail stops the bound handle, records the track, then starts
  the new loop on the stream's voice (`gSetEntityLoopingSound.c:55-64`). The port releases the
  stream's voice, then allocates and starts a fresh one from position 0
  (`SoundMixer.cs:1072-1096`); the stop-before-start order matches.
- **`0xFF` stops.** Retail stops the bound handle and records `0xFF` without starting anything
  (`gSetEntityLoopingSound.c:56-62`); the port releases the voice and returns
  (`SoundMixer.cs:1072-1074`); the record stays in `MechWorld.LoopingTracks`, so a repeated
  `0xFF` is silent, exactly as the C's unchanged-track early return makes it.
- **The untimed lifetime matches retail's reserved stream voice.** Retail's `stream->handle` is
  one dedicated class-2 voice allocated once at pool init (`gInitSoundPools.c:98-101` ->
  `gAllocReservedStreamVoice.c`, `gAllocPrioritySoundVoice(0x7F, 0xA, 2, 0xFF)`), so it is in
  neither the bank list nor the priority list, and `gPlaySoundIdOnVoice` reuses it instead of
  allocating (`gPlaySoundIdOnVoice.c:69-74`). The port's loop voice is class 0 with no owner
  channel and `TicksRemaining = -1`, a voice the weapon-loop expiry
  (`SoundMixer.cs:1227-1242`) and both steal paths skip (`SoundVoicePoolTests`,
  `ClassZeroBankHeadWithoutAnOwnerChannelIsNotStolen`). Two bookkeeping differences remain,
  both inert here and not changed: the port links the voice into the entry's bank (retail's
  reserved voice is in no bank), and it releases/re-allocates the voice per change instead of
  reserving it. Measured on `PA/CONFT.MIS`, the hover tracks own their banks outright -
  `0x28` -> bank `0x13`, `0x29` -> `0x14`, `0x2A` -> `0x15`, cap 2 each, and no effect,
  high-table or other weapon-state entry shares them - so the bank occupancy can neither
  block nor evict the loop. The 2P split pan of
  `gComputeSpatialSoundAttenuation.c:53-70` (entity `+0xC1` mode) stays out of scope because
  `AttachWalker` rejects a non-zero port (`LevelScene.cs:3023`) and passes the centered `0x40`
  of the solo path.

## Open

- Kai's in-game window playtest remains outstanding: hear idle (`0x28`), drive (`0x29`),
  lift (`0x2A`), return to idle, and stop on reverse morph in `tools/FcMainMenu` with the retail
  disc. Record host, mission and observations using the checklist in the prior status sections
  above. Mixer PCM is not speaker output; `LevelAudio` invokes `pw-play`
  (`Program.cs:335-354`, start at `:341`/`:344`). No audible playtest was observed during this
  re-verification at `4a190bb1`.
- Full retail suite green remains to be verified on the integrated delivery head by the lead;
  this re-verification ran only the filtered classes. The earlier full-suite counts are history.
- The other historical mutations, including the same-track gain-update survivor, were not
  re-tested here. The five parity cases use their own recorder and do not prove scene wiring
  or raw SPU callbacks; the current witness covers the scene assignment only. The historical
  bank-link/reallocation differences and excluded 2P split pan remain as described under
  `## Implementation`; no broader parity or device claim follows from these filtered results.
