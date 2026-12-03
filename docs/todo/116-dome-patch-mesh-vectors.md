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

## Acceptance

- The harness compiles the original units unmodified and is reproducible (`--emit` output identical to
  the checked-in vectors).
- The port test fails if the mesh half-width or the face count changes.
- Vector file checked in, with its generator named in a comment.

## Open

- The recovered `07c7ff4` candidate supplies 56 reproducible original builder vectors for the
  `0x50` mesh and the .NET builder checks. The shaded draw path (`QueueDomePatch` / `8006CB58`)
  and independent width and face-count mutations remain to be verified on the combined head.
