## Problem

Every shipped Precinct Assault mission contains twelve type-11 turret props whose attack
descriptor key is `0`, and key `0` matches no entry of the attack-def table. Retail would
therefore index one entry before the table. The port leaves those turrets unarmed, which
may be right or may silence twelve turrets per mission - nobody has checked what retail
actually reads there.

## Evidence

- Data: 12 type-11 records per mission (examples: CONFT request id 146 at `0x1833C0`, plus
  11 more), each carrying attack key `0` in its slot descriptor; the attack table
  (`D_800A2300` on the C side, 9 defs per mission, keys 1-9) has no key 0.
- The port documents the open point in `src/FutureCop.Army/ArmyTypeHandler.cs:84`: key 0
  matches no def, so the unit stays unarmed.
- Round 7 of the research loop verified that type-11 units are the only armed-capable type
  whose key does not resolve, so this is not a broader indexing bug.

## Task

1. Determine what retail reads for attack key `0` - the neighbouring table entry, a null
   table entry, or a code path that skips fire for key 0 - by reading the lookup site and
   the table bounds, not by assuming negative indexing.
2. Implement the verified behaviour and record the finding in the code comment.

## Acceptance

- A test with a type-11 record carrying key 0 asserts the verified outcome (armed with the
  identified def, or explicitly incapable of firing).
- The comment in `ArmyTypeHandler.cs:84` is replaced by the verified statement.
- Full retail suite green.

## Open

- This is an audit entry: if the lookup turns out to be undefined in retail as well, the
  correct outcome is "unarmed, documented", and the entry closes without behaviour change.
