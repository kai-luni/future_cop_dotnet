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
    - Otherwise it steals the bank head only when lower and (class byte +0x0C == 1 or its +0x18 word is
      set) (`:81`). The C names +0x18 `next`, but the asm reads `lw 0x18` (80046BD4) and +0x18 is the
      owner channel word that func_800462D0 sets and func_80046698 clears, not a list successor.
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

## Status

IN_PROGRESS (task/1212b-234r): every Acceptance bullet is met on the branch; two host-side items in
files outside the task scope remain open.

- Allocator (func_80046B04/8004665C/80046698/80046870/800469A0/80046804) and the per-frame
  func_800462D0 decay / weapon-loop expiry / 8-channel cap are ported (`SoundMixer`), the scene calls
  func_800462D0 at `gRunGameFrameLoop.c:172` (`LevelScene.UpdateSoundVoiceAssignments`).
- Retail has no voice-end release for class-1 one-shots: the only func_80046698 sites are
  func_800457B8, func_800462D0 x2, func_80046A34, func_80046B04, func_80046E88, func_80046F9C and
  func_80047554 x2; no code reads SPU ENDX (+0x19C) or key status; bank `voices` (+0x12) only drops
  in func_80046804 (callers func_80046698 and the func_800462D0 re-bucket). A held one-shot leaves
  only by a steal after func_800462D0 decays its priority.
- Four tests replayed one bank in the same frame beyond its cap, which retail drops (CONFT 0x41 bank
  cap 2, 0x2F cap 3, FE 0x47 cap 4; the CONFT fire 0x4E at 175 against class-1 fillers at >= 212).
  Their sequences now run one func_800462D0 update between frames; OriginPanTests also asserts the
  same-frame drop.

## Open

- Desktop host double step: `tools/FcMainMenu/Program.cs:40` still runs
  `LevelTicksAdvanced -> SoundMixer.StepTicks` while `LevelScene` (SfxMixer set at `:28`) now runs
  func_800462D0 itself, so weapon-loop timers and D_8009F744 decay advance twice per level frame.
  The host line must go (the Tizen host sets no SfxMixer and keeps StepTicks only).
- Front-end frame update: retail runs func_800462D0 every front-end frame
  (`gRunInteractiveScreenLoop.c:59`), the menu hosts never update the FE mixer. Until they do, the
  port's PCM-end release in `SoundMixer.MixAdditive` (a deviation: retail keeps a finished voice
  allocated until it is stolen) is what frees menu voices; remove it once both hosts call the
  per-frame update.
