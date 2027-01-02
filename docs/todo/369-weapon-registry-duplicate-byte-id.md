## Problem

Two weapon definitions can have different section IDs but the same lookup byte. Replacing the first with the last would silently change the ammunition and action selected at reset. This is a missing regression for the current first-wins behavior, not a reported disc defect.

## Evidence

- PS1 `b0b3084d`: `tests/host/leaf_more_harness.c:359-369`, `test_registries`, `@leaf 8006AAEC` (`gRegistryFind`): IDs `9, 0xF2, 0xF2, 7`, count three. The first record wins for `0xF2` (`leaf_more_harness.c:366` pins `gRegistryFind(0xf2) == &gVmRecordTable[1]`); 7 is outside the search. `src/game/gameplay-ai/gRegistryFind.c:30-42` scans forward by unsigned byte. `src/game/memory-resources/gRegistryLoad.c:78-86` appends copies; `src/game/gameplay-ai/gResetPlayerWeaponLoadout.c:76-90` reads the selected record's two ammo words.
- Port `53e9b96e`: `src/FutureCop.Game/WeaponCatalog.cs:227-253` uses `TryAdd` on the byte, not the section. `src/FutureCop.View/LevelWeapons.cs:414-450` loads the registry and resets the slots via `src/FutureCop.Game/WeaponSlots.cs:84-114`.
- `git grep -n '8006AAEC' -- tests` exits 1. `git grep -n 'gRegistryFind' -- tests` finds four lines: `PlayerLockAndWeaponActionTests.cs:142`, `WeaponAnimTests.cs:16`, `tests/golden/slots-bar.vectors:12` and the logging stub `tests/host/slots/h.c:49`. `tests/FutureCop.Assets.Tests/WeaponRegistryTests.cs:50-103` covers a single key, filtering, difficulty and misses; `tests/FutureCop.Assets.Tests/DomeEffectLoadoutTests.cs:172-174` combines distinct IDs.

## Task

Transfer the high-byte collision through `BuildRegistry` and real `WeaponSlots.Reset`. Use `WeaponRegistryTests.cs:15-48` to build valid type-0x63 chunks with distinct sections, ammo and actions. Feed only the three in-count records to the scanner. This tests lookup precedence, not which archive requests enter the six-entry runtime table.

## Acceptance

- Replay the original leaf and check identity, not just key count. At difficulty zero, the slot for `0xF2` receives the first duplicate's ammo and reserve; check its section and action too. Swap just the duplicate chunks and verify the winner reverses. ID 9 stays unchanged.
- Check the absent 7 and empty registry at lookup, without asking retail reset to dereference a miss. Keep the synthetic inputs separate from shipped loadout claims.
- Replacing `TryAdd` with last-wins assignment must fail the new test. Restore byte-for-byte, rebuild and rerun green.
