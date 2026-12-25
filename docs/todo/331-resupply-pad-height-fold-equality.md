## Problem

A player can be inside the horizontal reach of a closed resupply pad but exactly on the final 3D boundary. An inclusive comparison on the second distance test would start the opening animation one unit too early.

## Evidence

- PS1 `76bbd148`: `tests/host/leaf_runtime_harness.c:1057-1117` (`@leaf 80030498`, `gCheckResupplyPadProximity` / `func_80030498`) checks clip selection and distances. `src/game/gameplay-ai/gHandleResupplyEntity.c:80-86` gates message 10 by state and field match. `gCheckResupplyPadProximity.c:106-146` first tests X/Z, then folds in absolute Y and requires strict inequality again.
- Port `b0779b5a`: `src/FutureCop.View/LevelScene.cs:1410-1427` offers player contacts. `src/FutureCop.Game/ResupplyActorEntity.cs:146-158,398-410,431-438,446-497` reads the signed reach, checks the field, and rejects equality at line 491. `PurchasePadSystem.cs:1271-1273,1300-1301` accepts selector 1/value 1 for the type-1 `PlayerTarget.cs:12-19,35` in state 0.
- `git grep -nE 'gCheckResupplyPadProximity|new ResupplyContact|12693|12694' -- 'tests/*/*.cs'` returns no matches. `tests/FutureCop.Assets.Tests/ResupplyPadInvulnerabilityTests.cs:99-137` exercises opening and payout at the walker's location, not this paired height threshold. This concerns neither invulnerability nor the camera lock during payout.

## Task

Add a state-0 regression through `ResupplyActorEntity.HandleMessage(10, world, contact)`. Use fresh type-32 records and the animated model pattern at `ResupplyPadInvulnerabilityTests.cs:49-106`; set source `+0x2A` to `0x20` before spawning, selector/value 1/1. Supply a real `ResupplyContact` with a type-1 player, its matching target and slot list. Measure offsets from `pad.ModelCoord`, not an assumed terrain origin. Do not set the state or call the private distance routine.

## Acceptance

- Set target radius `0x30`, X offset 11000 and Z offset zero. Both horizontal tests pass against 16944. With Y offset 12693 the final fold gives 16943; with 12694 it gives 16944. Scratch QEMU replay of the original function observed `(state, clip calls)` of `(1,1)` and `(0,0)` respectively.
- Assert clip 1 versus unchanged initial clip immediately after contact, no payout, no latched target and unchanged countdown. Run `leaf_runtime_test.sh` and the managed pair.
- Mutate only the final `>= limit` rejection to `> limit`: equality must fail while the inside control stays green. Restore byte-for-byte and rebuild green.
