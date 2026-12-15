## Status

Items 1 and 2 of the carry below are delivered on `task/1217-251` on top of `dd437d7` (see
"Third delivery" and "Fourth delivery" under Implementation): the Csac type-8 unit's type-11 base
is a live world entity, an animated base model is ticked instead of refused, the
`LevelSceneRasterGoldenTests` UV-seed census derives its 19 entries per family from the C, and the
dead `ShotHitsLinkedTurretBase` helper is gone. What stays open is outside the Csac path and named
in `## Still open`: the two Cact-side refusals and the untested drone radius producer.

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

## Implementation

Delivered on `task/1216-251` from base `641a717` (items 3, 5, 6, 7; item 4 settled as a
negative). Items 1, 2 and 8 remain open; see below.

- **Item 7 — current animation frame (delivered).** `gUpdatePropTick.c:178` (spin) and `:288`
  (steering) transform `&self->model->frames->frame[self->frame]`, the frame the previous
  tick's `gSetModelFrame` (func_800175F8) committed to obj +0x70. Both ticks now take the frame
  from `LinkedPropPlacement.FrameVertex(Model, animation.Frame)` instead of the frame-0 vertex
  cached at create; the `_frameX/_frameY/_frameZ` caches of both placements are gone (the spawn
  vertex of `gInitObjectFromDef.c:395-397` is still frame 0, computed from the local frame).
  Regression `LinkedPropTickResidualTests.ShippedM4A1Record162_AnimatingSteeringProp_TransformsTheCurrentFrameVertex`
  (shipped M4A1 Cact record 162, Cobj 50 with 12 3DBB frames; re-authored to the search flags
  because its shipped fixed-target descriptor acquires nothing headless). Mutation
  `FrameVertex` -> frame 0: red (`expected z=1248944, actual 1248960`), restored byte-identical
  (`sha256sum -c OK`) and green. Reachability census (my run): the shipped animating linked
  props are M3A 211/213/214 (u40 0x00, no spin/steer), M4A1 162 (u40 0x23, steers) and the
  LAX1/LAX2 type-6 family (model 56/48, u40 0x03, but both 3DBB frames carry the same vertex
  `0,204,34`, so they cannot show the divergence). No shipped animating prop spins.
- **Item 6 — the `done:` animation step (delivered, latent in shipped data).**
  `gUpdatePropTick.c:293-296` runs `gAdvanceAnimTrack(self, self->anim, dt, 0)` +
  `gSetModelFrame` on the single exit label, flag `0x04` included (`:173 goto done`).
  `LinkedTurretPlacement.StepAnimation` now runs on all three exits of `Tick` (flag 4, spin,
  idle/steering tail) and `CsacUnitSpawner.StepRetailMover` passes the unit's own track
  (obj +0xC8, created from the gun model = record.Model()). Regression
  `ConftType8Gun_AnimatedGunTrack_AdvancesEveryTickIncludingUnderFlag04`: the shipped CONFT
  gun Cobj 20 carries no clip table (`Assert.Empty(...AnimationClips)`), so record 18 is
  re-authored with the animated Cobj 49 and spawned through `CsacSpawner.TrySpawn`; the track's
  `Elapsed` advances by dt on the normal path and again under flag 0x04. Mutation of
  `StepAnimation`: red (`Expected 8, Actual 0`), restored and green.
- **Item 5 — the entity's own `+0x0C` queue (delivered, latent in shipped data).**
  `gStepAttackScheduler.c:165-167` applies the commands of `arg2`, the entity block itself, so
  `SpawnedCsacUnit.SyncAttackOwner` now binds `_attackOwner.Queue` to the unit's
  `CommandQueue`; that covers the turret, hover and rail paths, which all step through
  `StepArmyAttack`. Regression
  `ConftType8Turret_AttackOpcodeSentToTheUnit_IsAppliedThroughItsOwnQueue` (shipped CONFT
  record 18, attack key 3): `(0x1E, 1)` and `(0x1E, 0)` drain the queue and clear/set the
  `0x100` gate of `80060238.c:172-174` (`gApplyAttackCommands`, `8005FFB8.c:88-94`). Mutation of
  the bind: red (`Expected 0, Actual 1` queued pair), restored and green.
  **Receiver census (my run, `MissionEntities.Parse` over the shipped MIS files).** The recorded
  send inventory (two independent decodes, see `LinkedTurretPlacement`'s type-8 note) finds
  exactly two shipped sends whose opcode operand is in `0x1E..0x26`: M4A1 script `0x21a`
  (tag 421, op `0x1E`) and `0x577` (group 32, op `0x2D` then `0x1E`). Both receivers are
  non-turret records: in M4A1 tag 421 is Cact record 421 (type 6, group 32) and group 32 is
  Cact 396 (type 6), Cact 421 (type 6) and Csac 399 (type 20); M3B has no group-32 or id-421
  attack record and no type-8 record; CONFT has neither id 421 nor a group-32 record. So no
  shipped `0x1E..0x26` send reaches a type-8 turret or a type 5/9/28 mobile unit: the bind is
  required for edited missions only, and the proof above uses the production send path on a
  shipped receiver.
- **Item 3 — part-1 index (delivered as a labelled deviation).** `gTransformPartVertex.c:86`
  indexes `model->parts[part]` (byte `part` of the 4DGI word at model +0x30) with no bounds
  check, so an out-of-range part-1 index makes retail transform an undefined vertex out of
  adjacent memory - not the part-0 vertex the port substituted. `LinkedPropPlacement.Create`
  now refuses such a record instead of placing the kind-33 child on a defined vertex retail
  never uses; the refusal is marked "Deviation" in code. Regression
  `Kind33Record_WithOutOfRangePart1Index_IsRejectedInsteadOfFallingBackToPart0` (shipped M1A1
  record 128, base model doctored only in its part-1 byte, control run with the shipped
  model). Mutation restoring the fallback: red (the record loaded with its child), restored and
  green.
- **Item 4 — kind-30 `+0x108` references (settled negative, nothing carried).** Writers:
  `gInitObjectFromDef.c:342,351` (`obj->unk108[0..3]`, scripted-actor kind `0x1E` = 30).
  Readers in the whole decompiled corpus: `gSetActorMode.c:99` (`obj->unk80 = obj->unk108`, the
  single-word actor view reached from `gTickActor`/`gProcessActorCommandQueue`) and, on another
  struct, `gInitHoverEnemy.c:225` (a `u16 unk108` of the hover record). No reader consumes the
  linked-prop's four words, so `gUpdatePropTick` never observes them and the port leaves them
  uncarried. This is a negative result, not a missing port.

### Second delivery (`9fb6533` and the item-8 commit)

Delivered on `task/1216-251` on top of `5439bbd`, so items 1, 2 and 8 are closed.

- **Item 1 — the type-11 base is a live entity.** `LinkedPropBaseEntity` (`CactLinkedPropLoader.cs`)
  is the port of `obj +0x104`: `gSpawnQueuedEntity` with the `gHandleType11EntityMessages` handler
  (`gInitObjectFromDef.c:297`), its own runtime id and list membership, its own model instance over
  the placement's `BasePose` (so its own `+0x68` radius and pair collisions), the `+0xB4` back-link
  (`:298`), `(flags | 0x11) & 0xFFEFDEF7` (`gInitType11Entity.c:141`) plus `0x200000 | 0x800000`
  (`:299-300`, the parent keeps `0x800000` at `:301`), and `tACT +0x40` bit `0x40` zeroing the
  `+0x20` slot the parent's message-2 arms set (`:289-292`) along with the cleared `+0x21` (`:294`).
  Message traffic follows `8002DEA8`: message 6 counts the frame tick (`:91-96`, the animation step
  stays latent, see below), message 10 answers `child != data` with the `child->unk100 == data`
  override (`:70-78`, which also answers 0 for a null payload when the prop is not kind 33),
  message 9 returns 0 while the back-link is set (`:79-83`), messages 11/14 run the parent's
  `gHandleLinkedPropEntity` (`:84-90`) and every other message reaches `gEntityBaseHandler`. The
  parent's own messages 9/11/14 mirror bit `0x2000000` and `unk1C` onto **both** child slots,
  `+0x104` then `+0x100` (`gHandleLinkedPropEntity.c:150-169`), and message 4 sets bit 8 on both
  (`:171-177`); `CactLinkedPropEntity.BaseEntity` and the kind-33 child's `LinkedBase`
  (`:316`) expose the slot.
  The base takes part in the projectile pair loop as its own entity, so a shot that reaches it
  sends message 11 into its handler and the damage lands on the prop, exactly like retail's
  `gSpawnQueuedEntity` member. The view draws it as an entity in the `CactLinkedPropPrimitives`
  pass (`LevelScene.cs`, at its own placement and `ModelUvOffset`) instead of from the parent's
  pose; `LevelSceneShotCollision.ShotHitsLinkedTurretBase` still stands for the **Csac** type-8
  unit, whose base remains a pose (see the residuals).
  Regression `ShippedM1A1Record32_Type11BaseIsItsOwnEntity_TakesMessageTrafficAndForwardsHits`
  (shipped M1A1 record 32, kind 8, base Cobj 18, flags 0x40, health 150): the flag pair, the
  back-link, the message-6 count, a real projectile contact through
  `LevelScene.DeliverShotContact` that drops the prop to 125 and mirrors it onto the base, the
  swallowed message 9 and message 4's bit 8. Mutations: dropping the base spawn red
  (`Expected 1, Actual 0`), the `11/14` forward removed red (`Expected 125, Actual 150`), the
  `+0x104` mirror removed red (`Expected 125, Actual 150`); all restored byte-identically
  (`sha256sum -c`).
- **Item 2 — the parent is appended after its children.** `EntityWorld.SpawnBeforeAppend`
  (`EntityLifecycle.cs`) models `8004D444.c:57-59`: the parent takes `++gEntityIdCounter` first,
  the callback runs the message-2 init, and the append happens last.
  `CactLinkedPropLoader.SpawnRecord` now runs the parent's map occupancy, the base spawn
  (`gInitObjectFromDef.c:297`), the kind-33 child (`:312`) and only then the parent's tail
  (`:393-402`) inside that callback, so ids run parent N, base N+1, child N+2 and `D_8009FA40`
  holds base, child, parent. Regressions: `ShippedM1A1Record128_Kind33Family_IdsAndListOrderFollowSpawnQueuedEntity`
  pins ids 52/53/54 and the three list positions (record 129's family at 55/56/57), and the
  rewritten `CactArchiveOrderTests` derive the ids of every family from the shipped record kinds
  (`AssertFamilyIds`) instead of pinning a consecutive prop range; their baselines keep the record
  ids, kinds and placements and only lose the old id column, and the M1A1 baseline now lists the
  child before its parent. Mutation: registering the parent first (the former order) red in five
  tests (`Expected 52, Actual 30` and the list mismatch), restored and green.
- **Item 8 — the `obj +0x68` radii in the `:206` limit.** `EnemyEntity.Radius68` carries the
  candidate's word; `LinkedPropPlacement.SyncAttackOwner` (props, both the Cact and the Csac
  linked prop), `CsacUnitSpawner.SyncAttackOwner` (units), `LevelSceneArmy.SyncArmyPlayerTarget`
  (`PlayerTarget.Radius`) and `SyncArmySkyCaptainCandidate` (`PairCoord.Radius`) publish it. Both
  ticks now compare `gVectorLength3D(delta) - (target->radius + self->radius)` against
  `range << 4`, `self->radius` being the same block's word (`ctx.Radius68`), as in the C where the
  seeker and the actor are one entity block. Regressions
  `ShippedM4A1Record162_SearchTargetJustPastRange_StaysAimedThroughBothRadiusWords` (Cact tick) and
  `ConftType8Turret_SearchTargetJustPastRange_StaysAimedThroughBothRadiusWords` (Csac twin): the
  target is acquired inside `range << 4`, then stands at `range << 4 + max(radius) + min(radius)/2`,
  where only the sum of both words keeps the pair aimed; the 1500-tick search window is reloaded
  first so no re-acquisition can fire. Mutations, each red in its own test and green after restore:
  the Cact subtraction removed, the Csac subtraction removed, the player view's `Radius68` dropped
  (both tests), the prop owner's `Radius68` zeroed (M4A1 test), the unit owner's zeroed (CONFT
  test).

### Third delivery (this commit, `task/1217-251`)

Closes items 1 and 2 of the carry for the **Csac** type-8 path. The Cact path keeps its own
refusals (see "Still open").

- **Item 1 — the Csac type-8 unit's base is a live entity.** `CsacLinkedBaseEntity`
  (`LinkedTurretPlacement.cs`) is the Csac twin of `LinkedPropBaseEntity`: the
  <code>gSpawnQueuedEntity</code> member retail spawns at <code>obj +0x104</code>
  (<code>gInitObjectFromDef.c:280-301</code>) with the <code>gHandleType11EntityMessages</code>
  handler. <code>CsacUnitSpawner.TrySpawn</code> builds it from the placement's base model and pose
  and spawns it through <code>EntityWorld.SpawnBeforeAppend</code>, so the unit takes id N, the base
  N+1 and <code>D_8009FA40</code> holds the base before its unit
  (<code>8004D4F8.c:54-59</code>, the Csac twin of <code>8004D444.c:57-59</code>); the base carries
  the <code>0x200000 | 0x800000</code> pair and <code>(flags | 0x11) &amp; 0xFFEFDEF7</code>
  (<code>gInitObjectFromDef.c:299-300</code>, <code>gInitType11Entity.c:141</code>), the unit the
  parent write of <code>:301</code>. Its <code>+0x94..+0x9C</code> stay zero because the spawn's def
  passes a zero offset word (<code>:286</code>, asm <code>0x8002C620</code>), so the base runs no
  script of its own (<code>gInitEntityBase.c:108-114</code>) - the assertion
  <code>TurretLifecycleTests.LethalProjectileHitRunsTheGunRetireScriptOnceAndNoScriptForTheShell</code>
  depends on. Messages: 6 counts and ticks (<code>8002DEA8.c:91-96</code>), 10 answers the
  <code>:70-78</code> identity test, 9 is swallowed while the <code>+0xB4</code> link is set
  (<code>:79-83</code>), 11/14 forward to the unit (<code>:84-90</code>). The unit mirrors its
  damaged bit and health onto the base on 9/11/14 and sets bit 8 on it on message 4
  (<code>gHandleLinkedPropEntity.c:150-177</code>), which is how a base whose mirrored health went
  negative is retired by the frame sweep. The view draws it from its own entity and matrix at its
  own frame (<code>LevelScene.cs</code>, <code>CactLinkedPropPrimitives</code> pass unchanged), and
  <code>LevelSceneShotCollision.ShotHitsLinkedTurretBase</code> is no longer consulted: the base
  answers the projectile pair itself.
  Regression <code>ConftType8Turret_Type11BaseIsItsOwnWorldMember_TakesMessageTrafficAndForwardsHits</code>
  (shipped CONFT record 21, gun Cobj 20 over base Cobj 21, health 500): the flag words, the
  back-link, the <code>+0xB4</code>-less script slots, ids N/N+1 and the list order, the message-6
  count, a real projectile contact through <code>LevelScene.DeliverShotContact</code> that drops the
  unit to 475 and mirrors it onto the base, the swallowed message 9 and message 4's bit 8.
  Mutations, each red and restored byte-identically (<code>sha256sum -c</code>): the base spawn
  dropped (<code>Assert.IsType</code> null in both new tests), the 11/14 forward removed
  (<code>Expected 475, Actual 500</code>), the 9/11/14 mirror removed
  (<code>Expected 475, Actual 500</code>), the parent appended first instead of last (the list
  position assertion failed on <code>CactType11Entity</code> vs <code>CsacLinkedBaseEntity</code>).
- **Item 2 — an animated base model is ticked, not refused (Csac path).**
  <code>gInitType11Entity.c:181-183</code> starts the base's own track from its model's clip table
  and message 6 advances it, so <code>LinkedTurretPlacement.Create</code> no longer rejects a base
  model that carries clips and <code>CsacLinkedBaseEntity.StepAnimation</code> runs
  <code>gAdvanceAnimTrack</code> + <code>gSetModelFrame</code> on the tick's delta
  (<code>8002DEA8.c:91-96</code>). No shipped Csac type-8 record has an animated base
  (<code>record.Model(1)</code> is Cobj 21 in every CONFT type-8 record and carries no clips).
  Regression <code>ConftType8Turret_AnimatedBaseModel_RunsItsOwnAnimationStepOnMessage6</code>:
  shipped record 21 re-authored with base Cobj 49 (eleven frames, one clip) and spawned through
  <code>CsacSpawner.TrySpawn</code>; the base's own <code>Elapsed</code> advances by the frame's
  delta. Mutations: the step removed (<code>Expected 8, Actual 0</code>), the create refusal
  restored (<code>LinkedTurret</code> null), both restored and green.

### Fourth delivery (this commit, `task/1217-251`)

Closes the census item and the dead helper the third delivery left for the coordinator.

- **The UV-seed census derives 19 entities per family.**
  `LevelSceneRasterGoldenTests.TheOvpmpFrame120DigestDeltaIsTheUvOffsetSpawnSeedOfTheLiveCsacUnitsAlone`
  now asserts 19 non-zero `ModelUvOffset` entities: eight type-8 units at `0x1800`, eight type-11
  bases at `0x1800` (`gInitObjectFromDef.c:280-301`, one base per type-8 record at `:297`, seeded
  from the same tACT block at `:285` through `gInitEntityBase.c:116-117`), one type-5 at `0x4C00`
  (id 77) and two type-9s at `0x4C00`; `gGetEntityHandlerForType.c:72-73` routes the base's
  dispatch type 11. Measured entity list: type11/type8 pairs for ids 18, 19, 20, 21, 22, 25, 36
  and 38, type 5 id 77 and two type-9 members of id 33. All five digests are unchanged (frame 0
  and frame 120 in both projections, plus the unseeded frame) and the zeroing delta is still 5850
  orbit / 2721 chase. The per-entity loop attributes each pixel to one entity and asserts that the
  only two that ever share one are a type-8 unit and the type-11 base of the same record: `:295-296`
  copies the record's `+0x14` offset into the base's spawn word, so the pair stands at one spot and
  a seeded texel that samples an empty one uncovers the surface underneath - three pixels in the
  orbit projection, none in the chase projection. Mutations, each restored byte-identically
  (`sha256sum -c`): the census expectation back to 11 red in both theory cases
  (`Expected: 11, Actual: 19`) and the type-11 family line at 7 red in both
  (`Expected: 7, Actual: 8`); green afterwards with `LevelSceneRasterGoldenTests` 39/39, the full
  retail Assets suite 5165 passed / 0 failed / 0 skipped and the Gpu suite 144 / 0 / 0, all exit 0.
- **`ShotHitsLinkedTurretBase` deleted.** `git grep` over `src/`, `tests/` and `docs/` left only its
  definition and one comment in `TurretDamageTests`; the Csac base answers the projectile pair as
  its own `D_8009FA40` member since the third delivery, so the pose stand-in in
  `LevelSceneShotCollision.cs` is gone (the `FutureCop.Assets` using stays, `Gte.Mat` is in that
  namespace). `TurretDamageTests` keeps its geometry and its comment now names the live base
  entity.

### Still open

- **The Cact path keeps both refusals.** `LinkedPropPlacement.Create` still rejects a kinds
  8/33/36 base model that carries a clip table and `LinkedPropBaseEntity`
  (`CactLinkedPropLoader.cs`) still has no message-6 animation step, so retail's
  `gAdvanceAnimTrack`/`gSetModelFrame` (`8002DEA8.c:91-96`) stays latent on that path. Both files
  sit outside this task's allowed paths; the Csac twin above is the reference. Latent either way:
  no shipped Cact kind-8/33/36 base model carries a clip table (the `CactArchiveOrderTests` counts
  agree with the record census of M1A1, M2C, M3B, OV and LAX1).
- **The drone candidate's radius is published but untested.** `SyncArmySkyCaptainCandidate` fills
  `Radius68` from `PairCoord.Radius`; no test drives a searching prop or turret against the drone
  (the two item-8 regressions use the walker), so that producer is covered by construction only.
