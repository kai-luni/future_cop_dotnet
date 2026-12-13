## Problem

Todo 97 settled the dispatch, ammo and sound of all five shipped player weapons and ported the
kind-15 proximity, dome contact and cell-event store families. Several downstream passes were
recorded as "not ported" and would be lost by the deletion of 97. They are carried here. Items
marked **Latent** have no shipped record that reaches them; the rest are visual or reachable
gaps.

1. **Kind-15 spin rotation matrix (visual).** The shot keeps its spin angle but the
   `gBuildRotationMatrix` output that orients its draw is not ported.
2. **Proximity-contact map-occupancy spawn.** On a kind-15 proximity hit retail calls
   `gSpawnEntityPrimaryType(self)`; the port's contact record never calls it, so no occupancy
   node is spawned at the contact. The function itself *is* ported (`ApplyPrimaryOccupancy`) —
   the call site is unwired, not the function.
3. **Dome visual passes.** The 3x4 matrix copy, the twelve lobe arcs and the armed-lobe sprite
   are not ported; only the spring/contact loop is.
4. **Latent — the action-0x11 attach sweep family.** The segment sweep, target-lifetime tick,
   payload words `+0x1E/+0x2B` and the `D_800A22B0` sprite pass are not ported. Every shipped
   action-0x11 column installs kind `0x59`, never the `0x57` emitter the gate requires.
5. **Latent — the action-0x0F message-9 effect chain.** The `func24` chain from the dome-mesh
   message 9 to the player handler is not ported; inert for the shipped weapon.
6. **Latent — the action-0x0F ground-marker readers.** The `gTickEffectNodes` /
   `gDrawGroundMarker` consumers of the cell-event word are not ported; the shipped column
   retires before any candidate is reached.

## Evidence

- **Kind-15 spin matrix.** C: `gStepProjectileMotion.c:215-217` — `self->unkD1 += step;
  gBuildRotationMatrix(self->unkD1 << 4, 0, 0, &self->unk2C)` while control bit 1 is set. Port:
  `LevelWeapons.cs` `Kind15Motion` (`:800+`) keeps `Spin`/`Spinning` (set at the contact record
  `:1047-1048`) but builds no rotation matrix and draws no oriented shot. Reachable: shipped ids
  `0x22`/`0x24` fly and spin (`Kind15ProximityTests`).
- **Contact occupancy spawn.** C: `gStepProjectileMotion.c:204` calls
  `gSpawnEntityPrimaryType(self)` (`func_8003BC0C`, `gSpawnEntityPrimaryType.c:50-59`):
  `tableIndex != 0` → `gGetSpawnDescColumn` → `gSpawnTypeAtOwner(object, kind, 0,
  gGetEntitySpawnBank(object), 0)`. Port: `func_8003BC0C` is ported as
  `MapObjectRegistry.ApplyPrimaryOccupancy` (`MapObjectRegistry.cs:1955`, callers `:1938`/`:2317`
  on the map-object/deferred paths), but `LevelWeapons.DetonateOnProximity` (`:1015+`, contact
  record `:1039-1049`) writes only the motion fields and never calls it — the shot carries no
  `MapOccupancySubject`. The comment `LevelWeapons.cs:1010-1012` ("func_8003BC0C ... is not
  ported") is stale. The contact is reachable (id `0x22`, `Kind15ProximityTests`
  `StaticLobContactKeepsTheShotFallingAndBlastsAtRetirement`); whether the spawned node is
  observable depends on the shot's spawn-desc `tableIndex`/column, which is not decoded.
- **Dome visual.** C: `gUpdateDomeFieldEffect.c:238-244` — twelve `gSpawnLobeArc` calls;
  `:370-376` — `gTakeArmedLobePoint` → `gCreateRibbonBeam` armed-lobe sprite; plus the 3x4
  matrix copy. Port: `LevelWeapons.cs:604-606` records them as "Not ported, all of it visual";
  `UpdateDomeContact` (`:610+`) ports only the damped spring and the contact walk. Reachable:
  shipped id `0x05` dome (`DomeFieldContactTests`).
- **Action-0x11 sweep (Latent).** C: `gHandleBeamSweepEffect.c:99`/`:105` gate
  `obj->unk20->type == 0x57`; `:106-121` the target-lifetime tick and `gSweepBeamSegments`
  (`func_8005C344`); contact spawn `gSweepBeamSegments.c:167-168` →
  `gSpawnBeamContactImpact.c:44-46`. Port: no sweep; `LevelWeapons` keeps only `ParamWord`
  (`+0x1C`, `:27`/`:33`). Shipped enumeration (97): every action-0x11 half spawns row-1 column
  `0x64`, whose installed record is kind `0x59` (the bank's kind-0x57 record is replaced by
  `gInstallSpawnRecord`); `NoShippedAttachmentColumnSpawnsTheEmitterKind` pins this across the
  five PA missions. `D_8005CA04` has no caller in the decompiled corpus (only its address is
  taken, `gAttachPartEffect.c:244`). A future `0x57` attach column must port
  `gHandleBeamSweepEffect` first.
- **Action-0x0F message-9 chain (Latent).** C: `gHandleDomeMeshEffect.c:92` → message 9 →
  `gHandleObjectEventMessages.c:99-113` → the anchor's link → the player's handler;
  `gHandlePlayerHitMessage.c:82-88` reads `+0x1A`/`+0x24` past the end of the 12-byte
  `struct Unk3C980Event`. Port keeps no such chain. Inert for shipped id `0x23`: column `0xAA`
  is kind `0x5C` with `+0x30 = 0`, so `gSpawnObjectFromTable.c:412-415` takes the message-9
  branch, but the firing half's `def + 0x0C` is `0x12C` — exactly the word the level already
  holds, so the store is a no-op (`CellEventConsumptionTests`).
- **Action-0x0F ground-marker readers (Latent).** C: `gTickEffectNodes.c:116`/`:144`/`:146`
  gate `func_8006D520` on the `+0x2E` word; `gDrawGroundMarker.c:103`/`:131` pass it as the
  strength argument. Port: not ported. For column `0xAA` the gate opens (`300 != 0`) but the
  width `+0x4C` (`58982`) exceeds the limit `+0x38` (`2048`), so the object retires on its first
  tick, and the banded wrapper's inner dead zone (`58982 << 4`) is far above the culled entity
  range, so `func_800410BC`'s `d >= D_8009F324` test rejects every object (97 record).

## Task

Close one downstream family at a time, driving the real consumer from the shipped weapon in a
production frame (`LevelScene.AdvanceSoloFrame`, pad → `LevelWeapons`), not a marker or an ammo
decrement alone:

- Port the kind-15 spin rotation matrix into the shot draw, and wire the proximity-contact
  `gSpawnEntityPrimaryType` call. First decode the shipped kind-15 shot's spawn-desc
  `tableIndex`/column: if it is zero the retail call is a no-op and the gap is inert — record
  that instead of inventing a node. Fix the stale `LevelWeapons.cs:1010-1012` comment.
- Port the dome 3x4 matrix copy, the twelve lobe arcs and the armed-lobe sprite as visual
  passes, reusing the shared attachment rendering (todo 105) without counting it as evidence
  for the other actions.
- For the latent families (0x11 sweep, 0x0F message-9 chain and ground-marker readers), record
  the shipped-data condition that keeps them inert and what future data would wake them; port
  them only when a shipped or edited record actually reaches the consumer.

## Acceptance

- Each reachable visual/contact gap has a regression through `LevelWeapons` /
  `LevelScene.AdvanceSoloFrame`, shown red without the production change and green after
  restore + rebuild; a rendered debug mark or a marker alone is not proof.
- The contact-occupancy change either spawns the retail node from the shipped shot's decoded
  spawn-desc, or records with C evidence that the shipped call is a no-op.
- Latent items record the search/condition that decides reachability; no guessed golden, no
  weakened assertion, no hidden skip.
- The full retail Assets suite (and Gpu if rendering is touched) stays green with no skips.

## Open

Verified delivered on base `1873c7a` (dropped from the carry): the five-action dispatch, ammo
and sound rules (`task/t97`; `PlayerLockAndWeaponActionTests.ShippedActionConsumesAmmoAndDispatches`
guards the entry point); the loadout reachability of all five ids (closed 2026-12-09); the
kind-15 proximity family (`Kind15ProximityTests`), the dome contact family
(`DomeFieldContactTests`) and the cell-event store (`CellEventConsumptionTests`). These are
ported and pinned, not residuals.
