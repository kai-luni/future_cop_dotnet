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

## Status

BLOCKED (task/1212b-231): no linked-prop spawn path carries the surface normal of `func_80066F78`,
and every site that could supply it lies outside this task's allowed files.

- `LinkedPropPlacement.Create` (`src/FutureCop.Game/LinkedPropPlacement.cs:79-80`) and
  `CactLinkedPropEntity.Create` (`src/FutureCop.Game/CactLinkedPropLoader.cs:58-64`) receive the
  terrain only as `Func<int, int, int, int> querySurfaceHeight` - the rank sampler of
  `func_80067684`, a bare height (`src/FutureCop.Assets/LevelGround.cs:11-42`).
- The normal-producing `MechGround.Probe` needs a `LevelMap`
  (`src/FutureCop.Game/Mech/MechGround.cs:26`); no input of `Create` carries one, and the port keeps
  no ambient map - every other spawn-time terrain query is handed the map explicitly
  (`src/FutureCop.Game/Mech/MechSpawn.cs:13`).
- The only caller of the Cact path, `CactLinkedPropLoader.LoadFromRecords`
  (`src/FutureCop.Game/CactLinkedPropLoader.cs:256-266`), is reached from
  `src/FutureCop.View/LevelScene.cs:849-859` with a `LevelGround.PlacementHeight` closure and nothing
  else; the Csac twin gets the same height-only delegate
  (`src/FutureCop.Game/CsacUnitSpawner.cs:1297`, `:1315`).
- The same gap is already recorded for the Csac type-11 arm,
  `docs/todo/184-purchase-pad-orientation.md:179-183`.

## Open

- Unmet: CW/M3A Cact record 76 through `CactLinkedPropLoader` with the `:163-169` basis and height
  (blocked upstream of the code this task may edit).
- Unmet: the neighbouring record without the bit keeps the yaw-only base (the yaw-only branch is the
  current behaviour, but its partner slope branch could not be built, so no paired regression).
- Unmet: mutation proof and the full retail suite (no production change was made).
- Required before delivery, each outside the allowed files: `src/FutureCop.Game/CactLinkedPropLoader.cs`
  forwards a new `Func<Vec3, GroundProbe>` to `LinkedPropPlacement.Create`;
  `src/FutureCop.Game/CsacUnitSpawner.cs` forwards one to `LinkedTurretPlacement.Create` /
  `LinkedPropPlacement.Create`; `src/FutureCop.View/LevelScene.cs` supplies
  `p => MechGround.Probe(Map, p)` at both hook sites.
