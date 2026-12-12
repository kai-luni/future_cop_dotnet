## Problem

Retail allocates sound voices from a 24-voice pool with per-sample-bank caps and a priority steal. The
port's mixer caps at 16 voices and evicts the first one-shot it finds. When many sounds overlap, the
port drops or keeps different sounds than retail.

## Evidence

- Original:
  - `gInitSoundPools.c:74,81` links 0x18 voices.
  - `gAllocPrioritySoundVoice.c:59-107` (func_80046B04): priority = arg0 + (arg1 << 4).
    - For slot 0xFF or a bank below its cap (`bank->voices < bank->unk14`, `:70`), it pops a free
      voice; when none is free it steals the head of D_8009F744 only if `node->time < value` (`:74`).
    - Otherwise it steals the bank head only when lower and (pan == 1 or it has a successor) (`:81`).
    - A voice with pan 1 gets +0x64 priority.
  - C host: `leaf_runtime_harness.c:1321` (`@leaf 80046B04`), `leaf_century_b_harness.c:823`
    (`@leaf 80046870`), `leaf_a2_harness.c:253` (`@leaf 8004665C`).
- Port: `SoundMixer.MaxVoices = 16` (`src/FutureCop.Audio/SoundMixer.cs:16`).
  `PlayOneShotEntryLocked` (`:526-540`) evicts `_voices.FindIndex(v => v.IsOneShot)` with no priority
  or bank cap. The same pattern is at `:595-597` and `:647-649`.
- Todo 128 recorded the 24-vs-16 difference as an observation only (`128-…md:78-80`).

## Task

Port the voice pool of func_8004665C/80046698/80046870/80046B04: 24 voices, priority value and pan-1
bonus, per-bank cap from the bank entry, and the two steal rules. Keep the port's weapon loops and
entity loops on the class lists retail uses.

## Acceptance

- The transferred `@leaf 80046B04` vectors pass through `SoundMixer` (free pop, bank cap, global
  steal lower/higher, bank-head steal with pan 1 / successor, generation wrap).
- A scene test that starts more than 16 overlapping one-shots through `LevelScene.PlayWorldSound`
  keeps the retail set.
- Mutation: restoring 16 / first-one-shot eviction turns it red.
- `ArmyFireSoundTests` is updated without weakening (its `MaxVoices` loop at `:180-187`).
- Full retail suite green, 0 failed, 0 skipped.

## Open

- Confirm where the port's bank entry carries the per-entry cap (`unk14`) before wiring.
