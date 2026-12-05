## Problem

Sound-bank tests cover selected real sounds and rotating sample order, but do not distinguish both low-ID destinations for the same ID or pin first-registration routing when a later record repeats the low-byte key.

## Evidence

- C: `src/game/memory-resources/gRegisterSoundBankByKey.c:64-67,88-103` (`func_80047344`) returns an existing slot without re-registering IDs, ignores 0 and values at or above `0x82`, and splits IDs below `0x46` by flag 7. IDs `0x46..0x81` go to the common high table. `tests/host/leaf_fifty_b_harness.c:620-639` (`@leaf 80047344`) pins both low destinations, the high range/rejection and the repeated low-byte key.
- Port: `src/FutureCop.Audio/SoundBank.cs:177-209` implements that routing in the production `FromMisFile` parser. `git grep -nE 'LookupWeaponState|LookupEffect|LookupHigh' -- tests` finds live lookups, including high `0x46` in `RetailSoundTests.cs:71,80` and zero/sample order in `SoundBankSampleOrderTests.cs:61-112`. Those tests are prior coverage, not a check of same-ID routing and duplicate registration together. The delivered sample-order Todo 57 is distinct.

## Task

Exercise the registration routing with a small deterministic SNDS fixture through the real parser, using distinct decodable samples for the keys. Do not change sample order, mixer behavior or registration capacity in this task.

## Acceptance

- The same low ID resolves to different entries in the weapon-state and effect tables; `0x45` remains low, `0x46` and `0x81` use the shared table, and `0`/`0x82` do not register. A repeated low-byte key must not register the later record's alias.
- Cite `func_80047344`; prove changing the low-route flag test or allowing duplicate alias registration makes the new regression fail. Keep the existing retail sound tests passing.
