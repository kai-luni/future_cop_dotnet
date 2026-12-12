## Problem

Every type-11 actor whose model carries an AnmD clip table is missing from the port. The Cact loader
skips them outright, and a Csac type-11 unit with clips is never stepped. Retail spawns them like any
type-11 entity, starts their animation track at init and advances it every frame. In Precinct Assault
these are the 16 animated emplacements of the four neutral corner compounds on every map.

## Evidence

- Original: `gGetEntityHandlerForType.c:72-73` routes type 11 to `gType11EntityHandler`
  (`gHandleType11EntityMessages`, func_8002DEA8). Message 2 runs `gInitType11Entity`, which starts the
  track with `gSetAnimClipTable(model->anim, track, 1, 0)` when the model has a clip table
  (`gInitType11Entity.c:182-184`). Message 6 runs `gAdvanceAnimTrack(object, +0xA0, dt, 0)` then
  `gSetModelFrame(&model, +0xAC)` while `model->unk10 != 0` (`gHandleType11EntityMessages.c:91-95`).
  Message 3 falls through to `gEntityBaseHandler`, which draws through `gSubmitModelWithUvOffset`
  unless flag 0x20 is set (`gEntityBaseHandler.c:83-87`).
- Port: `src/FutureCop.View/LevelSceneTerrainSigns.cs:25` skips every Cact type-11 record whose model
  has `AnimationClips.Count != 0` ("animated props ... need the type-11 entity update"). Csac type 11
  gets its placement (`CsacUnitSpawner.cs:206-235`) and a `UnitAnimation` when the model has clips
  (`:266-271`), but no type-11 step advances it (the only `Advance` calls are the hover, rail and
  linked-prop paths, `CsacUnitSpawner.cs:461,492,727`).
- Shipped census (port `MissionEntities` over the disc):
  - PA/CONFT, HK, JOKE, OVMP, SLIM: 24 Cact type-11 records each, 16 of them on model 28 (ids 245-248,
    250-261). Model 28 has 6 frames and one clip (start 0, end 5, duration 20).
  - CW/OV: 73 records on model 32 (2 clips, frames 0-3).
  - CW/M3B: 9 Cact records (models 49/50) and 4 Csac records (229/297/411/415, model 85, 2 clips).
  - CW/LAX1: 4 records (model 104). CW/M2C: 1 record (id 115, model 91).
  - No type-11 record on the disc sets `+0x25` bit 0, so the slope branch of `gInitType11Entity` is
    not needed for this todo.

## Task

Load every Cact type-11 record whose model carries clips as a live type-11 entity in the entity world
(gLoadActorChunk spawns all Cact actors). Place it with the default field set of
`gInitType11Entity.c:146-180`, the same placement `LevelSceneTerrainSigns` already ports. Start the
track at init and advance it plus the model frame on the message-6 tick. Draw it at the current frame
in the unit pass. Give the Csac type-11 unit the same message-6 animation step. Leave the static
(clip-less) signs on their current path.

## Acceptance

- CONFT record 245 (model 28) exists after scene load at the `gInitType11Entity` pose, and its frame
  advances through the clip 0..5 at the duration-20 rate through `LevelScene.AdvanceSoloFrame`.
- The rendered CONFT frame contains its faces at that frame (face count and pixels attributed to the
  record), and a static sign keeps its existing draw.
- An M3B Csac type-11 unit on model 85 advances its frame through the production spawner path.
- Mutations: dropping the load turns the existence/draw assertions red; dropping the message-6
  advance turns the frame assertion red. Restore byte-identically and rebuild.
- Full retail suite and Gpu suite green with 0 failed and 0 skipped. Re-pin any golden only with
  per-pixel attribution to these records.

## Open

- Retail also routes messages 9/10/11/14 of a type-11 actor (`gHandleType11EntityMessages.c`).
  Damage to these emplacements is not part of this todo.
