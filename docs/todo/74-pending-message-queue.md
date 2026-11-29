## Problem

The retry queue for entity messages exists in the port (`PurchasePadSystem.EnqueuePendingCommand`,
`StepPendingCommands`) but no .NET test drives it. `EntityCommandQueueTests` covers only the full-slot
fallback and the 600 frame timer; the enqueue slot selection and the timer walk are unverified, so a
change to the slot scan, the re-arm value or the stale-id path would go unnoticed.

## Evidence

- `gEnqueuePendingMessage` — C `8004D9EC`, `src/game/boot-frontend/gEnqueuePendingMessage.c`. C suite
  `leaf_more`, marker at `tests/host/leaf_more_harness.c:876`. The harness asserts: enqueue takes the
  first free slot including bit 15 (mask `0x000b` → slot 2; `0x7fff` → slot 15), snapshots
  kind/value/target/id and timer 600, leaves occupied slots untouched, and rejects a full queue
  (mask `0xffff` → return 0) before dereferencing the target.
- `gStepPendingMessages` — C `8004DB74`, `src/game/gameplay-ai/gStepPendingMessages.c`. C suite
  `leaf_fewmore_b`, marker at `tests/host/leaf_fewmore_b_harness.c:482`. The harness asserts: the
  sparse-mask walk decrements each occupied timer by the elapsed ticks (599 → 1, still pending), an
  exact expiration (timer `<= 0`) re-arms to 600 and retries delivery with retry disabled into the
  freed slot, a stale stored id clears the entry without delivering, overshoot is preserved
  (600 - 605 → 595; 1 - 605 → -4 with the bit cleared, no re-clamp), and an empty mask leaves stored
  timers intact.
- Port `39f677e`: `src/FutureCop.Game/PurchasePadSystem.cs:1202` `EnqueuePendingCommand(LiveEntity, byte, byte)`
  (original name at `:1200`, doc `:1096`) and `:1216` `StepPendingCommands(int elapsedTicks)`
  (original name at `:1213`, doc `:1156`). The port scans the 16-entry `_pendingCommands` array for a
  null `Target` instead of the C bit mask, and clears the whole struct on success/stale where C keeps
  the bytes and clears only the mask bit — behaviourally equivalent, both treat the slot as free.
- Missing-test proof, from the port root: `git grep -n -w 'gEnqueuePendingMessage' -- tests` and
  `git grep -n -w 'gStepPendingMessages' -- tests` both exit 1 with no output.
  `tests/FutureCop.Assets.Tests/EntityCommandQueueTests.cs:168-194` (`FullSlotTableUsesThePendingMessageTable`)
  covers the full-slot case and the timer only.

## Task

Apply `leaf_more` and `leaf_fewmore_b` to the two production members and keep the original C names:
`EnqueuePendingCommand` / `StepPendingCommands` already carry them in comments (`PurchasePadSystem.cs:1200,1213`).

Transfers verbatim:

- First-free-slot scan over all 16 entries including slot 15; payload snapshot (kind, value, target,
  runtime id, timer 600); occupied neighbours untouched; full-queue rejection returning false before
  touching the target.
- Timer decrement by elapsed ticks; exact expiration at `<= 0`; re-arm to 600; retry delivered with
  retry disabled into the freed slot; stale-id removal without delivery; overshoot preserved
  (595 / -4); empty queue a no-op; mask-hole slot untouched.

Cannot transfer, with substitutes: the `D_800A2090` bit mask → the port's null-`Target` scan
(equivalent occupancy test); the target dereference on delivery → a recording `LiveEntity` fixture;
no hardware, DMA or PRNG is involved in either function, so the value tables transfer unchanged.

## Acceptance

- `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --filter "FullyQualifiedName~EntityCommandQueueTests|FullyQualifiedName~PendingMessage"`
  from the .NET root, exit 0, no skipped cases. Pass criterion mirrors the C fixtures:
  `leaf_more_harness.c:876` (mask `0x000b` → slot 2 with kind `0x92`, value `0x7f`, id -739, timer 600;
  `0x7fff` → slot 15; `0xffff` → reject with the table unchanged) and `leaf_fewmore_b_harness.c:482`
  (599 → timer 1; +1 → re-arm 600 and retry; 605 → timers 595 / -4, the successful retry delivers
  `0x3D`/`0x71` into the freed slot, the stale entry delivers nothing, the mask-hole slot is
  untouched, an empty mask leaves the timers). Removing the 600 re-arm, delivering a stale entry, or
  clamping the overshoot at zero must fail the test.
- C side stays the source of truth, from `/home/kai-luni/git/future-cop-lapd-ps1`:
  `bash tests/host/leaf_more_test.sh` and `bash tests/host/leaf_fewmore_b_test.sh`; expect exit 0 and
  `all 276` / `all 218` checks PASS.

## Open

- The script-event ring (`D_800A0BC0`) is a separate gap, not part of this entry: `gAppendScriptEvent`
  (`800298EC`, `leaf_century_d_harness.c:320`) and `gQueueScriptEvent` (`80029974`,
  `leaf_ui_r4_harness.c:317`) have no port member, only the VM hooks `RpnsScriptVm.OnAppendEvent`
  (`:161`) / `OnQueueEvent` (`:164`), and those hooks are already exercised through op 12/13 in
  `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:71`, `:738-747`. A ring-buffer entry has to
  start with the decision where the ring lives.
- `gBroadcastEntityMessage` (`8004CD6C`) and `gLoadScriptTimers` (`80049420`) were checked and are
  already covered under renamed members (`MapObjectRegistryTests.cs:245-252`,
  `PurchasePathTests.cs:145,697-723`); they are not proposed again.
