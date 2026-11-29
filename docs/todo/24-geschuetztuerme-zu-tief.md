# Precinct Assault: gun turrets appear sunk into the ground

## Problem

Some visible gun turrets look partly sunk into the ground.

## Evidence

Observation during the playtest of PR #20. Affected maps and positions have not been recorded yet; neither the cause nor the deviation from the PS1 original is proven.

## Task

Localise the affected turrets and compare their placement relative to the terrain surface at the same spots with the PS1 version. Fix only proven deviations.

## Acceptance

- Affected map, position and turret are documented, together with the comparison against the PS1 version.
- For a confirmed deviation the placement matches the original. A targeted regression test fails without the fix.

## Confirmed on CONFT.MIS

The normal mode-1 Csac spawn drew the type-8 turret (Cobj 20) at its raw tACT
position, with no Cobj 21 base. On the raised pad at defender 18 that put the
turret origin 12,288 world units below the surface. Defender 21 is a flat-ground
control: raw Y is already the ground height there, but the turret still sits
2,768 units too low.

| Defender (team 2) | Raw turret position (X, Y, Z) | PS1 base position (Cobj 21) | PS1 turret position (Cobj 20) |
| --- | --- | --- | --- |
| 18 | (1360640, 0, 868602) | (1360640, 12288, 868602) | (1360656, 15056, 868544) |
| 21 | (1335808, 0, 893440) | (1335808, 0, 893440) | (1335824, 2768, 893392) |

PS1 reference: `gInitObjectFromDef.c:280–301` spawns the linked type-11
base from the second Cobj. `gInitType11Entity.c:137–180` uses payload
offsets +0x34 (surface selector), +0x3A (lift × 16), +0x44 (slope flag), and +0x46 (base
heading). Both records select the highest surface, with zero lift, no slope
alignment and base heading 0x800; `gQuerySurfaceHeight.c:84ff` is the ranked
query. `gInitObjectFromDef.c:364,385–398` gives the turret its own heading
(0xC00 here) and takes its position from the base's transformed part 0.
`gTransformPartVertex.c:72–95` (80017668) resolves part 0 through model
+0x30, the low byte of 4DGI word 9. Here that byte is 9 and frame 0's vertex 9
is (-1, 173, 3). The yaw and GTE's 16-unit translation quantization produce
the X/Z differences above; the vertical attachment offset is 173 × 16 = 2768.
The comparison is derived from the PS1 code and retail assets, not from an
emulator capture.

The same-camera software-renderer comparison (`LevelScene.Render`, yaw 35°,
elevation 25°, distance 0xA00, at each pad) shows defender 18 buried in the
baseline. Setting Y to the surface lifts the head onto the pad but overlaps
the base. The linked placement exposes both the head and the pedestal; the
flat control changes from a head without a pedestal to the same assembled
profile. Defender 18 emitted 10 unit primitives on the baseline and 24 with
the two linked models.

The regression queues a normal Csac burst and advances the scene. It checks
the exact live origins, visible base pose and renderer-facing turret basis:
raw-Y and surface-only both fail. This change handles the static, yaw-only
defender placements found in all five retail PA missions. It does not add a
separate damageable child or change construction, spawner timing, or
retirement.
