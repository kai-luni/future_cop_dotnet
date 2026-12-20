## Problem

The VM ignores arithmetic on the address words behind the session pointer bank. Changing a pointed-to value instead would also be incorrect. This is a latent interpreter difference; no shipped mission symptom is claimed.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c` (`func_80069D68`), 222-224,234-236 dereference the address for 17/30; 246-248,258-260,270-272,282-284 modify `gGameSession[a + 0x39]` itself. Lines 178-194 pop operands; 408-415 implement push and return.
- `src/FutureCop.Game/RpnsScriptVm.cs:130-147,243-244,406-417` represents address words and dereferenced targets separately and signals writes on 30. The host harness sets up real pointer words at `tests/host/rpns-purchase/harness.c:611-615` and observes target 3 at line 639.
- Port `src/FutureCop.View/LevelScene.cs:1584-1597` runs entity scripts through `RpnsScriptVm.Execute`. Operands are popped before dispatch (`RpnsScriptVm.cs:329-344`); ops 22/26/49/53 update the address word and push the index (`RpnsScriptVm.cs:421-440`).
- `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:32,84` executes shared vectors. `git grep -niE '831600|831a00|82833100|82833500' -- tests/golden/rpns-purchase.vectors` returns no matches for these encodings. This does not exclude other bytecode. The C probe below uses `tests/host/rpns-purchase/harness.c:158-203` with the original interpreter under QEMU, not a standalone VM leaf.

## Task

Model the 32-bit session address word separately from its target. Apply +1, -1, +b and -b for 22, 26, 49 and 53; keep direct session reads and indirect access coherent without exposing native pointers.

## Acceptance

- C returns index 3 and leaves target 3 unchanged for `831600`, `831a00`, `82833100`, `82833500` respectively. Compare address deltas with C via session loads before/after, not absolute host addresses.
- Verify no op-30 callback on arithmetic. Reverse each update before dereferencing and verify the original target is still accessible.
- Exercise the production interpreter, not a helper in isolation. Restoring the default fall-through must fail the regression.

## Status

Open. Re-verified at base `87727b4efbb3f2eccd36a5d46d38321bb657c2e1` (branch `task/1220-264`): the code
delivery and all cited locations remain intact, the C host harness and managed filtered suites pass,
and the fall-through witness mutation reproduces red and restores green.

- **Delivery and citations confirmed at this base.** Every citation in Evidence holds at
  `87727b4efbb3f2eccd36a5d46d38321bb657c2e1` after the re-pins noted below:
  - PS1 `/home/kai-luni/git/future-cop-lapd-ps1/src/game/gameplay-ai/gInterpretEntityScript.c`
    (`func_80069D68`): operand decode/pop at `:178-194`, op 17/30 dereference at `:222-224` and
    `:234-236`, ops 22/26/49/53 address-word arithmetic on `gGameSession[a + 0x39]` at
    `:246-248,258-260,270-272,282-284`, push/return at `:408-415` (read-only spot-check, unchanged).
  - `src/FutureCop.Game/RpnsScriptVm.cs`: `PointerBankBase = 0x39` and `SessionPointerBank` at
    `:130-147`, `OnSessionPointerWrite` at `:243-244`, operand pop/dispatch at `:329-344`, loads/stores
    (ops 16-19, 29-30) at `:406-417`, and ops 22/26/49/53 at `:421-440` (`:424`, `:428`, `:434-435`,
    `:439-440`) — all hold; the file is byte-identical to the previous re-verification base.
  - `src/FutureCop.View/LevelScene.cs:1584-1597` (`RunEntityScript` calling `RpnsScriptVm.Execute` at
    `:1592`) — re-pinned from `:1584-1593` to the function's closing brace; the file is unchanged
    since the previous base.
  - `tests/host/rpns-purchase/harness.c`: `check_pointer_arithmetic` at `:158-203` (was `:127-172`),
    real pointer word setup at `:611-615` (was `:243-247`), target 3 observation at `:639` (was
    `:271`) — re-pinned after package 1219 (todos 299-303) added five probes to the file; the probe
    body is unchanged and also sets up its own pointer words at `:172-176` with target 3 checks at
    `:181,187,193`. All `harness.c` citations in this todo were re-pinned to the delivery head
    `f847493b92306e6d30ab39c0ada399cde740430a` after todos 304-308 appended five probes to the file.
  - `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:32,84` and
    `tests/FutureCop.Assets.Tests/RpnsSessionAddressWordTests.cs:6-132` — hold.
  - `git grep -niE '831600|831a00|82833100|82833500' -- tests/golden/rpns-purchase.vectors` still
    returns no matches.
- **C host harness at `87727b4efbb3f2eccd36a5d46d38321bb657c2e1`.** `bash tests/host/rpns-purchase/run.sh`
  exited 0 under `qemu-mipsel`; this todo's C output lines are unchanged:
  - `rpns opcode10: 0, -126, -119, opcode11 456, random calls 0, reset 0`
  - `rpns bp-arithmetic: index 3, deltas 1/-1/+2/-2, target intact, op30 target 5, wrap 0x80000000/0x7fffffff`
  - `rpns-purchase: shared vectors PASS (unchanged C, qemu-mipsel)`
  (the run additionally prints the ten newer probe lines from todos 299-303 and 304-308: entry-order,
  zero-source seed, saved-argument replay, opcode table wrap, group command stack, script variable
  capacity, negative random draw, team command signed payload, event stack preservation, auxiliary
  pointer isolation.)
- **Filtered managed tests at `87727b4efbb3f2eccd36a5d46d38321bb657c2e1`** (with `FC_REQUIRE_RETAIL=1`,
  `FC_RETAIL_DISC="$PWD/build/disc/files"`, `FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`,
  `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` exited 0):
  - `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~RpnsSessionAddressWordTests"`
    -> exit 0: Failed 0, Passed 13, Skipped 0.
  - `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~PurchasePathTests"`
    -> exit 0: Failed 0, Passed 44, Skipped 0.
- **Mutation witness reproduced.** Removing all four opcode arms (`case 22`, `case 26`, `case 49`,
  `case 53`) in `src/FutureCop.Game/RpnsScriptVm.cs` so they fall through to default, rebuilding
  `FutureCop.Assets.Tests.csproj` with `-m:1 --no-incremental` (exit 0), and re-running the
  `RpnsSessionAddressWordTests` filter produced exit 1: Failed 13, Passed 0, Skipped 0 — all 13 tests
  red, including `AddressArithmeticReturnsSlotAndLeavesTarget` for `831600`, `831a00`, `82833100`
  and `82833500`, `ReversedUpdateKeepsOriginalTargetReachable`, `FollowingSessionLoadSeesAddressDelta`,
  `AddressArithmeticDoesNotSignalPointerWrite`, `AddressWordWrapsAs32BitSessionWord` and
  `PurchasePadTimerAdvancesAddressWordThroughLevelVmState`. Restoring
  `src/FutureCop.Game/RpnsScriptVm.cs` via `git checkout` gave identical sha256 hashes before and
  after (`55a4519db15912bd1f83947cfe63bf0b7aefb2c96dff36273d9023139f5d3357` pre-mutation and
  `55a4519db15912bd1f83947cfe63bf0b7aefb2c96dff36273d9023139f5d3357` post-restore); after a
  `-m:1 --no-incremental` rebuild (exit 0), `RpnsSessionAddressWordTests` returned exit 0: Failed 0,
  Passed 13, Skipped 0 (and `PurchasePathTests` returned exit 0: Failed 0, Passed 44, Skipped 0).
- **Not re-run in this verification.** Full suites (`FutureCop.Assets.Tests`, `FutureCop.Gpu.Tests`) and
  the single-opcode fall-through splits reported at `74b83c2` were not re-run at
  `87727b4efbb3f2eccd36a5d46d38321bb657c2e1`; the older `FutureCop.Assets.Tests` 5006/0/0 and
  `FutureCop.Gpu.Tests` 144/0/0 counts predate this base and are unverified here.

History — previous re-verification at base `57aec567601781c6632155bc98def38c4e918e5c` (branch
`task/1222-264v`), kept as record; its per-class counts (13 and 44) and witness result were
re-measured at `87727b4` and agree. Its `harness.c` and `LevelScene.cs` line numbers are corrected
in place below to this head (original values at that base: `:127-172`, `:243-247`, `:271`,
`:1584-1593`).

Open. Re-verified at base `57aec567601781c6632155bc98def38c4e918e5c` (branch `task/1222-264v`): the code
delivery and all cited locations remain intact, the C host harness and managed filtered suites pass,
and the fall-through witness mutation reproduces red and restores green.

- **Delivery and citations confirmed at this base.** Every citation in Evidence held at
  `57aec567601781c6632155bc98def38c4e918e5c`:
  - PS1 `/home/kai-luni/git/future-cop-lapd-ps1/src/game/gameplay-ai/gInterpretEntityScript.c`
    (`func_80069D68`): operand decode/pop at `:178-194`, op 17/30 dereference at `:222-224` and
    `:234-236`, ops 22/26/49/53 address-word arithmetic on `gGameSession[a + 0x39]` at
    `:246-248,258-260,270-272,282-284`, push/return at `:408-415`.
  - `src/FutureCop.Game/RpnsScriptVm.cs`: `PointerBankBase = 0x39` and `SessionPointerBank` at
    `:130-147`, `OnSessionPointerWrite` at `:243-244`, operand pop/dispatch at `:329-344`, loads/stores
    (ops 16-19, 29-30) at `:406-417`, and ops 22/26/49/53 at `:421-440` (`:424`, `:428`, `:434-435`,
    `:439-440`).
  - `src/FutureCop.View/LevelScene.cs:1584-1597` (`RunEntityScript` calling `RpnsScriptVm.Execute` at
    `:1592`).
  - `tests/host/rpns-purchase/harness.c`: `check_pointer_arithmetic` at `:158-203`, real pointer word
    setup at `:611-615`, target 3 observation at `:639`.
  - `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:32,84` and
    `tests/FutureCop.Assets.Tests/RpnsSessionAddressWordTests.cs:6-132`.
  - `git grep -niE '831600|831a00|82833100|82833500' -- tests/golden/rpns-purchase.vectors` still
    returns no matches.
- **C host harness at `57aec567601781c6632155bc98def38c4e918e5c`.** `bash tests/host/rpns-purchase/run.sh`
  exited 0 under `qemu-mipsel` with unchanged C output:
  - `rpns opcode10: 0, -126, -119, opcode11 456, random calls 0, reset 0`
  - `rpns bp-arithmetic: index 3, deltas 1/-1/+2/-2, target intact, op30 target 5, wrap 0x80000000/0x7fffffff`
  - `rpns-purchase: shared vectors PASS (unchanged C, qemu-mipsel)`
- **Filtered managed tests at `57aec567601781c6632155bc98def38c4e918e5c`** (with `FC_REQUIRE_RETAIL=1`,
  `FC_RETAIL_DISC="$PWD/build/disc/files"`, `FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`,
  `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` exited 0):
  - `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~RpnsSessionAddressWordTests"`
    -> exit 0: Failed 0, Passed 13, Skipped 0.
  - `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~PurchasePathTests"`
    -> exit 0: Failed 0, Passed 44, Skipped 0.
- **Mutation witness reproduced.** Removing all four opcode arms (`case 22`, `case 26`, `case 49`,
  `case 53`) in `src/FutureCop.Game/RpnsScriptVm.cs` so they fall through to default, rebuilding
  `FutureCop.Assets.Tests.csproj` with `-m:1 --no-incremental`, and re-running the
  `RpnsSessionAddressWordTests` filter produced exit 1: Failed 13, Passed 0, Skipped 0. Restoring
  `src/FutureCop.Game/RpnsScriptVm.cs` via `git checkout` gave identical sha256 hashes before and
  after (`55a4519db15912bd1f83947cfe63bf0b7aefb2c96dff36273d9023139f5d3357` pre-mutation and
  `55a4519db15912bd1f83947cfe63bf0b7aefb2c96dff36273d9023139f5d3357` post-restore); after `touch`
  and a `-m:1 --no-incremental` rebuild, `RpnsSessionAddressWordTests` returned exit 0: Failed 0,
  Passed 13, Skipped 0 (and `PurchasePathTests` returned exit 0: Failed 0, Passed 44, Skipped 0).
- **Not re-run in this verification.** Full suites (`FutureCop.Assets.Tests`, `FutureCop.Gpu.Tests`) and
  the single-opcode fall-through splits reported at `74b83c2` were not re-run at
  `57aec567601781c6632155bc98def38c4e918e5c`; the older `FutureCop.Assets.Tests` 5006/0/0 and
  `FutureCop.Gpu.Tests` 144/0/0 counts predate this base and are unverified here.

## Open

- Kai's personal playtest remains pending; no live playtest result or audible/visual verdict is
  claimed, and the entry remains open pending that verdict.
- This is a latent interpreter difference with no shipped mission symptom claimed; full-suite runs at
  `87727b4efbb3f2eccd36a5d46d38321bb657c2e1` are left to the orchestrator (the unfiltered suite was
  not run in this re-verification).
