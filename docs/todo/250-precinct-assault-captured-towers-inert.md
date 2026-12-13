## Problem

In Precinct Assault the towers can now be captured, but after capture they look wrong and neither
turn nor fire. Kai's playtest of PR #67 (head `2738172`), 2026-12-13: "man kann tuerme in precinct
assault jetzt einnehmen, aber sie sehen komisch aus und schiessen/drehen sich nicht".

This is a new symptom after the package-1212b deliveries, distinct from todo 120 (paused corner
turrets that could not be activated) and todo 36 (turrets not erected).

## Evidence

- Playtest report above; map CONFT (Precinct Assault). Which object Kai captured (record id, type,
  cell) and what "looks wrong" means (model, texture, pose, missing parts) is not recorded yet.
- Leads, none proven to be the cause:
  - Type-0x24 outposts are capturable. `CaptureObjective.TryCapture` (CaptureObjective.cs:316-358)
    follows `8002D1A0.c:197-212`: it sets team, mode and the +0x92/+0x93 counters and mirrors them
    onto the child part (`ChildPart`, built through the gInitType11Entity mode-0x24 branch,
    CaptureObjective.cs:250-255). PR #67 todo 230 now draws the +0x92/+0x93 UV offset, and todo
    229 ported the entry-pass opcodes and the radar +0x23.
  - PR #67 todo 228 now loads, ticks and draws the animated type-11 actors that were skipped
    before. Todo 120 (Implementation) names 16 CONFT type-11 records (models 28/29) in the corner
    compounds. Todo 102's findings (`Type11AttackKeyTests`) say retail type 11 installs no attack
    slot (`gHandleType11EntityMessages.c:60-100`).
  - The type-8 linked turret family (`LinkedTurretPlacement`) is the one that turns and fires
    (`TurretFireDeliveryTests`).
- A turret that neither turns nor fires after capture may be retail behaviour for that family.
  It is a defect only if retail shows a different result for the same object and trigger.

## Task

Identify the captured object from the disc data (record offset, type, model, child part) and
compare its capture result in retail and in the port: model and texture (UV offset) after capture,
the turning and firing path, and which C function would drive them. Fix only proven deviations,
with production-path tests. If retail behaves the same, record the C evidence and close this todo.

## Acceptance

- The captured tower family is named with its record offset(s) and C evidence for its capture,
  draw and (if any) attack path.
- Each visible deviation after capture (look, turning, firing) is either fixed with a
  production-path regression that is proven red without the fix, or proven to match the original.
- The full retail Assets and Gpu suites pass.

## Open

- Which object Kai captured and what exactly looks wrong; a screenshot or position would pin it.
