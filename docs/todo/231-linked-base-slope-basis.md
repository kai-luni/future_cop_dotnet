## Problem

A linked prop of kind 8/33/36 spawns a type-11 base that takes the alternate field set of
`gInitType11Entity`. When tACT +0x44 bit 0 is set, retail refines the base height with
`gGetGroundHeight` and builds the base basis from the surface normal. The port always uses the
yaw-only base, so 27 shipped M3A bases (and the guns on them) sit off the retail surface orientation.

## Evidence

- Original `gInitType11Entity.c`:
  - `:139-145`: modes 8/0x21/0x24 take selector +0x34, flag +0x44, lift +0x3A<<4 and angle +0x46.
  - `:163-169`: `flag & 1` sets `pos.y = gGetGroundHeight(&pos, &out, 0, 0) + base`; then
    `vec = (cos, 0, sin)` of the angle; then `gBuildBasisFromPair(&out, &vec, basis)`.
  - `gBuildBasisFromPair.c` (func_800192AC): rows[0] = normalize(first x second),
    rows[2] = rows[0] x first, rows[1] = first.
  - The parent's origin is the base's part vertex under that basis (`gInitObjectFromDef.c` child
    branch).
- Port:
  - `LinkedTurretPlacement.LinkedBasePoses` (`src/FutureCop.Game/LinkedTurretPlacement.cs:143-158`) is
    yaw-only.
  - `LinkedPropPlacement.Create` notes the gap at `src/FutureCop.Game/LinkedPropPlacement.cs:136` and
    calls `LinkedBasePoses` at `:144`.
  - The Csac twin returns null for the bit (`LinkedTurretPlacement.cs:165`).
  - The normal-producing probe and the GTE cross product are already ported:
    `MechGround.Probe` (`src/FutureCop.Game/Mech/MechGround.cs:26-80`, normal block `:81-82`),
    `MechMath.GteCross` (`Mech/MechMath.cs:222-225`), `MechMath.Normalize` (`:174`).
- Shipped census: CW/M3A Cact kinds 8/33/36 with +0x44 bit 0 = 27 records (ids 76, 59, 60, 61, 72, 73,
  75, 77, 78, 79, 260, 264, 265, 25, 230, 267, 186, 270, 366, 367, 363, 370, 371, 372, 373, 374, 375).
  No PA record and no Csac record sets it.

## Task

Port the `flag & 1` branch for the linked base: the `gGetGroundHeight` refinement with the normal
output (no ground-object probe, a3 = 0) and `gBuildBasisFromPair` with the GTE cross product and
normalisation the C uses. Derive the parent origin from the resulting base pose. Apply it on the Cact
path and, for parity, on the Csac path instead of rejecting the record.

## Acceptance

- CW/M3A Cact record 76 loads through `CactLinkedPropLoader` with the base basis and height of an
  independent re-computation of `:163-169` from the map's surface normal at its x/z, and with the
  parent origin at the base part vertex under that basis.
- A neighbouring record without the bit keeps the yaw-only base.
- Mutation: dropping the flag branch turns it red. Restore byte-identically and rebuild.
- Full retail suite green, 0 failed, 0 skipped.
