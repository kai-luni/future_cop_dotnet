## Problem

The radar shows the player heading line but no outpost or objective blips, so after a
capture the player has no way to see who owns which base. Retail draws up to eight
team-coloured point markers per player.

## Evidence

- Retail: the marker node is a type-35 entity attached to the player through
  `gSetPlayerInfoTarget` (`info->target` at `+0x300`, `gSetPlayerInfoTarget.c:55`, called
  from the type-35 message handler). It is drawn as 2x2 tiles in
  `gDrawRadarBackgroundAndMarkers.c:298-353` and as triangles in
  `gDrawRadarMarkers.c:125-144`, both indexing `gMarkerColorTable[flags[i] & 0x1F]`.
- Port data model exists and is faithful: `RadarMarkers.cs` is a verified pure port of
  `func_8005A740/8005A828/8005A934/8005A9C4` including the colour table and the pulse
  (`RadarMarkers.cs:266-307`).
- Port producer is missing: `HudPlayerBlock.RadarMarkers` (`HudDraw.cs:61`) is never set -
  `git grep -n "new RadarMarkerNode" -- src tools` finds tests only, and
  `tools/FcMainMenu/MenuFlow.cs:505-560` builds the HUD player block without it. So
  `InGameHud.Markers` (`InGameHud.cs:192-213`) passes `node: null` and
  `RadarMarkers.cs:648` (`node is not null`) skips every marker.
- Outside board entry `34`, which is the geometry of the own-mech arrow only.

## Task

1. Model the type-35 marker entity (spawn from the map definition, attach by side through
   the player-info target, slots and masks from `gInitType35Entity.c:142-145`).
2. Build a `RadarMarkerNode` from it and pass it into `InGameHud.Markers` in the live host.
3. Keep the colour index sourced from the marker flags, not from the objective team
   directly - see `94` for the writer.

## Acceptance

- Outposts appear as radar blips with the correct colour for their owner, and the blip
  set survives the anchoring and heading changes of both views.
- Golden vector test compares the emitted marker primitives; full retail suite green.
