## Problem

Five of the fifteen shipped player weapons do nothing when fired: no projectile, no
effect, and no ammo is spent. The port rejects their action bytes as "not ported", so a
loadout containing them is dead weight the player cannot distinguish from a miss.

## Evidence

- Shipped data (all 5 PA missions): ids `0x05`, `0x12`, `0x22`, `0x23`, `0x24` carry
  actions `0x0D`, `0x11`, `0x05`, `0x0F`, `0x09` respectively (CONFT records `0x17BD70`,
  `0x17BF38`, `0x17C490`, `0x17C574`, `0x17C658`).
- Retail routes those actions in `gWeaponFireDispatch.c`: `0x05` static at `:256`, `0x09`
  jitter lob at `:241`, `0x0D` `gWeaponEffectUpdate` (`func_8005D690`) at `:276`, `0x0F`
  `gWriteCellEventValue` at `:267`, `0x11` `gAttachPartEffect` (`func_8005CBCC`) at `:271`.
- Port: `src/FutureCop.View/LevelWeapons.cs:248-254` builds the fly list from actions
  `1/2/3/0x12/0x13/0x15/4/0x14`, routes beams earlier (`:302`) and otherwise returns `0`;
  `SpendAmmo` only runs at `:291` on the projectile path.
- Side effect found while verifying: the fire sound event is queued at `:242-243` before
  that return, so a rejected weapon clicks, spawns nothing and keeps its ammo. The comment
  at `:246` claims retail spends ammo either way, which the code does not do.

## Task

1. For each of the five actions, port the retail branch or decide explicitly that it is
   inert in Precinct Assault - and record the decision in the code comment.
2. Make the ammo and sound behaviour of a rejected action consistent with that decision
   instead of the current mixed state.

## Parity audit

- **.NET vs PS1 — five actions dispatch now; downstream parity is partial.** `LevelWeapons.cs:316-397` covers the dispatch and ammo rules omitted in the original report. The dome upkeep/contact loop (`gUpdateDomeFieldEffect`), kind-15 proximity checks (`gStepProjectileMotion.c:166-208`) and effect-object/cell consumers for actions `0x11`/`0x0F` are not proved by dispatch tests.
- **Resolution.** Keep action dispatch. Trace actual loadout/equip routes and close one downstream family at a time: `0x05` static and `0x09` jittered lob motion/contact; `0x0D` dome; `0x0F` cell event; `0x11` attachment/callback. Reuse shared attachment rendering with Todo 105 without counting it as evidence for all five actions.
- **Reuse.** `leaf_render_harness.c:751` (`8005D690`) supplies dome allocation/toggle/timer cases; `shot-move.vectors` and `radial-blast.vectors` cover their named helpers, not the complete kind-15 lifecycle. Keep `PlayerLockAndWeaponActionTests.ShippedActionConsumesAmmoAndDispatches` as the entry-point guard.
- **New tests.** Drive each remaining real consumer from the shipped weapon in a production frame: proximity hit versus excluded target with single retirement blast; dome activation and contact/cleanup; cell event consumed; sprite follows and expires with its owner. Do not use a marker or ammo decrement alone as proof of the effect.

## Acceptance

- Each of the five shipped ids either produces its retail behaviour (projectile, effect,
  cell event) or is documented as inert with the ammo rule it follows.
- Regression test per action family through `LevelWeapons`; full retail suite green.

## Implementation

Two of the five families are closed on `task/t97`; the other three stay open with the exact
remaining gap under Open. Every new test drives the shipped id through
`LevelScene.AdvanceSoloFrame` (pad -> `LevelWeapons`), and each was shown red with its production
change removed.

### Family 0x05 / 0x09 - kind-15 motion and proximity contact (closed)

- `gStepProjectileMotion.c:166-208` is ported whole into `LevelWeapons.DetonateOnProximity`:
  owner-id drop (:165-167), the `+0xD2` gate (:168-169), the walk of D_800A8F90 with the id
  (:180), kind 0x0B (:181), team (:182) and `+0x24` bit 0 (:183) rejections, the 0xFFFF delta
  bound (:187-189), the combined-radius comparison (:190-195) and the contact record of :196-204
  (lifetime 0x12C, velocity `(0, -0x8000, 0)`, radius cleared, gravity 0x8000, spin cleared,
  control bits `(unkD0 & 0xFE) | 2`). The mover also keeps the C's motion gate: landing (:234)
  and contact (:203) both stop gravity, the ground snap and the ray (:208).
- The radius word is the spawner's `args.unk4A`: `gSpawnStaticProjectile.c:142` carries
  `obj+0x04` (def + 0x10, `0x0400` in CONFT) into `gInitKind15Projectile.c:133`, while
  `gSpawnJitterProjectile.c:173` writes zero. Action 0x09 is therefore inert for proximity by
  construction, and the code comment says so instead of leaving it ambiguous.
- `LevelScene.EnableFiring` wires `LevelWeapons.OwnerTeam` from the player record's `+0x18`
  (`_playerTeam`), the C's cached-owner team.
- Not ported: `gSpawnEntityPrimaryType(self)` (:204), i.e. the map-occupancy spawn of
  `func_8003BC0C` (`gSpawnEntityPrimaryType.c:50-59`). Because the impact node the C keeps alive
  for the 0x12C lifetime does not exist in the port, the shot ends at the contact point and its
  message-4 retirement blast (`gHandleProjectileMessage.c:89-90`) is the impact. The spin
  (`+0xD1`/`gBuildRotationMatrix`) is visual and unported.
- Tests (`Kind15ProximityTests`): `StaticLobDetonatesOnAProximityCandidateAndBlastsOnce` (id 0x22
  stops at the launch point, one blast, source word, no further movement),
  `JitterLobHasNoProximityStage` (id 0x24 flies through the same candidate), and
  `ProximitySkipsExcludedCandidates` / `ProximitySkipsTheFiringTeam` (each rejection keeps the
  untouched probe flight).
- Mutations: removing the contact call -> 2 red; removing the team gate -> 1 red; removing the
  kind-0x0B gate -> 1 red.

### Family 0x0D - dome upkeep and contact (closed)

- `gUpdateDomeFieldEffect` (`func_8005D8F4`) now runs in full for the owner block, from
  `LevelWeapons.UpdateDomeAmmo`: the damped spring of :208-213 toward the target radius
  (taken from the radius before the update, `v48`), the unarmed reset of :385-388, and the
  contact walk of :301-368 - id (:305), team (:308) and `0x01000084` (:311) rejections, the
  `+0x4E * 16` broad phase (:314-326), the narrow phase of :332-340, the `-0x10` radius kick
  (:345) and message 0xE with kind byte 8, the player's `+0x14` as source and the block's `+0x50`
  as damage for every candidate kind but 2, 7 and 0xF (:350-365, whose 1-in-8 0x12C draw is
  ported; the 1000-damage branch needs flag bit 2 and is not).
- `gWeaponEffectUpdate.c:89-92` now copies the firing half's parameters into the block: interval
  (def + 0x0A), target radius (def + 0x0E, `0x333` for the shipped id 0x05), contact limit
  (def + 0x10, raised to `low * 8 / 5` = `0x51E`) and base damage (def + 0x0C, `0x14`).
- Not ported, all visual or owner-facing: the 3x4 matrix copy, the twelve lobe arcs (:235-241,
  `gSpawnLobeArc`), the armed-lobe sprite of :370-376 and the owner-facing dot test of :327-331
  (it needs flag bit 2 of the owner slot).
- Tests (`DomeFieldContactTests`): `DomeFieldContactExpandsWithTheSpringAndDeliversTheBaseDamage`
  (a 0x5000 candidate is untouched on the armed frame and contacted only once the spring has
  expanded the field, then once per frame with the 0x14 damage word and the player source) and
  `DomeFieldContactSkipsRejectedCandidates` (broad phase, `0x84` flag, team byte).
- Mutations: removing the contact call -> 1 red; replacing the spring with a constant target
  radius -> 1 red.

## Open

- `ShippedActionConsumesAmmoAndDispatches` still guards the dispatch of all five ids (sound,
  ammo, kind-15 launch, dome toggle, cell-event column/kind/value, attached node
  column/kind/lifetime). It is an entry-point guard only, as the parity audit asked.
- Whether every one of the five is reachable from a loadout the player can actually equip is
  still unverified: the pad scripts that equip specific ids were not traced.
- **Family 0x0F (cell event, id 0x23) - open.** The port spawns the column through the row-1
  spawn table, writes the firing half's `def + 0x00` into the record's `+0x2E`
  (`gWriteCellEventValue.c:58-61`, `gSpawnObjectFromTable.c:347-349`) and shows the object as a
  viewer marker. Unported, and the reason the family is not closed: the `+0x2E` value is only
  ever read as the object's *event id* by `gHandleObjectEventMessages.c:70-84`
  (`func_8003C980`, message 9 -> `callback(14, handler, &event, 0)`), which needs the object's
  link record and message-9 firing, and the kind-0x5C object's own handler chain
  (`gHandleDomeMeshEffect.c:62-93` init, `gTickEffectNodes` stepping, whose `+0x2E` gate calls
  `func_8006D520` every fourth frame). The port has no per-object handler/link chain, so the
  written value currently reaches nothing but the spawn record.
- **Family 0x11 (attachment/callback, id 0x12) - open.** The port keeps one node per owner,
  clears bit 2 / sets bit 0 of the column's cell flags and spawns the object at the arm's part-0
  vertex with the node lifetime `0x96` refreshed by later shots (`gAttachPartEffect.c:205-206,
  222-223, 265-271`); that node is also only a viewer marker. Unported: the node's per-frame
  callback `gHandleBeamSweepEffect` (`func_8005CA04`, installed at
  `gAttachPartEffect.c:224-225`), whose `unk20->type == 0x57` branch ticks the target lifetime,
  sweeps segments and delivers hits along them (`gHandleBeamSweepEffect.c:93-123`,
  `gSweepBeamSegments`); the node payload words `+0x1C/+0x1E/+0x2B` from
  `arg5+0x00/+0x0E/+0x13` (:234-237); the `0x0C` flag block and the `&node->self` owner
  argument of `gSpawnTypeAtOwner` (:227-228); and the `D_800A22B0` sprite-pool render step.
  Note for the next run: the shipped column `0x64` resolves to kind `0x59`, so the callback's
  `0x57` branch is not taken for this weapon - the segment sweep has to be proved with a
  `0x57` column before it can be counted for id 0x12.
- Run of 2026-12-03: an independent expert confirmed the dispatch-level handling
  (all five actions consume ammo, queue the sound and take their branch) and that none of them
  is inert. This run closed the kind-15 proximity family (0x05/0x09) and the dome contact family
  (0x0D); the `0x0F` and `0x11` object/callback families above are the residue.
