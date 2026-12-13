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

Code acceptance met (delivered in `95c12ae`, ancestor of base `1873c7a`;
`HoverEngineAudioTests.SceneMixesIdleDriveAndLiftUntilTheWalkerMorphFinishes` plus the five
`MechLoopingSoundParityTests` pass 6/6 with `FC_REQUIRE_RETAIL=1` on task/1213-91, exit 0;
full retail suite green at this base: Assets 4885 passed / 0 failed / 0 skipped, Gpu 144/0/0);
only Kai's personal playtest remains.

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
- Reverting the `LoopingSound` assignment, the voice start, the `0xFF` stop or the untimed
  lifetime each fails this test (5 mutations run on `task/1205b-91`; only the same-track
  gain update survives, because `MechWorld.SetLoopingSound` suppresses equal tracks first, as
  `func_800471C4` does).
- Retail suite with the disc: 4234 passed / 0 failed / 0 skipped. Without the disc link:
  1576 passed / 0 failed / 382 skipped (this test among the skipped).

Still needs the window playtest (Kai):

- Audible idle, drive and lift loops and the stop on the form change in the running
  `tools/FcMainMenu` window. The mixer PCM is proven, not the speaker output: `LevelAudio`
  depends on `pw-play` being installed, and this sandbox has no X11 or PipeWire.
