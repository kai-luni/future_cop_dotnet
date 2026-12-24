Status: OPEN — pkg 1227 delivered partial scope (module-read ring scheduler: the shared reader words and the boundary advance only; PortraitPlayback.cs documents that the ring pump is not wired; task/1227-337b 0f0aebb, merge 1a23302); the Acceptance items not named above stay open.

## Status (pkg 1227)

Delivered on `task/1227-337b` (commit `0f0aebb`, merge `1a23302`): module-read ring scheduler —
partial scope, not the full scheduler. `PortraitPlayback.cs` documents that the ring pump itself is
not wired (no reusable-buffer submission and no per-frame read start/completion of
`gServiceModuleReadQueues`/`gStartNextModuleBufferRead`); production uses only the shared reader
words (`D_800A0B70`: read position, read-stopped, active stream id) and the boundary advance. Any
Task or Acceptance item not named above stays open.

## Problem

Portrait/module playback loads data through a host-specific whole-read path. Retail's reusable-buffer rings, asynchronous read scheduling and completed-asset pop are not represented, leaving queue timing and ownership behavior untested in the port.

## Evidence

- Audit base: `8e01ee034052e67ad08fae648d2911ea24845d9c`. `git grep -nE 'func_80028AB4|func_80028E58|func_800295E8|gStartNextModuleBufferRead|gServiceModuleReadQueues|gPopCompletedModuleAsset' -- src tests` returns nothing. `PortraitPlayback.cs` instead documents whole-range delivery.
- Retail: `gStartNextModuleBufferRead.c:54-70` (`func_80028AB4`) dequeues a four-cell pending ring, records position, marks busy and starts seek/read; `gServiceModuleReadQueues.c:42-72` (`func_80028E58`) fills that ring and optionally drains the completion ring; `gPopCompletedModuleAsset.c:51-71` (`func_800295E8`) optionally parses, pops the head, recycles its node and returns its value.
- C tests: `tests/host/leaf_queue_r8_harness.c:276,311,372`. Existing `PortraitPlayback`/`CanmPortraitBank` tests cover chunk parsing and completion, not these rings.

## Task

Introduce a reusable module-read scheduler with the three original boundaries and connect portrait/module loading through it or a verified production-equivalent adapter. Preserve four-cell wrap, busy/stop gates, FIFO completion order, node recycling and parser-before-pop order. Keep actual host I/O behind an adapter; exclude CVK bank registration (todo 338) and unrelated portrait drawing.

## Acceptance

- Transfer the cited round-8 QEMU cases to the managed production path, preserving the original inputs, state transitions, ordering, signed arithmetic and boundary/negative cases. Expectations derived from the C must identify that evidence; do not bless the current port output as a golden.
- Prove each new regression by disabling or mutating the implementing arm, rebuilding to RED, then restoring byte-identically and rebuilding GREEN. Run the applicable full Retail Assets/Gpu suites at the delivery SHA and report Passed/Failed/Skipped; asset-free CI is separate.
- Keep external hardware callees as explicit adapters. Do not claim native PS1 hardware parity from recording stand-ins, and do not replace the production path with a test-only model.
