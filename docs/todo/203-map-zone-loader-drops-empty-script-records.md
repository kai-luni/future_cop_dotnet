## Problem

The map-zone loader drops a zone or pad record when the record's first script byte is 0. The original
keeps the record, runs the empty script (which returns at once) and draws one random number per zone.
Because the same PRNG feeds the zone rescan jitter, one dropped record shifts every later random draw
in that mission.

## Evidence

- Original: `src/game/gameplay-ai/gLoadMapZone.c:110-143` (`gLoadMapZone`, `func_800319D4`) keeps the
  record unconditionally and ends with `node->f16 = func_80019668() & 0xFF`, so every installed map zone
  consumes exactly one draw of the shared PRNG; the trigger-attachment sibling
  `gInitTriggerAttachmentEntity.c:100-158` keeps a zero-script record the same way but draws no random.
  Neither loader tests the first script byte.
- Port: `src/FutureCop.Game/PurchasePadSystem.cs:690` exits the record loop
  (`if (s0 != 0 && ((uint)s0 >= (uint)pool.Length || pool.Bytes[s0] == 0)) break;`), so the remaining
  records of that section are never installed.
- Measurement on the port at base 96656df: `CW/M3B.MIS` installs 65 map zones instead of 67 and
  `FindPad(212)` returns null, so all later random draws in the mission are shifted.

## Task

Remove only the "first script byte is 0" condition; keep the range check, so a record with a valid
offset but an empty script is installed like the original. Do not change which records are considered
zones or pads.

## Acceptance

- Loading `CW/M3B.MIS` through the production mission/scene path installs 67 map zones, including
  records 212 and 247, and the zone PRNG is drawn once per installed zone.
- Loading `CW/M1A1.MIS` installs pad 297.
- A regression asserts the record count, the presence of the named pads and the draw count; restoring
  the removed condition turns it RED.
- The existing purchase, map-zone and retail suites stay green.

## Status

DONE: delivered by commit `5dbc822`; the acceptance is proven by
`tests/FutureCop.Assets.Tests/PadLoaderRecordsTests.cs`.
