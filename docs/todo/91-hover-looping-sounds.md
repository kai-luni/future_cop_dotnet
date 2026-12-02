## Problem

Flying the mech in hover form is silent. Retail loops an engine sound that changes with
the hover state; the port computes the loop id and calls a hook nobody listens to.

## Evidence

- Retail: `gTickHoverPhysics.c:234` drives `gSetEntityLoopingSound` (`func_800471C4`) with
  the hover loop ids `0x28`/`0x29`/`0x2A` depending on drive/lift state.
- Port: `MechHover.cs:60` and `MechPlayer.cs:82` call `SetLoopingSound`
  (`MechWorld.cs:102-113`, with track `0xFF` meaning stop); `git grep -n "LoopingSound\s*="
  -- src tools` shows no production assignment, only tests.
- Mixer capability: `src/FutureCop.Audio/SoundMixer.cs` has short one-shots and a 30-tick
  weapon loop (`RefreshWeaponLoop`) but no sustained looping voice; `SoundBank.cs:37`
  already exposes the `Loops` flag of a bank entry.

## Task

1. Add a sustained looping voice to the mixer (start/update/stop, volume from the current
   hover state).
2. Assign `world.LoopingSound` in the production wiring of the level scene, mapping
   track `0xFF` to stop.

## Parity audit

- **.NET vs PS1 — wiring present; window audibility unverified.** `LevelScene.cs:1572` forwards track changes to `SfxMixer.SetEntityLoop`; `HoverEngineAudioTests` exercises the scene/mixer. This supersedes the earlier missing-hook evidence. The retail references remain `gTickHoverPhysics.c:234` and `gSetEntityLoopingSound` (`800471C4`).
- **Resolution.** No new implementation justified. In the actual FcMainMenu window check idle, drive, lift and stop after returning to walker; if PCM is present but inaudible, inspect host output rather than changing hover timing.
- **Reuse.** `leaf_spu_r3_harness.c:433` gives same-track/no-op and `0xFF` stop semantics. Keep `MechLoopingSoundParityTests` and `HoverEngineAudioTests` for routing and PCM.
- **New tests.** No new automated case until the window check identifies a gap; record host, mission and the four observed states. Do not equate mixer PCM with an audible device result.

## Acceptance

- Hover idle, drive and lift each audibly loop and the loop stops on the form change in
  `tools/FcMainMenu`.
- Regression test asserts the start/stop calls for the three hover states; full retail
  suite green.

## Open

- The CONFT scene regression verifies sustained PCM for idle, drive and lift and
  silence after morphing back, but audible output in the running FcMainMenu window
  still needs a playtest (the implementing sandbox could not reach X11 or PipeWire).
  The todo stays open for that window check only.
- The VSTest retail run that the sandbox could not execute was verified by the integrator at
  merge head `1b1f521`: 4042 passed / 0 failed / 0 skipped, plus 1484 passed / 0 failed /
  295 skipped asset-free.
