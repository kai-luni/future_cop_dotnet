IN_PROGRESS (task/1205b-133)

## Problem

Todo 119 fixed the main defect: the primary beam now aims at the player's lock (`b->unk6C`)
instead of the owner axis, and the locked hit goes straight to the lock with no geometric
entity test. Four retail branches of the same beam path are still not ported, so a locked
`0x0B` beam and the half-1 radial still behave unlike retail.

## Evidence

- Locked `0x0B` with an `s1` record: retail `src/game/renderer-scene/gBeamPartUpdate.c:271-281`
  aims the far end at a part vertex and takes the radius from the `s1` record. The port's
  `LockedBeam` uses the old unlocked path for this case — no C-backed representation exists for
  the part-vertex aim yet.
- Half-1 locked radial: retail centres it on `c+0x50`; the port centred it on the beam end
  (corrected below: `LiveEntity.GroundPosition` is the obj+0x50/+0x58 record). See
  `gBeamPartUpdate.c:352-385`.
- Unlocked beams: retail delivers no direct hit at all when the lock is absent. `gBeamPartUpdate.c`
  takes `if (c == 0) goto skip_callback;` at `:371-372` (the `chk_s5` branch of `:370-375`), so
  `do_cb` and therefore message 14 never happen without a lock. The port still runs its own
  segment test against `entity.Coord` (`LevelWeapons.cs:1196` onward), so an unlocked beam can
  damage an entity retail would not. **This is a deviation, not a missing extension.**
- Map trace: at walker X − `0x10000` on CONFT the outpost plateau blocks the trace and no hit
  lands — this matches retail's trace gate (`:368-372`) and is therefore correct, not a defect.
- All four were reported by the independent run that delivered the 119 fix; the delivered test
  `tests/FutureCop.Assets.Tests/SkyCaptainPrimaryBeamTests.cs` covers only the aimed hit.

## Task

1. Read `gBeamPartUpdate.c:250-400` in full and port the `s1`-record `0x0B` branch: part-vertex
   aim, `s1` radius, and its own callback condition.
2. Give the half-1 locked radial its real centre (`c+0x50`) once the `+0x50` record is
   available; until then keep the current stand-in and say so in the code comment instead of
   implying retail parity.
3. Decide the unlocked case against the C: retail delivers nothing there, so the port's segment
   test either has to go or be documented as a deliberate port-only behaviour.
4. Regression tests per branch through the shipped weapon path, each failing when its branch is
   removed. Do not weaken `SkyCaptainPrimaryBeamTests`.

## Acceptance

- The locked `0x0B` `s1` branch exists with C line references and a test that bites.
- The unlocked-beam behaviour is either gone or explicitly labelled port-only; no comment claims
  retail parity that the code does not have.
- Full `.NET` retail suite green.

## Open

### From the self-review of 119 on 2026-12-03 (author's own model, not independent)

Retail recomputes the aim point and its random scatter (`v38`) on **every** `gBeamPartUpdate`
call. The port computes the beam end once, in `LockedBeam` at fire time, so if the locked target
moves during the beam's life the beam keeps aiming at the stale point while the callback still
reaches `c` (`gBeamPartUpdate.c:236-385`). Not measured: whether a beam lives long enough for the
drift to be visible. This belongs to the same family as the branches below.

Also unsettled, and needing an independent check before 119 can be called done:
- that `ReadPlayerLockPoint` returns `c->vec` (`+0x5C`);
- that `CollisionCoord.Width` equals `c->unk6E`;
- that the `Random()` draw order matches retail's `func_80019668` sequence (the port also draws
  `WobbleSeed` afterwards);
- that `SkyCaptainPrimaryBeamTests` exercises production lock acquisition rather than a lock the
  test sets up itself. That test was written by the same model that wrote the fix and was not
  mutation-checked in that run.

## Implementation (task/1205b-133, 2026-12-05)

- `LevelWeapons.LockedBeam`: the locked `0x0B` `s1` branch of `gBeamPartUpdate.c:271-281`.
  `s1->unk1E < 4` aims at part `(s8)unk1E` of the lock's instance through the new
  `LevelWeapons.LockedPartVertex` wiring (`LevelScene.EnableFiring`: `UnitPartVertex` for units, the
  Captain's body basis otherwise) with fp clear (:273-275); otherwise the scatter radius is
  `s1->unk34 << 4`, or `c->unk68 >> 1` when the word is negative (:276-281). The fields are read by
  `RibbonParams.FromSpawnRecord` (+0x1E, +0x34). The callback condition is unchanged: the shipped
  record 0x03 has `s3->unk0E == 0`, so `chk_s5` (:368-372) delivers unless the map trace hit.
- `LevelWeapons.DeliverLockedBeamHit`: the locked half-1 radial is centred on `c + 0x50` (:358),
  read from `LiveEntity.GroundPosition` (obj+0x50/+0x58). Stand-in, labelled in the code: the y word
  (+0x54) has no general record and the +0x5C y stands in; func_800410BC does not read it on this
  call (planar distance, band and cone off).
- Unlocked beams: the port's segment test is kept and labelled `PORT-ONLY DEVIATION` in the
  `DeliverBeamHits` remarks; retail delivers nothing there (:376-377).
- Tests: `tests/FutureCop.Assets.Tests/LockedBeamBranchTests.cs`, four tests through the held
  trigger on the CONFT scene with the production lock-on. Each one fails under the mutation that
  removes its branch (s1 radius -> definition radius, part-vertex branch off, radial centre ->
  beam end, half-0 unlocked beams skipped).

## Open

- The part-vertex aim is unreachable with the shipped CONFT data (column 0x32 carries `0xFF` at
  +0x1E); its test loads the retail mission with that single byte set to 0.
- The `+0x54` y of the `c + 0x50` blast centre is a labelled stand-in (see above).
- The unlocked segment test remains a port-only deviation; removing it means reworking the tests
  that use an unlocked beam to drive message 14 (`BeamRadialSpreadTests`,
  `BeamGroundClipSpreadTests`, `RetirementChainHookTests`, `UnitHitAndDeathAnimationTests`).
- The per-frame re-aim of the 119 self-review above is still open.
