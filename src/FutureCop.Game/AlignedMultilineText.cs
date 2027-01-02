using FutureCop.Assets;

namespace FutureCop.Game;

/// <summary>
/// One glyph sprite of <c>gEmitFontGlyphSprite</c> (<c>func_80048F98</c>, gEmitFontGlyphSprite.c:76-127):
/// the opaque SPRT 0x64 with its screen position, the texel rectangle inside its font bank and the
/// modulation colour of the text palette word.
/// </summary>
public readonly record struct TextGlyphSprite(HudFont Bank, int U, int V, int Width, int Height,
    int X, int Y, int R, int G, int B);

/// <summary>
/// <c>gDrawAlignedMultilineText</c> (<c>func_800788F0</c>) with its text callees
/// <c>gDrawAlignedString</c> (<c>func_80049100</c>) and <c>gMeasureTextExtent</c>
/// (<c>func_800492A0</c>). Like the C it emits sprites in draw order; the host rasterises
/// <see cref="Sprites"/> with <see cref="TextGlyphRaster"/>.
/// </summary>
public sealed class AlignedMultilineText
{
    private readonly FrontEndFonts _fonts;
    private readonly Func<sbyte> _panelSyncValue;
    private readonly Func<ushort, byte[]?> _lookupText;
    private readonly Func<int, (int R, int G, int B)> _textColour;
    private readonly List<TextGlyphSprite> _sprites = new();

    /// <param name="fonts">The registered banks behind gSelectFontBank.</param>
    /// <param name="panelSyncValue">D_8009F8BC, the bank the active panel selected.</param>
    /// <param name="lookupText">gLookupTextString (func_80089914); null when the id is missing.</param>
    /// <param name="textColour">The D_8009AAE0 word of a colour index, split into sprite bytes.</param>
    public AlignedMultilineText(FrontEndFonts fonts, Func<sbyte> panelSyncValue,
        Func<ushort, byte[]?> lookupText, Func<int, (int R, int G, int B)> textColour)
    {
        _fonts = fonts;
        _panelSyncValue = panelSyncValue;
        _lookupText = lookupText;
        _textColour = textColour;
    }

    /// <summary>The emitted glyph sprites in packet order.</summary>
    public IReadOnlyList<TextGlyphSprite> Sprites => _sprites;

    /// <summary>
    /// gDrawAlignedMultilineText.c:53-146. An empty <paramref name="text"/> span is the C null pointer,
    /// which resolves <paramref name="textId"/>; a string ends at its NUL or at the end of the span.
    /// alignX 2 is right and 4 centre; alignY 0x10 is bottom and 0x20 middle.
    /// </summary>
    public void Draw(ReadOnlySpan<byte> text, int x, int y, int colour, int textId, int alignX, int alignY, int font)
    {
        if (text.IsEmpty)
        {
            byte[]? resolved = textId != 0 ? _lookupText((ushort)textId) : null;   // :75-82
            if (resolved == null) return;
            text = resolved;
        }
        int end = text.IndexOf((byte)0);
        if (end >= 0) text = text[..end];

        // :84-87: the switch leaves D_8009F8BC alone, so -1 means "nothing to restore".
        int oldFont = -1;
        if (_panelSyncValue() != font)
        {
            oldFont = _panelSyncValue();
            _fonts.Select(font);
        }

        int lineCount = 0, line = 1;
        if (alignY == 0x10)
        {
            // :89-97: the scan starts one past the text, so a leading newline is not counted.
            lineCount = 1;
            for (int i = 1; i < text.Length; i++)
                if (text[i] == (byte)'\n') lineCount++;
        }

        while (!text.IsEmpty)
        {
            int newline = text.IndexOf((byte)'\n');
            var row = newline >= 0 ? text[..newline] : text;
            int drawX = x, drawY = y;
            if (alignY == 0x10) drawY = y - (lineCount - line) * LineHeight(_fonts.CurrentFont);   // :107-110
            if (alignX != 1 || alignY != 8)
            {
                var (width, height) = Measure(row);
                if (alignX == 2) drawX -= width;
                else if (alignX == 4) drawX -= width / 2;
                if (alignY == 0x10) drawY -= height;
                else if (alignY == 0x20) drawY -= height / 2;
            }
            DrawString(row, drawX, drawY, (ushort)colour);
            if (newline < 0) break;
            text = text[(newline + 1)..];
            line++;
            y += LineHeight(_fonts.CurrentFont);                                    // :129-137
        }

        if (oldFont != -1) _fonts.Select(oldFont);                                  // :143-145
    }

    /// <summary>gMeasureTextExtent.c:41-64 with the selected bank: bytes below 0x20 are skipped, both
    /// outputs are 0 without a font.</summary>
    public (int Width, int Height) Measure(ReadOnlySpan<byte> text)
    {
        if (_fonts.CurrentFont is not { } font) return (0, 0);
        int width = 0;
        foreach (byte character in text)
            if (character >= 0x20) width += font.Lookup(character).Advance;
        return (width, LineHeight(font));
    }

    /// <summary>gDrawAlignedString.c:42-65 with the selected bank: nothing without a loaded font; bytes
    /// 10..0x1F switch the colour.</summary>
    public void DrawString(ReadOnlySpan<byte> text, int x, int y, int colour)
    {
        if (_fonts.CurrentFont is not { } font) return;
        foreach (byte character in text)
        {
            if ((uint)(character - 10) < 0x16)
            {
                colour = character - 10;
                continue;
            }
            var glyph = font.Lookup(character);
            var (r, g, b) = _textColour(colour);
            _sprites.Add(new TextGlyphSprite(font, glyph.U, glyph.V, glyph.Width, glyph.Height,
                (short)(x + glyph.OffsetX), (short)(y + glyph.OffsetY), r, g, b));
            x += glyph.Advance;
        }
    }

    /// <summary>Font entry +0x06: the tallest glyph of the bank (gRegisterFontBank.c:114-117).</summary>
    private static int LineHeight(HudFont? font)
    {
        int height = 0;
        if (font != null)
            foreach (var glyph in font.Glyphs) height = Math.Max(height, glyph.Height);
        return height;
    }
}

/// <summary>
/// Rasterises <see cref="TextGlyphSprite"/> packets into the 640x480 RGB frame both menu hosts
/// present: 320x240 screen pixels doubled, texels through the white text ramp and the PS1 modulation.
/// </summary>
public static class TextGlyphRaster
{
    // Every bank samples the bank-0 CLUT D_8009F768 (gEmitFontGlyphSprite.c:125, gLoadFontAsset.c:107-114).
    private static readonly ushort[] Ramp = HudFont.ColorRamp(0x1F, 0x1F, 0x1F);

    public static void Draw(byte[] rgb, IReadOnlyList<TextGlyphSprite> sprites)
    {
        const int width = FrontEndBackdrop.Width, height = FrontEndBackdrop.Height;
        const int stride = FrontEndBackdrop.DisplayWidth * 3;
        if (rgb.Length < stride * FrontEndBackdrop.DisplayHeight)
            throw new ArgumentException("The frame buffer must hold 640x480 RGB.", nameof(rgb));
        foreach (var sprite in sprites)
        {
            for (int row = 0; row < sprite.Height; row++)
            {
                for (int col = 0; col < sprite.Width; col++)
                {
                    int x = sprite.X + col, y = sprite.Y + row;
                    if ((uint)x >= width || (uint)y >= height) continue;
                    var (r, g, b, transparent) = Vram.Abgr1555ToRgb(Texel(sprite.Bank, sprite.U + col, sprite.V + row));
                    if (transparent) continue;
                    int o = y * 2 * stride + x * 6;
                    for (int i = 0; i < 2; i++, o += 3)
                    {
                        rgb[o] = rgb[o + stride] = Modulate(r, sprite.R);
                        rgb[o + 1] = rgb[o + stride + 1] = Modulate(g, sprite.G);
                        rgb[o + 2] = rgb[o + stride + 2] = Modulate(b, sprite.B);
                    }
                }
            }
        }
    }

    // The bank's nibble-swapped upload bytes: the low nibble is the left texel of a pair.
    private static ushort Texel(HudFont bank, int u, int v)
    {
        if (u >= bank.Width || v >= bank.Height) return 0;
        int pair = bank.Bitmap[(v * bank.Width + u) / 2];
        return Ramp[(u & 1) == 0 ? pair & 0xF : pair >> 4];
    }

    private static byte Modulate(int texel, int tint) => (byte)Math.Min(0xFF, texel * tint / 0x80);
}
