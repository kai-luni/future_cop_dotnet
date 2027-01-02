## Problem

An attack with an empty first resource slot and a model in a later slot can borrow that later model for its direct shot. Retail keeps the slots positional. This is a loader discrepancy for a controlled resource layout, not a claim that a shipped bolt looks wrong.

## Evidence

- PS1 `b0b3084dbdc67f316ce746b6da90429d120397e7`: `tests/host/leaf_runtime_harness.c:2177-2204`, `test_attack_definition`, `@leaf 80060838` (`gLoadAttackDefinition`) leaves slot 0 null while slots 1 and 2 resolve. `src/game/memory-resources/gLoadAttackDefinition.c:86-95` writes four independent pointers, never compacts them. `tests/host/leaf_a2_harness.c:209-219`, `t_lists`, `@leaf 80019BF0` and `src/game/memory-resources/gFindRegisteredResource.c:46-55` establish the group/name lookup for a named pair.
- `src/game/gameplay-ai/gFireEntityWeapon.c:396-416` (`func_8005F6E8`) passes zero to `gSpawnDirectShot` when the pointer at `+0x20` is null, regardless of `+0x24` or `+0x28`.
- Port `53e9b96eb008485dc19e452cbb73029c1f5f2f16`: `src/FutureCop.Game/AttackDefinitionLoader.cs:46-56,80,93-107` scans the matching aRSL for the first nonzero Cobj anywhere. `src/FutureCop.View/LevelSceneArmy.cs:61` loads the table; `src/FutureCop.Game/EnemyWeaponFire.cs:226-239` requests a direct shot and `src/FutureCop.View/LevelEnemyFire.cs:507-528` takes `ModelId` from `ResolvedW20`.
- `git grep -nE 'ResolveFirstResource|gFindRegisteredResource' -- tests` has no matches. `tests/FutureCop.Assets.Tests/AttackDefinitionScalingParityTests.cs:55-69` covers scaling; `EnemyBoltAndMuzzleTests.cs:99-109` covers the positive key-3 path. In `PA/CONFT.MIS` (5,013,504 bytes), tACT at `0x17A72C` is section 4, key 3, type 2; aRSL at `0x17A768` has `(Cobj,14)` first and three null names.

## Task

Make the direct-shot model read slot zero of the matching aRSL only. Keep the section-id filter and bounds checks. Factor a positional pair reader if needed; do not broaden this into general registry reconstruction, scaling or projectile rendering work.

## Acceptance

- In an in-memory copy of CONFT, verify the original tags, section and pairs before swapping the first and second pairs. Load via `LoadFromMission`; the original yields 14, the swapped record yields 0 even though 14 is still present. Also cover a zero name with the Cobj tag retained and a valid first model followed by a different model. Do not commit mission bytes.
- Reuse the turret-26 firing path from `EnemyBoltAndMuzzleTests` with the original and modified mission input. Prove a direct shot was actually spawned in both cases and compare its model id to the C argument, not to the loader's own result. Do not inject a prepared definition or shot.
- Restoring the scan for a later Cobj must turn the empty-first case red. Restore the fix byte-identically, rebuild and rerun green; retain the unmodified CONFT drawing check.
