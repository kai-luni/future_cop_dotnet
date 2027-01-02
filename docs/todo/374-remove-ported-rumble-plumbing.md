Status: OPEN

## Problem

Kai, 2026-12-27: "dont be too serieous to cut out the rumble stuff, make a new todo instead to delete all rumble things later on."

The port carries rumble-related plumbing inherited from the retail profile record (saved rumble setting bytes per port, the normalized per-port flag on the option source/target and its setter). No ported screen exposes a rumble option and there is no actuator consumer, so the plumbing is inert. It stays for now to keep profile records and the Load/apply path compatible (TODO 322 scope decision, updated 2026-12-27); this TODO removes it later.

## Evidence

Port (read at `task/1230` head `eb50694` plus the TODO 322 Load slice):

- `src/FutureCop.Game/ProfileSaveSystem.cs`: `IProfileOptionSource.PadRumbleEnabled`, `IProfileOptionTarget.SetPadRumbleEnabled(int,int)`, `ApplySavedAudioSettings` reading the per-port rumble bytes at record offsets `0xA`/`0xB`, and the save path writing the same bytes back.
- `tools/FcMainMenu/MenuFlow.cs`: the `SetPadRumbleEnabled` implementation and the `PadRumbleEnabled => 1` default; the Load slice normalizes `0x02` to `1` per port.
- `tests/FutureCop.Assets.Tests/ProfileLoadFlowTests.cs`: assertions that pin the rumble normalization and the per-port flag values.

Retail: `src/game/memory-resources/gApplySavedAudioSettings.c` applies the rumble bytes after the five audio presets; the argument order (stereo, SFX, VAGM, voice, rumble, then the signed presets) is fixed by `main.s:130385-130442` and must not be reordered when the rumble arm is removed.

## Task

1. Remove the ported rumble plumbing: the option-source flag, the option-target setter and its host implementations, and the apply/save read/write of the per-port rumble bytes, or reduce them to inert no-ops if that preserves the retail call order more faithfully.
2. Keep the card record layout and the retail argument order intact; the rumble bytes stay on the card as inert data so existing profile files remain loadable.
3. Update or remove the tests that pin rumble normalization; re-derive the remaining Load/apply assertions against the retail oracle, not by weakening them.

## Acceptance

- No rumble symbols remain under `src/` and `tools/` (grep evidence in the delivery note).
- `ProfileLoadFlowTests` and the full Retail suite are green at the exact delivered head; the Load/apply oracle replay still matches field by field.
- A saved profile record from before the removal still loads with identical non-rumble fields.