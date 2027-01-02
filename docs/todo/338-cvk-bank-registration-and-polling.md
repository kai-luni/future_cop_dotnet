Status: PARTIAL — pkg 1227 delivered `CvkBankServices.cs` (task/1227-338, merge 887cfcb); pkg 1230 (task/1230) connected the production caller: `SoundMixer.cs:411` constructs `CvkServices` and `SoundMixer.cs:418` registers every loaded CVK chunk through `RegisterCvkChunk`, `SoundMixer.cs:1350` runs `ServiceAudioStreamStop` on the frame tick, `SoundMixer.cs:1611-1663` drives configure/prime/start/stop, and `FrontEndModuleStream.cs:49` binds the stop observer. Open: the streamed `VAGM` block producer with its start-request adapter (`SoundMixer.RequestVagmStreamStart` is still unassigned at the hosts; the detail is under TODO 322 Open) and Kai's listening check.

## Historical delivery (pkg 1227, superseded)

Delivered on `task/1227-338` (merge `887cfcb`): CVK bank registration and polling
(`CvkBankServices.cs`) — partial scope, missing production caller. No production code constructs
`CvkBankServices` or sets `SoundMixer.CvkServices` (`SoundMixer.cs:1414`), so the call at
`SoundMixer.cs:1328` is a no-op; only `CvkBankServicesTests.cs:52` creates it. Any Task or
Acceptance item not named above stays open.

## Problem

The port decodes sound banks and models SPU upload/voice state, but the retail CVKH/CVKB pending-pair registration, eight-slot lifetime poll and stream-stop/deadline dispatch are missing. Round-8 tests expose behavior that current sound tests do not reach.

## Evidence

- Audit base: `8e01ee034052e67ad08fae648d2911ea24845d9c`. Exact `func_80021CB0`, `func_800236FC`, `func_8002385C`, `func_80022654` and their public C names return no managed production/test matches. `SoundMixer.UploadCvkSpuData` and `SoundBank` are different functions.
- Retail: `gRegisterSoundBank.c:40-66` (slot search/occupancy and `-1/-2/-3` results), `gRegisterPendingCvkPair.c:41-73` (matching IDs, CSHD validation, eight slots, 1500-tick deadline and failure frees), `gPollCvkBankSlots.c:48-78` (state 2 install, state 1 pending/timeout and return values), and `gPollAudioStreamStop.c:44-54` (stop versus expired restart and deadline reset).
- C tests: `tests/host/leaf_queue_r8_harness.c:426,490,552,596`. Existing `RetailSoundTests` covers upload rounding and voice acquisition, not these paths.

## Task

Port the CVK registration/slot state machine and stream polling as reusable audio services, then connect the real CVK chunk and frame/audio service producers. Preserve slot selection, failure cleanup, pending pointers, tick comparisons, return values and call order. Reuse `SoundBank` decoding and `SoundMixer` primitives; exclude upload rounding and voice acquisition already covered.

## Acceptance

- Transfer the cited round-8 QEMU cases to the managed production path, preserving the original inputs, state transitions, ordering, signed arithmetic and boundary/negative cases. Expectations derived from the C must identify that evidence; do not bless the current port output as a golden.
- Prove each new regression by disabling or mutating the implementing arm, rebuilding to RED, then restoring byte-identically and rebuilding GREEN. Run the applicable full Retail Assets/Gpu suites at the delivery SHA and report Passed/Failed/Skipped; asset-free CI is separate.
- Keep external hardware callees as explicit adapters. Do not claim native PS1 hardware parity from recording stand-ins, and do not replace the production path with a test-only model.
