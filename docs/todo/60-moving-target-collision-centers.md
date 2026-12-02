# Todo 60: Track model-space collision centers on moving targets

## Problem

The port stores the model origin as the coarse collision center for moving CSAC targets. A nonzero 3DBB frame center therefore does not move with the model's pose, so a shot near the edge can reach (or fail to reach) the model-part test at the wrong point. The outpost correction in Todo 54 does not update moving targets.

## Evidence

- PS1 `27d24db`: `src/game/gameplay-ai/gInitActorFromSpawn.c:243-244` and `gUpdateHoverEnemy.c:383-384` transform the selected frame's center by the live matrix into `obj+0x5C`. `gTestEntityPairCollision.c:91-100` uses the resulting coordinate before the model-part test.
- Port `79480ad`: `src/FutureCop.View/LevelScene.cs:382` initializes a CSAC unit's coordinate with `CoordOf` at its world origin. `src/FutureCop.Game/CsacUnitSpawner.cs:476-487` resets it to that origin during synchronization. `src/FutureCop.View/LevelSceneShotCollision.cs` binds live pose separately but does not move the coarse center for these units.
- `src/FutureCop.View/LevelSceneSkyCaptain.cs:991-999` makes the same origin assignment for the Sky Captain. Trace the retail drone lifecycle separately before applying the CSAC correction to that target.
- Playtest after PR #45 (`6e2ab3d`): player fire lands no hit on the Sky Captain at all. That is broader than this todo's edge-offset scope and is tracked as Todo 119.

## Task

Use the retail frame center and live pose to refresh the coarse center for moving targets at the matching lifecycle point. Keep the world origin available separately for movement and for the part pose. Scope is projectile pair collision, not radial recipient selection (Todo 59) or the model-part predicate itself (Todo 54).

## Parity audit

- **Writers, checked one path at a time.** `gUpdateHoverEnemy.c:381-384` (`func_800324E0`, tail reached from every non-death path) and `gTickActor.c:378-379` write the centre from the matrix at `+0x2C`; the rail mover writes it in `gUpdateFallMotion.c:121-122` and `gStepPathMover.c:254-255`; a linked prop writes it in `gUpdatePropTick.c:176-178/286-288`; the spawn-side writers are `gInitMoverObject.c:170-182` (`func_8002EED8`) and `gInitObjectFromDef.c:398`. `gInitActorFromSpawn.c:243-244` (`func_80038754`) is the mounted-part constructor, so it is **not** on the CSAC spawn path: `gInitHoverEnemy` (`func_80032180`) stores nothing at `+0x5C`, which the C run pins as `mcenter_flyer6_spawn` = 0. Retail's first hover tick therefore writes the centre before any pair test; the port holds the same transform from spawn on. `gOrientEntityBasis.c:75-90`'s fixed-yaw branch writes `basis[0]=(unk140.z,0,-unk140.x)`, `basis[1]=(0,0x10000,0)`, `basis[2]=(unk140.x,0,unk140.z)` and leaves `+0x5C` to its caller, which is the basis the port rebuilds from `DirX`/`DirZ`.
- **Delivered.** `SpawnedCsacUnit.CollisionCoordOf` (`CsacUnitSpawner.cs:610`) returns `CollisionCoord.FromModel(X,Y,Z,model,frame,basis)` for a unit with an initialized mover, and `FillBasis` (`:561`) moved to the unit so the mover update, the draw and the centre share one basis. `SyncRuntimePosition` (`:597`) and `LevelScene.cs:576` call it at the spawn and per-tick lifecycle points. The part pose keeps `Tx/Ty/Tz` = `obj+0x50`.
- **Vectors.** Six rows appended to `tests/golden/unit-movers.vectors` from the unchanged units `80032180`/`800324E0` under qemu-mipsel, with the retail CONFT 3DBB record of Cobj 42 (`mcenter_frame42`, centre `0,21,0`). The harness models `func_80010750`/`func_80010234` from their transcribed encodings (`tests/host/unit-movers/harness.c`); the C# side asserts the same record against the model the production reader loads. All eleven pre-existing rows stayed byte-identical, so the shared harness edit is behaviour-neutral for them.
- **Tests.** `MovingCollisionCenterTests` (C vectors at spawn, t1 and t6 plus the production-scene transform check) and the boundary pair test whose origin-only mutation fails at the pair decision, with a coarse-pass/part-miss control. `SkyCaptainAircraftMovementTests:178-196` replaced its origin-equality assertion with the transformed-centre contract.
- **Re-verified** on `166b9cf` without a code change: `tests/host/unit-movers/run.sh` reproduces all 17 rows under qemu-mipsel from 30 retail-identical units, so the six new rows and the eleven older ones both come out of the unchanged C. `FC_REQUIRE_RETAIL=1` retail suite: 4082 passed / 0 failed / 0 skipped (`FutureCop.Assets.Tests`) and 133 passed / 0 failed / 0 skipped (`FutureCop.Gpu.Tests`). The origin-only mutation is red in both places: dropping the `FromModel` branch of `CollisionCoordOf` fails `CsacHoverCenterMatchesTheRetailGteAtSpawnAndAfterEveryTick` on the `mcenter_flyer6_spawn_transform` row, the production-scene transform check and the Sky Captain aircraft test, while forcing the pair pass back to the world origin fails the boundary shot on the production contact decision (`MovingCollisionCenterTests.cs:98`, "the pair pass left health at 2000"). Both files were restored byte-identically.
- **Sky Captain.** The rule does apply: `gUpdateStrategicDrone.c:233` ends every path of `func_8003532C` in `func_800324E0`, so the drone's `+0x5C` is the hover writer's output, and `LevelSceneSkyCaptain.cs:575` refreshes at that same point. `SkyCaptainTarget.RefreshCoord` (`:1061-1072`) still takes frame-0 bounds at the body position, i.e. **the drone's own coarse centre is still origin-only**. That is left alone here: a wrong drone centre is one of the candidate causes named in Todo 119, and closing it is that todo's call, not this one's.

## Acceptance

- In a production scene with a retail moving CSAC model and a nonzero frame-center offset, verify the coarse center against the PS1 transform after spawn and after movement or rotation. Assert the model-part pose translation remains the model origin.
- Test a shot near a coarse boundary where substituting the world origin changes the result, and verify the production contact decision. If the retail Sky Captain follows the same rule, add its own regression and replace the existing origin-equality assertion with the verified contract.

## Open

- Sky Captain: the retail writer is verified and the origin-equality assertion is replaced, but the drone's own regression waits on the owner decision about its centre. Todo 119 covers "no hit at all" and states that Todo 60 keeps its own edge-offset acceptance, yet its first candidate cause is the same wrong drone centre, so the call belongs to one of the two; `RefreshCoord` still uses the origin. Nothing is written here either way: a regression now would pin the wrong centre, and fixing it from this todo would pre-empt Todo 119's first link.
