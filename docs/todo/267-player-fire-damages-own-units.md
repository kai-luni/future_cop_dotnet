## Problem
Kai's window playtest at delivery head `6215228b795f6e613273c07262364393ac88aac4` (package 1215):
the player can destroy their own Csac tanks and their own turrets with their own fire. Reported
2026-12-14 as a follow-up todo for the next package. The observation is not yet pinned to a
mission, a weapon slot or a target record, and the retail rule that prevents own damage has not
been located in the C yet.

## Evidence
- **Report.** Personal playtest of PR #71 at `6215228b795f6e613273c07262364393ac88aac4`: own tanks
  and own turrets go down under the player's own shots. First task is to capture mission, player
  slot, weapon slot and the target record of a reproduction.
- **Port, direct-hit path today.** The scene collision step delivers message 11 in pairs
  (`LevelScene.cs:3468-3469`); the base handler routes message 11 and 14 to
  `EntityLifecycle.ApplyBaseDamage` (`EntityLifecycle.cs:238`, `:249-280`), which subtracts the
  amount and never tests a team or owner. The player's source word is the player actor id ORed
  with `0x8000` (`LevelScene.cs:596-598`), so a hit from the player is indistinguishable from an
  enemy hit inside the damage routine itself.
- **Port, proximity paths today.** Both proximity loops already skip the owner's team
  (`LevelWeapons.cs:645`, comment `:308` in `gUpdateDomeFieldEffect.c` where the dome loop compares
  `cand->unk18` against `self->unk04->unk18`; `LevelWeapons.cs:1048`, comment `:170-176` in
  `gStepProjectileMotion.c`, comparison at `:182`), via
  `EntityCommandDispatch.TeamOf(candidate) == OwnerTeam`.
- **Working hypothesis, not established.** Those two loops being team-filtered and the
  `ApplyBaseDamage` routine having no team test is consistent with the report, but it does not
  prove which path delivered the damage Kai saw: the direct-hit causation is still unverified.
  **Answered below (see "Traced path"):** the direct-hit pair is the path, and the C has no
  own-team gate on it, so the port is retail-faithful and no filter is ported.
- **C, checked and clean of a team test.** `gApplyEntityBaseDamage.c` has no team gate;
  `gTestEntityPairCollision.c:91-100` delivers callback 11 only when `gTestPartPairHit` returns a
  nonzero part-hit, so a pair merely passing the flag test does not deliver damage;
  `gStepProjectileMotion.c:182` skips `o->unk18 == s1` only in the kind-15 proximity loop
  (`s1` is the owner's team byte set at `:170-176`, `0xFF` without an owner). No own-team filter
  for a direct projectile hit was found in these three files. Candidates to check next: the
  collision-class masks of the cell lists that feed `gProcessCellCollisionPairs`, the direct-shot
  projectile's own contact handler (`gHandleDirectShotProjectile.c`,
  `gHandleProjectileMessage.c`, `gHandleProjectileMsg.c`), the message-11 arm of the Csac/type-8
  and type-11 families, and the player's own collision bookkeeping
  (`gApplyPlayerCollisionImpulse.c`).

## Task
1. Reproduce in the port against retail data and pin the retail rule: which C function keeps own
   fire off own tanks, turrets and captured emplacements, and how it is expressed (team byte
   `+0x18`, collision-class mask, per-family message-11 arm, or a projectile contact filter).
2. Port exactly that rule on the production path found in step 1, leaving enemy fire, self-damage
   and the proximity loops unchanged.
3. Add a regression over retail records with an own unit and an enemy unit on the same shot path,
   plus the mutation proof.

## Acceptance
- Own Csac tank, own turret and own captured emplacement take no damage from the player's bullets
  or rockets, in the window and in the producing test; enemy units keep the exact damage they take
  today (no golden changes).
- The rule implemented is the one found in the C, cited by `file:line`, with no other behaviour
  change.
- Removing the ported filter turns the new test red; restoring the file byte-identically and
  rebuilding returns the full retail suite green.

## Traced path (step 1, resolved)

The report is a direct-hit pair, and **no C function keeps own fire off own units**. The chain,
every link read in `src/game`:

1. **Broadphase is team-blind.** `gBuildSingleViewObjectGrid.c:97-163` walks all of `D_800A8F90`,
   skipping only a non-positive id (`:99`) and flag 4 (`:136`); the cell map and the coverage mask
   are per-view, not per-team (`gUpdateViewCollisionGrid.c:51-91`).
2. **The only pair gate is a per-object callback.** `gProcessCellCollisionPairs.c:49-55` requires
   combined flags `0x2200` and asks `a->callback(10, a, b, 0)` / `b->callback(10, b, a, 0)` only for
   objects whose own flag word carries `0x800000`. A Csac type-8 unit and its type-11 base carry it
   (`gInitObjectFromDef.c:300-301`), a direct-shot projectile carries it too
   (`gProjectileInit.c:239`, `| 0x800002`).
3. **That message is an identity question, not a team test.** The type-8 unit answers "is the
   payload my base / my `+0x100` child" (`gHandleLinkedPropEntity.c:141-149`), the type-11 base
   answers "is the payload my `+0xB4` unit or that unit's `+0x100` child"
   (`gHandleType11EntityMessages.c:70-78`), and the direct-shot projectile only vetoes its shooter,
   its shooter's carrier and a same-firing-team type-2 projectile
   (`gHandleDirectShotProjectile.c:127-143`; `+0x18` of a projectile is the *firing* entity's team
   byte, copied by `gInitEntityBase.c:119` from `args.unk1C`, `gSpawnDirectShot.c:76`). None of
   these compares the victim's team byte with the shooter's.
4. **The pair test delivers message 11 unconditionally.** `gTestEntityPairCollision.c:75` runs the
   part test whenever the combined flags carry `0x200` (the player's weapon flags always do:
   `gWeaponFireDispatch.c:178-179` sets `0x201`), and `:96-100` sends callback 11 to *both* sides
   as soon as `gTestPartPairHit` reports a hit. No team word is read anywhere in the function.
5. **The damage routine has no team gate.** `gApplyEntityBaseDamage.c:86-88` tests flag `0x80` only,
   `:95-96` takes the amount from the other body's `+0x1A` and the source from its `+0x14`, `:100-103`
   subtracts. The message-11 arms above all reach it (type 8 through
   `gHandleLinkedPropEntity.c:150-153`, type 11 through `gHandleType11EntityMessages.c:84-90`).
6. **Complete census of the team byte `+0x18`.** Every comparison in the tree is one of: AI target
   search (`gConsiderType26Target.c:79`, `gFindNearestOpposingEntity.c:67`,
   `gFindTargetEntity.c:131,192`), the capture guard (`gTryCaptureObjective.c:138`), the team
   command sender (`gSendCommandByTeam.c:43`), the kind-15 proximity blast
   (`gStepProjectileMotion.c:170-182`), the dome field (`gUpdateDomeFieldEffect.c:308`) and the
   kind-0x57 sphere blast (`gTraceWeaponSphereRays.c:101-104`). The last three are area passes and
   are already ported with an own-team skip; the direct-hit pair and the radial blast
   (`gApplyRadialContactDamage.c:191-196` rejects only `0x200080`) have none.
7. **Rejected as the reported path:** `gHandleType26Entity.c:170-171` answers message 11 with
   `unk163` instead of the base handler, i.e. a type-26 actor takes no pair damage at all - class
   wide, not team specific, and no shipped PA `Csac` record is type 26 (the CONFT `Csac` section
   carries dispatch types 8, 9, 11 and 16 only, see the census in the reproduction). The
   projectile-side files `gHandleProjectileMessage.c:62-99` and `gHandleProjectileMsg.c:111-197`
   (message 4/10/7-11 arms) and `gApplyPlayerCollisionImpulse.c` (knock-back integrator) contain no
   team test either.

## Reproduction (step 1, measured)

`PA/CONFT.MIS`, P1, weapon slot 0 (registry id `0x00`, the primary gun), Csac type-8 record 26
(team 1, the player's side) and record 18 (team 2) - the two shipped tanks of that map. Both hold
500 health, both carry `0x800000` and a type-11 base. The map's 41 `Csac` slots are dispatch types
8 (linked tanks/turrets, teams 1 and 2, 500 health), 9 (flyers, 150), 11 (bases) and 16 (pickup
props, team 0) - no type 26. Walker 0xE000 south of the target, angle 0,
fire button held: the first contact takes the unit 500 -> 475 (25 damage) for the own unit and for
the enemy unit alike, on the same frame, and the type-11 base mirrors 475
(`gHandleLinkedPropEntity.c:150-169`). The own unit is destructible by the player exactly like the
enemy one. Pinned by `tests/FutureCop.Assets.Tests/PlayerFireOwnTeamTests.cs`
(`OwnAndEnemyCsacUnitsTakeTheSameDamageFromThePlayersPrimarySlot`).

## Status

Open by decision, not by omission. Step 1 is delivered (path pinned, C cited, reproduction
measured); step 2 is **not** delivered because the rule it would port does not exist: retail
damages the player's own Csac tanks, turrets and captured emplacements with the player's own fire,
and the port already reproduces that path and amount. Adding a team filter would invent a mechanic
and would silently change `ApplyBaseDamage`/`DeliverShotContact` beyond the C. Acceptance bullet 1
is therefore unattainable as written; bullets 2 and 3 are moot.

Mutation proof (inverse, because there is no filter to remove): a hypothetical
`EntityCommandDispatch.TeamOf(entity) == 1` skip inserted in `LevelScene.DeliverShotContact`
(`src/FutureCop.View/LevelScene.cs`) turns the new test red (`Assert.NotEqual() Failure: Expected
Not 500 / Actual 500`, 1 failed / 0 passed); the file was restored byte-identically
(sha256 `13bc87cb239cc5ffacf7ca69cf19a58925374370ef5ad0252e832aad92a96ea6` before and after),
rebuilt, and the suites are green again: full retail Assets 5190 passed / 0 failed / 0 skipped
(5189 without the new file, i.e. the coordinator's declared 5163 is stale for this base), Gpu
144 / 0 / 0, exit 0 both. That mutation also proves the test reaches the production delivery, not a
stand-in.

## Open

- The decision on record: keep retail fidelity (current state) or deviate on purpose and make own
  units immune. A deviation would need a product decision, a `DeliverShotContact` team skip and a
  re-baselined `PlayerFireOwnTeamTests`; it is not a parity fix.
- Own captured emplacements have the same shape but were not pinned by a test: the objective
  (`CaptureObjective`, type 0x24) reaches `gEntityBaseHandler` through
  `gHandleLinkedPropEntity.c:150-153` like the unit, so the answer is the same by the same lines;
  only the unit case is measured.
- `gHandleType26Entity.c:170-171` (message 11 answers `unk163`, no damage) is a real port gap for
  hypothetical type-26 units, but no shipped PA record uses it, and it is class-wide rather than
  team-based - out of this todo's scope.
- The rocket blast was traced by reading (`gApplyRadialContactDamage.c:191-196` plus the message-4
  arm of `gHandleDirectShotProjectile.c:163-174`) but not measured; the bullet case above is the
  measured one.
