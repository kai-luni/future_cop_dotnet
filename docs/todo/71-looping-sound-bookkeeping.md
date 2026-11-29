## Problem

The port tracks each mech stream's requested loop, but no .NET test directly checks the per-stream transition contract from the PS1 leaf fixture. The hover/form tests assert sound selection and a transform's `0xFF` notification, not the notification count, track state at notification time, or isolation between streams.

## Evidence

- PS1 `f432b24`: `gSetEntityLoopingSound` (`0x800471C4`), suite `leaf_spu_r3`, marker `tests/host/leaf_spu_r3_harness.c:433`. The fixture asserts that an equal request leaves the stream and handle alone, a playing stream stops before a replacement starts, an idle stream starts without stopping, and `0xFF` records the new track without starting playback whether previously playing or idle.
- Port `39f677e`: renamed `MechWorld.SetLoopingSound` at `src/FutureCop.Game/Mech/MechWorld.cs:108`, with the original-name comment at `:105`; `LoopingTracks` and the `LoopingSound` delegate are at `:99` and `:102`. From the port root, `git grep -n -w 'gSetEntityLoopingSound' -- tests` and `git grep -n -w 'SetLoopingSound' -- tests` both returned no output (exit 1). Indirect checks exist at `tests/FutureCop.Assets.Tests/MechHoverFormPlatformTests.cs:174`, `:217`, and `:358`–`:372`.
- Scope exclusions: `gAllocPositionalSoundChannel` (`0x80045678`, not `0x80045E88`) and `gAssignSceneSoundVoice` (`0x8008363C`) are not implemented in the port; `src/FutureCop.Game/MapObjectRegistry.cs:710`–`:716` documents the gap. `gRegisterSoundBankByKey` (`0x80047344`) maps in part to `SoundBank.FromMisBytes` (`src/FutureCop.Audio/SoundBank.cs:122`, `:177`–`:193`), whose routing is already exercised through `FromMisFile` and the lookups in `tests/FutureCop.Assets.Tests/WeaponSoundTests.cs:32`–`:70`.

## Task

Port the `leaf_spu_r3` looping-track cases into `MechLoopingSoundParityTests` and drive `MechWorld.SetLoopingSound` directly. Keep `gSetEntityLoopingSound` in the member's comment. Reuse the fixture's track values (`7 → 7`, `7 → 9`, `3 → 4`, `8 → 0xFF`, `1 → 0xFF`); map PS1 stream indices 2 and 5 to managed stream 1 because `MechWorld` has only two slots. Verify the other managed slot remains untouched. Use the existing mission-backed mech setup or a minimal map fixture; map geometry is not part of any assertion.

- Transfer the same-track no-op, new-track value (including `0xFF`), and stream isolation verbatim. Capture `LoopingTracks[stream]` from inside the `LoopingSound` recorder to assert that a changed track is stored before the notification.
- Use `LoopingSound` as the managed substitute for the fixture's SPU stop/play callbacks. The port emits one track-change notification, not separate stop and play calls: assert one replacement request for a changed non-`0xFF` track, one `0xFF` change notification when the stored track differs, and no notification when repeated. A changed `0xFF` on a seeded idle case is still a managed notification, not evidence of an SPU stop or start. The raw `playing` byte, handle reuse, call arguments and actual stop-before-play sequence cannot be checked at this seam; do not simulate them in the recorder or add an SPU backend for this test.

## Acceptance

- `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --filter 'FullyQualifiedName~MechLoopingSoundParityTests'` runs the five fixture cases with no skipped cases. All match the stored track and notification sequence above, with coverage of both managed streams; removing the equal-track guard or moving the write after the notification makes the tests fail.
- PS1 source of truth, from the C root: `bash tests/host/leaf_spu_r3_test.sh`; `func_800471C4` must report 32 checks and zero failures. Draft verification used `/home/kai-luni/.local/share/qemu-user/extracted/usr/bin/qemu-mipsel tests/host/build-leaf-spu-r3/leaf_spu_r3` (94 suite checks passed; prebuilt, no fresh build).
