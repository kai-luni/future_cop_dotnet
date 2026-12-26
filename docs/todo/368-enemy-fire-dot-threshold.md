## Problem

The enemy weapon hard angle gate rejects equality at `0xF22F`. A one-unit change can let a shot through and consume ammunition instead of taking the failed-burst path. Existing pass/fail examples are far from this boundary; the current comparison agrees with retail.

## Evidence

- PS1 `b0b3084d`: `tests/host/leaf_more_harness.c:53-56` (`test_vectors`, `@leaf 8001AB00`, `gVectorDot` / `func_8001AB00`) checks signed and zero products. `src/game/utilities/gVectorDot.c:50-69` shifts each product before summation. The threshold is in its consumer, not in the leaf suite.
- Under `src/game/gameplay-ai/`, `gStepAttackScheduler.c:286` calls `gFireEntityWeapon` (`func_8005F6E8`). `gFireEntityWeapon.c:215-235,302-307` normalizes the target vector and fails when bit `0x800` is set and dot **<=** `0xF22F`. Compare direct spawning and ammo at `:397-429` with the burst increment at `:455-462`.
- Port `f5a7e9bf`, under `src/FutureCop.Game/`: `EnemyAttackScheduler.cs:264` enters `EnemyWeaponFire.cs:54-76,101-107,150-157,225-251,279-285`. `Mech/MechMath.cs:55,175-196` supplies the dot and normalization. This is the hard gate, not the low-bit band masks.
- `git grep -inE '0xf24[ef]\b|0xf230\b|\b61999\b|\b62000\b' -- tests` returns no matches. `git grep -in '0xf22f' -- tests` finds comments in `tests/FutureCop.Assets.Tests/EnemyWeaponFireTests.cs:156,175,184-185`: the armed cases exercise zero and `0xFFE0`, not equality.

## Task

Add adjacent fixed-point cases at the existing weapon dispatch boundary. Use controlled actor inputs, not an injected dot result or an assumed retail spawn pose. No changes to weapon data, normalization, other bands or projectile motion.

## Acceptance

- Run `leaf_more_test.sh`. Reproduce the pair with the original normalization and dot code. From muzzle to target use `(0x40000,0,0)`. `src/game/utilities/gNormalizeVector.c:96-128`, `gInitReciprocalTable.c:46-60` and `func_80019904.c:35-54` give sum `0x1000000`, table index `0x100`, packed entry `0xFFE9`, scale `0xFFE`, normalized X `0xFFE0`. Facing X `0xF24E` and `0xF24F` give dots `0xF22F` and `0xF230` after the shift. Verify these derived cases independently before pinning them.
- Use fresh instances as in `EnemyWeaponFireTests.cs:186-208`: type 3, flags exactly `0x800`, valid target and matching ID, clear ray, fire flag 1, ammo 3, burst 1. Pass the real target through `EnemyWeaponFire.Fire`; do not bypass the muzzle or aim calculation. At equality assert return 0, no direct shot, ammo 3 and burst 2. One unit above, assert return 1, one direct spawn with the normalized aim, ammo 2 and burst 1.
- Mutate only `<=` to `<` at the hard gate. Equality must fail and the upper control must pass. Restore byte-for-byte and rebuild green.
