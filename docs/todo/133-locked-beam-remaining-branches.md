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
- Half-1 locked radial: retail centres it on `c+0x50`; the port centres it on the beam end
  because there is no general `+0x50` record to read. See `gBeamPartUpdate.c:352-385`.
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
