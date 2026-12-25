using System.Text;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// func_800788F0 (gDrawAlignedMultilineText.c:53-146) over the three FE.MIS font banks. Every sprite
/// list was produced by interpreting the routine and its callees in SLUS_007.39 and decoding the SPRT
/// packets, written as bank:x,y,u,v,r,g,b with v relative to the bank.
/// </summary>
public sealed class AlignedMultilineTextAdapterTests
{
    private static (AlignedMultilineText Text, FrontEndFonts Fonts) Create(sbyte sync)
    {
        string path = Path.Combine(Assert.IsType<string>(LevelTerrainTests.FindDisc()), "CW", "FE.MIS");
        var fonts = new FrontEndFonts();
        fonts.Load(File.ReadAllBytes(path));
        if (sync >= 0) fonts.Select(sync);
        var table = FrontEndText.FromMisFile(path);
        return (new AlignedMultilineText(fonts, () => sync,
            id => table.Lookup(id) is { } s ? Encoding.ASCII.GetBytes(s) : null, InGameHud.TextColour), fonts);
    }

    [MechRetailTheory]
    [InlineData(1, "AB\nC", 160, 100, 0xF, 0x0, 1, 0x8, 1,
        "1:161,101,236,21,52,68,96 1:174,101,1,31,52,68,96 1:161,112,14,31,52,68,96")]
    [InlineData(1, "AB\nC", 160, 100, 0xF, 0x0, 2, 0x8, 1,
        "1:137,101,236,21,52,68,96 1:150,101,1,31,52,68,96 1:149,112,14,31,52,68,96")]
    [InlineData(1, "AB\nC", 160, 100, 0xF, 0x0, 4, 0x8, 1,
        "1:149,101,236,21,52,68,96 1:162,101,1,31,52,68,96 1:155,112,14,31,52,68,96")]
    [InlineData(1, "AB\nC", 160, 100, 0xF, 0x0, 1, 0x10, 1,
        "1:161,79,236,21,52,68,96 1:174,79,1,31,52,68,96 1:161,101,14,31,52,68,96")]
    [InlineData(1, "AB\nC", 160, 100, 0xF, 0x0, 1, 0x20, 1,
        "1:161,96,236,21,52,68,96 1:174,96,1,31,52,68,96 1:161,107,14,31,52,68,96")]
    [InlineData(1, "AB\nC", 160, 100, 0xF, 0x0, 4, 0x10, 1,
        "1:149,79,236,21,52,68,96 1:162,79,1,31,52,68,96 1:155,101,14,31,52,68,96")]
    [InlineData(1, "AB\nC", 160, 100, 0xF, 0x0, 4, 0x8, 2,
        "2:151,101,214,1,52,68,96 2:161,100,158,18,52,68,96 2:156,110,226,1,52,68,96")]
    [InlineData(1, "AB\nC", 160, 100, 0xF, 0x0, 2, 0x20, 0,
        "0:147,98,140,9,52,68,96 0:154,98,148,9,52,68,96 0:154,107,156,9,52,68,96")]
    [InlineData(1, "AB\nC", 160, 100, 0xF, 0x0, 1, 0x10, 0,
        "0:161,84,140,9,52,68,96 0:168,84,148,9,52,68,96 0:161,102,156,9,52,68,96")]
    // Bank 3 is not registered: gSelectFontBank refuses it and bank 1 stays active.
    [InlineData(1, "AB\nC", 160, 100, 0xF, 0x0, 4, 0x8, 3,
        "1:149,101,236,21,52,68,96 1:162,101,1,31,52,68,96 1:155,112,14,31,52,68,96")]
    [InlineData(-1, "AB\nC", 160, 100, 0xF, 0x0, 4, 0x8, 0,
        "0:154,102,140,9,52,68,96 0:161,102,148,9,52,68,96 0:158,111,156,9,52,68,96")]
    // The bottom line count starts one past the text, so the leading newline is not counted.
    [InlineData(1, "\nAB", 160, 100, 0xF, 0x0, 1, 0x10, 1,
        "1:161,112,236,21,52,68,96 1:174,112,1,31,52,68,96")]
    [InlineData(1, "AB\n", 160, 100, 0xF, 0x0, 1, 0x10, 1,
        "1:161,79,236,21,52,68,96 1:174,79,1,31,52,68,96")]
    [InlineData(1, "A\u0013B", 160, 100, 0xF, 0x0, 4, 0x8, 1,
        "1:149,101,236,21,52,68,96 1:162,101,1,31,124,124,0")]
    [InlineData(1, "ABC", -3, -5, 0x1000F, 0x0, 4, 0x20, 1,
        "1:-20,-9,236,21,52,68,96 1:-7,-9,1,31,52,68,96 1:4,-9,14,31,52,68,96")]
    [InlineData(1, "", 160, 100, 0xF, 0x0, 4, 0x10, 2, "")]
    [InlineData(1, null, 160, 100, 0xF, 0x0, 4, 0x8, 1, "")]
    [InlineData(1, null, 160, 100, 0xF, 0xFFFF, 4, 0x8, 1, "")]
    [InlineData(1, null, 160, 100, 0x10, 0x10BD1, 4, 0x8, 2,
        "2:123,100,12,27,48,96,124 2:131,101,214,1,48,96,124 2:140,100,44,27,48,96,124 2:148,100,44,27,48,96,124 2:157,100,218,9,48,96,124 2:172,100,1,27,48,96,124 2:181,100,34,27,48,96,124 2:190,100,178,18,48,96,124")]
    public void SpritesMatchTheRetailPackets(sbyte sync, string? text, int x, int y, int colour, int textId,
        int alignX, int alignY, int font, string expected)
    {
        var (draw, fonts) = Create(sync);
        int before = fonts.CurrentIndex;

        // Bytes behind the NUL must not be drawn.
        draw.Draw(text == null ? default : Encoding.ASCII.GetBytes(text + "\0ZZ"),
            x, y, colour, textId, alignX, alignY, font);

        Assert.Equal(expected, string.Join(' ', draw.Sprites.Select(s =>
            $"{fonts.Banks.ToList().IndexOf(s.Bank)}:{s.X},{s.Y},{s.U},{s.V},{s.R},{s.G},{s.B}")));
        Assert.Equal(before, fonts.CurrentIndex);
    }

    [Fact]
    public void WithoutAFontNothingIsDrawn()
    {
        var draw = new AlignedMultilineText(new FrontEndFonts(), () => 1, _ => null, InGameHud.TextColour);
        draw.Draw(Encoding.ASCII.GetBytes("AB\nC\0"), 160, 100, 15, 0, 4, 0x10, 2);
        Assert.Empty(draw.Sprites);
    }

    /// <summary>Doubled, clipped on every edge, transparent texels keep the frame.</summary>
    [RetailFact]
    public void RasterClipsAndKeepsTransparentTexels()
    {
        var (draw, fonts) = Create(1);
        var glyph = fonts.Banks[1].Lookup((byte)'A');
        var sprite = new TextGlyphSprite(fonts.Banks[1], glyph.U, glyph.V, glyph.Width, glyph.Height, 100, 100, 0x7C, 0x7C, 0x7C);
        byte[] whole = Raster(sprite);
        int lit = Lit(whole);
        Assert.InRange(lit, 1, glyph.Width * glyph.Height - 1);
        for (int y = 0; y < 480; y++)
            for (int x = 0; x < 640; x++)
                Assert.Equal(whole[(y / 2 * 2 * 640 + x / 2 * 2) * 3], whole[(y * 640 + x) * 3]);

        int cut = Lit(Raster(sprite with { X = -4 })) + Lit(Raster(sprite with { X = 316 }))
            + Lit(Raster(sprite with { Y = -4 })) + Lit(Raster(sprite with { Y = 236 }));
        Assert.InRange(cut, 4, 4 * lit - 4);
        Assert.Equal(0, Lit(Raster(sprite with { X = 320 })));
        Assert.Empty(draw.Sprites);
    }

    private static byte[] Raster(TextGlyphSprite sprite)
    {
        var rgb = new byte[640 * 480 * 3];
        TextGlyphRaster.Draw(rgb, new[] { sprite });
        return rgb;
    }

    private static int Lit(byte[] rgb)
    {
        int count = 0;
        for (int i = 0; i < rgb.Length; i += 3) if (rgb[i] != 0) count++;
        return count / 4;
    }
}
