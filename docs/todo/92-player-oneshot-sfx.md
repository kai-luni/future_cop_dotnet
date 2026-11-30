## Problem

Player one-shot sounds other than weapon fire are silent: the death cue, the cue that
plays when a form change is refused, and the health-gauge edge cue. All three hooks exist
in the port and none is connected.

## Evidence

- Retail: death sound `0x41` in `gRetirePlayerUnit.c:100`; refused transformation `0x2A` in
  `gUpdatePlayerFormAndMotion.c:182`; gauge edge sound via `gPlayGaugeEdgeSound.c`
  (`func_8005A154`).
- Port: the refused-transform cue is invoked through `MechPlayer.cs:43`
  (`world.Sound`), but `git grep -n "\.Sound = " -- src tools` is empty, so no listener
  exists. `PlayerUnit.Retire()` (`PlayerUnit.cs:186-197`) has no sound call at all, so
  `0x41` has no producer. The gauge hook is invoked at `PlayerUnit.cs:195,218` and is
  likewise unassigned.
- The mixer already supports all three as non-positional one-shots
  (`SoundMixer.PlayEffect`); nothing new is needed in the audio layer.

## Task

1. Assign `world.Sound` in the level scene wiring and play the cue it receives.
2. Emit `0x41` from `PlayerUnit.Retire()`.
3. Assign the gauge hook and play its cue on the gauge edge.

## Acceptance

- Death, a refused transform and a gauge edge each produce a `PlayEffect` call in
  `tools/FcMainMenu`.
- Regression test fails when any of the three wirings is removed; full retail suite green.
