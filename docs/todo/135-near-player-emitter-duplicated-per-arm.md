## Problem

Todo 105 attached the `0x0E` near-player emitter sprite to the beam's own arm side and keyed the
existing-node lookup on owner **plus** arm side. Retail has one node per owner, always on arm
record 0, so the port produces a second sprite on the other arm that retail never draws.

## Status

Done. `LevelWeapons.AttachNearPlayerEffect` now keys the existing node on the owner alone
(`existing.NearPlayer`, as `gFindActiveEffectByOwner` matches `node->second == owner`) and spawns
it on arm record 0 (`SpawnEffect(..., 0, true)`), so a second `0x0E` attach refreshes the live
node's lifetime instead of taking a second one. The `0x0B` muzzle transform side selection
(`beamSide`) is untouched. `NearPlayerArmSpriteTests.AlternatingArmFireKeepsOneNearPlayerEmitterOnArmRecordZero`
fires six frames from sides 0, 1, 0, 1, 0, 1 and asserts one live emitter on side 0 after every
frame; with the per-arm key and parity side restored it fails with "The collection contained 2
items". Retail suite: 4192 passed, 0 failed, 0 skipped.

## Evidence

- `gBeamPartUpdate.c:418` passes the fixed instance `(u8 *)b + 0x178` — arm side 0 — to
  `gAttachNearPlayerEffect`. The `0x0E` attach call is fixed to `b + 0x178` on its own; only the
  `0x0B` case at `:258-261` selects a side for the muzzle transform, and that is a different call.
- `gAttachNearPlayerEffect.c:206-215` finds an existing node with
  `gFindActiveEffectByOwner(pool, owner)` — the key is the **owner only** — and on a hit it just
  refreshes the lifetime and `arg2` instead of creating a second node.
- Port: `src/FutureCop.View/LevelWeapons.cs:964-975` (`AttachNearPlayerEffect`) matches on column
  **and** `existing.ArmSide != beam.ArmSide`, and spawns with `beam.ArmSide`. `beamSide` alternates
  by parity for `0x0E` (`LevelWeapons.cs` around line 728), so `ArmMatrix` (`:993`) and `Muzzle`
  (`:1091`) attach each emitter to its own arm.
- Measured by the independent reviewer with a scratch probe, weapon `0x02` for 40 frames: up to
  **2** near-player emitters alive at once, on sides 0 and 1. Retail shows one sprite on arm
  record 0.
- `NearPlayerArmSpriteTests` fires a single beam per test, so it cannot catch a second live emitter.

## Task

1. Key the existing-node lookup on the owner only, as `gFindActiveEffectByOwner` does.
2. Attach the `0x0E` emitter to arm record 0 always, regardless of which arm fired. Keep the
   `0x0B` muzzle transform's side selection untouched — that one genuinely switches arms.
3. Add a test that fires `0x0E` alternately from both arms over several frames and asserts exactly
   one live near-player emitter, on side 0. It must fail if the parity side is used again.

## Acceptance

- One live emitter per owner after alternating-arm fire; the test bites when the side is put back.
- `NearPlayerArmSpriteTests` still passes and is not weakened.
- Full `.NET` retail suite green.
