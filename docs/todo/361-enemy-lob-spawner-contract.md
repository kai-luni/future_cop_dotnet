## Problem

The enemy weapon dispatcher can reach a lob-attack action whose spawn callback is unbound, and the port then throws `NotImplementedException`. X1 reported this on LAX2, M3A and OV; the final reviewer confirmed the throwing branch but did not replay a mission crash.

## Evidence

Status: partial — pkg 1230 round-2 fixes player-lob message-4 timing; shared projectile-list and enemy blast scheduling (TODO 377), radial ordering (TODO 375), Kai playtest, mission census, burst-child call and map-death effects remain open.

The player and enemy kind-7 blast carrier is message 4, not message 6:
`jtbl_80011380` entries 3/5 at `asm/us/main.s:1548-1560` route to `0x80036FCC`
(`gUpdateLinkedDamageSource.c:62-64`) and `0x80036EE0` (motion), respectively.
The player shot moves once after contact, blasts in the deferred walk, and is retired
without a blast on the direct 0x58000 leash exit. Beam radial calls are in the beam
update (`gBeamPartUpdate.c:352-365`); kind-0xF and direct blasts are message 4
(`gHandleProjectileMessage.c:89-93`, `gHandleDirectShotProjectile.c:163-174`).
The port's enemy-shot tick runs after its deferred phase, and the player weapon blocks retire
outside the shared entity walk; exact scheduling and mixed-shot order remain open in TODO 377.

The scheduler-fired `CW/M3A.MIS` record-267 lob now reaches the player; the regression checks
116 damage at distance 4096 against the existing QEMU-MIPS oracle. Suppressing the separate player
walk or the player's message-9 base countdown each makes it RED; byte-identical restoration and
forced rebuilds are GREEN. This one case does not establish the full culled-list parity tracked in
TODO 375.

### Delivered at this head

The scene binds `OnSpawnLobShotArgs` and drains the real army and Sky Captain
requests into kind-7 projectiles. LAX2 record 22 and M3A turret 267 are
exercised from their production schedulers; OV record 330 exercises action
0x14 and four colocated newborn children. This does not establish every
shipped mission's normal-play reach. HK, JOKE, OVMP and SLIM were only a
records census. M3B records 27 and 357 start with scheduler flags `0x0100`
and `0x01A0` respectively, and OV record 455 starts with `0x0106`:
`gStepAttackScheduler.c:172` blocks firing on bit `0x100` until command
`0x1E` with a nonzero argument clears it (`gApplyAttackCommands.c:88-93`).
No such command has been demonstrated for those M3B records; their reach
is unproven, not established by their weapon definition.

`gRunSoloSessionFrame.c:180-183` and split-frame `gRunSessionFrame.c:228-231` step message 6,
process message 4 and only then sweep pairs. Map-dead shots no longer deliver pair contacts;
contact-dead lobs take the next message-6 step before the message-4 blast. Regressions at this
head, each with a mutation proof (RED on the mutated arm, byte-identical restore, GREEN rebuild;
LevelEnemyFire.cs sha256 aee2df4a8e13eb3ae52878240c95eb813de64b7fb241dffbc492701346e5ff17
before and after):

- `EnemyLob_MapDeathPrecedesPairSweep` (new): a two-pass fixture flies the scheduler-fired M3A
  record-267 lob; pass 1 discovers the fatal frame and pre-step position from production
  observations only (the exact QEMU-MIPS func_800410BC(200, 9824, d=4096) falloff 116 at
  dx=0x1000 proves the blast centre is that pre-step position), pass 2 replays the deterministic
  script and waits a pair-capable receiver there. The receiver takes no message 11 while the
  blast lands. Mutations: removing the mapHit retirement RED ("did not leave flight");
  delivering contacts before the map-death retirement RED (receiver took Record 267).
- `EnemyLob_ContactBlastIsDeferredUntilNextMotionStep` (strengthened): the next-step blast
  centre is pinned without port helpers — `gStepBurstProjectileMotion.c:136-143` biases only
  the velocity Y word, so the next step repeats the observed planar step; a listener at
  contact + that step takes 199 (the C fixed-point falloff maximum for planar d in [0, 49],
  see the coverage caveats) and a listener at the contact position takes strictly less.
  Mutations: immediate detonation on contact RED (blast in the contact frame); suppressing
  the extra step RED (199 became 192, the falloff at d≈378).
- `EnemyFireSceneTests.ArmyDirectShotDamagesAnEnemyTankButNotTheOwnerRecord` now asserts the
  retail retirement timing: the contact-dead direct shot is still in flight after the contact
  tick and retired by the following advance (`gRunSoloSessionFrame.c:180-183`,
  `gProcessDeferredEntityUpdates.c:59-60`, `gHandleDirectShotProjectile.c:144-155`,
  `gRetireEntityBase.c:141`, `gBuildSingleViewObjectGrid.c:99`). Mutation: immediate
  retirement on contact RED (ShotCount 0 instead of 1 after the contact tick).

### Merge with TODOs 357-358 (merge `1ac3281`)

- The merged contact pass called the projectile first for every pair, so the LAX2 record 22 receiver,
  spawned after the lob, read health -1 instead of 0x28. Retail calls the newer list entry first;
  `DeliverContacts` now follows that order (C chain and mutation proof in TODO 357). Burst children
  take their list position when they are allocated (`gAllocAndLinkEntity.c`).
- `DetonateLob` and `DetonateDirectShot` no longer send message 4 to a player below zero health; the
  next frame's deferred pass does (TODO 357).
- The LevelEnemyFire.cs hashes above belong to the pre-merge head.

### Burst-child SecondaryColumn (review F3) — no-divergence settlement

Retail calls `gSpawnTypeAtOwner(new, unkB5, 0, 1, 0)` for each burst child
(`gStepBurstProjectileMotion.c:173-175`; asm func_80036BD4 at 80036E18-80036E38: a3 = 1 is the
bank, the column is the parent's unkB5, the owner is the newborn child). unkB5 = data+0x4A =
the spawn request's a8 parameter = `s2->unk1B` = definition W1B (func_8005E9E4 stack layout:
args at $sp+0x28 so data+0x4A sits at $sp+0x72, the 9th stack parameter; caller
`gFireEntityWeapon.c:264-266` passes `s2->unk1B`). `gSpawnTypeAtOwner.c:88-90` returns 0 when
`D_800A7040[row][column]` is empty, before any owner handling. An independent parse of the Csfx/
Cact streams of all 15 shipped missions (row switches per `gParseCsfxChunks.c:79`, installations
per `gInstallSpawnRecord.c:68`) shows the only shipped burst (type 0x14) definitions are OV key 6
(W1B = 0xE2) and M3B key 15 (W1B = 0xDD), and neither column is ever installed in bank 1 (both
are bank-0 only; bank 1 holds ~112 other columns per mission). Retail's child call therefore
returns 0 and spawns no effect for every shipped burst definition, and the port — which stores
`SecondaryColumn` but never reads it — matches retail on all shipped data. No production change
was made (no-divergence settlement). Open residual: the port never models the call, so a future
mission whose burst W1B column exists in bank 1 would diverge, and the attached-owner lifecycle
(owner = newborn child) is unmodeled in the port's enemy-fire path and unverifiable on shipped
data. Do not substitute a stationary effect or fabricate a bank record.

### Open fidelity gaps

- Map-dead and leash-death impact effects remain unported: `gRetireEntityBase.c:131` spawns the
  retiring entity's slot types when unk20 != 0, and unk20 = data+0x48 = definition W1A
  (asm-confirmed: func_80036940 at 80036974-8003697C reads data+0x48 into self+0x20; the
  func_8005E9E4 stack layout puts obj+0x0E = descriptor+0x1A at data+0x48). The
  `gSpawnEntitySlotTypes` bank resolution and the port's occupancy-only treatment of entity-slot
  columns are unverified, so no effect is spawned and none is claimed.
- Enemy action 9 jitter still lacks a production spawner binding; definitions occur in LAX1,
  M2C, M3B and OV, but armed-record reach is unchecked.
- `EnemyWorld.OnSpawnLobShot` and the never-cleared `LobShots` diagnostic remain in
  `EnemyEntities.cs` (outside this rework's file scope); `EnemyShotView.Age` remains exposed
  but unused by any test. These are not claimed fixed.

### Coverage caveats

- C-source-reading-only coverage: the F3 settlement above and the 199 centre value rest on C
  reading plus the disc census, not on executed retail behavior. The 199 derivation
  (amount(d) = ((9824 - d) * 87438200) >> 32 for this lob, from
  `gApplyRadialContactDamage.c:146-171,194-205`) reproduces the QEMU-MIPS oracle points 116 at
  d=4096 and 74 at d=6144 but was not itself QEMU-run; it pins the blast centre to a 49-unit
  box, not exact coordinates. An exact pin would need a QEMU run of the lob step.
- Some expectations remain calculated using port helpers: launch basis, rotation,
  lob solve/lift/length, static-lob part grids, and JOKE/M4A1 easing/normalize.
  They are not independent C/disc goldens. The weak former Part 3 was removed;
  the OV colocated-child assertion fails when burst allocation is disabled.
  Tests of M4A1 paths that inject requests remain adapter checks, not scheduler
  reach evidence.
- Kai's playtest, the full mission census and the effect regressions above remain open.

- Historical baseline: before the candidate, `EnemyWeaponFire.cs` could reach an unbound lob callback. The current `OnSpawnLobShotArgs` binding is described above.
- Retail: `gWeaponFireDispatch.c:248-253` and `gFireEntityWeapon.c:260-267` call `gSpawnLobShot` (`func_8005E9E4`, `gSpawnLobShot.c:52-60`) for these actions.
- The X1 report names LAX2, M3A and OV as shipped missions with the throwing reach; this lead verification did not independently replay those mission binaries.
- Exact shipped definition bytes and normal-play reach remain to be pinned for the remaining census.

## Task

Census the shipped weapon definitions and mission records for actions 4 and 0x14, pin `gSpawnLobShot`, and bind the real production spawner or record a measured negative for each reported mission. Do not silently suppress the action or replace it with a different projectile.

## Acceptance

- Production-path evidence for every shipped mission that can select the lob action, with the exact record/definition offsets and callback binding.
- No `NotImplementedException` on a reachable production path; an unreachable reported mission needs a measured negative and its C/disc evidence.
- A regression test with mutation proof, plus Kai's gameplay check for the affected missions.
