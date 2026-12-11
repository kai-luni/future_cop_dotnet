## Problem

Stopping a portrait stream does not clear the tracked-voice latch bit `0x10`. A radio message requested
while a portrait is still playing therefore finds the request queue locked and is never served: the
portrait subsystem wedges after one interrupted portrait until the stream deadline expires.

## Evidence

- Original: `src/game/boot-frontend/gStopPortraitStreamAndVoice.c:35-46` (`func_80029DD8`) calls
  `gStopTrackedSoundVoice` (`gStopTrackedSoundVoice.c:55-69`), whose last statement is
  `gMarkPortraitVoiceStopped()`; `gMarkPortraitVoiceStopped.c:31-39` clears bit `0x10` of
  `gBitFieldState` and sets `0x08` only when `0x20` was clear.
- Port: `src/FutureCop.Game/ScriptEventRing.cs:262-271` releases a tracked voice through an unbound
  hook and never clears `0x10`.
- Measurement on the port at base 96656df (`M2C`): queueing a radio message during portrait `0x2A`
  leaves the flags at `0x1E`; after 2000 frames they are unchanged and message `0x2B` never plays. The
  original's value would be `0x0E` with `0x2B` served on the next frame.

## Task

Clear the voice latch inside the stop and let the bank-end path reuse the same helper, reproducing the
two branches of `gMarkPortraitVoiceStopped.c:31-39`.

## Acceptance

- After an interrupted portrait, the flags are `0x0E` and the newly requested message is served on the
  next frame; the interrupted portrait is no longer painted.
- The `0x20`-set branch leaves `0x08` clear; the guard and the deadline/latch clears keep working.
- Removing the clear turns the regression RED; full retail suite green.

## Verification and report

Full retail run (required):

```
FC_REQUIRE_RETAIL=1 FC_RETAIL_DISC="$PWD/build/disc/files" \
  FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39" \
  dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj
```

Take the exit code on the line directly after the command.

Commit locally on `task/205` only (conventional message, one commit per logical step); never push, merge
or use `--no-verify`; leave the worktree clean. Report in English: commit SHA(s), files with rationale,
exact commands with exit codes and Passed/Failed/Skipped, the mutation proof with the RED message and
the byte-identical restore, and anything unproven.
