## Problem

The linked-prop family (kinds 6/8/30/33/36, `gHandleLinkedPropEntity`) runs the command
dispatch, steering, spin and the kind-33 second child, but several parity gaps outside
todo 77's acceptance are still open. They are carried here so the deletion of 77 does not
lose them. Items marked **Latent** have no shipped record known to reach them.

1. **The type-11 base is a pose, not a live entity** (kinds 8/33/36). Retail spawns a second
   entity at `obj +0x104`; the port carries only `BaseModel`/`BasePose`. The base has no
   message traffic, is never targetable or hittable on its own, and has no `+0xB4` back-link.
2. **Spawn list order is parent-first.** Retail assigns the parent id N, runs the init that
   spawns the base (N+1) and the kind-33 child (N+2), and appends the parent only afterwards;
   the port registers the parent first and the child second.
3. **Part-1 index falls back to part 0.** `LinkedPropPlacement.Create` substitutes the part-0
   index when the part-1 index is out of range; retail indexes `model->parts[part]` unchecked.
4. **Latent — kind 30's four model references at `obj +0x108` are not carried.** No retail
   reader of the kind-30 words was found in the decompiled corpus.
5. **The Csac type-8 turret and mobile types 5/9/28 never bind the shared `+0x0C` queue** to
   their attack owner, so attack opcodes `0x1E..0x26` sent to those units do not reach
   `func_8005FFB8`. Only `LinkedPropPlacement.StepMessage6` binds.
6. **Latent — the type-8 Csac turret has no animation step** (`gUpdatePropTick.c:293-296`),
   which retail also runs under flag `0x04`. The kind-6/Cact twin runs it. Triggers only when
   the gun model carries a clip table; the shipped PA type-8 defenders are static.
7. **Spin and steering re-transform the frame-0 vertex, not the current frame.** The port
   caches `FrameBounds[0]` at create; retail transforms `frame[self->frame]`.
8. **The prop search omits the `obj +0x68` radius**, so the `:206` range limit compares the
   plain vector length instead of `length - (target->radius + self->radius)`.

## Evidence

- **Base entity / message traffic.** C: `gInitObjectFromDef.c:280-299` spawns `obj->unk104`
  through `gSpawnQueuedEntity` with `gType11EntityHandler`, writes the back-link
  `*(unk104 + 0xB4) = obj` and sets `0x200000 | 0x800000` on the child, `0x800000` on the
  parent. `gHandleLinkedPropEntity.c:150-177` syncs bit `0x2000000` and `unk1C` (health) onto
  `unk104`/`unk100` on messages 9/11/14 and bit 8 on message 4. Port:
  `CactLinkedPropLoader.cs:258-261` (`BaseModel`/`BasePose`), `HandleMessage:153-180` mirrors
  `DamagedFlag`/`Health` only onto `LinkedPartner` (the kind-33 child); the base is a pose.
  Reachable: shipped M4A1 carries 31 type-8 and M1A1 8 type-33 Cact records (77 fifth-delivery
  census).
- **List order.** C: `gSpawnQueuedEntity.c:57-59` — `entity->id = ++gEntityIdCounter`,
  `handler(2, ...)` (the init that spawns the children), then `gAppendEntityToList(entity)`;
  `gInitObjectFromDef.c:285-318` spawns base then kind-33 child inside that init. Port:
  `CactLinkedPropLoader.cs:380-382` registers the parent then the child via
  `RegisterLinkedEntity` (`:389`), base still a pose. Distinct from the delivered archive-order
  walk (todo 244, commit 7ca6542), which orders the
  *between-record* archive walk, not the within-record base/child/parent family.
- **Part-1 fallback.** Port: `LinkedPropPlacement.cs:154-157` — `if (part1Index >=
  baseVerts.Count) part1Index = (byte)baseModel.Header[9]`. C: `gTransformPartVertex.c:86`
  `index = model->parts[part]` with no bounds check. Triggers only on an out-of-range part-1
  index; no shipped census of that condition is recorded.
- **Kind-30 references (Latent).** C: `gInitObjectFromDef.c:337-353` writes `obj->unk108[0..3]`
  from the def's aRSL list. Port: no field carries them; the doc comment
  `LinkedPropPlacement.cs:13` claims the init but `CreatePlacement` stores no references. The
  only `+0x108` reader in the corpus is `gSetActorMode.c:99` (`obj->unk80 = obj->unk108`) on
  the scripted-actor struct `Unk2E2BC`, reached from `gTickActor`/`gProcessActorCommandQueue`,
  not the linked-prop tick; `gInitHoverEnemy.c:225` writes a `u16 unk108` on the hover struct.
- **Queue binding.** Port: `BindCommandQueue` is called only at `LinkedPropPlacement.cs:252`
  (`StepMessage6`); `EnemyEntities.cs:237` defines it. `CsacUnitSpawner.cs` `StepRetailMover`
  turret (`:433-455`), hover (`:466-480`) and rail (`:482-503`) paths never bind
  `_attackOwner.Queue` to `unit.CommandQueue`; `EnemyAttackScheduler.cs:169-170` reads
  `owner.Queue`. C: `func_8005FFB8` walks the entity's own `+0x0C` slots
  (`gStepAttackScheduler.c:165-167`). The recorded shipped-send audits cover opcodes
  `0x29..0x2D` only; a `0x1E..0x26` send audit for these receivers is not recorded.
- **Turret animation (Latent).** C: `gUpdatePropTick.c:293-296` — `done:` runs
  `gAdvanceAnimTrack(self, self->anim, dt, 0)` and `gSetModelFrame` whenever `self->model->anim`,
  including under flag `0x04` (`:173 goto done`). Port: `LinkedTurretPlacement.cs:384-386`
  records the gap; `Tick:421-423` returns early on flag 4 and has no animation step; the
  `StepRetailMover` turret path passes no `Animation`. The kind-6/Cact twin runs it
  (`LinkedPropPlacement.StepMessage6`).
- **Frame-0 vertex.** C: `gUpdatePropTick.c:178` (spin) and `:288` (steering) transform
  `&self->model->frames->frame[self->frame]`. Port: `LinkedPropPlacement.cs:200` seeds
  `_frameX/_frameY/_frameZ` from `FrameBounds[0]`, used at `:320`/`:375`;
  `LinkedTurretPlacement.cs:279` seeds them, used at `:432`/`:506`. Reachable for animating
  props that spin or steer (123 census: M4A1 type-8 162 swings 0..11, M3A type-6 211/213/214
  swing 0..9, LAX1/LAX2 type-6 swing 0..1).
- **Radius.** C: `gUpdatePropTick.c:206` —
  `gVectorLength3D(delta) - (target->radius + self->radius) < (self->range << 4)`. Port:
  `LinkedTurretPlacement.cs:416`/`:469` carry no `obj +0x68` radius for the prop or its
  candidates. Reachable for searching props (M4A1 group-32 396/421, mode 1 / kind 1).

## Task

Port each gap faithfully, mapping new/changed code to the original symbol and address in an
English comment, preserving integer widths, signedness, rounding and call order:

- Spawn the type-11 base as a live entity for kinds 8/33/36 with the `+0xB4` back-link and the
  message-4/9/11/14 flag/health sync, and make it targetable/hittable as retail is; keep the
  delivered slope branch (todo 231) and the kind-33 second child (todo 235).
- Append the parent after its children so ids and `D_8009FA40` order match
  `gSpawnQueuedEntity`; coordinate with the delivered archive-order walk (todo 244, commit
  7ca6542) without duplicating it.
- Remove the part-1 fallback to match the unchecked `gTransformPartVertex` index (or document
  the retail behaviour for an out-of-range index from the C before changing it).
- Bind `_attackOwner.Queue` to `CommandQueue` on the Csac type-8 turret and mobile type paths
  so `func_8005FFB8` consumes the entity's own `+0x0C` slots; decode whether any shipped
  `0x1E..0x26` send reaches those receivers and record the result.
- Add the `:293-296` animation step to the type-8 Csac turret tick, including under flag
  `0x04`; re-transform the current animation frame in the spin and steering blocks; carry the
  `obj +0x68` radius into the `:206` limit.
- For kind 30, carry the four `+0x108` references from the def's aRSL list, or record from the
  C that no reader consumes them and leave them uncarried with that evidence.

## Acceptance

- Each reachable gap has a regression through the production path (`LevelScene.AdvanceSoloFrame`
  and the real loader/spawner), shown red with the fix removed or mutated and green after
  restore + rebuild; shipped records are used where they reach the gap, synthetic cases identified.
- The base-entity change proves the child message traffic and targetability; the order change
  proves ids/list order against the archive; the queue-binding change proves an attack opcode
  consumed on a Csac turret/mobile unit.
- Latent items (kind-30 references, turret animation) record the search/condition that decides
  reachability instead of inventing a shipped case.
- No existing assertion is weakened; the full retail Assets suite (and Gpu if rendering is
  touched) stays green with no skips.

## Open

Verified delivered or resolved on base `1873c7a` (dropped from the carry, recorded so the
knowledge survives the deletion of 77):

- Kind-33 second child: delivered by todo 235 (`286bca6`); `CactLinkedPropChildEntity` is
  spawned and registered (`CactLinkedPropLoader.cs:247-249`, `:382`).
- Kind-36 capture fields (`+0xF6..+0xFE` from `st+0x48`) and the `gTryCaptureObjective`
  (`func_8002D1A0`) message-10 path: delivered by `CaptureObjective.cs` (`EntityType = 0x24`
  `:133`, `FromRecord:241-262` reads `st+0x48..0x4E`, `TryCapture:316`, message-10 contract
  `:123`), wired in `LevelScene.EnableObjectives:569-572` and the Csac post-spawn hook
  `:845-858`. The 77 claim "not ported; no shipped mission carries type 36" is stale: shipped
  PA CONFT type-0x24 outposts are capturable (todo 250 playtest). **Latent residual:** a
  *Cact*-container kind-36 record would load as a `CactLinkedPropEntity` without capture fields
  (`CactLinkedPropLoader.EntityTypes:208` includes 36) and also spawn a `CaptureObjective` from
  the same record list; no shipped Cact type 36 exists (77 census).
- Spin block (flag 2): delivered by todo 232 (`a689e07`); present in both linked ticks.
- Type-11 base slope branch (tACT +0x44 bit 0): delivered by todo 231 (`fd5f73c`).
- Entry pass of `func_8004CECC` and the tag/group/team pair: delivered by todo 229 (`011833a`).
