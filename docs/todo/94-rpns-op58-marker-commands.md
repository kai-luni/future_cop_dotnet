## Problem

Capturing a base never changes the colour of its radar marker, because the script command
that carries the new colour is not implemented. Retail recolours markers through a script:
capture writes the new team, then the post-capture script sends a colour command to that
team's markers.

## Evidence

- Retail chain: `gTryCaptureObjective.c:200` writes `self->unk18 = id` (team) and `:238-239`
  runs the post-capture script; RPNS opcode 58 (`gInterpretEntityScript.c:386-388`) calls
  `gSendCommandByTeam`, which matches entities by team at `+0x18`
  (`gSendCommandByTeam.c:42-45`); `gSendEntityCommand` stores the `{kind, value}` pair in
  one of the entity's four slots (`gSendEntityCommand.c:81-87`); message 6 applies it
  (`gHandleType35Msg.c:52-53`).
- The colour index is written by type-35 command op `0x4C`
  (`gStepType35Commands.c:65-71`: `q[0xA8] = (q[0xA8] & 0xE0) | (arg & 0x1F)`, slot
  `arg >> 5`), and the 3-bit mask field by op `0x4B` (`:56-63`).
- Port: `RpnsScriptVm.cs:364-367` lists op 58 as unimplemented, and
  `MapObjectRegistry.cs:137,170` maps type 35 to a label only - there is no type-35 entity
  model, so no command can reach a marker.

## Task

1. Implement RPNS op 58 (`send command by team`) and the entity-command queue with slots.
2. Model type-35 entities and their message-6 command application, including ops `0x4B`
   and `0x4C`.

## Acceptance

- Running a PA post-capture script recolours the capturing team's markers in a script-VM
  test, and a capture in the scene changes the marker colour of that outpost.
- Regression test fails when op 58 is removed; full retail suite green.

## Open

- There is no direct C pass from `obj+0x18` to the marker flags: the team link is entirely
  script-driven. Wiring `CaptureObjective.Team` straight into the colour index would look
  right in one mission and diverge from retail scripting elsewhere.
