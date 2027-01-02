using FutureCop.Assets;

namespace FutureCop.Game;

/// <summary>
/// One 0x34-byte primitive of the front end: the flat POLY_F4 of gEmitFlatQuadRect (func_80082EF0) or,
/// with <paramref name="Atlas"/>, the textured POLY_FT4 of gDrawAtlasSprite (func_80082B0C).
/// </summary>
public readonly record struct FrontEndQuad(int Link, int X, int Y, int Width, int Height, int R, int G, int B,
    FrontEndAtlas? Atlas = null, FrontEndAtlas.Entry Entry = default);

/// <summary>
/// The packets one front-end screen emits in a frame. <see cref="Quads"/> are in drawing order and lie
/// below <see cref="Text"/>.
/// </summary>
/// <remarks>
/// gSubmitRenderFrame sorts by link: larger links are drawn first and link 0, which every glyph has, last.
/// The screens here emit their quads in that order already - 0xBB8, then 0x14, then 10 - so the list needs
/// no sort. The links stay on the quads as evidence.
/// </remarks>
public sealed class FrontEndFrame
{
    private readonly FrontEndAtlas? _atlas;
    private readonly List<FrontEndQuad> _quads = new();
    private readonly Dictionary<int, (int R, int G, int B)> _paletteEntries = new();

    /// <param name="frontEnd">The menu state, whose font service selects the banks.</param>
    /// <param name="lookupText">gLookupTextString (func_80089914).</param>
    /// <param name="textColour">The boot words of D_8009AAE0 as sprite colours.</param>
    public FrontEndFrame(PrecinctAssaultFrontEnd frontEnd, Func<ushort, byte[]?> lookupText,
        Func<int, (int R, int G, int B)> textColour, FrontEndAtlas? atlas)
    {
        _atlas = atlas;
        Fonts = frontEnd.Panels.Fonts;
        Text = new AlignedMultilineText(Fonts, () => frontEnd.Panels.PanelSyncValue, lookupText,
            index => _paletteEntries.TryGetValue(index, out var colour) ? colour : textColour(index));
    }

    public FrontEndFonts Fonts { get; }
    public AlignedMultilineText Text { get; }
    public IReadOnlyList<FrontEndQuad> Quads => _quads;

    /// <summary>gDrawAlignedMultilineText with a text id.</summary>
    public void DrawTextId(int x, int y, int colour, int textId, int alignX, int alignY, int font) =>
        Text.Draw(default, x, y, colour, textId, alignX, alignY, font);

    /// <summary>gEmitFlatQuadRect (func_80082EF0).</summary>
    public void FlatQuad(int x, int y, int width, int height, int link, int r, int g, int b) =>
        _quads.Add(new FrontEndQuad(link, x, y, width, height, (byte)r, (byte)g, (byte)b));

    /// <summary>
    /// gEmitAtlasSpriteSimple (func_80082AB0) at the entry's own size, the only size its front-end callers
    /// use (-1, -1). alignX 4 centres and 2 is right; alignY 0x20 centres and 0x10 is bottom
    /// (gDrawAtlasSprite.c:114-141). A missing table or index emits nothing (:105).
    /// </summary>
    public void AtlasSprite(int index, int x, int y, int link, int shade, int alignX, int alignY)
    {
        if (_atlas is null || index < 0 || index >= _atlas.Entries.Count) return;
        var entry = _atlas.Entries[index];
        if (alignX == 4) x -= entry.Width / 2; else if (alignX == 2) x -= entry.Width;
        if (alignY == 0x20) y -= entry.Height / 2; else if (alignY == 0x10) y -= entry.Height;
        _quads.Add(new FrontEndQuad(link, x, y, entry.Width, entry.Height, (byte)shade, (byte)shade, (byte)shade, _atlas, entry));
    }

    /// <summary>gSetTextPaletteEntry (func_800493C0), for the text drawn after it; the sprite colour is
    /// the split of gEmitFontGlyphSprite.c:108-110.</summary>
    public void SetTextPaletteEntry(int index, int blue, int green, int red)
    {
        int word = (blue << 10) | (green << 5) | red;
        _paletteEntries[index] = ((word >> 8) & 0x7C, (word >> 3) & 0x7C, (word & 0x1F) << 2);
    }
}

/// <summary>Rasterises <see cref="FrontEndQuad"/> packets into the 640x480 RGB frame both menu hosts
/// present, 320x240 screen pixels doubled like <see cref="TextGlyphRaster"/>.</summary>
public static class FrontEndQuadRaster
{
    public static void Draw(byte[] rgb, IReadOnlyList<FrontEndQuad> quads)
    {
        const int width = FrontEndBackdrop.Width, height = FrontEndBackdrop.Height;
        const int stride = FrontEndBackdrop.DisplayWidth * 3;
        if (rgb.Length < stride * FrontEndBackdrop.DisplayHeight)
            throw new ArgumentException("The frame buffer must hold 640x480 RGB.", nameof(rgb));
        foreach (var quad in quads)
        {
            var sampler = quad.Atlas?.Vram.Sampler(quad.Entry.Texpage, quad.Entry.Clut);
            for (int row = 0; row < quad.Height; row++)
            {
                for (int col = 0; col < quad.Width; col++)
                {
                    int x = quad.X + col, y = quad.Y + row;
                    if ((uint)x >= width || (uint)y >= height) continue;
                    byte r = (byte)quad.R, g = (byte)quad.G, b = (byte)quad.B;
                    if (sampler is { } texels)
                    {
                        // Code 0x2C is opaque and modulated; texel 0 stays transparent.
                        var texel = Vram.Abgr1555ToRgb(texels.Sample(quad.Entry.U + col, quad.Entry.V + row));
                        if (texel.Transparent) continue;
                        r = Modulate(texel.R, r); g = Modulate(texel.G, g); b = Modulate(texel.B, b);
                    }
                    int o = y * 2 * stride + x * 6;
                    for (int i = 0; i < 2; i++, o += 3)
                    {
                        rgb[o] = rgb[o + stride] = r;
                        rgb[o + 1] = rgb[o + stride + 1] = g;
                        rgb[o + 2] = rgb[o + stride + 2] = b;
                    }
                }
            }
        }
    }

    private static byte Modulate(int texel, int tint) => (byte)Math.Min(0xFF, texel * tint / 0x80);
}
