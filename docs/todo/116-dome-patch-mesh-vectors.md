## Problem

The dome-patch mesh path has no geometry test any more. `tests/golden/dome-patch-mesh.vectors` was
deleted because nothing in the tree could regenerate it, so `DomePatchMesh.Build` and
`QueueDomePatch` are currently covered by no assertion: changing the vertex width or the face count
leaves the whole suite green.

## Evidence

- Review finding on PR #43 (mutation X7): `DomePatchMesh.Build` width/face count changed, full suite
  stayed at 4068 passed / 0 failed.
- The path is latent in Precinct Assault: the only row-0 kind-`0x5C` record carrying mesh bit `0x40`
  is column `0x50`, and no PA attack definition uses that column. It must still be correct for the
  other game modes.
- The C is `gBuildDomePatchMesh` and `func_8006CB58`, reached from `gHandleDomeMeshEffect.c:74-80`
  when `flags98 & 0x40` is set.

## Task

Add a host vector run under `tests/host/` that compiles the unchanged `gBuildDomePatchMesh` and
`func_8006CB58`, emits the vertex and index packets for the retail mesh record, and a `[ConftFact]`
test that compares `DomePatchMesh.Build` against those vectors.

## Parity audit

- **.NET vs PS1 — missing independent geometry oracle, not a proven render mismatch.** `BeamGeometry.cs:245-261` implements header/mesh generation and `LevelSceneEnemyVisuals.cs:201,251` selects/projects the mesh. `gBuildDomePatchMesh.c:70-95` and `gGenDomePatchVertices` define mesh generation; `gDrawShadedModel` (`8006CB58`) is a separate draw-stage consumer. Existing mesh-flag tests do not establish parity for width or face count.
- **Resolution.** Port the verified C mesh cases as a reproducible vector generator; separate mesh vertices/index topology from the shaded-model draw packets so a geometry failure cannot be hidden by clipping. Keep the unshipped PA path labelled latent; feed the retail `0x50` definition through a suitable fixture.
- **Reuse.** `leaf_render_harness.c:1223-1284` (`8006C84C`) covers headers, flags, quantisation, bounds and allocation failures; `leaf_fifty_b_harness.c:243-261` (`8006C4C4`) covers signed vertex/expansion cases. Keep `MuzzleEffectGeometryTests.ConftTurretMuzzleAllocatesAPatchOnlyWhenTheMeshBitIsSet` for allocation choice. None is a full `8006CB58` packet oracle.
- **New tests.** Compare header, exact vertex and face/index packets from the original builder for `0x50`, plus an odd quantisation and half-width case. Add a draw fixture that visits `QueueDomePatch`; prove the width and face-count mutations independently fail.
- **Unmerged candidate.** Local `task/104-116-117-muzzle` contains the generator, vectors and `DomePatchMeshVectorTests` (`07c7ff4`), with the focused .NET suite passing at branch head `513f052` in a scratch copy. Reuse those builder checks and verify any uncovered draw-stage acceptance before closing.

## Acceptance

- The harness compiles the original units unmodified and is reproducible (`--emit` output identical to
  the checked-in vectors).
- The port test fails if the mesh half-width or the face count changes.
- Vector file checked in, with its generator named in a comment.
