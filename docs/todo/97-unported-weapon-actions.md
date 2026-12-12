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

All five families are settled on `task/t97`: `0x05`/`0x09` and `0x0D` are ported, `0x0F` is
ported where the shipped data reaches a consumer, and `0x11` is proved inert for the shipped
columns. Each new test drives the shipped id through `LevelScene.AdvanceSoloFrame`
(pad -> `LevelWeapons`) or the shipped spawn record through its production path, and each was
shown red with its production change removed or inverted.

### Family 0x05 / 0x09 - kind-15 motion and proximity contact (closed)

- `gStepProjectileMotion.c:166-208` is ported whole into `LevelWeapons.DetonateOnProximity`:
  owner-id drop (:165-167), the `+0xD2` gate (:168-169), the walk of D_800A8F90 with the id
  (:180), kind 0x0B (:181), team (:182) and `+0x24` bit 0 (:183) rejections, the 0xFFFF delta
  bound (:187-189), the combined-radius comparison (:190-195) and the contact record of :196-203
  (lifetime 0x12C, velocity `(0, -0x8000, 0)`, radius cleared, gravity 0x8000, spin angle cleared,
  control word `(unkD0 & 0xFE) | 2`). **Corrected in the PR 60 review:** the contact *clears* bit 0
  of `+0xD0` and sets bit 1, so it does not stop the shot. The motion gate of :208 stays open, the
  shot keeps falling under the 0x8000 gravity of :242-245, spins (:215-217) and lives the 0x12C
  lifetime until it retires on the ray (:257), the landing (:233) or the lifetime (:268). Only the
  landing writes bit 0 (`self->unkD0 |= 1`, :234). The blast is therefore the ordinary message-4
  blast of that retirement, never a blast at the contact point.
- The sweep continues after a hit: `s4`/`s5` are cached before the loop (:172-173), so the cleared
  radius word does not change the comparison and a later candidate of the same sweep can match too.
  The earlier note that "the cleared radius cannot match again" was wrong. The port keeps the
  sweep; each match repeats the :196-203 writes, which are idempotent.
- The radius word is the spawner's `args.unk4A`: `gSpawnStaticProjectile.c:142` carries
  `obj+0x04` (def + 0x10, `0x0400` in CONFT) into `gInitKind15Projectile.c:133`, while
  `gSpawnJitterProjectile.c:173` writes zero. Action 0x09 is therefore inert for proximity by
  construction, and the code comment says so instead of leaving it ambiguous.
- `LevelScene.EnableFiring` wires `LevelWeapons.OwnerTeam` from the player record's `+0x18`
  (`_playerTeam`), the C's cached-owner team.
- Not ported: `gSpawnEntityPrimaryType(self)` (:204), i.e. the map-occupancy spawn of
  `func_8003BC0C` (`gSpawnEntityPrimaryType.c:50-59`). The port has no node to add for it; the shot
  itself keeps flying and its message-4 retirement blast (`gHandleProjectileMessage.c:89-90`) is
  applied where it retires. The spin step (`unkD1 += step`, :215-217) is kept as
  `Kind15Motion.Spin`; the `gBuildRotationMatrix` output is visual and unported.
- Tests (`Kind15ProximityTests`): `StaticLobContactKeepsTheShotFallingAndBlastsAtRetirement` (id
  0x22: the contact lands on the first motion frame at the launch point, the next frame steps the
  shot 555 units down, the following frames keep descending, the shot retires on its 0x12C lifetime
  after 60 steps at a position that is not the contact point, and the single blast arrives on that
  last frame), `ProximityContactBoundaryMatchesTheCombinedRadius` (a 0x7800 candidate counts 900 of
  the 1024 and is taken on the first frame, a 0x9C40 one counts 1525 and is left alone),
  `JitterLobHasNoProximityStage` (id 0x24 flies through the same candidate), and
  `ProximitySkipsExcludedCandidates` / `ProximitySkipsTheFiringTeam` (each rejection keeps the
  untouched probe flight; the other team byte takes the contact and keeps flying).
- Mutations: removing the contact call -> 2 red; removing the team gate -> 1 red; removing the
  kind-0x0B gate -> 1 red. Review of PR 60 added two the earlier suite let through: flipping the
  contact `velocity.y` to `+0x8000` -> 2 red, and shifting the combined-radius term
  `((r + 2h) * r) >> 13` -> 1 red; shifting the distance sum `(d >> 4)^2 >> 13` -> 2 red.

### Family 0x0D - dome upkeep and contact (closed)

- `gUpdateDomeFieldEffect` (`func_8005D8F4`) now runs in full for the owner block, from
  `LevelWeapons.UpdateDomeAmmo`: the damped spring of :202-206 toward the target radius
  (taken from the radius before the update, `v48`, with `twice` and `scale` of :207-208), the
  unarmed reset of :385-388, and the contact walk of :302-368 - id (:305), team (:308) and
  `0x01000084` (:311) rejections, the `+0x4E * 16` broad phase (:314-326), the owner-facing dot
  test of :327-331, the narrow phase of :332-340, the `-0x10` radius kick (:345) and message 0xE
  with kind byte 8, the player's `+0x14` as source and the block's `+0x50` as damage for every
  candidate kind but 2, 7 and 0xF (:350-365, whose 1-in-8 0x12C draw is ported; the 1000-damage
  branch needs flag bit 4 of the block and is not).
- `gWeaponEffectUpdate.c:89-92` now copies the firing half's parameters into the block: interval
  (def + 0x0A), target radius (def + 0x0E, `0x333` for the shipped id 0x05), contact limit
  (def + 0x10, raised to `low * 8 / 5` = `0x51E`) and base damage (def + 0x0C, `0x14`).
- **Corrected in the PR 60 review:** the owner-facing dot test of :327-331 *is* in the branch the
  port implements and is now ported. It is gated on `+0x18` bit 4 of the dome mesh, which
  `gWeaponEffectUpdate.c:82-88` sets while the slot counter is spent (`<= 0`) and clears while it is
  positive; the port models the spent state (the random 0x12C draw branch, no block flag bit 4), so
  a candidate behind the owner's `+0x44/+0x48/+0x4C` axis - `gVectorDot(delta, &unk30) < 0`
  (`gVectorDot.c:50-69`) - is skipped. The earlier note called that test visual and unported and the
  port hit candidates behind the owner that retail skips.
- Not ported, all visual: the 3x4 matrix copy, the twelve lobe arcs of :238-244 (`gSpawnLobeArc`)
  and the armed-lobe sprite of :370-376.
- Tests (`DomeFieldContactTests`): `DomeFieldContactExpandsWithTheSpringAndDeliversTheBaseDamage`
  (a 0x5000 candidate is untouched on the armed frame and contacted on the exact third armed frame,
  the one the shipped spring produces, then once per frame with the 0x14 damage word and the player
  source), `DomeFieldContactSkipsTheCandidatesBehindTheOwner` (two candidates at the same distance,
  only the one in front is contacted) and `DomeFieldContactSkipsRejectedCandidates` (broad phase,
  `0x84` flag, team byte).
- Mutations: removing the contact call -> 1 red; replacing the spring with a constant target
  radius -> 1 red. Review of PR 60 replaced the loose `firstHit >= 2` with the exact frame and added
  two the earlier suite let through: the spring gain `* 2` -> `* 4` -> 1 red, and dropping the
  direction test -> 1 red (flipping it -> 2 red).

### Family 0x0F - the cell-event word (consumed and ported; the shipped weapon's branch is inert)

- The previous audit reported `+0x2E` as only the event id of `gHandleObjectEventMessages.c:105`.
  That is one of five readers. Searched as the literal offset (`0x2E`, `unk2E`, `field2e`,
  `eventId`, `->event`) over every C file, as the definition-pointer dereference
  (`lw $v0, 0x20($s0)` then `lhu $v0, 0x2E($v0)`) in `asm/us/main.s`, and through the
  `Source`/`Def`/`Sub`/`Unk5C048Def` struct views:
  1. `gSpawnObjectFromTable.c:411-417` - strength `+0x2E` and radius `+0x30` of a
     `gApplyRadialContactDamage` (`func_800410BC`) blast at the spawn point; a non-positive
     radius sends the new object message 9 instead (:415).
  2. `gTickEffectNodes.c:116`, `:144`, `:146` - the truthiness gate of the `func_8006D520` call
     (asm `0x8006D8D4`, `0x8006DB6C`, `0x8006DBBC`).
  3. `gDrawGroundMarker.c:103` (`func_80041428`) and `:131` (`func_800413EC`) - the strength
     argument of both wrappers.
  4. `gHandleObjectEventMessages.c:105` - the event id of `handler->callback(14, ...)`.
  5. `gHandleBeamObjectMsg.c:167` - `def->event` handed to `gCreateRibbonBeam` (ribbon kinds only,
     never a kind-0x5C cell).
- Ported: reader 1, on the installed D_800A7040 record. `SpawnRecordCell` now carries `+0x2E`
  (mutable) and `+0x30`; the store of `gWriteCellEventValue.c:59-61` goes through
  `MapObjectRegistry.SetSpawnCellEventValue` (kind-0x5C guard of `:59`), so the write and the read
  share one word again, and `LevelScene` wires `OnRadialContact` to
  `RadialContactDamage.Apply` (no source record: `D_8009F374` is 0 on this path).
- Shipped records that exercise it: row 0 column `0x47` (kind 0x57, `1000` / `119`) and row 1
  column `0x6B` (kind 0x5C, `50` / `20291` - superseded in the bank by a later kind-0x5A record).
- Inert for the shipped weapon: column `0xAA` is kind 0x5C with `+0x2E = 0x12C` and `+0x30 = 0`,
  so `:412-415` takes the message-9 branch. That branch needs the table objects' `func24` chain
  (`gHandleDomeMeshEffect.c:92` -> message 9 -> `gHandleObjectEventMessages.c:99-113` -> the
  anchor's link -> the *player's* handler), and the delivered record is the 12-byte
  `struct Unk3C980Event` while `gHandlePlayerHitMessage.c:82-88` reads `+0x1A`/`+0x24` of it - past
  its end. The port keeps no such chain and the store is a no-op on the value anyway: the firing
  half's `def + 0x0C` is `0x12C`, exactly the word the level already holds.
- Readers 2/3 read the same word while the object lives. For column `0xAA` the gate opens
  (`300 != 0`) and the width `+0x4C` (`58982`) already exceeds the limit `+0x38` (`2048`), so the
  object retires on its first tick and `func_8006D520` runs there (`+0x9A != +0x12` after the
  growth of `+0x34`). What it does not reach is a candidate: the banded wrapper's inner dead zone
  is the previous width shifted left by four (`58982 << 4 = 0xE67E0`), far above the whole culled
  entity range, so `func_800410BC`'s `d >= D_8009F324` test rejects every object. Not ported:
  recorded instead of invented.
- Tests (`CellEventConsumptionTests`): `ShippedCellEventRecordsBlastAtTheSpawnPoint` (column
  `0x47` blasts a probe 100 units inside its 119 radius and not one at 500; column `0xAA` spawns
  without a blast), `ShippedCellEventWritesTheInstalledRecordAndBlastsNothing` (id `0x23` writes
  `0x12C` into the installed word and no candidate of the cell takes a hit),
  `CellEventStoreIgnoresNonDomeMeshRecords` (the kind-0x5C guard).
- Mutations: dropping the contact call -> 1 red; dropping the 0x5C guard -> 1 red; dropping the
  bank write -> 1 red; installing the first record of a cell instead of the last -> 2 red.

### Family 0x11 - the attach node's sweep (confirmed inert for shipped data)

- The gate is `gHandleBeamSweepEffect.c:99` and `:105`: `obj->unk20->type == 0x57` reads the
  spawned object's definition kind at `+0x04`. Every reader of the node payload words
  `+0x1C/+0x1E/+0x2B` sits behind it: the lifetime tick and `gSweepBeamSegments`
  (`gHandleBeamSweepEffect.c:106-121`, `func_8005C344`), and the contact spawn
  (`gSweepBeamSegments.c:167-168`, `gSpawnBeamContactImpact.c:44-46`).
- Shipped enumeration, all five PA missions: every half with action `0x11` spawns row-1 column
  `0x64`, and the *installed* record of that column is kind `0x59`. The bank holds a kind-0x57
  record first (payload `+0x32 = 4`) and a kind-0x59 one last (`+0x32 = 0x2000`);
  `gInstallSpawnRecord` (`8003C404.c:55-69` with `8003C2A4.c:68,80-83`) replaces the slot, so the
  0x57 record is never the live one. No shipped action-0x11 column resolves to the emitter kind.
- Not ported, and inert for that reason: the segment sweep, the target-lifetime tick, the payload
  words `+0x1E/+0x2B` and the `D_800A22B0` sprite pass. `+0x1C` is kept as
  `WeaponEffectSpawn.ParamWord` (`gAttachPartEffect.c:254`); the other two are not written
  because nothing can read them for kind 0x59. `D_8005CA04` additionally has no caller in the
  decompiled corpus - only its address is taken (`asm/us/main.s 0x8005CDDC-0x8005CDE0`,
  `gAttachPartEffect.c:244`) - so the sweep is blocked on an update loop the original does not
  expose. A future 0x57 attach column must port `gHandleBeamSweepEffect` first.
- Test: `NoShippedAttachmentColumnSpawnsTheEmitterKind` asserts the installed kind of every
  shipped action-0x11 column across the five PA missions, plus the double install of column
  `0x64` and the wins-last rule.
- Mutation: installing the first record of a cell instead of the last -> that test and the
  kind-0x5C guard test red.

## Open

- `ShippedActionConsumesAmmoAndDispatches` still guards the dispatch of all five ids (sound,
  ammo, kind-15 launch, dome toggle, cell-event column/kind/value, attached node
  column/kind/lifetime). It is an entry-point guard only, as the parity audit asked.

### Loadout reachability (closed, 2026-12-09)

All five ids are offered by shipped data. No pad script equips a weapon: the only route from
retail data into a player slot is the front-end loadout screen.

- **Selector.** `gLoadoutTable` (`D_8009C0A8`, `gClampLoadoutSelections.c:10`,
  `gDrawLoadoutScreen.c:8`) holds the three row lists - primary `D_8009C030`
  (`gDrawLoadoutScreen.c:99`), heavy `D_8009C050` (`:100`), special through the pointer word at
  `D_8009C0D0` (`:102`). `gInitSelectionIndices.c:53-60` swaps that word: `D_8009C090` with four
  rows while `gGameSession +0x5C == 1` (Precinct Assault), else `D_8009C070` with five. Row byte
  +0 is the weapon id; +1/+2 are the row's atlas sprite ids and +4 the text id of its number
  (`gDrawLoadoutListRow.c:53-55`). Port: `PrecinctAssaultData.LoadoutRows`,
  `LoadoutList0Address`/`LoadoutList1Address`/`LoadoutList2SplitOnAddress`.
- **Row limits.** `gInitSelectionIndices.c:70-84` sets the column minimum to 1 unless the
  unlock word (`gGameSession` +0x8C/+0x90/+0x94, written by `gApplyPasswordUnlocks.c:222-227`
  and restored from the profile) is set, takes the maximum from the mission record
  (`D_8009B4E4` +0x19..+0x1B) and clamps the cursor; `gClampLoadoutSelections.c:47-59` resets a
  row above the maximum to the minimum. All five PA records (`D_8009B72C` = 3, 7, 10, 15, 6)
  carry `4 / 3 / 3`.
- **Write.** `gFinalizeMissionLoadout.c:83-88` stores the confirmed row bytes of the three
  columns (and of both ports) into `gGameSession[10..15]`.
- **Slot.** `gResetActorAndPlaceView.c:224-235` copies them into the player block
  `+0x90..+0x92`; `gResetPlayerWeaponLoadout.c:78` resolves them with `gRegistryFind`. Port:
  `PrecinctAssaultFrontEnd.InitSelectionIndices`/`FinalizeMissionLoadout` (`:332-407`),
  `LevelScene.EnableFiring` -> `LevelWeapons.Equip` (`LevelScene.cs:383`), host row cursor
  `tools/FcMainMenu/MenuFlow.cs:244`.

| id | action | column / row | offered | note |
|----|--------|--------------|---------|------|
| `0x05` | `0x0D` | primary / 0 | yes | row 0: confirm needs the column unlock word (+0x8C) |
| `0x12` | `0x11` | heavy / 2 | yes | row 2 of 4, limit 3 |
| `0x22` | `0x05` | special / 2 | yes | row 2 of the four-row PA list, limit 3 |
| `0x23` | `0x0F` | special / 3 | yes | last PA row; the five-row Crime War list puts it on row 4 |
| `0x24` | `0x09` | special / 0 | yes | row 0: confirm needs the column unlock word (+0x94) |

- **Row 0.** Retail's row-cursor update is not in the decompiled corpus - the loadout item table
  is data only (`D_8009B760`, "nonmatching" in the asm split) - so whether the cursor can step
  onto row 0 without the unlock word cannot be proved from the C. The port's host wraps at the
  column minimum (`MenuFlow.cs:244`), i.e. row 0 needs the word; the shipped rows are the same
  either way. Not established: the retail cursor's lower bound.
- **Negative result (the pads).** Every RPNS pool of the 15 shipped mission files was decoded -
  the 5 PA files and the 10 CW files including `FE.MIS`: 1311 NUL-terminated scripts, plus every
  one of the 23000 pool bytes tried as a script entry offset. No instruction writes
  `gGameSession[10..15]`: no store (`29`), add/sub (`48`/`52`) or inc/dec (`21`/`25`) carries that
  index, and none of the 517 session writes and 690 session reads in those scripts has a computed
  index - every one is a literal, so no operand path can reach the loadout words either. The
  session words the pads do write are 25/26 (score), 27..34 and 40..43 (counters), plus the
  pointer bank at `+0x39`; the purchase path spends score and fires spawner commands (op 60).
  `Csac`/`Cact` gate scripts are a single `0x00` (see `docs/precinct-assault-map-objects.md`).
  So the menu row tables are the only source of a weapon id, and all five ids come from them.
- Tests (`PlayerLockAndWeaponActionTests`): `LoadoutRowsOfferEveryShippedWeaponAndTheMissionLimitsAllowTheRow`
  (row bytes, the 4/3/3 limits of all five PA records, the CONFT registry id and action of each
  row, the five-row list's row 4), `RowZeroOfAColumnOnlyReachesTheConfirmWithTheColumnUnlock`
  (init raises a row-0 start to 1 and the confirm then yields the row-1 id; with the unlock word
  the confirm yields `0x05`/`0x24`), and `ConfirmedLoadoutRowEquipsTheShippedIdAndTheSoloFrameFiresIt`
  (all five ids confirmed through the host loadout screen, then fired through
  `LevelScene.AdvanceSoloFrame` on their own slot: ammo -1 and the family marker of
  `ShippedActionConsumesAmmoAndDispatches`).
- Mutations of the new tests: the heavy column cut to three rows -> 1 red; `0x23` moved to row 2
  -> 1 red (the scene case, since the confirm then writes `0x22` into the special slot).
- Run of 2026-12-03: an independent expert confirmed the dispatch-level handling
  (all five actions consume ammo, queue the sound and take their branch) and that none of them
  is inert. This run closed the kind-15 proximity family (0x05/0x09) and the dome contact family
  (0x0D).
- Run of 2026-12-04: the `0x0F` word was traced to four readers the earlier audit had missed, and
  its spawn-time consumer is ported; both `0x0F` and `0x11` are closed as inert for the shipped
  data (see Implementation).
