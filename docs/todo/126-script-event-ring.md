## Problem

RPNS opcodes 12 and 13 produce no event in the port. `RpnsScriptVm` forwards them to the optional
`OnAppendEvent` / `OnQueueEvent` callbacks, and no production host assigns either one, so a script
that queues a dialogue/event id changes nothing. The retail 8-slot event ring `D_800A0BC0` with its
screen-state and voice gates, its immediate-dispatch shortcut, the `0x40` latch and the ring-insert
never made it into the port.

## Evidence

- PS1 `gAppendScriptEvent` (`src/game/boot-frontend/gAppendScriptEvent.c:50`,
  `__asm__("func_800298EC")`): only when `D_8009FA00 < 5` and `func_800452C8() != 0`, and only when
  fewer than 8 events are pending; the slot is `(baseIndex + length) & 7`, the value is stored with
  a cleared state byte and the length grows by one.
- PS1 `gQueueScriptEvent` (`src/game/boot-frontend/gQueueScriptEvent.c:58`,
  `__asm__("func_80029974")`): same two guards, then either the direct `gAppendScriptEvent(arg0)`
  when the ring is empty and `(D_8009F6B8 & 0x70) == 0`, or `D_8009F6C0 = 1` when bit `0x40` is set,
  otherwise `gStopPortraitStreamAndVoice()`; the insert writes index `head - 1` (wrapping to 7),
  moves the head and caps the count at 8.
- C suites: `tests/host/leaf_century_d_harness.c:320` (`@leaf 800298EC`) covers both guards, the
  `(base + length) & 7` slot, the cleared state byte, the length growth and the full-ring drop;
  `tests/host/leaf_ui_r4_harness.c:317` (`@leaf 80029974`) drives a five-path case table
  (screen guard, silent voice, direct event, latch event, stop event) plus the ring wrap and the
  saturation at 8.
- Port: `src/FutureCop.Game/RpnsScriptVm.cs:167` and `:170` declare the two callbacks,
  `:309-310` invoke them for opcodes 12/13. From the port root,
  `git grep -n 'OnAppendEvent\|OnQueueEvent' -- src` hits only those four lines, so nothing in
  production subscribes. `RpnsScriptVm.cs:371` also lists opcodes 14/15
  (`gQueueEntityStreamRequest`, the same ring) as unimplemented.
- The legacy C harness inside the port (`tests/host/rpns-purchase/harness.c:77-79`) stubs
  `func_800298EC`/`func_80029974`, so it only observes that the VM calls them, never the ring.

## Task

Add a `ScriptEventRing` to `FutureCop.Game` that ports `D_800A0BC0` (count at `+0`, head at `+2`,
eight `{s16 value, u8 state, u8[5]}` slots) with both producers and every gate above; inject the
screen-state word and the voice-volume probe as delegates so tests can drive both. Wire opcodes
12/13 in `RpnsVmState.Execute` to the ring instead of the unwired callbacks, keeping the original
symbols and addresses in comments. The audio-side consumer of the ring (`gServiceStreamRequestQueue`)
is out of scope.

## Acceptance

- `ScriptEventRingTests` transfers the `leaf_ui_r4` case table one to one: screen state 5 ->
  nothing; volume 0 -> nothing; empty ring with `(flags & 0x70) == 0` -> direct append, no insert;
  `0x40` -> latch set and insert at `head - 1`; other flags -> stop call before the insert; head 0
  wraps to slot 7; count saturates at 8.
- The `leaf_century_d` append cases hold: slot `(base + length) & 7`, value stored, state byte
  cleared, length grows, a full ring drops the value.
- A VM test runs a real script that reaches opcode 12 and asserts the ring contents; removing the
  wiring changes it to an empty ring.
- `dotnet test ... --filter 'FullyQualifiedName~ScriptEventRingTests'` passes without skips.

## Open

- No shipped script has been checked yet for opcodes 12/13, so the game-visible effect is unproven;
  the task is decidable from the C suites regardless.
- The ring is wired into `RpnsVmState.Execute`, but no host supplies the two gates: `EventRing`
  defaults to screen state 0 and voice volume 0, and the port has no owner for the voice volume
  probe (`func_800452C8`) because the options screen is not ported. With volume 0 both producers
  return immediately, so in a running scene the ring still accepts nothing. Injecting the live
  screen state word and a voice volume source in `LevelScene` is the remaining step.
- Opcodes 14/15 (`func_80029A60`, suite `tests/host/leaf_entity_harness.c:883`) write the same ring
  with a priority prepend and stay a separate follow-up so this entry keeps one behaviour family.
