## Problem

Flying the mech in hover form is silent. Retail loops an engine sound that changes with
the hover state; the port computes the loop id and calls a hook nobody listens to.

## Evidence

- Retail: `gTickHoverPhysics.c:234` drives `gSetEntityLoopingSound` (`func_800471C4`) with
  the hover loop ids `0x28`/`0x29`/`0x2A` depending on drive/lift state.
- Port: `MechHover.cs:62` and `MechPlayer.cs:83` call `SetLoopingSound`
  (`MechWorld.cs:108-123`, with track `0xFF` meaning stop). Before the fix,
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

- **.NET vs PS1 — wiring present; window audibility unverified.** `LevelScene.cs:2339` (`AttachWalker`) forwards track changes to `SfxMixer.SetEntityLoop`; `HoverEngineAudioTests` exercises the scene/mixer. This supersedes the earlier missing-hook evidence. The retail references remain `gTickHoverPhysics.c:234` and `gSetEntityLoopingSound` (`800471C4`).
- **Resolution.** No new implementation justified. In the actual FcMainMenu window check idle, drive, lift and stop after returning to walker; if PCM is present but inaudible, inspect host output rather than changing hover timing.
- **Reuse.** `leaf_spu_r3_harness.c:433` gives same-track/no-op and `0xFF` stop semantics. Keep `MechLoopingSoundParityTests` and `HoverEngineAudioTests` for routing and PCM.
- **New tests.** No new automated case until the window check identifies a gap; record host, mission and the four observed states. Do not equate mixer PCM with an audible device result.

## Acceptance

- Hover idle, drive and lift each audibly loop and the loop stops on the form change in
  `tools/FcMainMenu`.
- Regression test asserts the start/stop calls for the three hover states; full retail
  suite green.

## Status

**Open; only the audible window check is outstanding.** The code half is re-verified at base
`a5971b4` (task/1215-91), not merely inherited: the delivery is `95c12ae`, an ancestor of this
base, and nothing in it was rewritten. `HoverEngineAudioTests` plus the five
`MechLoopingSoundParityTests` pass 6/6 with `FC_REQUIRE_RETAIL=1` (exit 0). Full retail suite at
this base: Assets 4947 passed / 0 failed / 0 skipped (exit 0), Gpu 144 passed / 0 / 0 (exit 0).

The four mutations below were re-applied one at a time at this base, each rebuilt and run against
the six tests: every one is RED (`Failed: 1, Passed: 5, Total: 6`, exit 1) and the restored file
is byte-identical to the pre-mutation file (sha256 before -> mutated -> after, prefixes):

| Mutation | sha256 before -> mutated -> after | RED |
| --- | --- | --- |
| drop `LoopingSound = (stream, track) => SfxMixer?.SetEntityLoop(...)` in `AttachWalker` | LevelScene `c18dbe6a7f080b4e` -> `92e00d5b1cbdd1eb` -> `c18dbe6a7f080b4e` | `ActiveVoiceCount` expected 1, actual 0 |
| drop the voice start of `SoundMixer.SetEntityLoop` | SoundMixer `b68767b00ef707d3` -> `c8ffda7de7e73c15` -> `b68767b00ef707d3` | `ActiveVoiceCount` expected 1, actual 0 |
| keep the voice on `0xFF` instead of releasing it | SoundMixer `b68767b00ef707d3` -> `b5ac9510d5e3fe4e` -> `b68767b00ef707d3` | `ActiveVoiceCount` expected 0, actual 1 |
| time the entity voice like a weapon loop (`TicksRemaining = 30`) | SoundMixer `b68767b00ef707d3` -> `f66bc7da08581a08` -> `b68767b00ef707d3` | `ActiveVoiceCount` expected 1, actual 0 |

Each restore was followed by a rebuild and a green 6/6 run (exit 0). The worktree carries no
mutation residue.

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
  (`src/FutureCop.Game/Mech/MechWorld.cs:122-126`: the same compare against
  `LoopingTracks[stream]`, the port's `D_800A1810[stream].track`), and the mixer would not
  restart either: its equal-track branch reuses the live `Sample` and returns with `Position`
  and `Step` untouched (`SoundMixer.cs:902-906`). Stronger than the C, which leaves the voice
  completely alone, the port re-derives the gain from the current `D_8009F330` word; the value
  is identical unless the front end moved the volume between two calls.
- **A track change replaces.** Retail stops the bound handle, records the track, then starts
  the new loop on the stream's voice (`gSetEntityLoopingSound.c:55-64`). The port releases the
  stream's voice, then allocates and starts a fresh one from position 0
  (`SoundMixer.cs:907-931`); the stop-before-start order matches.
- **`0xFF` stops.** Retail stops the bound handle and records `0xFF` without starting anything
  (`gSetEntityLoopingSound.c:56-62`); the port releases the voice and returns
  (`SoundMixer.cs:909`); the record stays in `MechWorld.LoopingTracks`, so a repeated
  `0xFF` is silent, exactly as the C's unchanged-track early return makes it.
- **The untimed lifetime matches retail's reserved stream voice.** Retail's `stream->handle` is
  one dedicated class-2 voice allocated once at pool init (`gInitSoundPools.c:98-101` ->
  `gAllocReservedStreamVoice.c`, `gAllocPrioritySoundVoice(0x7F, 0xA, 2, 0xFF)`), so it is in
  neither the bank list nor the priority list, and `gPlaySoundIdOnVoice` reuses it instead of
  allocating (`gPlaySoundIdOnVoice.c:69-74`). The port's loop voice is class 0 with no owner
  channel and `TicksRemaining = -1`, a voice the weapon-loop expiry
  (`SoundMixer.cs:1066-1077`) and both steal paths skip (`SoundVoicePoolTests`,
  `ClassZeroBankHeadWithoutAnOwnerChannelIsNotStolen`). Two bookkeeping differences remain,
  both inert here and not changed: the port links the voice into the entry's bank (retail's
  reserved voice is in no bank), and it releases/re-allocates the voice per change instead of
  reserving it. Measured on `PA/CONFT.MIS`, the hover tracks own their banks outright -
  `0x28` -> bank `0x13`, `0x29` -> `0x14`, `0x2A` -> `0x15`, cap 2 each, and no effect,
  high-table or other weapon-state entry shares them - so the bank occupancy can neither
  block nor evict the loop. The 2P split pan of
  `gComputeSpatialSoundAttenuation.c:53-70` (entity `+0xC1` mode) stays out of scope because
  `AttachWalker` rejects a non-zero port (`LevelScene.cs:2510`) and passes the centered `0x40`
  of the solo path.

## Open

Proven by `HoverEngineAudioTests.SceneMixesIdleDriveAndLiftUntilTheWalkerMorphFinishes`
(CONFT retail mission; skipped without the disc):

- The path is the production one: `LevelScene.EnableMechMovement` -> `AttachWalker` wiring ->
  `MechHover`/`MechPlayer` -> `MechWorld.SetLoopingSound` -> `SoundMixer.SetEntityLoop`. The
  test sets `scene.SfxMixer` only, as FcMainMenu does.
- Idle (`0x28`), drive (`0x29`) and lift (`0x2A`) each start exactly one looping voice whose
  PCM equals a reference playback of the same sample, keep playing after 31 mixer ticks and
  are not weapon loops. A repeated frame with the same track does not restart the sample.
- The morph back to walker form (`MechPlayer` sends `0xFF` when the reverse morph finishes)
  removes the voice; the mixer output is silent afterwards.
- Reverting the `LoopingSound` assignment, removing the voice start, keeping the voice on
  `0xFF` or timing the voice like a weapon loop each turns these tests RED at base `a5971b4`
  (table in `## Status`; the fifth mutation of `task/1205b-91`, the same-track gain update, is
  the one that survives, because `MechWorld.SetLoopingSound` suppresses equal tracks first, as
  `func_800471C4` does).
- Retail suite with the disc at base `a5971b4`: Assets 4947 passed / 0 failed / 0 skipped
  (exit 0), Gpu 144 passed / 0 failed / 0 skipped (exit 0). Without the disc link this test is
  among the skipped.
- Same-track, replacement and `0xFF` behave as the C does, and the voice is as untimed as
  retail's reserved stream voice; the two bookkeeping differences listed under
  `## Implementation` are inert on the retail bank layout and are not changed.

Still needs the window playtest (Kai):

- Audible idle (`0x28`), drive (`0x29`) and lift (`0x2A`) loops and the stop on the reverse
  morph, in the running `tools/FcMainMenu` window. The mixer PCM is proven, not the speaker
  output: `LevelAudio` depends on `pw-play` being installed, and this sandbox has no X11 or
  PipeWire.
