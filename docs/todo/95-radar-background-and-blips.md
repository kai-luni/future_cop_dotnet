## Problem

Beyond the missing marker data (`93`), the radar has no background pass and no entity
blip sprites. The HUD device methods that retail uses for them are empty stubs, so a
mission with many units shows a bare radar.

## Evidence

- Retail: `gDrawInGameHud.c:214-215` calls `gDrawRadarBackgroundAndMarkers`
  (`func_8005AB8C`) and `gDrawTargetMarkers` (`func_8004EDC8`) every frame in screen state
  4. The first sets the radar origin and yaw globals (`D_8009F7EC/E8`, `D_8009F7E0/E4`),
  draws the background sprite/ring (`unk310` variant), and emits per-entity blips through
  `gWorldToMinimapCell` and `gEmitTranslucentTileRect`. The second emits the sprite blips
  of `func_8005B088` and the target-lock sprite of `func_80047888`.
- Port: `InGameHud.TargetPass()` is an empty method (`InGameHud.cs:180`, declared in
  `IHudDevice.cs:30`) and `Marker()` is empty (`InGameHud.cs:89`);
  `git grep -n "8005B088\|DrawRadarMarker\b" -- src tools` is empty, so the blip sprite
  emission has no counterpart. `git grep -n "Minimap\|MapView" -- src` finds only a
  comment: the map-screen minimap (`gDrawMinimapMarkers`, `func_80066684`) is unported too.
- Marker colours also feed the "call" marker (`unk24 & 0x10`,
  `gDrawRadarBackgroundAndMarkers.c:355-363`), which has no port counterpart.

## Task

1. Port `func_8005AB8C`: origin/yaw globals, background variant, per-entity blips.
2. Port the `func_8005B088` blip sprite emission and the `func_80047888` target-lock
   sprite.
3. Use `RadarMarkers.cs` for the colour table and scaling rather than a second copy.

## Acceptance

- The HUD device call sequence matches `tests/golden/hud-draw.vectors` including the
  background and the blips for a mission with units.
- Regression test fails when the background pass is removed; full retail suite green.

## Open

- `93` supplies the marker node data; this entry supplies the drawing passes. Land `93`
  first or keep them in one branch.
- `ExpandedHudPacketsMatchOriginalC` checks the ring, map panel, blip shapes, and
  projected lock-reticle packet sequence against the original C. `LiveConftUnitEmitsOriginalRadarPackets`
  checks the ring and spawned CONFT unit through the menu renderer. Both lose the expected
  packets when the background pass is disabled; the CONFT test also fails when the
  active-entity feed is cut.
- The lock-reticle consumer is wired through the scene, but the live lock-on producer
  (player +0x6C) is still todo `98`. The C fixture verifies the reticle after projection;
  no gameplay-generated lock has been verified.
- Full retail VSTest acceptance remains for the integrator; the sandbox cannot bind
  the test-platform loopback socket.
