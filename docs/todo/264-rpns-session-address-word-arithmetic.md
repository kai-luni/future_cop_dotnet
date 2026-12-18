## Problem

The VM ignores arithmetic on the address words behind the session pointer bank. Changing a pointed-to value instead would also be incorrect. This is a latent interpreter difference; no shipped mission symptom is claimed.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c` (`func_80069D68`), 222-224,234-236 dereference the address for 17/30; 246-248,258-260,270-272,282-284 modify `gGameSession[a + 0x39]` itself. Lines 178-194 pop operands; 408-415 implement push and return.
- `src/FutureCop.Game/RpnsScriptVm.cs:130-147,243-244,406-417` represents address words and dereferenced targets separately and signals writes on 30. The host harness sets up real pointer words at `tests/host/rpns-purchase/harness.c:243-247` and observes target 3 at line 271.
- Port `src/FutureCop.View/LevelScene.cs:1584-1593` runs entity scripts through `RpnsScriptVm.Execute`. Operands are popped before dispatch (`RpnsScriptVm.cs:329-344`); ops 22/26/49/53 update the address word and push the index (`RpnsScriptVm.cs:421-440`).
- `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:32,84` executes shared vectors. `git grep -niE '831600|831a00|82833100|82833500' -- tests/golden/rpns-purchase.vectors` returns no matches for these encodings. This does not exclude other bytecode. The C probe below uses `tests/host/rpns-purchase/harness.c:127-172` with the original interpreter under QEMU, not a standalone VM leaf.

## Task

Model the 32-bit session address word separately from its target. Apply +1, -1, +b and -b for 22, 26, 49 and 53; keep direct session reads and indirect access coherent without exposing native pointers.

## Acceptance

- C returns index 3 and leaves target 3 unchanged for `831600`, `831a00`, `82833100`, `82833500` respectively. Compare address deltas with C via session loads before/after, not absolute host addresses.
- Verify no op-30 callback on arithmetic. Reverse each update before dereferencing and verify the original target is still accessible.
- Exercise the production interpreter, not a helper in isolation. Restoring the default fall-through must fail the regression.

## Status

Open. Re-verified at base `57aec567601781c6632155bc98def38c4e918e5c` (branch `task/1222-264v`): the code
delivery and all cited locations remain intact, the C host harness and managed filtered suites pass,
and the fall-through witness mutation reproduces red and restores green.

- **Delivery and citations confirmed at this base.** Every citation in Evidence holds unchanged at
  `57aec567601781c6632155bc98def38c4e918e5c`:
  - PS1 `/home/kai-luni/git/future-cop-lapd-ps1/src/game/gameplay-ai/gInterpretEntityScript.c`
    (`func_80069D68`): operand decode/pop at `:178-194`, op 17/30 dereference at `:222-224` and
    `:234-236`, ops 22/26/49/53 address-word arithmetic on `gGameSession[a + 0x39]` at
    `:246-248,258-260,270-272,282-284`, push/return at `:408-415`.
  - `src/FutureCop.Game/RpnsScriptVm.cs`: `PointerBankBase = 0x39` and `SessionPointerBank` at
    `:130-147`, `OnSessionPointerWrite` at `:243-244`, operand pop/dispatch at `:329-344`, loads/stores
    (ops 16-19, 29-30) at `:406-417`, and ops 22/26/49/53 at `:421-440` (`:424`, `:428`, `:434-435`,
    `:439-440`).
  - `src/FutureCop.View/LevelScene.cs:1584-1593` (`RunEntityScript` calling `RpnsScriptVm.Execute` at
    `:1592`).
  - `tests/host/rpns-purchase/harness.c`: `check_pointer_arithmetic` at `:127-172`, real pointer word
    setup at `:243-247`, target 3 observation at `:271`.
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
  `57aec567601781c6632155bc98def38c4e918e5c` are left to the orchestrator.
