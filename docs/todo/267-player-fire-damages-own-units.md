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

## Status (2026-12-18)

Re-verified at base `57aec567601781c6632155bc98def38c4e918e5c` (branch `task/1222-267v`,
package 1222), docs-only: no production or test file changed in the delivery commit. The
delivery cited below still stands at this base; the conclusion is unchanged - retail has no
own-team gate on the direct-hit path, so step 2 stays not delivered and only the product
decision in `## Open` remains.

- **Delivery confirmed.** Both test classes exist in `tests/FutureCop.Assets.Tests`:
  `PlayerFireOwnTeamTests.cs:27` (`OwnAndEnemyCsacUnitsTakeTheSameDamageFromThePlayersPrimarySlot`
  at `:36`, `OwnUnitTakesThePlayersRocketBlastDamage` at `:92`) and
  `PlayerFireOwnEmplacementTests.cs:26` (`OwnCapturedEmplacementTakesThePlayersBulletDamage` at
  `:35`). The cited production code is present (re-pinned lines below).
- **Filtered runs, real numbers** (`FC_REQUIRE_RETAIL=1`, disc at `build/disc/files`,
  `dotnet build ... -m:1` exit 0, then `--no-build -m:1` per class, project
  `tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj`):
  `FullyQualifiedName~PlayerFireOwnTeamTests` exit 0, Failed 0 / Passed 2 / Skipped 0;
  `FullyQualifiedName~PlayerFireOwnEmplacementTests` exit 0, Failed 0 / Passed 1 / Skipped 0.
  Both classes live in the Assets test project; no other project was involved. The full suite
  was not run (orchestrator's job).
- **Mutation witnessed (the one quoted for `DeliverShotContact`).** `EntityCommandDispatch.TeamOf(entity) == 1`
  skip inserted at the top of the candidate loop in `LevelScene.DeliverShotContact`
  (`src/FutureCop.View/LevelScene.cs:3901`, loop at `:3899`), forced `dotnet build ... -m:1 --no-incremental`
  (exit 0), then the filtered classes: `PlayerFireOwnTeamTests` exit 1, Failed 2 / Passed 0;
  `PlayerFireOwnEmplacementTests` exit 1, Failed 1 / Passed 0 - 3 failed / 0 passed in total,
  the red count the todo claims. Failure messages match the quoted shapes: `Expected: Not 500 /
  Actual: 500` (unit case), `Expected: 50 / Actual: 0` (emplacement case), and the blast test
  red on its producer side. Restored with `git checkout --`: sha256
  `77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6` before and after (equal),
  file touched, forced `--no-incremental` rebuild (exit 0), green rerun: TeamTests exit 0,
  0/2/0; EmplacementTests exit 0, 0/1/0. **Contradicting evidence:** the sha256 quoted at
  package 1219 (`2956828c...`) is stale - `LevelScene.cs` changed since; the pair above is the
  measured one at this base. The second quoted mutation (the `RadialContactDamage.Walk` skip)
  was not re-witnessed at this base; that claim rests on the package-1219 measurement.
- **Re-pinned citations (Evidence line numbers gone stale at this base).** Message-11 pair
  delivery is `LevelScene.cs:3917-3918` (was `:3468-3469`); the player source word ORed with
  `0x8000` is `LevelScene.cs:661-663` (was `:596-598`); the base handler routes 11/14 at
  `EntityLifecycle.cs:246` with `ApplyBaseDamage` at `:257` (was `:238`, `:249-280`); the
  proximity team skips are `LevelWeapons.cs:715` (dome loop, C comment `:308`) and
  `LevelWeapons.cs:1287`/`:1295` (projectile loop, C comments `:170-176`/`:182`) (was `:645`,
  `:1048`), and `LevelWeapons.cs` now lives in `src/FutureCop.View/`. `RadialContactDamage.Walk`
  is `src/FutureCop.Game/RadialContactDamage.cs:130`. The C-side citations were not re-read
  against the evidence repo this pass.
- **Not re-measured at this base:** the PA `Csac` dispatch-type census (rests on package 1219),
  the full retail Assets/Gpu suite counts, and Kai's window playtest - no playtest, audible or
  visual claim is made here.

## Status

Open by decision, not by omission, but **fully measured** as of package 1219. Step 1 is delivered
(path pinned, C cited, reproduction measured), and the two evidence gaps that `## Open` used to
carry are now closed by tests: the player's own **captured emplacement** and the player's own
**rocket blast** both take the player's own fire, on the production frame path, by the same C the
port already follows. Step 2 stays **not** delivered because the rule it would port does not exist:
retail damages the player's own Csac tanks, turrets, captured emplacements and anything inside a
projectile blast with the player's own fire, and the port reproduces that path and amount. Adding a
team filter would invent a mechanic and would silently change `ApplyBaseDamage`,
`DeliverShotContact` and `RadialContactDamage` beyond the C, so Acceptance bullet 1 remains
unattainable as written and bullets 2 and 3 remain moot. The only thing left is the product
decision in `## Open`.

## Implementation

Measured on branch `task/1219-267` (package 1219 base `96702df`), verification only - no production
file changed.

- **Own captured emplacement, bullet.** `tests/FutureCop.Assets.Tests/PlayerFireOwnEmplacementTests.cs`
  (`OwnCapturedEmplacementTakesThePlayersBulletDamage`). CONFT outpost 113 is captured on the
  production path (walker on the outpost, one `L1` press edge through `AdvanceSoloFrame`) so
  `outpost.Team == weapons.OwnerTeam == 1`, then the slot-1 shot is fired from 0xC000 south of it.
  Measured: 25 per message-11 delivery, and **50 hit points in one bullet** for the outpost (25 from
  its own pair plus 25 forwarded by its type-11 child part), the child's health mirroring 450. C:
  pair delivery `gTestEntityPairCollision.c:91-100`, type-0x24 message-11 arm
  `gHandleLinkedPropEntity.c:150-153`, damage `gApplyEntityBaseDamage.c:95-103` (no team read,
  `+0x18` is never compared), child forward `gHandleType11EntityMessages.c:84-90`, child health
  mirror `gHandleLinkedPropEntity.c:154-161`, projectile `+0x1A` from def + 0x0C
  (`gSpawnDirectShot.c:101`).
- **Own unit, rocket blast.** `tests/FutureCop.Assets.Tests/PlayerFireOwnTeamTests.cs`
  (`OwnUnitTakesThePlayersRocketBlastDamage`). CONFT registry id `0x14` is the mission's only
  blasting *direct* shot (action 3 on both halves); half b carries def + 0x0E 1024
  (`+0xD0` 64, radius 0x4000) and def + 0x0C 150 (`+0x1A`). Equipped in slot 1 with
  `Reserve[1] = 7` so `func_8006BA50:172-185` picks half b, fired at one own Csac unit while the
  second own unit stands 0x2000 to the side. Measured: the pair pass delivers 150 to the target only
  (the victim is outside the reach of `gTestEntityPairCollision.c:73`, `:91` and keeps 500 on the
  impact frame), then message 4 blasts and the victim loses **39** - the message-4 amount
  (150 - 22 = 128 after the distance scaling of `gHandleDirectShotProjectile.c:166-172`) less the
  linear falloff at planar distance 11303 of `gApplyRadialContactDamage.c:227-233`, i.e.
  `(0x4000 - 11303) * 128 >> 16`. The walk's only gates are the id and the flag word
  `0x200080` (`:191-196`); no team byte is read.
- **Mutation proof (inverse, there is no filter to remove).** Each mutation was restored
  byte-identically, rebuilt without `--no-build`, and re-run green.
  1. `EntityCommandDispatch.TeamOf(entity) == 1` skip at the top of the candidate loop in
     `LevelScene.DeliverShotContact` (`src/FutureCop.View/LevelScene.cs`, in-scope mutation):
     `Failed: 3, Passed: 0` for the three `PlayerFireOwn*` tests - `NotEqual() Failure: Expected
     Not 500 / Actual 500` (unit case), `Equal() Failure: Expected 50 / Actual 0` (emplacement case),
     `NotNull() Failure: Value is null` (no projection into a projectile, so no blast: the blast
     test fails on its producer side). sha256 of the file `2956828c268dc4ed2a22f2ef058d668d5bf0ee6617fad49ce22c435bb7c51d4f`
     before and after.
  2. `EntityCommandDispatch.TeamOf(entity) == 1` skip at the top of the recipient loop in
     `RadialContactDamage.Walk` (`src/FutureCop.Game/RadialContactDamage.cs`, **mutation only** -
     outside this todo's allowed edit paths, restored and not committed): `Failed: 1, Passed: 2` -
     only the blast test red, `Equal() Failure: Expected 461 / Actual 500` (the own unit kept its
     health). sha256 of that file `d482d74be5aeba175bbf513e6e7a86ceb34e2bae5819c94bc1c84b5071b83af0`
     before and after.
- **Suites on the final tree.** Full retail Assets 5280 passed / 0 failed / 0 skipped, exit 0
  (5278 at this base plus the two new tests); Gpu 144 / 0 / 0, exit 0.
- **Census re-check (brief item 3).** `gHandleType26Entity.c:170-171` stays out of scope and its
  note stays: parsing every `PA/*.MIS` Csac record of the disc gives dispatch types
  `05, 08, 09, 0B, 10, 1C, 24` only (CONFT 05x10, 08x32, 09x12, 0Bx12, 10x11, 1Cx2, 24x32; HK, JOKE,
  OVMP and SLIM in the same shape), so no shipped PA record is type 0x26. The census holds.

## Open

- The decision on record, still open at base `57aec567` (re-verified 2026-12-18, filtered tests
  green, mutation red/green reproduced): keep retail fidelity (current state) or deviate on
  purpose and make own units immune. A deviation would need a product decision, a
  `DeliverShotContact` team skip plus a radial-walk skip, and re-baselined
  `PlayerFireOwnTeamTests` / `PlayerFireOwnEmplacementTests`; it is not a parity fix. This is
  the only open item and it needs Kai; no playtest was run at this base.
- `gHandleType26Entity.c:170-171` (message 11 answers `unk163`, no damage) is a real port gap
  for hypothetical type-26 units, but no shipped PA record uses it (census measured at package
  1219, not re-measured at this base), and it is class-wide rather than team-based - out of
  this todo's scope.
