## Problem

A positive refill can leave a negative ammo counter on PS1, but the port clamps the full-width sum first. This is a reproducible signed-storage difference with synthetic pad amounts, not a reported shortage on a shipped map.

## Evidence

- PS1 `76bbd148`: `tests/host/leaf_century_b_harness.c:706-728` (`@leaf 8006BE90`, `gRefillWeaponSlotAmmo` / `func_8006BE90`) uses slot 0, ID 3, limit 100. In `src/game/gameplay-ai/gRefillWeaponSlotAmmo.c:4-8,44-61`, the addition stores to `s16` at `+0x84` **before** the signed comparison. `gGetScaledWeaponReserveLimit.c:53-68` takes the ammo word unscaled for side 0, session state 0.
- Producer in that directory: `gInitTerrainEntity.c:138-144` sets the instant bit and copies `+0x34`; `gUpdateResupplyEntity.c:75,167-169` passes the signed amount on the first payout tick. `gApplyPlayerResupply.c:173-193` selects the supplied player's slot by mask.
- Port `b0779b5a`: `src/FutureCop.Game/ResupplyActorEntity.cs:151-153,510-517,589-593` feeds `WeaponPickups.cs:570-578,626-633`. `WeaponSlots.cs:43` uses an int array; `WeaponPickups.cs:514-524` applies `Math.Min` before any narrowing, so both examples below yield 100.
- `git grep -nE 'gRefillWeaponSlotAmmo|32737|32738' -- 'tests/*/*Pickup*' 'tests/*/*Resupply*'` returns no matches. `tests/FutureCop.Assets.Tests/WeaponPickupTests.cs:126-163,592` already covers ordinary clamping, full slots and negative steps. The missing case is not the difficulty selector.

## Task

Preserve the halfword store and signed reload in `RefillAmmo` without changing the registry, reserve path or slot representation. Use the archive fixture pattern at `WeaponPickupTests.cs:60-120`; verify the resulting ammo limit before exercising `WeaponPickups.Apply` with the target in `ctx.Players`, payload `0x01000001` and no sharing.

## Acceptance

- Reproduce the following scratch QEMU observations with the original refill, registry lookup and limit functions. Start each row at 30, slot 0, ID 3, max 100, both selectors zero: step 32737 stores 100 after clamping; step 32738 stores -32768. Both return 0 (`false`). Check the leaf return separately from the payout outcome.
- Assert both final counters through `Apply`, one touched slot, and unchanged neighbouring ammo and reserve. Retain the full and negative-step controls. Run `leaf_century_b_test.sh` and the managed regressions.
- The overflow row must fail on the pinned port and pass after the fix. Restoring the wide clamp must reproduce the failure; restore the fix byte-for-byte and rebuild green.
