## Problem

The Cact definition loader searches every aligned word in the packet for the requested `tACT` tag and ID. A matching byte pattern inside another section can win over the actual section header and install the wrong slot descriptor. This is a parser edge case; no shipped mission is known here to contain that pattern.

## Evidence

- C: `src/game/memory-resources/gLoadActorDef5B.c:39-44` (`func_8003BDA0`) looks up the requested `tACT` and passes payload minus four to the slot installer. `tests/host/leaf_res_r3_harness.c:302-332` (`@leaf 8003BDA0`, `tests/host/leaf_res_r3_test.sh`) pins the tag, request ID and pointer adjustment using stand-ins.
- The real lookup advances by each section's length, not by four bytes: `src/game/memory-resources/gFindSectionPayload.c:40-60` (`func_80019C38`), with two real section headers tested in `tests/host/leaf_extra_harness.c:797-808` (`@leaf 80019C38`, `tests/host/leaf_extra_test.sh`). The slot copy is defined in `src/game/memory-resources/gSetSlotSpawnDescriptor.c:37-61`.
- Port: `src/FutureCop.Game/MapObjectRegistry.cs:1586-1607` scans by four bytes and stops at the first matching pattern. `src/FutureCop.View/LevelScene.cs:570-580` calls this loader with the mission bytes. `git grep -nE '8003BDA0|gLoadActorDef5B|80019C38|gFindSectionPayload|SetSlotDescriptorFromChunk' -- tests/FutureCop.Assets.Tests` finds a direct call to the descriptor installer and a fixture-format comment, not a Cact section-selection assertion. The retail test at `tests/FutureCop.Assets.Tests/MapObjectRegistryTests.cs:409-429` only checks aggregate slot and cell counts.

## Task

Make the Cact type-0x5B loader find the requested section at real chunk boundaries. Exercise `MapObjectRegistry.LoadFromMission` with a synthetic Cact SHDR/SDAT pair containing a well-formed preceding section, an aligned false matching header within its payload, and a real matching section after it. Use distinct slot indices and field values for the decoy and real descriptor.

## Acceptance

- The fixture installs exactly the descriptor from the requested top-level section, with the correct slot, columns and flags; neither the preceding section nor its embedded decoy installs a slot. The existing four-byte scan fails this fixture.
- Keep the existing retail CONFT load regression passing. Do not copy the C lookup's out-of-range pointer on a miss into the managed parser. Preserve the `func_8003BDA0` and `func_80019C38` mappings.
