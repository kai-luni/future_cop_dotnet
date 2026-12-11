## Problem

New Cshd bank registrations publish raw bytes 4 and 5 in `SoundBankEntry`. The PS1 normalizes these bytes at first registration. This is observable in parsed metadata; no audible effect in the current mixer is claimed.

## Evidence

- C: `src/game/memory-resources/gInstallCvkGroupSamples.c:58-66` passes the Cshd record to `gAppendSoundProgramSample` (`src/game/boot-frontend/gAppendSoundProgramSample.c:49-59`). `src/game/memory-resources/gRegisterSoundBankByKey.c:64-86` (`func_80047344`) clamps byte 4 to `[1,10]` and byte 5 to at most 4 only for a newly registered key; existing keys return before that step.
- `tests/host/leaf_fifty_b_harness.c:620-639` (`@leaf 80047344`, `tests/host/leaf_fifty_b_test.sh`) pins `(0,9)` to `(1,4)` and byte 4 value 20 to 10 on another key.
- Port: `src/FutureCop.Audio/SoundBank.cs:153-178,198-204` reads the raw record and stores its first flags directly in the public entry. `git grep -nE 'Flags4|Flags5' -- tests` has no matches. `tests/FutureCop.Assets.Tests/SoundBankRoutingTests.cs:10-32,36-52` already covers duplicate-key aliases and routing through a decodable fixture (delivered todo 149); it does not assert metadata normalization.

## Task

Normalize only the published first-registration metadata in the production `SoundBank.FromMisBytes` path. Extend the existing decodable Cshd/Cvk fixture to cover both bounds. Leave playback eligibility, sample count/order, key capacity and ID routing out of scope.

## Acceptance

- Looking up two new keys through the parser exposes `Flags4/Flags5` as `(1,4)` for raw `(0,9)` and `(10,2)` for raw `(20,2)`. A later record with the first key's low byte does not replace its normalized metadata.
- `Flags5` equal to zero remains zero in the metadata. Removing either clamp makes the fixture fail; ID-routing and sample-order regressions still pass. Cite `func_80047344`.
