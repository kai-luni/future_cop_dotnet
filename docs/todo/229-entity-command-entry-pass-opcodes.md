## Problem

The port's entry pass of `gDispatchQueuedEntityCommands` (func_8004CECC) handles only opcode 0x3D.
Every other generic entity command retail executes there is dropped or left queued: the health
writes, flag toggles, damage message, radar mark byte, UV words and spawn commands. Shipped Precinct
Assault scripts use two of them on every map to recolour the corner-compound emplacements.

## Evidence

- Original: `src/game/boot-frontend/gDispatchQueuedEntityCommands.c:58-216` walks D_800A8F90
  (id > 0) and up to four +0x0C pairs. It handles:
  - 0x39: stop sound, write `unk21`.
  - 0x3A: write `+0x1A`.
  - 0x3B: flag 4.
  - 0x3C (`:93`): clear 0x1000080, send damage message 14.
  - 0x3D (`:106`): retire.
  - 0x3E (`:111`): `+0x23 = arg`.
  - 0x3F: flags 0x1000080.
  - 0x40: flag 0x20000.
  - 0x38 (`:122`): health = arg*100, mirrored to the children of kinds 20/28.
  - 0x41: health.
  - 0x42 / 0x43: `+0x17` / `+0x18`.
  - 0x44 (`:151`): `+0x92 = 0`, `+0x93 = arg`, propagated to children for kinds 1/20/28.
  - 0x45 (`:184`): hide flag 0x20, propagated likewise.
  - 0x64 / 0x65 (`:176`): `gDispatchSpawnCommand`.
  - default: skip the slot without consuming it. Consumption is at `:212`.
- Readers: `+0x23` is the radar blip kind (`gDrawMapRadarBlips.c:44`, initialised from tACT +0x1E at
  `gInitEntityBase.c:132`). `+0x92/+0x93` are the model UV offset of the base draw
  (`gInitEntityBase.c:116-117`, `gSubmitModelWithUvOffset.c:63-67`, todo 230).
- Port: `PurchasePadSystem.RunEntityCommands` (`src/FutureCop.Game/PurchasePadSystem.cs:1509-1534`)
  skips every kind but 0x3D (`:1525`). Tag/group sends store non-0x3D kinds only for
  `IEntityCommandTarget` entities (`:452-460`). The radar reads the record byte +0x1E for Csac units
  rather than a live +0x23 (`LevelScene.cs:1093-1104`).
- Shipped sends (byte scan of every RPNS pool and Cfun tEXT blob):
  - Every PA map: 8 op-57 sends of 0x44 and 8 of 0x3E. CONFT pool 0x116 is `8B C4 99 39` (group 11,
    0x44, 25) and 0x11A is `8B BE 81 39` (group 11, 0x3E, 1). Both sit inside the +0x2C script of Cact
    151 (pool 0xF2..0x127). CONFT group 11/12 = Cact 245/253/254/255 and 246/250/251/252 (type 11,
    model 28) plus Cact 65/66 (type 99).
  - CW uses 0x3C, 0x3E, 0x3F, 0x40, 0x39, 0x3A, 0x3B, 0x41, 0x43, 0x45 and 0x64 (e.g. M2C: 38 sends of
    0x3C, 22 of 0x3E, 2 of 0x64 from tEXT).

## Task

Port the whole entry-pass switch of func_8004CECC for every live entity of the active table,
including the child propagation of kinds 1/20/28 and the skip-without-consume default. Give the
targets of tag/group/team sends the +0x0C slots the pass reads, without breaking the existing
linked-prop queue consumers. Make the radar read the live +0x23 byte of an entity.

## Acceptance

- Running CONFT's Cact 151 +0x2C script through the production VM sets +0x93 = 25, +0x92 = 0 and
  +0x23 = 1 on the group-11 emplacements on the next entry pass, and leaves the group-12 ones untouched.
- The radar blip of those emplacements changes kind accordingly through `BuildRadarFrame`.
- A CW case (M2C 0x3C damage, or M3B 0x45 hide) changes the target through `AdvanceSoloFrame`.
- Unknown opcodes stay queued without stopping the walk.
- Mutations: removing the 0x44 arm, the 0x3E arm or the default skip each turns a test red.
- Full retail suite green, 0 failed, 0 skipped.

## Open

- The PA recolour is visible only once todo 230 draws the +0x92/+0x93 offset.
- `gDispatchSpawnCommand` (0x64/0x65, func_8003FD10) may need its own porting; scope it in the
  delivering change.
