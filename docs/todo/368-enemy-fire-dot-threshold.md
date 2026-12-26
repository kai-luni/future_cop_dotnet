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

## Attempt 1 evidence (branch task/1230-368, base c3804359)

- Independent derivation, transcribed from the C units at reference `b0b3084`
  (`gComputeU32Reciprocal.c`, `gSqrtU32Q8.c`, `gInitReciprocalTable.c`, the
  `func_80019904.c` asm listing, `gNormalizeVector.c`, `gVectorDot.c`,
  `gGteLeadingZeros.c`), not from the port: reciprocal(0x100) = 0xFFFFFF, root
  = 0xFFFFF, table pack shift 0x15 - LZCR(0xFFFFF) = 12 gives 9, value
  0xFFFFF >> 9 = 0x7FF, `<< 5 | 9` = packed entry **0xFFE9** at index **0x100**.
  `gNormalizeVector(0x40000,0,0)`: max 0x40000, LZCR 13, shift 0x1F-13 = 18 < 0x15,
  so prescale left by 0x14-18 = 2 -> 0x100000; sum = FMUL(0x100000,0x100000) =
  **0x1000000**; `func_80019904`: shift = 0x16 - (LZCR = 7 & ~1) = 16, index 0x100,
  scale = ((0xFFE9>>5) << (0xFFE9&0x1F)) >> 8 = (0x7FF << 9) >> 8 = **0xFFE**,
  normalized X = FMUL(0x100000, 0xFFE) = **0xFFE0** (Y = Z = 0). `gVectorDot`
  against that aim: facing X **0xF24E** -> FMUL(0xF24E,0xFFE0) = **0xF22F** (61999);
  facing X **0xF24F** -> **0xF230** (62000). All brief values reproduced.
- New production cases in `tests/FutureCop.Assets.Tests/EnemyWeaponFireTests.cs`:
  `AngleGateHardThresholdRejectsEqualityAtDotF22F` and
  `AngleGateHardThresholdAdmitsOneUnitAboveAtDotF230`. Fresh `EnemyWeaponFire.Fire`
  instances as in lines 186-208: type 3, flags exactly 0x800, valid target with
  matching ID, clear ray, fire flag 1, ammo 3, burst 1; the real muzzle transform
  and normalize aim path run, no dot result is injected. Equality (dot 0xF22F):
  return 0, no direct shot, ammo 3, burst 2. One unit above (dot 0xF230): return 1,
  one direct spawn with the normalized aim (0xFFE0,0,0), ammo 2, burst 1.
- Mutation proof: only `<=` -> `<` at the hard gate (`EnemyWeaponFire.cs:156`).
  Focused run under mutation: equality **failed** (Assert.Equal expected 0, actual 1
  - the shot fires and consumes ammo), upper control **passed**, remaining 26 passed
  (Failed 1, Passed 26, Total 27). Restored byte-identically; SHA-256
  `1044764ea078e76c185a4d1934ce93f57e60995c871689c656c7536519043eaf` before and
  after; forced `--no-incremental` rebuild green (27/27). No production change is
  kept: the comparison agrees with the C source reading.
- Original C checks, run read-only with the build OUT redirected outside the
  reference checkout: `tests/host/leaf_more_test.sh` - 53 functions, 276 checks,
  all PASS, exit 0 (`func_8001AB00` gVectorDot leaf: 2 checks, 0 failures).
- Suites in this worktree (retail env, `FC_REQUIRE_RETAIL=1`): focused
  EnemyWeaponFireTests 27 passed / 0 failed; full FutureCop.Assets.Tests 6401
  passed / 0 failed / 0 skipped, exit 0; full FutureCop.Gpu.Tests 179 passed /
  0 failed / 0 skipped, exit 0.
- Residual limits: no executed C host harness covers `gNormalizeVector`
  (8001A180), `func_80019904`, `gInitReciprocalTable` (80019828) or the
  `gFireEntityWeapon` threshold itself; of this chain only `gVectorDot` (8001AB00)
  is executed in C (leaf_more). The normalize/table arithmetic above is verified by
  independent source transcription, not by an executed C unit - that coverage is
  C-source-reading only, not transferred execution. No hardware or playtest claim.
