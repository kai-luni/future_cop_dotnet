## Problem

On a nonpositive reserve refill the original mutates two words in the cached weapon record. The port copies the cycle byte and reloads the counter but explicitly leaves the record mutation out. No player-visible consequence has been established.

## Evidence

- C: `src/game/gameplay-ai/gRefillWeaponSlotReserve.c:62-77` (`func_8006BDFC`) swaps the signed 32-bit words at `+0x44` and `+0x50` before unconditionally reloading reserve. `src/game/gameplay-ai/gApplyPlayerResupply.c:188-200` is a producer. `tests/host/leaf_century_b_harness.c:671-697` (`@leaf 8006BDFC`) checks the swap at zero reserve and its absence on a positive refill.
- .NET: `src/FutureCop.Game/WeaponPickups.cs:291-295,466-474,555` documents the unmodelled fields and routes live resupply into the refill. `git grep -nE 'RefillReserve|8006BDFC' -- tests` shows `tests/FutureCop.Assets.Tests/WeaponPickupTests.cs:169-187` covers the counter/cycle byte, not the two words. `tests/FutureCop.Assets.Tests/WeaponAnimTests.cs:320-325` explicitly tests muzzle selection separately and excludes the record swap. Todo 130 concerns which player's scaling is used, not record mutation.

## Task

Determine how the C registry record's two fields are read and whether they alias authored descriptor data. Model the swap on the corresponding live registry state reached by reserve pickup, not on a private pair of test-only fields. If only state parity can be demonstrated, keep the result explicitly latent.

## Acceptance

- Drive a real resupply call with distinguishable original words and demonstrate a swap for zero and negative reserve, but not for positive reserve. Verify the cycle byte follows the same gate and the reload behavior is unchanged.
- Removing the swap or performing it for a positive reserve fails the regression. Cite `func_8006BDFC` and document the mapped consumer or the remaining visibility limitation; do not claim changes to muzzle behavior from the raw swap alone.
