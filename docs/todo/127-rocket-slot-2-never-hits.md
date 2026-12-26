Status: OPEN — pkg 1227 delivered (PlayerProjectileContactTests extended to actions 3 and 0x12 from both players through the production split-frame shot path, exactly 25 health lost; task/1227-127 58749e6, merge b60c0eb); the Open items below stay open.

## Status (pkg 1227)

Delivered on `task/1227-127` (commit `58749e6`, merge `b60c0eb`):
`tests/FutureCop.Assets.Tests/PlayerProjectileContactTests.cs` was extended to cover actions `3` and
`0x12` from both players through the production split-frame shot path (exactly 25 health lost). No
production change: the lead solver is only called for action 2 (`gWeaponFireDispatch.c:198-209`);
the other listed actions use the lock line. Mutation of the damage word fails all four contact rows.

Residual: visible-hit playtest and hover-lock reachability unverified.

## Problem

Weapon slot 2 (registry id `0x10`) fires and draws a projectile, but never lands a
hit: neither the Csac tanks and outposts it is aimed at nor the Sky Captain show any
reaction. Slot 2 is the slot the menu fills for every player
(`MenuFlow.cs` default loadout `0x00, 0x10, 0x20`), so the report is about the second
weapon of the default loadout, not an exotic pick.

## Evidence

- Shipped record of id `0x10` is at `0x17BE54` in `PA/CONFT.MIS`
  (`tACT` payload type `0x63`, section `0x1B`). Both halves are verified from the raw
  bytes:
  - a half `@0x17BE58`: action `0x03`, flags `0x01`, damage word `+0x0E` = **0**,
    obj word `+0x0C` = `0x19` (Cobj 25), arc `+0x16` = `8192`, secondary column
    `+0x1B` = `0x4F`, sound `+0x1C` = `0x2D`.
  - b half `@0x17BE78`: action `0x12`, damage word `+0x0E` = **0**, same obj word,
    arc and secondary column, sound `0x2F`.
- Retail routes both halves through the same branch: `gWeaponFireDispatch.c:183-232`
  (`case 2/3/0x12/0x13/0x15`) calls `gSpawnDirectShot(def + 0x0C, …, t1, s4, action, …)`
  with `t1 = *(u8**)(state + 0x6C)` — the locked target block — and
  `t2 = *(u8*)(def + 0x1B)`, the secondary column.
- The port spawns those halves as a straight ray along the walker facing:
  `src/FutureCop.View/LevelWeapons.cs:369-386` builds
  `new Shot(half, model, muzzle.X, …, direction: Facing(body))`, and
  `LevelWeapons.cs:377-380` states in the comment that the trajectory rules stay
  unported "until their target/lead state is ported". `LevelWeapons.cs:313-315`
  remaps action `2` to `1` for the same reason.
- Damage is read from the same zero word: `LevelWeapons.cs:620-623` and `:696-698`
  pass `shot.Definition.DamageWord << 4` as the radial blast strength, which is `0`
  for both halves of id `0x10`.
- The secondary column is spawned but carries no damage argument:
  `LevelWeapons.cs:390-393` calls `SpawnEffect(0x4F, …, paramWord: 0, …)`.
- The line numbers above are the pre-change state at `1873c7a`; the code they name now sits at
  `LevelWeapons.cs:455-475` (the lock aim and the spawn word), `:393` (the action-2 remap) and `:981`,
  `:1709` (the radial strength words).

## Task

1. Port the target/lead state the direct-shot branch reads at `state + 0x6C` so
   actions `2/3/0x12/0x13/0x15` fly at the locked target instead of along the raw
   facing axis (`gSolveLeadDirection`, `gWeaponFireDispatch.c:189-205`).
2. Decide from the C whether id `0x10` carries its damage in the projectile impact or
   in the `0x4F` secondary spawn (`gHandleDirectShotProjectile.c` applies
   `self->pos, amount, self->strength << 8`, with `amount` from
   `gSpawnDirectShot.c:106` `args.unk4C = obj->unk0E` and
   `gProjectileInit.c:180` `self->unk20 = data->unk4C`), and wire that path so a
   rocket hit has an effect.
3. Cover the whole family: a test per action byte `3` and `0x12` that a hit reduces the
   target's state through the production shot path.

## Acceptance

- Firing slot 2 at a Csac tank, an outpost and the Sky Captain through
  `tools/FcMainMenu` produces a visible hit reaction.
- Regression test drives the production `LevelWeapons` path (not a hand-built
  `ProjectileContact`) and fails when the aim or the damage word is reverted.
- Full retail suite green.

## Status

Default-slot gap settled at base `80d974194737fe251f2778e1af804f1bf99079d3`, branch
`task/1221-127`, 2026-12-20; this is filtered code evidence, not a playtest or a full-suite
result. `RocketSlotHitTests.DefaultSlotRocketHitReducesSkyCaptainHealth` (ConftTheory, rows action
`3` / `0x12`) fires the DEFAULT slot-2 id `0x10` — it asserts `Slots.SlotIds[1] == 0x10` and equips
nothing — at a real lock on the Sky Captain (`ParkOnCaptainLane`, `Assert.Same(captain,
LockedEntity)`), through the production path (`HeldPadWord` = `WeaponInput.SecondaryMask`,
`AdvanceSoloFrame`), and asserts the Captain's health drops by exactly 25, the same def + 0x0C word
(`ObjWord00`) the turret rows of the class lose per hit, plus the `Body.F1C` sync. Citations
verified in the evidence checkout: `gWeaponFireDispatch.c:223` (`ap = def + 0x0C`) and `:230-232`
(the `gSpawnDirectShot` call), `gSpawnDirectShot.c:101` (`args.unk1A = obj->unk00`),
`gProjectileInit.c:209` (`self->unk1A = data->unk1A`), `gApplyEntityBaseDamage.c:87-88` (the 0x80
guard), `:95` (`amount = hit->amount`, the +0x1A field of `struct Unk2AA1CHit`) and `:103`
(`object->unk1C -= amount`). With retail required and the disc installed, the test-project build
exited 0 (27 warnings, 0 errors). Filtered `dotnet test --no-build -m:1
--filter "FullyQualifiedName~RocketSlotHitTests"`: 0 failed / 14 passed / 0 skipped, exit 0 (12
passed before the two new rows). Witness mutation: gating the Captain add out of
`weapons.ExtraHitTargets` (`LevelScene.cs:669`, `if (false && …)`) with a `--no-incremental` build
produced 2 failed / 12 passed / 0 skipped, exit 1 — only the two new rows fail (action `3`:
expected 725, actual 750, the health untouched because the shot can no longer reach the Captain).
After `git checkout --` restore, the sha256 of `LevelScene.cs` is
`77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6` before and after (mutant:
`ea29507bc55b4f173f633c5f14c6c30b5dc5ddeb8c5e6587285bd096b50aa18f`); forced rebuild and re-run
green, 14/0/0, exit 0. The full retail suite was not run (filtered-only per package rules) and the
`tools/FcMainMenu` playtest stays in Open. History — the re-verifications at `7bcba6b` and
`b4207f1a` below are retained unchanged.

Re-verified delivery at base `7bcba6b137c1bcf2be8a763082ce01bca64359d2`, branch
`task/1219-127`; this is filtered code evidence, not a playtest or a full-suite result. The
production path still has lock aim, action-2 lead, pursuit and the contact amount:
`LevelWeapons.cs:436-441,495-527`, `:1501-1514,1536-1544`; `Shot.cs:149-187`;
`LevelScene.cs:1459-1477,3847-3867`; `CsacUnitSpawner.cs:1003-1011` (`CsacUnitSpawner.cs` and
`EntityLifecycle.cs` live in `src/FutureCop.Game/`). Direct-shot blast words pass through
`LevelScene.cs:3864-3865` to `EntityLifecycle.cs:420-427`. The named test classes exist in
`tests/FutureCop.Assets.Tests/{RocketSlotHitTests,TurretDamageTests,TurretLifecycleTests}.cs`.
The default heavy slot id and name are data-tested at `RocketSlotHitTests.cs:407-434`; the
Captain's stored lead word and action-2 aim are tested at `:327-365`.

With retail required and the disc installed, the test-project build exited 0 (27 warnings,
0 errors). Filtered `dotnet test --no-build -m:1` results (failed / passed / skipped):
`RocketSlotHitTests` 0/12/0, `TurretDamageTests` 0/1/0, `TurretLifecycleTests` 0/5/0;
each exited 0 — identical to the `b4207f1a` counts. The full retail suite was not run in this
filtered-only re-verification and remains to be verified at an exact delivery head.

Witness: deleting the `SkyCaptainTarget` arm of `LevelWeapons.TargetMotion`
(`LevelWeapons.cs:1542-1543`) and forcing a non-incremental test-project build produced
`RocketSlotHitTests` 1 failed / 11 passed / 0 skipped, exit 1: only
`LockedActionTwoLeadsTheSkyCaptainByItsStoredScaleWord` failed at `RocketSlotHitTests.cs:365`,
expected `[-34155, 1290, 55981]`, actual `[64586, 1957, 10804]` — the same failing row and
vectors as at `b4207f1a`. After `git checkout --` restore, forced rebuild and re-run, the same
filter was 0 failed / 12 passed / 0 skipped, exit 0. `LevelWeapons.cs` SHA-256 before and after
was `d6e397ac821bff1a835ef11b2fd9b52d4af3f122d6bab26632bfd5eab3cf3780` in both cases; the
mutant was `364e0b081153276396e2027863412a4229b5b7ab9239b23e06dc1781af465035` — both hashes
identical to the `b4207f1a` record.

Citation check at this head: every port citation above was re-pinned against the files at
`7bcba6b` and none had drifted. The C evidence checkout still identifies the stated code at
`gGameMain.c:195-201`, `gDrawLoadoutScreen.c:100,111`, `gDrawLoadoutListRow.c:142-144,212`,
`gFinalizeMissionLoadout.c:84`, `gInitHoverEnemy.c:232-233`, `gInitStrategicDrone.c:148,167-176`
and `gApplyEntityBaseDamage.c:91-96` (`:87-88` guards invulnerability). Of the historical Open
citations (which refer to their stated bases per the Open preamble), the cycle-wiring line has
moved from `LevelScene.cs:492` to `:650` at this head. What stays open: the `tools/FcMainMenu`
playtest with visible hit reactions, whether a player loadout reaches a locked hover unit, and
the full retail suite on the exact delivery head — all kept in Open.

History — the previous re-verification at base `b4207f1a9496e15ad40f157aca92b670111e00ef` is
retained below unchanged; its per-class counts, witness vectors and hashes were re-measured
identical at `7bcba6b`.

Re-verified delivery at base `b4207f1a9496e15ad40f157aca92b670111e00ef`;
this is filtered code evidence, not a playtest or a full-suite result. The production path
still has lock aim, action-2 lead, pursuit and the contact amount: `LevelWeapons.cs:436-441,495-527`,
`:1501-1514,1536-1544`; `Shot.cs:149-187`; `LevelScene.cs:1459-1477,3847-3867`;
`CsacUnitSpawner.cs:1003-1011`. Direct-shot blast words now pass through
`LevelScene.cs:3864-3865` to `EntityLifecycle.cs:420-427`, rather than the historical radial
citations. The named test classes exist in
`tests/FutureCop.Assets.Tests/{RocketSlotHitTests,TurretDamageTests,TurretLifecycleTests}.cs`.
The default heavy slot id and name are data-tested at `RocketSlotHitTests.cs:407-434`; the
Captain's stored lead word and action-2 aim are tested at `:327-365`.

With retail required and the disc installed, the test-project build exited 0 (27 warnings, 0 errors).
Filtered `dotnet test --no-build -m:1` results (failed / passed / skipped):
`RocketSlotHitTests` 0/12/0, `TurretDamageTests` 0/1/0, `TurretLifecycleTests` 0/5/0;
each exited 0. The earlier Assets 5227/0/0 and Gpu 144/0/0 results in Implementation are
historical results, not re-measured at this base; the full retail suite remains to be verified at
an exact delivery head.

Witness: deleting the `SkyCaptainTarget` arm of `LevelWeapons.TargetMotion`
(`LevelWeapons.cs:1542-1543`) and forcing a non-incremental test-project build produced
`RocketSlotHitTests` 1 failed / 11 passed / 0 skipped, exit 1: only
`LockedActionTwoLeadsTheSkyCaptainByItsStoredScaleWord` failed at `RocketSlotHitTests.cs:365`,
expected `[-34155, 1290, 55981]`, actual `[64586, 1957, 10804]`, matching the historical red
count and vectors. After byte-identical restore, touch and forced rebuild, the same filter was
0 failed / 12 passed / 0 skipped, exit 0. `LevelWeapons.cs` SHA-256 before and after was
`d6e397ac821bff1a835ef11b2fd9b52d4af3f122d6bab26632bfd5eab3cf3780` in both cases;
the mutant was `364e0b081153276396e2027863412a4229b5b7ab9239b23e06dc1781af465035`.
The older `d2ca403e...` hash in Implementation is stale as a hash for this base, not a
contradiction of its historical run.

Citation check against the current C evidence checkout: `gGameMain.c:195-201`,
`gDrawLoadoutScreen.c:100,111`, `gDrawLoadoutListRow.c:142-144,212`,
`gFinalizeMissionLoadout.c:84`, `gInitHoverEnemy.c:232-233` and
`gInitStrategicDrone.c:148,167-176` still identify the stated loadout and lead code.
The old `gApplyEntityBaseDamage.c:87-88` citation in Implementation is stale: the message-11
amount is read at `:91-96` (87-88 now guards invulnerability). The Evidence's post-change
`LevelWeapons.cs:455-475,393,981,1709` and Implementation's old test line numbers are stale
at this base; the current direct aim/remap and test citations are above. The old delivery
contact citation `LevelScene.cs:3247` is now `:3862`, and the former `c18dbe6a...` hash is
historical (`LevelScene.cs` at this base is `77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6`).
The older Implementation statement that no `+0xF4` rewrite occurs is superseded for the Sky
Captain by its later stored-`F84` paragraph and the C rescale cited above.

## Implementation

- `LevelWeapons.TryFireSlot` (actions `1/2/3/0x12/0x13/0x15`) now aims a direct shot the way
  `gWeaponFireDispatch.c:141-151, :170-176` does: `posB` is the locked target's `+0x5C` centre,
  else `posA + owner axis`, and the launch vector is `normalize(posB - posA)`. The spawn passes
  the lock for every action but `1` (`t1`, `:205-212`), so `Shot` starts with `unkE0 = 1`
  (`gSpawnDirectShot.c:108-109`, `gProjectileInit.c:187`).
- `Shot.Tick` ports the pursuit block of `gGuidedProjectileUpdate.c:470-513` for states 1 and 3:
  the aim point is the spawn target `unkC4`'s `+0x5C`, re-read every tick; without a live target
  (`p1 = 0`, `:471-472`) the state drops to 0. Within the step the shot snaps onto the aim
  direction (`:488-497`, stops pursuing closer than 8), otherwise it eases a quarter toward it,
  lifts the residual by `0x2000` and re-normalises (`:501-509`). `LevelScene.EntityAimPoint`
  supplies that `+0x5C` for the block the lock held at the shot, whichever entity the player
  control's `+0x6C` handle names later.
- `SpawnedCsacUnit.CollisionCoordOf` takes the transformed frame centre for a standing unit too
  (identity basis): `gInitObjectFromDef.c:398` and `gTickActor.c:378-379` are the generic actor
  writers of `+0x5C` and do not depend on a mover. With the origin-only bounds of a standing unit
  the pursued shot misses the turret base (`TurretDamageTests`, `TurretLifecycleTests` and the
  pursuit rows of `RocketSlotHitTests` fail when the `IsMobile` gate is restored).
- Damage: no production change was needed. The hit is the message-11 contact, and
  `gApplyEntityBaseDamage.c:87-88` takes the amount from the projectile's `+0x1A`, which
  `gSpawnDirectShot.c:101` fills from def `+0x0C` = 25 (`ProjectileContact.Word1A` already
  carries it). The message-4 burst is off for this weapon: the dispatch passes `a9 = 0`
  (`gWeaponFireDispatch.c:230-232`), which `gSpawnDirectShot.c:83` stores as the strength word
  `+0xD8`, so the `strength > 0` gate of `gHandleDirectShotProjectile.c:164` fails. The zero
  damage word def `+0x0E` is retail-faithful; the `0x4F` of def `+0x1B` is the
  `gSpawnTypeAtOwner` effect column of `:279-286` and carries no damage.
- `gSolveLeadDirection` (`func_8005E2A0`) is now wired for action `2`. `TryFireSlot` keeps action `2`
  only while the slot holds a lock and aims it with `LeadDirectionSolver.Solve` in the dispatch call
  shape of `gWeaponFireDispatch.c:198-205`: step `*(s16*)(def + 0x12)` unshifted, travel limit
  `*(s16*)(def + 0x16) << 4`, march start the lock's `+0x5C` (`posB`, `:141-151`), direction the
  lock's `+0x78` and scale the `*(s32*)(lock + 0x84)` word. Without a lock the port keeps retail's
  remap to `1` (`:170-180`), so the shot flies along the owner axis. `LeadDirectionSolver` is the same
  function with the same rounding as `gSolveLeadDirection.c` (`dir * scale >> 10`, the `scale << 4 <
  step` iteration budget of 8, `travelled >= distance || travelled >= arg3`, the half-step bias and the
  final normalise), so nothing was duplicated: the enemy path (`func_8005F6E8`) already calls it with
  its own `<< 4` step. `LevelWeapons.TargetMotion` supplies the pair from the two kinds of block that
  publish it in retail: the rail mover, where `gStepPathMover.c:183` writes the current speed to
  `op + 0x84` and `:248` the heading to `op + 0x78`; and a hover unit, where `gInitHoverEnemy.c:232-233`
  stores `obj->unk84 = obj->unkF4 >> 8` after `obj->unkF4 = (src->unk46 << 12) / 300` while
  `gUpdateHoverEnemy.c:346-356` keeps the `f78` accumulator normalised. `HoverEnemy` carries both words
  (`Dir` = `+0x78`, `F4` = `+0xF4`), nothing rewrites `+0xF4` after the spawn, so a locked flyer answers
  `(Dir, F4 >> 8)`. Every other block answers zeros like an unwritten retail block
  (`gInitEntityBase.c:164` stores `+0x84 = 0`), where the solver's step is zero and its result is the
  plain `normalize(posB - posA)` of `:170-176`. The action-2 spawn keeps `t1` = the lock and `t2` = 0
  (`:205-212`), so the shot carries the pursuit word and no secondary column of its own.
- Tests, all through `LevelScene` + `LevelWeapons` (`RocketSlotHitTests`):
  `LockedActionTwoSolvesTheLeadDirection` fires registry id `0x13` (both halves action `2`) out of slot
  2 at a locked, rail-moving team-2 tank (Csac record 57) and pins the launch vector against
  `LeadDirectionSolver.Solve` for that target state, against the lock line and against the facing axis;
  `LockedActionTwoLeadsAHoveringUnit` fires the same record at a locked team-2 type-9 aircraft (Csac
  record 99) and pins the launch vector against `Solve` with that flyer's live `Dir` and `F4 >> 8`
  (`27962 >> 8 = 109`), against the lock line and against the facing axis;
  `ActionTwoWithoutLockFiresAlongTheFacingAxis` pins the no-lock branch (facing axis, `PursuitState` 0,
  no `PursuitTarget`).
- Mutation proof: reverting `TryFireSlot` to the unconditional action-2 remap and dropping the solver
  call fails `LockedActionTwoSolvesTheLeadDirection` (`RocketSlotHitTests.cs:187`: expected the solved
  `[8828, -3851, 64829]`, got the lock line `[9062, -3953, 64813]`). Dropping the lock gate of the aim
  instead (solver marching from a zeroed lock point, remap removed) fails
  `ActionTwoWithoutLockFiresAlongTheFacingAxis` (`:223`: expected `[0, 0, 65504]`, got
  `[-40573, -928, -51495]`). The no-lock branch is unchanged by construction, so it goes red only under
  the second mutation, not under the first. `LevelWeapons.cs` was restored byte-identically after each
  mutant (sha256 match) and the worktree left clean.
- Mutation proof of the hover arm: deleting the `SpawnedCsacUnit { HoverMover: { } hover }` arm of
  `TargetMotion` (the flyer then answers `(0, 0, 0, 0)` and the solver returns the lock line) fails
  `LockedActionTwoLeadsAHoveringUnit` (`RocketSlotHitTests.cs:234`: expected `[2446, 57627, 31275]`,
  got `[3848, 57998, 30484]`) and leaves the other eight rows of `RocketSlotHitTests` - the rail mover
  and the no-lock cases included - green. Rebuilt between mutant and restore; the restored file matched
  the pre-mutation sha256 (`4c07c392ac51b1f3bc61eb16f819cb6c5c74f244efe74114aec2eca8464a30f4`).
- Full retail suite after the hover rework: 4689 passed, 0 failed, 0 skipped (the reviewed head measured
  4688/0/0; the new fact is the flyer row of `RocketSlotHitTests`).
- Full retail suite after the change: 4650 passed, 0 failed, 0 skipped (baseline 4648/0/0; the two new
  facts). Both counts are the numbers of those runs; the base `1873c7a` of this package measures
  4885/0/0 (see Status).
- This round (base `a5971b4`, no source change to the delivery): added
  `RocketSlotHitTests.FireButtonCycleMovesTheLockAndTheShotFollows` (the CycleTarget coverage of Open)
  and tightened `FacingRocketHitReducesOutpostHealth` to `Assert.Equal(50, lost)` with the settled
  retail-faithful-double comment. The cycle test spawns records 21/22 as stationary team-2 turrets via
  `CsacUnitSpawner.ApplyCommandById(id, CommandQueueBurst, 1)`, steps the walker out of range once to
  drop any spawn-time auto-lock (`PlayerAim.Validate`), then places both candidates nearly on the facing
  axis (lateral `+0x1000`): the acquire cone is narrow (`PlayerAim.AcquireCone = 0xF9EE`), so a candidate
  ~13° off-axis is rejected while a nearer-looking but wider one is not — on-axis placement makes the
  nearer turret the deterministic first lock. `LevelScene.cs` is byte-identical to the base after the
  reverted outpost-gate experiment (see Open).
- This round (base `ca2aa8d`), the identification of the slot: the retail loadout data names it.
  `gGameMain.c:195` loads the local `0x10`, `:196-201` write the three column words per player, so
  the heavy column `+0x2C`/`+0x38` boots to `0x10` while primary is `0` and special `0x20` — the same
  triple `WeaponSlots.DefaultSlotIds` holds. The loadout screen draws that column from D_8009C050
  (`gDrawLoadoutScreen.c:100` for the split layout, `:111` for solo, both through
  `gLoadoutHeavyWeaponIndices`); `gInitSelectionIndices.c:66` maps the session word back to a row with
  `gFindListEntryByValue` (`func_8007D39C`, first match), and `gFinalizeMissionLoadout.c:84` stores
  row byte `+0` back into the session, so that byte is the
  weapon id. The heavy list is `{0x15, 0x10, 0x12, 0x13, 0x14}` (`PrecinctAssaultData.LoadoutRows`,
  byte-identical to the EXE at file offset `0x8C850`), so `0x10` is row 1; that row is
  `10 11 10 00 7e 27`, i.e. icon sprites 17/16 (bytes `+1`/`+2` are the two variants
  `gDrawLoadoutListRow.c:142-144` picks by `sel`) and name text id `0x277E` (half-word `+4`, handed
  to `func_800788F0` at `:212`). The FE.MIS text table of the same disc resolves `0x277E` to
  "Hellfire2000 Missile". Pinned by `RocketSlotHitTests.SlotTwoIsTheHeavyRowNamedHellfire2000Missile`
  through `PrecinctAssaultData.LoadoutRows` and `FrontEndText` — data coverage (the table and the text
  decoder are production), no rendered art is decoded.
- The Sky Captain's lead word, fixed this round. `HoverEnemy.F84` is the port's `obj+0x84`, written
  where `gInitHoverEnemy.c:232-233` writes it (`+0xF4 >> 8`) in `HoverEnemyInit.Create`, and captured
  in `StrategicDroneInit.Apply` for the drone, whose init calls `gInitHoverEnemy` at
  `gInitStrategicDrone.c:148` and then rescales `+0xF4` only at `:167-176` — so `+0x84` keeps the
  spawn word there while `+0xF4` moves (and moves again on rearm, `gRearmDroneWander.c:132`).
  `LevelWeapons.TargetMotion` answers `(Dir, F84)` for a `SkyCaptainTarget` (through the new
  `SkyCaptainTarget.DroneBody` accessor) and for a `SpawnedCsacUnit` hover mover, so the action-2
  march of `gWeaponFireDispatch.c:198-205` leads every lock the production candidate list offers
  instead of answering the zeros an unwritten block has (`gInitEntityBase.c:164`).
  `RocketSlotHitTests.LockedActionTwoLeadsTheSkyCaptainByItsStoredScaleWord` parks the walker on the
  Captain's lane (`Angle` `0x400`, `AxisX` `0x10000`, 0x6000 to `-X`), asserts the lock is the
  `SkyCaptainTarget`, asserts `F84 == (((s16)rec[0x46] << 12) / 300) >> 8` and
  `F84 != F4 >> 8` (the level's difficulty word is 4, so `:174` added 1056), fires registry id
  `0x13` out of slot 2 and pins the launch vector against `LeadDirectionSolver.Solve` with the
  body's `Dir`/`F84`, against the lock line and against the facing axis. The words are read after the
  fire frame because the drone's message-6 tick is phase `:180` of the frame and the player update
  that fires is `:183` (`800271A4.c`), so nothing moves the body between the dispatch and the read.
- Mutation proof of the Captain arm at this base (`ca2aa8d`), each with a fresh build and the file
  restored byte-identically (`sha256sum -c` clean, `LevelWeapons.cs`
  `d2ca403e5ba699fc0a95dbb38dc4cd348b38198b78d17f68cf12e309cc710e88`, `StrategicDrone.cs`
  `739f5b7fa92fda1b5ee340d22d0a9664ea996a9dd3eab71fae5774ff4acb47ad`, `HoverEnemy.cs`
  `091c48e80c7a308d86ba81da4098307c3eb6e8ec76d3a3732f4ef9745dd42dc6`), all filtered to
  `RocketSlotHitTests` (12 rows):
  - deleting the `SkyCaptainTarget` arm of `TargetMotion` fails
    `LockedActionTwoLeadsTheSkyCaptainByItsStoredScaleWord` alone (11 passed / 1 failed, exit 1:
    expected the lead `[-34155, 1290, 55981]`, got the lock line `[64586, 1957, 10804]`);
  - moving the `o.F84 = o.F4 >> 8` capture in `StrategicDroneInit.Apply` behind the difficulty
    scaling fails the same row alone (11/1, exit 1: expected the spawn word 98, got the scaled 102);
  - reading `captain.F4 >> 8` in that arm instead of `captain.F84` fails the same row alone (11/1,
    exit 1: expected `[-34155, 1290, 55981]`, got `[-35470, 1227, 55158]`).
  The Csac hover row keeps passing under all three because a CSAC flyer's `+0xF4` is never rescaled,
  so its stored word and its live word agree.
- Full retail suite at this round's head: Assets 5227 passed / 0 failed / 0 skipped, exit 0 (the two
  new rows), Gpu 144/0/0, exit 0, `FcMainMenu` builds with 0 errors.

## Open

- Personal playtest through `tools/FcMainMenu` remains required: in Precinct Assault, solo,
  default loadout, lock a record-21 Csac tank and fire slot 2; face an outpost without a lock
  and fire; fire at the Sky Captain. The acceptance requires visible hit reactions for all three.
  No playtest, visual reaction, or player-reached flying lock was observed in this re-verification.
- Whether a player loadout actually reaches a locked hover unit in play is still Kai's question.
  `LevelScene.cs:1431-1447` offers the Captain as a candidate. The automated half of that gap is
  settled at base `80d9741` (Status): `DefaultSlotRocketHitReducesSkyCaptainHealth` fires the
  default slot-2 id `0x10` (actions `3`/`0x12`, nothing equipped) at a real lock on the Captain
  through `AdvanceSoloFrame` and asserts the exact 25 health drop, so a default-loadout slot-2
  rocket locked on the Captain provably delivers its damage in the port. What no automated test
  establishes is that a player acquires that lock or sees a hit reaction in normal play.
- Full retail suite green on the exact delivery head is still required. It was not run in this
  filtered-only re-verification; the historical suite counts in Implementation are not current
  evidence. The previous aim and damage-word mutations below are historical too; this round
  re-ran only the Captain lead-arm witness in Status. Integration must run
  `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` and
  `dotnet test tests/FutureCop.Gpu.Tests/FutureCop.Gpu.Tests.csproj -m:1` with retail required
  on its exact combined head; the visible result belongs to Kai's playtest.
- Residuals found while porting the 2P lock (base `194dfe7`, see the Status blocks). The
  `ConfigureWeapons` owner-team residual is closed at base `b0779b5` (Status 2026-12-21,
  task/1225-127); what remains:
  - Not verified whether a player projectile contact reaches the other `PlayerUnit`: the contact
    pass offers `world.Active` (runtime id > 0) plus `ExtraHitTargets`, and the player units are
    in neither list. The new drop-arm row asserts the pursuit state and heading only.
  - `LevelWeapons.TargetMotion` answers zeros for a `PlayerUnit` lock, so an action-2 shot locked on
    the other player aims down the plain lock line; the player's `+0x78`/`+0x84` words are not
    modelled for that read. Re-checked at base `b0779b5`: the only player-adjacent writer found in
    the C is `gSetActorMode.c:97` (`obj->unk78 = obj->unk100`, a mode-2 exit copy of
    `+0x100..+0x108` that never writes `+0x84`), so the arm stays unported.
  - The player's runtime id comes from the shared counter (`gSpawnQueuedEntity.c:57`) but is taken
    after the port's load-time spawns, whose order already differs from the retail archive walk,
    so its absolute value is not the retail one (only positivity, uniqueness and "older than any
    frame spawn" are).
- Historical investigation below is retained; old file lines and hashes refer to their stated
  bases unless re-pinned in Status.
- Pursuit arms of `gGuidedProjectileUpdate.c`. The "target complete" drop (`:482-486`) is now
  ported for type-1 targets (last Status); its type-`0x12` half stays without a port block (negative
  verdict below). The target-velocity lead stays unported (negative verdict; no production-path test
  can reach it):
  - Target-velocity lead (`:474-475`, `if (p1->unk08 > self->unk08) gVectorAddScaled(...)`): the
    extrapolation fires only when the bound lock's serial is NEWER than the shot's. Actions
    `2/3/0x12/0x13/0x15` all route through `gSpawnDirectShot` (`gWeaponFireDispatch.c:183-232`), which
    sets `unk30 = 1` with a lock / `0` without (`gSpawnDirectShot.c:107-108`); `gProjectileInit.c:187`
    copies it to `unkE0` — never the seeking state `4` (`unk30 = 4` appears nowhere in `src/game`).
    The only mid-flight re-bind of `unkC4` (`gFindNearestOpposingEntity`, `:312-325`) is gated on
    `unkE0 == 4` (`:297`), which a direct shot never enters; the state-1/3 block only drops to `0`.
    The lock is acquired before firing, so its serial (`++gEntityIdCounter`) is older than the shot's,
    and the serial-match guard `:471` drops `p1` to `0` on a freed/respawned lock rather than re-binding
    a newer one. Hence `p1->unk08 > self->unk08` is always false for shipped data.
  - "Target complete" drop, type-`0x12` half (`:484-485`, the `+0x324` word one indirection deeper
    through the target's `+0xB4` owner): the `0x12` entity is the player's companion
    (`gSpawnCompanionEntity.c:97-98` copies the player's team and flags, `gInitCompanionEntity.c:99`
    then ORs `0xA20210`, which carries `0x20000`), and `gFindNearestOpposingEntity.c:79` rejects
    every candidate with `unk24 & 0x20005`, so a player lock (`gAcquirePlayerLockOnTarget.c:60`) never
    binds a companion and no player direct shot carries one as `unkC4`. pkg-1229 now
    creates a real `PlayerCompanionEntity`, but `Shot.TargetComplete` still reads only the type-1
    arm and there is no direct companion target search; projectile contact against the companion is
    tracked separately in TODO 357. Enemy-fire pursuit paths that might bind a companion through
    other target searches were not examined here. (History: before base
    `194dfe7` the port offered no player lock at all, so the type-1 half was unreachable too; that is
    superseded by the last Status.)
- The lock is proven non-null in the menu level by `LockedRocketHitReducesTurretHealth`
  (`LockedEntity` is the spawned turret of record 21). `CycleTarget` is now covered through the
  production input path: `RocketSlotHitTests.FireButtonCycleMovesTheLockAndTheShotFollows` drives the
  R1 press edge (`WeaponInput.FireMask`; `gWeaponSlotInput.c:68-70` cycles via `func_8006C34C` before
  any slot update) through `LevelScene.HeldPadWord`, asserts the lock moves from the nearer to the
  farther of two stationary team-2 turrets (records 21/22, `gAcquirePlayerLockOnTarget.c:51-68`
  excludes the current target and takes the next nearest), and that the slot-2 shot then aims at the
  cycled lock point. No-op-ing the cycle wiring (`LevelScene.cs:492`) fails the row (RED, sha256
  `236027bc…`); restoring it passes.
- Mutation proof of the regression: reverting the aim to the facing axis fails both rows of
  `LockedRocketHitReducesTurretHealth`; zeroing the `ProjectileContact` amount word
  (`LevelScene.cs`, `shot.Definition.ObjWord00`) fails all six rows; not wiring `PursuitTarget`
  in `TryFireSlot`, or dropping the quarter ease in `Shot.Tick`, fails both rows of
  `PursuitTurnsShotOntoTargetMovedAfterLaunch`. A standing turret is reached by the launch vector
  alone, so only the moved-target rows prove the pursuit block.
- The `LockedOrigin` collision with PR #51 (head `c4d0a75`) described here is gone: #51 landed as
  `de5b5db` and was reconciled by `0389ebf`, and `LockedOrigin` is no longer a member of `LevelWeapons`
  at `1873c7a` (`git grep LockedOrigin HEAD -- src` is empty), so `EntityAimPoint` is the only lock
  declaration this todo adds.
- A neutral outpost is never locked, in retail as in the port: the record flags of every outpost
  of this mission carry bit 0, which `gFindNearestOpposingEntity` rejects (`unk24 & 0x20005`).
  The outpost regression therefore fires along the facing axis. The 50 health lost per hit IS
  retail-faithful (settled; behaviour left, pinned at 50). Retail's grid gate
  `gBuildSingleViewObjectGrid.c:136-143` skips flag `4` but admits an entity on a coverage hit OR on
  flag `0x100`; the stationary outpost parent carries `0x100` (record flags `0x00110148`,
  `0x148 & 0x100 != 0`), so it enters the collision grid even without a coverage hit and is paired
  with the projectile alongside its type-11 child. `gTestEntityPairCollision.c:96-99` delivers
  message 11 to both paired entities, and the child also forwards its message 11 to the parent
  (`gHandleType11EntityMessages.c:86-87`), so the parent takes 25 directly + 25 forwarded = 50.
  Pinned by the unchanged-C/QEMU golden `child_pair_doubles_the_damage`
  (`tests/host/outpost-retirement`: 3 shots of 100 -> health -100 = 600 = double; the harness offers
  every live entity to the pair pass, and the parent's `0x100` confirms it is grid-eligible in full
  retail, so the double is not a harness artefact). `FacingRocketHitReducesOutpostHealth` now asserts
  `Assert.Equal(50, lost)`. Correction: the child-forwarding lines are
  `gHandleType11EntityMessages.c:86-87` (`func_8002DEA8`), not the earlier `8002C584.c:86-87`
  (`func_8002C584` is `gInitObjectFromDef`). The first attempt to "fix" the double by gating the
  parent on flag `0x10` was a misreading of the grid gate (it is flag `4` / coverage / `0x100`, not
  `0x10`) and broke 23 golden/scene tests; it was reverted, leaving `LevelScene.cs` byte-identical to
  the base.
- Delivery mutation re-proven at this base (`a5971b4`): swapping the projectile impact amount from
  `shot.Definition.ObjWord00` (25) to `DamageWord` (0) in `LevelScene.DeliverShotContacts`
  (`LevelScene.cs:3247`) fails six rows of `RocketSlotHitTests` (the turret, pursuit and outpost
  damage rows; the four aim-only rows stay green), exit 1. sha256 triple of `LevelScene.cs`:
  base/restored `c18dbe6a7f080b4e2cc7fe4856fd7b8cf686633e14ff5952bccbd72a28f540dd`, mutated
  `47642b2d6e1d09827906cbf121a9341c8004ce9447c6c00efa3e9849ce80d2f9`, restored == base. GREEN after
  restore: `RocketSlotHitTests` 10/0/0 and full Assets 4948/0/0, exit 0.

## Status (2026-12-21, base 194dfe7, task/1224-127b)

The three residuals of the previous rounds landed in one commit on `task/1224-127b` (base
`194dfe7`). This is filtered code evidence, not a playtest and not a full-suite result.

- P2 lock team (residual 1). `gAcquirePlayerLockOnTarget.c:60` calls
  `gFindNearestOpposingEntity(object, ...)` with the acting player as source and `:67-69` skips a
  candidate whose `+0x18` equals the source's. `LevelScene.AcquireLock` (`LevelScene.cs:1539`) now
  takes the acting player's own unit and team (`:1523` P1, `:1529` P2) instead of `_playerTeam` for
  both, and skips the source entity (`:76-78`).
- Opposing player as lock candidate (residual 2). `gFindNearestOpposingEntity.c:65-90` has no type
  filter and the player entities are members of `D_800A8F90` (flag 8, `gInitPlayerUnit.c:207`).
  `PlayerUnit.Team` (`PlayerUnit.cs:119`) is the `+0x18` byte `gInitEntityBase.c:118` copies from the
  record, and the unit's `+0x08` now comes from the shared counter (`gSpawnQueuedEntity.c:57`) through
  the new `EntityWorld.AssignRuntimeId` (`EntityLifecycle.cs:687`). `LevelScene.RegisterPlayerEntity`
  (`LevelScene.cs:1296`) sets both once the entity world exists: at unit creation (`:3290`, `:3342`)
  and at the end of `EnableObjectives` (`:1283-1284`), because `_playerTeam` and `_entities` are only
  built there and `EnableMechMovement` runs first on the menu path. A first draft that read
  `_playerTeam` at unit creation captured team 0 and moved 42 raster digests (frame 120 only); that
  draft was discarded and with the registration helper no digest moves. `LockCandidates` yields
  the other `D_8009FA58` entry (`LevelScene.cs:1562`). `EntityAimPoint` answers a player lock with the
  player's `+0x5C` instance centre (`PlayerPairCoord`, `gUpdatePlayerEntity.c:281-286`; `:1583`). The
  type-`0x12` companion never qualifies: `gInitCompanionEntity.c:99` ORs `0xA20210` (bit `0x20000`),
  which `gFindNearestOpposingEntity.c:79` rejects.
- "Target complete" drop (residual 3). `Shot.Tick` now runs `gGuidedProjectileUpdate.c:481-487`: within
  `s4 <= 0x7FFF` (measured before the state-3 lift) of a type-1 spawn target whose `+0x324` is positive
  the state drops to 0 (`Shot.cs:180`). The rest of that tick still steers with the new state, as the C
  does. The target block is carried through `LevelWeapons` as `Shot.PursuitEntity`
  (`LevelWeapons.cs:599`, `gProjectileInit.c:212`). `Shot.TargetComplete` (`Shot.cs:119`) reads
  `PlayerUnit.DamageTimer324`, the word `gApplyPlayerResupply.c:179` sets to `0x34BC` and
  `gUpdatePlayerEntity.c:294-296` counts down. The `0x12` half has no port block (Open).
- Stale expectation reconciled from the C. `SecondPlayerWeaponTests.SecondPlayerAimsThroughItsOwnLockBlock`
  had P2 lock the Sky Captain. CONFT type-`0x25` records 287/295/296/297 and actor 16 (P2) all carry
  team 2 (actor 12, P1, team 1; read from the disc), so `gFindNearestOpposingEntity.c:67-69` rejects
  that lock. The old pass came from the search using P1's team for P2. The row now has P2 lock the
  opposing P1 entity (same claim: P2 aims through its own block and P1's block stays empty). The
  moved expectation is pinned by the new `SecondPlayerDoesNotLockItsOwnTeamsSkyCaptain`: P2 parked on
  the Captain's lane gets no lock, and P1 parked on the same spot locks the Captain. No assertion was
  weakened.
- New production-path rows, all through `LevelScene.AdvanceSplitFrame`:
  `RocketSlotHitTests.OpposingPlayersAcquireEachOtherThroughSplitFrame` checks counter ids, teams 1/2,
  the mutual automatic locks and the `+0x5C` aim points. `RocketSlotHitTests.CloakedOpposingPlayerDropsTheRocketPursuit`
  has 4 rows: action `3`/`0x12` (default slot-2 id `0x10`) × cloaked/uncloaked. In the cloaked rows P2
  walks onto the shipped CONFT `0x03040000` pickup, which pays `+0x324 = 0x34BC` through the frame's
  pickup scan. P1 auto-locks P2 at `0x14000` and fires. On the frame after the shot first ends within
  `0x7FFF`, the cloaked shot is in state 0 and flies straight past a `0x2000` sidestep, while the
  uncloaked shot stays in state 1 and turns.
- Digests: no digest moved (`LevelSceneRasterGoldenTests` 49/0/0 inside the filter below).
- Build: `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental`
  exit 0, 0 errors, 26 warnings (base build 28; the reworked `SecondPlayerWeaponTests` row no longer
  dereferences the nullable `LockedTarget` hook without `!`). Filtered retail run (`RocketSlotHitTests`,
  `SecondPlayerWeaponTests`, `PlayerLockOnLeafVectorTests`, `PlayerLockAndWeaponActionTests`,
  `LevelSceneRasterGoldenTests`, `SplitScreenViewTests`, `HeavyUnitPurchaseP2Tests`, `MenuFlowTests`,
  `BeamSweepEffectTests`): 0 failed / 201 passed / 0 skipped, exit 0 (base `194dfe7`: 0/195/0; +6 new
  rows). A wider filtered sweep (Lock/Turret/Captain/Resupply/Purchase/Rival/Hud/Radar/Pickup/Shot/
  Projectile/Enemy/Csac/LinkedProp/ClassFive/Respawn/Split) gave 2 failed / 1167 passed / 0 skipped.
  Both failures, `EnemyWeaponRayMuzzleTests.CaptainType12_UsesMuzzleVerdictForTargetMessage` and
  `HudLiveFeedTests.CameraWordsOfCommand061RestartTheAddressedPlayersBlockedViewCount`, fail the same
  way on the unchanged base `194dfe7` (same messages), so they were already failing there.
- Mutation witnesses (filter `RocketSlotHitTests|SecondPlayerWeaponTests`, 27 rows; each mutant built
  `--no-incremental`, restored byte-identically, rebuilt and re-run 0/27/0 exit 0):
  - M1, P2 search team reverted to `_playerTeam` (`LevelScene.cs:1529`): 3 failed / 24 passed /
    0 skipped, exit 1 (`SecondPlayerDoesNotLockItsOwnTeamsSkyCaptain`, `SecondPlayerAimsThroughItsOwnLockBlock`,
    `OpposingPlayersAcquireEachOtherThroughSplitFrame`). `LevelScene.cs` sha256 before = after
    `97e55148803bf1d794730064d912a9bc698cd245d758f9456d7b2c6bbe9efab2`, mutant
    `1fb8e5a5ad09feef1de23a11b545ac59fd7d9df35db33be360cd7f719a53db1e`.
  - M2, no player candidates (`:1562` iterates an empty array): 6 failed / 21 passed / 0 skipped,
    exit 1 (the 4 drop rows, `SecondPlayerAimsThroughItsOwnLockBlock`, `OpposingPlayers...`). sha256
    before = after `97e55148…efab2`, mutant `95d3cec3f721db8b34d09aac9712d5a41386bc788cdc04669cbe3c51f15609ff`.
  - M3, drop arm removed (`Shot.cs:180`): 2 failed / 25 passed / 0 skipped, exit 1 (the two cloaked
    rows: expected state 0, actual 1). `Shot.cs` sha256 before = after
    `f744ce5f942ca85897e881d818dd138ec64d697865d2eac4ed46bdc9a2e901fd`, mutant
    `9c5fc7de3b1e3ef82e635192ed53af0b8c38161d6f048d6560839230ff2255d7`.
  - M4, no counter id for the player (`RegisterPlayerEntity`, `LevelScene.cs:1300`): 6 failed /
    21 passed / 0 skipped, exit 1 (same rows as M2). sha256 before = after `97e55148…efab2`, mutant
    `b4e5a6229bc21919024bfdf28ce7e9220ed50e173ac8de89f764f235a2844808`.
- Scope note: `src/FutureCop.Game/EntityLifecycle.cs` is outside the brief's file list. It got the
  13-line `AssignRuntimeId` method because `EntityWorld.IdCounter` has a private setter and residual 2
  asks for the counter id. No other file outside the list was touched; no other test file's pins moved.
- Still open: Kai's `tools/FcMainMenu` playtest, the full retail suite on the exact delivery head,
  and the residuals listed in Open.

## Status (2026-12-21, base b0779b5, task/1225-127)

The first 2P-lock residual of Open (P2's weapon block carrying player 1's team and source word)
landed in one commit on `task/1225-127` (base `b0779b5`). This is filtered code evidence, not a
playtest and not a full-suite result.

- P2's own team and source words. `LevelScene.ConfigureWeapons` (`LevelScene.cs:732-760`) now
  takes the firing player's own actor id and team byte instead of writing player 1's into both
  blocks: the P1 call (`:711-712`) passes `Actor.Id` / `_playerTeam` (values unchanged), the P2
  call (`:792-793`) passes `_secondPlayerId` and
  `_secondPlayerUnit?.Team ?? ResolvePlayerTeam(_secondPlayerId)` - the same derivation
  `AcquireSecondPlayerLock` already used. `weapons.BeamSourceWord` (`:753`) is
  `actorId | 0x8000` and `weapons.OwnerTeam` (`:760`) is that player's own team. C evidence,
  verified in the checkout: both spawners take both words from the firing entity `ent` itself -
  `gSpawnDirectShot.c:73` (`args.flags = ent->unk14 | 0x8000`), `:76` (`args.unk1C = ent->unk18`),
  `:104` (`args.unk38 = ent`); `gSpawnStaticProjectile.c:114`, `:119`, `:137`
  (`args.unk44 = (u32)ent`). The projectile keeps `ent` as its owner (`gProjectileInit.c:226`
  `self->unkC8 = data->unk38`; `gInitKind15Projectile.c:131` `dest->unkC8 = p->unk44`), and the
  kind-15 proximity test reads the owner's own team byte (`gStepProjectileMotion.c:171-175`,
  `s1 = owner->unk18`) and skips same-team candidates (`:182`).
- Stale expectation reconciled from the C. `SecondPlayerWeaponBlockIsWiredToTheSameLevelServices`
  used to pin `second.BeamSourceWord == scene.Actor.Id | 0x8000` - player 1's source word inside
  P2's block, i.e. the bug itself. It now asserts P2's own words (`SecondPlayerWeaponTests.cs:397-399`:
  `SecondActor.Id | 0x8000`, `SecondPlayerUnit.Team == second.OwnerTeam`, plus the P1 contrast
  `PlayerUnit.Team == Weapons.OwnerTeam`). No assertion was weakened; the moved expectation
  follows `gSpawnDirectShot.c:73,76` and `gSpawnStaticProjectile.c:114,119`.
- New production-path regression. `SecondPlayerKind15ProximitySkipsItsOwnTeamAndHitsTheOpposingOne`
  (`SecondPlayerWeaponTests.cs:419-446`) fires P2's static lob (registry id `0x22`, action `5`,
  `gWeaponFireDispatch.c:256-258`) through the production split frame (`AdvanceSplitFrame` with
  P2's own pad word `WeaponInput.PrimaryMask` firing P2's own block) and walks the kind-15
  proximity test of `gStepProjectileMotion.c:168-207` against two fixture candidates placed
  0x4E20 below the launch point (inside the combined radius of `:190-195`, outside the
  region-pass pair test, as in `Kind15ProximityTests`). The own-team row (candidate team = P2's
  team 2) asserts the flight is identical to a no-candidate probe flight - the `:182` skip; the
  opposing row (team = P1's team 1) asserts the `:196-203` contact lands on the first motion
  frame (the flight deviates from the probe at position 1) and that the retirement blast reaches
  the candidate (health < 500). Only the candidates are fixtures; the shot, the frame and the
  proximity walk are production.
- Optional `TargetMotion` arm NOT taken. The C does not evidently define a player walker's
  `+0x78`/`+0x84` lead words: the only player-adjacent writer found is `gSetActorMode.c:97`
  (`obj->unk78 = obj->unk100`, a mode-2 exit copy of `+0x100..+0x108` that never writes `+0x84`).
  `LevelWeapons.TargetMotion` stays untouched and the residual stays in Open.
- Build: `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1
  --no-incremental -v q` exit 0, 0 errors, 27 warnings (base 27). Filtered retail run
  (`SecondPlayerWeaponTests|RocketSlotHitTests|SplitScreenViewTests`, `-m:1`, unpiped, rc
  captured): 0 failed / 48 passed / 0 skipped, exit 0 (base `b0779b5`: 0/47/0; +1 new row).
  Digest check: `LevelSceneRasterGoldenTests` 0 failed / 49 passed / 0 skipped, exit 0 - no
  golden digest moved. The full retail suite was not run (filtered-only per package rules).
  (`dotnet test` needs the csproj path; there is no solution at the repo root.)
- Mutation witness: restoring the old assignment (`weapons.OwnerTeam = _playerTeam;` at
  `LevelScene.cs:760`) with a `--no-incremental` rebuild produced 2 failed / 46 passed /
  0 skipped, exit 1 - exactly the new row (the own-team candidate took the `:196-203` contact:
  flight position 1 expected the free-fall y 8341, actual 7805, the `-0x8000` velocity write of
  `:197`) and `SecondPlayerWeaponBlockIsWiredToTheSameLevelServices` (expected team 2, actual 1).
  `LevelScene.cs` sha256 before = after restore
  `5eaf0fa0cf49bea18dbc26952652cff120fca22e2e38aa77a2c12033f01359c1`, mutant
  `435e16775578daf64e546099afa099f7453c3be2bc6e21de6a61f32d1a1eb581`; forced rebuild after the
  byte-identical restore, green 0/48/0, exit 0.
- Still open: Kai's `tools/FcMainMenu` playtest, the full retail suite on the exact delivery
  head, and the residuals listed in Open.
