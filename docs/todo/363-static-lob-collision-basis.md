Status: **PARTIAL — implementation and targeted mutation regressions delivered; visual/gameplay and evidence gaps remain open.**

## Problem

The two projectile contact paths disagree about the static lob's model basis: the enemy-fire pair pass uses the current flight basis, while the player-weapon query path forces the launch `+z` basis. The shipped static-lob models are off centre, so the two paths can test different part poses.

## Original evidence at task opening

- Port: `src/FutureCop.View/LevelEnemyFire.cs:553-558` builds the enemy-fire shot coordinate from `ShotMotion.FlightBasis(new[] { shot.DirX, shot.DirY, shot.DirZ })`. `src/FutureCop.View/LevelScene.cs:4710-4719` instead gives an action-5 static lob the launch basis `FlightBasis([0, 0, 0x10000])`, with a comment that the shipped models are off centre.
- Retail: `gStepProjectileMotion.c:215-218` rebuilds the rotation matrix only for the spin-controlled kind, and the shared tail at `:262-265` derives direction from velocity. The exact basis used by the static lob's pair query and model transform is not yet pinned.
- `gInitKind15Projectile.c` is the cited initialization family, but the static lob's launch/query basis still needs a direct C/asm and shipped-model measurement.
- Accelerating enemy-bolt speed is a separate residual in TODO 362.

## Delivered evidence (reference C `b0b3084`)

- `gSpawnStaticProjectile.c:126-146` queues kind `0x0F` with zero velocity. `gInitKind15Projectile.c:146-155` (`func_80037064`, asm `0x80037180–0x800371E0`) substitutes `+z` for zero velocity, otherwise normalizes, then builds the matrix at `+0x2C` with `gBuildBasisFromAxis` (`func_800193F8`). `gStepProjectileMotion.c:203,215-218` replaces it with an X-spin matrix only after the proximity control bit is set; `:262-265` changes direction/speed from velocity without replacing that matrix. `gHandleProjectileMessage.c:70-73` transforms the frame centre with it; `gTestEntityPairCollision.c:91-100` consumes that pose. Kind-7 instead rebuilds its basis from live direction (`gHandleProjectileMsg.c:146-157`); kind-2 does likewise (`gGuidedProjectileUpdate.c:553-568`).
- `4d186628483a7002849f375dcdaa19db7800123c` retains the launch matrix for kind-15, gives proximity spin precedence, and uses the result in player projectile query, pair contact, impact metadata and draw. Kind-7 and direct shots use the live basis. This is a bounded change, not a claim that an enemy action-5 shot is naturally produced. The later integration's `entityFirst` contact ordering is unchanged.
- Retail disc census from independent byte scan of 15 `CW/*.MIS` and `PA/*.MIS` files: 159 enemy type-`0x62` definitions, **zero** actions 5 or 8, four action 9: `CW/LAX1` key 8, `CW/M2C` key 3, `CW/M3B` key 3, `CW/OV` key 9. Definitions alone do not prove producer reach; the enemy action-9 jitter spawner is unbound in this port. Player weapon `0x22` action 5 has CONFT frame-0 centre `(-16, 36, 0)`, half-extents `(83, 35, 94)`; `0x24` action 9 has centre `(0, 0, 0)`, half-extents `(53, 61, 46)`.
- QEMU provenance correction: the unmerged `b0aaef7` doc said **“`mover_objects_test.sh` (ALL PASS, 257 checks / 63 cases, confirming `basis_axis_posz` …) and `rotation_test.sh` (ALL PASS)”**. Neither script establishes that basis vector: reference `tests/host/mover_objects_test.sh:35-36` lists eight other units, not `800193F8`; `rotation_test.sh:29-34` compiles `gSinCos` and `gBuildRotationMatrixVariant`, not `gBuildBasisFromAxis`. The cited text was never merged here. The actual vector comes from port `tests/host/unit-movers/harness.c:643-679` and `tests/host/unit-movers/run.sh`: real retail-identical `func_800193F8` for `+z` gives `[65504, 0, 0, 0, 65504, 0, 0, 0, 65536]`. The harness uses software stand-ins for reciprocal square root and COP2 cross product; it is not a hardware-GTE measurement. Local script exit 0, golden vectors PASS (30 retail-identical units, qemu-mipsel).

### Regression and mutation evidence

`BaseEntityShotQueryTests` includes shipped-model falling and spinning pair/query coverage, and these follow-up cases: `PlayerKind7_UsesLiveFlightBasisAfterItsArcChanges` fires 0x20 action 4 through its special slot after resupply/half-B depletion; `StaticLob_ImpactActorReceivesRetainedBasis` fires 0x22 through its special slot and observes the real column `0xA7` kind-59 impact actor and its placement matrix (`gBuildNodePlacement.c:283-305`); `SecondPlayerStaticLob_DrawUsesItsRetainedBasis` selects/resupplies 0x22 for player two, verifies the retained draw basis and renders with and without the shot. Test receivers are controlled collision fixtures, not shipped enemies. Kind-7 compares the port's live-basis helper (independently vector-tested in `ShotFlightBasisFixedPointTests`), so it specifically guards stale capture rather than independently proving every matrix coefficient. The P2 image comparison proves submission changes pixels, not that the pixels independently establish orientation.

The former action-9 draw/query test computed its expected basis using the production helper under test; it was removed rather than passed off as an independent oracle. Action-9 speed coverage remains, but independent action-9 retained-basis coverage is open.

Each following mutation was applied separately on the integrated code, built with `dotnet build ... -m:1 --no-restore --no-incremental` (exit 0), and its named focused Retail test failed (exit 1, 0 passed/1 failed/0 skipped); original bytes were copied back and verified by `cmp` (exit 0) and SHA-256, then a forced rebuild and the same focused test passed (build/test exit 0, 1/0/0):

| Mutation | Mutant SHA-256 | Test failing | Restored SHA-256 |
|---|---|---|---|
| Remove kind-7 launch-capture guard (`LevelWeapons.cs`) | `1641654bc38f1f7aa138c9ec7846612d071b8567d975b072dad4b38c7b19c8ac` | `PlayerKind7_UsesLiveFlightBasisAfterItsArcChanges` (live vs stale matrix) | `e0e1eb136cfb85d59d1626e9f943ac9b3eb7ae1b6288d6a016b91fe7c1271abd` |
| Impact metadata uses live/spin basis, not retained (`LevelScene.cs`) | `3b4261b2db779337eb495568c9740d65a64610f1b9b9f4428fcd72d0de85a511` | `StaticLob_ImpactActorReceivesRetainedBasis` (actor matrix) | `935f209829972f23239b74ed02aef3c5b49e7d570ad50c33bc8735a37e6c561c` |
| P2 draw chooses `ShotBasis` instead of retained basis (`LevelScene.cs`) | `17f9b837c23608f3016c5a6425a53bda5ccfe921eae01c73be75eb4e09e47a0a` | `SecondPlayerStaticLob_DrawUsesItsRetainedBasis` (basis assertion) | `935f209829972f23239b74ed02aef3c5b49e7d570ad50c33bc8735a37e6c561c` |
| Suppress P2 `QueueShotModels` (`LevelScene.cs`) | `0071176244390fa916883939f8a217586a412f7ebc2e9eca45527b5018246b47` | same P2 test (identical with/without-shot pixels) | `935f209829972f23239b74ed02aef3c5b49e7d570ad50c33bc8735a37e6c561c` |

The targeted test failures establish that these tests will fail when included in the full suite with those mutants; the mutant full suites were not rerun in this follow-up. Prior independent review's mutations of launch capture, spin precedence and pair-only basis also failed focused tests, but its action-9-only proof depended on the deleted circular test.

### Open

- Kai's actual visual/gameplay check of the static-lob collision and rendered pose remains open; no device/window playtest is claimed.
- Independent action-9 launch-basis regression and a rendered-pixel orientation oracle for P2 remain open. Existing pair tests use port collision/transform helpers in their expected path and cannot rule out correlated helper errors.
- Landing, broader kind-7 and kind-2 behavior, and other effect behavior are pre-existing residuals outside this bounded change; TODO 362 covers accelerating enemy-bolt speed. The fixture does not establish shipped enemy static-lob reach.

## Task

Pin the retail static-lob basis used for its model transform, pair query and collision coordinate, then make both port contact paths use that measured basis or record a C-proven reason for the difference. Correct the comments once the measurement settles the behaviour.

## Acceptance

- Exact C/asm and shipped-model evidence for the static-lob basis at launch, mid-flight and query time.
- The enemy-fire pair pass and player-weapon query path agree with that evidence, or the entry records a measured C-proven divergence with production reach.
- A regression test on a shipped off-centre static-lob pose with mutation proof; restore byte-identically and force a clean rebuild.
- Kai's visual/gameplay check for the static lob's collision and rendered pose.
