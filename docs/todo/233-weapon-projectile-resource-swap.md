## Problem

Retail fires a weapon's projectile from the registry record's live +0x44 resource word. That word is
swapped with +0x50 when the reserve counter runs out and again when a reserve refill finds it empty.
The port fires the static first-half model and never swaps on exhaustion. Shipped weapons with two
different projectile models therefore keep the first model after their reserve is spent.

## Evidence

- Original:
  - `gWeaponFireDispatch.c:225-262` passes `config + 0x44` as the projectile resource to every
    spawner.
  - `gWeaponSlotUpdate.c:215-222`: a spent reserve clears +0x8A, reloads +0x93 and swaps
    `tgt->unk44`/`tgt->unk50`.
  - `gRefillWeaponSlotReserve.c:70-76` swaps them when it finds +0x8A <= 0.
  - `tgt` is the shared registry record (`gRegistryFind`).
  - C host: `leaf_century_b_harness.c:671` (`@leaf 8006BDFC`).
- Port:
  - `WeaponSlots.SpendAmmo` (`src/FutureCop.Game/WeaponSlots.cs:167-181`) clears the reserve and the
    cycle but does not swap.
  - `WeaponPickups.RefillReserve` swaps only its cached `WeaponSlotLimits` (`WeaponPickups.cs:484-500`).
  - Its remarks say the swap is "latent" because `LevelWeapons` reads `ShotDefinition.ModelId`
    (`WeaponPickups.cs:291-299,474-479`; `LevelWeapons.cs:282-284,410,436`).
- Shipped (PA/CONFT registry, aRSL slot 0 vs 3, reserve word +0x28):
  - `0x13`: 45/46, reserve 80.
  - `0x14`: 47/48, reserve 10.
  - `0x21`: 47/48, reserve 15.
  - `0x22`: 51/52, reserve 15 (offered on the PA special row, todo 97 table).
  - CW/M2C 0x13 and 0x22 differ the same way.

## Task

Model the shared registry record's +0x44/+0x50 pair as live state used by the fire path. Swap it at
reserve exhaustion (`gWeaponSlotUpdate.c:215-222`) and at the empty-reserve refill. Have `LevelWeapons`
resolve the projectile model from the live word for every action family that receives `config + 0x44`.

## Acceptance

- With 0x22 equipped through the production loadout and fired through `LevelScene.AdvanceSoloFrame`,
  the 15 reserve shots use model 51 and the next shot uses model 52.
- A reserve refill by a pickup swaps it back.
- Mutations: removing the swap in the spend path, or reading the static model again, turns it red.
- Full retail suite green, 0 failed, 0 skipped.

## Open

- The record is shared between both players in retail; keep one shared word, not one per player.
