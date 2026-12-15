## Problem

The menu in `tools/FcMainMenu` shows only text on a flat colour; retail's front-end draws a background
picture behind the menus. Reported by Kai, 2026-12-15: "background picture in the menu missing?".

## Evidence

- Port: `tools/FcMainMenu/Program.cs:509-531` — `Draw(MainMenu, …)` and `DrawPanel(…)` fill the window
  with solid `0x10182e` (`XFillRectangle`) and call `XDrawString` for the labels; no image is read or
  blitted anywhere in the launcher (`FrameBlit.RgbToBgrx` is used only for level frames).
- Port archive use: `tools/FcMainMenu/MenuArchive.cs:61-80` reads `CW/FE.MIS` only through
  `FrontEndText.FromMisFile` (label table). `CW/FE.MIS` is 1 941 504 bytes; its graphics payload is
  never parsed.
- Retail: the front-end is run as a screen module from `FE.MIS` — `gGameMain.c:248`
  `gRunScreenModule(gFrontEndBootstrapModule, 1)` then `gGameMain.c:263`
  `gRunScreenModule(gFrontEndModuleName, 0)` (comment at `gGameMain.c:123` names `FE.mis`). Menu items
  draw through the atlas (`gUpdateAndDrawFrontEndMenu.c:342` `gEmitAtlasSpriteSimple(item->icon, …,
  item->flags & 7, item->flags & 0x38)`), and front-end panes emit flat/atlas quads
  (`func_8007D138.c:45-46`, `func_80082FA4`/`func_80082AB0`; e.g. `gDrawProfileSlotList.c:128-129`,
  `gDrawVehicleSchematic.c:135`).
- Not yet pinned: which module function and which atlas record/palette in `CW/FE.MIS` draws the
  main-menu backdrop (and whether the panel screens share it). The decompiled module body is not in
  `src/game`; it has to be read out of the retail executable or the MIS module packet.

## Task

Pin the retail main-menu background (module entry, atlas record index, palette, position/size) from
the retail code / `CW/FE.MIS`, then port that draw into the launcher's menu render path. Do not
invent art or substitute a placeholder bitmap; if the record turns out to be a single full-screen
atlas sprite, port the generic sprite path rather than a one-off.

## Acceptance

- The retail draw call and the atlas record it indexes are cited by file and line (or retail address
  plus packet offset), and the port's menu renders that record through the production render path.
- A raster-level regression renders the menu frame and asserts the background pixels come from that
  record (not the flat fill); the mutation proof (background draw disabled) fails it, restored
  byte-identically.
- Kai's visual check of the menu agrees with retail; the flat-fill path stays for the no-archive
  failure case.
