## Problem

The in-game HUD draws all text (slot counts, gauge numbers, objective label) with a port-made 3x5 digit
font and a fixed 4-pixel advance. Retail draws each character as a glyph sprite from the loaded font bank
and measures strings with the per-glyph advances of that font. Glyph shapes, colours, string widths and
therefore the centred objective label position all differ from retail.

## Evidence

- C: `src/game/gpu-2d-hud/gDrawAlignedString.c` (`func_80049100`) returns when no font is loaded
  (`D_8009F768 == 0`), emits one texpage packet from `D_800A1940[D_8009F76C]` and then calls
  `gEmitFontGlyphSprite` (`func_80048F98`) per character; bytes `10..0x1F` switch the colour.
  `src/game/gpu-2d-hud/gMeasureTextWidthPx.c` (`func_80049340`) sums
  `gLookupFontGlyph(font, c)->advance` (`func_800489C8`) for characters `>= 0x20` and returns twice the sum.
- C host: `tests/host/leaf_engage_harness.c:725` (`@leaf 80048F98`), `:813` (`@leaf 80049100`),
  `tests/host/leaf_a1_harness.c:470` (`@leaf 800489C8`), `tests/host/leaf_thirty_harness.c:691`
  (`@leaf 80049340`).
- Port: `src/FutureCop.View/InGameHud.cs:41-42` states that the retail glyph atlas is not decoded and that
  shapes and advances are an approximation. `Text` (`:441-462`) paints a 3x5 table glyph and advances by the
  constant `Advance = 4` (`:542-543`); `TextWidth` (`:465-471`) returns `text.Length * Advance * 2`, i.e. it
  also counts characters below `0x20`, which the C skips. `TextColour` (`:530-540`) guesses four colours
  instead of using the font CLUT.
- Consumers on the production path: `HudDraw.DrawLabel` (`src/FutureCop.View/HudDraw.cs:261-266`) centres
  the label with `148 - TextWidth / 2`; `SlotsBarDraw.DrawNumber` (`src/FutureCop.View/SlotsBar.cs:118-122`).
- `git grep -nE "80048F98|800489C8|gEmitFontGlyphSprite|gLookupFontGlyph" -- src tests` is empty; the HUD
  vector files (`tests/golden/hud-draw.vectors:18`, `tests/golden/slots-bar.vectors:13`) record the
  `func_80049100` call arguments, not the glyph pixels.

## Task

Load the font bank the retail HUD uses, draw each character through a port of `gEmitFontGlyphSprite`
(glyph record via `gLookupFontGlyph`, texture page from the bank) and measure with the C rule of
`gMeasureTextWidthPx`. Keep the HUD call order and coordinates unchanged.

## Acceptance

- `InGameHud.TextWidth` equals the C result of `func_80049340` for disc-font strings, including a string
  with a control byte below `0x20`.
- A production-path HUD frame shows the objective label at the retail-centred x and slot counts drawn as
  font glyph sprites; a regression fails when the 3x5 fallback or constant advance is restored.
- Existing HUD, slots-bar and radar vector tests and the full retail suite stay green.

## Open

- Which disc asset and loader (`gLoadFontAsset`, `gRegisterFontBank`) fill `D_8009F768`/`D_8009F76C` for
  the in-game HUD is not traced here.
