## Problem

Script opcode 62 (`send scene node command by id`) is dropped by the port's script VM, so no script can
show, hide, move or animate a scene node.

## Evidence

- Original: `src/game/gameplay-ai/gInterpretEntityScript.c:401-403` dispatches case 62 to
  `gSendSceneNodeCommandById(c, b, a)` (id, mode, index), which resolves the node by id and applies the command.
- Port: `src/FutureCop.Game/RpnsScriptVm.cs:402-410` implements 60 and 61 and lists 62 among the
  unimplemented opcodes in its own comment.
- Data: OV uses op 62 twenty-two times; zone 532's script shows nodes 534-543; two type-6 objects'
  scripts hide ten further nodes.

## Task

Add the VM hook and the case-62 dispatch, and implement the command semantics in the scene against an
id-to-node map.

## Acceptance

- Zone 532's retail script clears the hide bit of nodes 534-543; a following hide command sets it again.
- Unknown node ids and unknown command bytes are no-ops.
- Disabling case 62 turns the regression RED.
- OV has no supported walker in the port, so the regression drives the zone script through the live
  script state instead of walking into the zone; the test states this limit.

## Status

DONE: delivered by commit `029d19a`; the acceptance is proven by
`tests/FutureCop.Assets.Tests/SceneNodeCommandTests.cs`.
