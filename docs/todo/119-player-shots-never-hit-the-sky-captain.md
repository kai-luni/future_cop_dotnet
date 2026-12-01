## Problem

Player fire never registers on the Sky Captain. Kai's playtest after PR #45 (Precinct Assault, 1
player): the mech shoots at the Captain and no hit lands at all, not merely at the model edges.

This is narrower and stronger than Todo 60 (moving-target collision *centers*, i.e. edge shots
decided by a wrong center) and than Todo 68 (gun turrets take no damage). A complete absence of hits
means one of the earlier links in the chain is missing: no hit test for this target at all, a coarse
center far off the model, or the model-part predicate rejecting every packet. Which one it is has not
been investigated.

## Evidence

- Playtest report by Kai, 2026-12-01, after head `6e2ab3d` (PR #45): "guck mal ob der mech richtig auf
  den sky captain schiessen kann, mir scheint es ich kann keine treffer landen".
- The Sky Captain is a CSAC-style moving target: `src/FutureCop.View/LevelSceneSkyCaptain.cs:991-999`
  assigns the world origin as its coarse collision center, which Todo 60 already flags as a
  deviation from `gInitActorFromSpawn.c:243-244` / `gUpdateHoverEnemy.c:383-384`.
- Todo 113 (merged in PR #45) gave the Captain a working attack path and a real target source; that
  work says nothing about the Captain as a *recipient* of player damage.
- Not yet checked: whether a shot ever reaches `LevelSceneShotCollision` for this unit, whether the
  Captain carries an entry in the collision/registry list the shot walk iterates, and whether its
  model-part predicate sees the same frame the renderer draws.

## Task

Establish the first broken link in the retail chain for player projectile vs. Sky Captain: entity
registration in the collision walk, coarse center, then the model-part predicate. Compare against
`gTestEntityPairCollision.c:91-100` and the drone's own update, then fix only the proven deviation.
Do not substitute a distance-only hit test for the retail model-part test.

## Acceptance

- A production-path test fires at the Sky Captain through the real shot walk and observes its health
  drop; the test fails without the fix.
- The test pins the retail frame center and the part that was hit, not an invented proximity radius.
- Todo 60 keeps its own edge-offset acceptance; this todo only covers "no hit at all".

## Open

- Which map and position the playtest used, and whether any hit ever registered (e.g. occasional
  hits) has not been recorded.
- Whether the same defect affects other moving CSAC targets or only the Captain.
