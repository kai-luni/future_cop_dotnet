using FutureCop.Assets;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 245: the in-game HUD draws the retail font bank instead of the port's 3x5 table. The bank is the
/// mission's <c>Cfnt</c> chunk (<c>gRegisterFontBank</c> func_80048A14, <c>gLoadFontAsset</c>
/// func_80048BF8), the string walk is <c>gDrawAlignedString</c> (func_80049100) over
/// <c>gEmitFontGlyphSprite</c> (func_80048F98), and the width is <c>gMeasureTextWidthPx</c>
/// (func_80049340).
/// </summary>
/// <remarks>
/// Every expected number below was produced by running the original C over the same disc data, not by
/// this port: the widths by linking <c>gMeasureTextWidthPx.c</c> and <c>gLookupFontGlyph.c</c> against
/// the reassembled <c>PA/CONFT.MIS</c> bank, the colour ramp by running <c>gBuildColorRampRow.c</c>
/// (func_800488A4) for white, and the palette by reading <c>D_8009AAE0</c> out of <c>SLUS_007.39</c>.
/// </remarks>
public sealed class HudFontGlyphTests
{
    private static string Conft() => Assert.IsType<string>(LevelSceneRetirementTests.FindMission());

    private static HudFont Font() => Assert.IsType<HudFont>(HudFont.FromMisFile(Conft()));

    /// <summary>The retail executable from FUTURECOP_SLUS, the disc copy, or the decomp checkout.</summary>
    private static byte[]? LoadSlus()
    {
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable("FUTURECOP_SLUS"),
            Path.Combine(Environment.GetEnvironmentVariable("FC_RETAIL_DISC") ?? "build/disc/files",
                "SLUS_007.39"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "git", "future-cop-lapd-ps1", "baseroms", "us", "SLUS_007.39"),
        };
        foreach (var candidate in candidates)
            if (!string.IsNullOrEmpty(candidate) && File.Exists(candidate))
                return File.ReadAllBytes(candidate);
        return null;
    }

    /// <summary>The white ramp <c>func_80048EC4</c> registers as row 0 (func_80048978(0x1F,0x1F,0x1F)).</summary>
    private static readonly ushort[] WhiteRamp = HudFont.ColorRamp(0x1F, 0x1F, 0x1F);

    [ConftFact]
    public void BankDecodesTheRetailHeaderAndGlyphTable()
    {
        var font = Font();

        // Info block: 4-bit format, 256x27 bitmap (gGetFontBitsPerPixel func_800489EC, gLoadFontAsset
        // func_80048BF8), which is (256 * 27) / 2 = 3456 nibble-swapped bytes.
        Assert.Equal(HudFont.FourBitFormat, font.Format);
        Assert.Equal(256, font.Width);
        Assert.Equal(27, font.Height);
        Assert.Equal(3456, font.Bitmap.Length);
        Assert.Equal(111, font.Glyphs.Count);

        // Bank 0 lands at VRAM row 0x101 and its texpage word is 0x1E: X base 0xE * 64 = 0x380,
        // Y base bit set (gLoadFontAsset.c:64,84).
        Assert.Equal(0x1E, (int)font.Texpage);
        Assert.Equal(0x380, (font.Texpage & 0x0F) * 64);
        Assert.Equal(0x380, Vram.DecodeClut(HudFont.Clut).ClutX);
        Assert.Equal(0x1FF, Vram.DecodeClut(HudFont.Clut).ClutY);

        // Glyph records are the 11-byte entries of gLookupFontGlyph: 'A' is 6x7 at (140, 9) with
        // advance 7 and pen offset (1, 2); a character the bank does not carry resolves to glyph 0,
        // the space glyph (gRegisterFontBank.c:117 leaves the rest of the map zero).
        var a = font.Lookup((byte)'A');
        Assert.Equal(new FontGlyph(6, 7, 140, 9, 7, 1, 2), a);
        var space = font.Lookup((byte)' ');
        Assert.Equal(new FontGlyph(1, 1, 10, 1, 2, -1, -3), space);
        Assert.Equal(space, font.Lookup((byte)0x01));
    }

    [ConftFact]
    public void TextWidthMatchesTheCMeasureOverTheDiscFont()
    {
        var font = Font();

        // Raw output of gMeasureTextWidthPx over this bank.
        var widths = new (string Text, int Width)[]
        {
            ("Close-Up Side Camera", 188),
            ("Close-Up Camera", 148),
            ("Crowd Control Side Camera", 232),
            ("Standard Camera", 144),
            ("001", 30),
            ("00/00", 46),
            ("1234", 40),
            ("-5/-12", 48),
            ("07", 20),
            ("", 0),
        };
        foreach (var (text, width) in widths)
            Assert.Equal(width, InGameHud.MeasureTextWidth(font, text));

        // Bytes below 0x20 are skipped: the 0x1F (a colour switch for func_80049100) adds nothing,
        // so both spellings measure the same 30 / 188 pixels.
        Assert.Equal(30, InGameHud.MeasureTextWidth(font, "001\u001f"));
        Assert.Equal(30, InGameHud.MeasureTextWidth(font, "\u001f001"));
        Assert.Equal(188, InGameHud.MeasureTextWidth(font, "Close-Up \u001fSide Camera"));
    }

    [ConftFact]
    public void TextWidthDoublesTheSignedAdvancesAndIsZeroWithoutABank()
    {
        var font = Font();
        var device = new InGameHud(new byte[LevelScene.Width * LevelScene.Height * 3], 0, null, new Vram(),
            HudViewport.Solo, font);
        Assert.Equal(188, device.TextWidth("Close-Up Side Camera"));
        Assert.Equal(94, InGameHud.MeasureTextWidth(font, "Close-Up Side Camera") / 2);

        // func_80049340 returns 0 when D_8009F35C is 0, and func_80049100 draws nothing at all.
        var frame = new byte[LevelScene.Width * LevelScene.Height * 3];
        var blank = new InGameHud(frame);
        Assert.Equal(0, blank.TextWidth("Close-Up Side Camera"));
        Assert.Equal(0, InGameHud.MeasureTextWidth(null, "Close-Up Side Camera"));
        blank.Text("Close-Up Side Camera", 12, 74, 8);
        Assert.DoesNotContain(frame, b => b != 0);
    }

    [Fact]
    public void TextColourIsTheRetailTextPalette()
    {
        var exe = LoadSlus();
        if (exe == null)
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return;
        }
        // D_8009AAE0, 20 words at SLUS_007.39 file offset 0x8B2E0, split into sprite bytes the way
        // func_80048F98 does: R = (w >> 8) & 0x7C, G = (w >> 3) & 0x7C, B = (w & 0x1F) << 2.
        int palette = (int)(0x8009AAE0 - 0x80010000 + 0x800);
        for (int i = 0; i < 20; i++)
        {
            int word = exe[palette + i * 2] | (exe[palette + i * 2 + 1] << 8);
            Assert.Equal(((word >> 8) & 0x7C, (word >> 3) & 0x7C, (word & 0x1F) << 2), InGameHud.TextColour(i));
        }

        // The two HUD colours that are visible in a normal frame: 8 is white, 9 the flash yellow.
        Assert.Equal((0x7C, 0x7C, 0x7C), InGameHud.TextColour(8));
        Assert.Equal((0x7C, 0x7C, 0x00), InGameHud.TextColour(9));
    }

    /// <summary>
    /// The objective label of a two-player frame: <c>HudDraw.DrawLabel</c> centres it on x 148 with the
    /// doubled width <c>func_80049340</c> returns, and every character is drawn as its bank glyph.
    /// </summary>
    [ConftFact]
    public void TwoPlayerLabelIsCentredWithTheRetailWidthAndDrawnAsBankGlyphs()
    {
        var level = new LevelScene(Conft());
        var game = new HudGameBlock
        {
            Health = 100,
            MaxHealth = 100,
            Player = new HudPlayerBlock { ValueA4 = 3, ValueAe = 1, ValueC1 = 1 },
        };
        var globals = level.HudGlobals(new HudGlobals { FrameTime = 0, PlayerCount = 2 });
        Assert.NotNull(globals.Font);

        var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
        InGameHud.Paint(rgb, game, new HudSession(), globals, level.Vram);

        string label = HudDraw.DefaultLabels[3];
        int x = 148 - InGameHud.MeasureTextWidth(globals.Font, label) / 2;
        Assert.Equal(54, x);
        AssertGlyphRun(globals.Font!, rgb, label, x, 74, InGameHud.TextColour(8));
    }

    [ConftFact]
    public void SlotCountIsDrawnAsTheFontGlyphOfItsDigit()
    {
        var level = new LevelScene(Conft());
        var game = new HudGameBlock
        {
            Health = 100,
            MaxHealth = 100,
            Player = new HudPlayerBlock
            {
                Value64 = 2,
                Value84 = new[] { 7, 0, 0 },
                Value8A = new[] { 0, 0, 0 },
                Value90 = new[] { 0, 0, 0 },
            },
        };
        var globals = level.HudGlobals(new HudGlobals { FrameTime = 0 });

        var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
        InGameHud.Paint(rgb, game, new HudSession(), globals, level.Vram);

        // func_8006C080 draws slot 0's count at 0x33, 0xD8 in colour 8 (gDrawThreeSlotStatusBar.c:52-53).
        AssertGlyphRun(globals.Font!, rgb, "7", 0x33, 0xD8, InGameHud.TextColour(8));
    }

    /// <summary>
    /// <c>gDrawAlignedString.c:52-58</c> tests the unsigned <c>character - 10</c>, so a byte of 1..9
    /// wraps past 0x16 and is emitted as a glyph (glyph 0, the space record) with the colour left
    /// alone, while 10..0x1F switch it.
    /// </summary>
    [ConftFact]
    public void BytesBelowTenDrawAndKeepTheColour()
    {
        var level = new LevelScene(Conft());
        var font = Assert.IsType<HudFont>(level.HudFont);
        var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
        var device = new InGameHud(rgb, 0, null, level.Vram, HudViewport.Solo, font);

        // "\u0005A": byte 5 is not a colour switch, so it advances by the space glyph's 2 pixels and
        // 'A' is drawn in the caller's colour 8.
        device.Text("\u0005A", 12, 74, 8);
        AssertGlyphRun(font, rgb, "\u0005A", 12, 74, InGameHud.TextColour(8));
    }

    /// <summary>
    /// Asserts one string exactly: every texel of every glyph the bank carries is either unchanged
    /// (texel 0) or the ramp colour of that texel modulated by the palette word.
    /// </summary>
    private static void AssertGlyphRun(HudFont font, byte[] rgb, string text, int x, int y,
        (int R, int G, int B) tint)
    {
        int pen = x, drawn = 0;
        foreach (char character in text)
        {
            var glyph = font.Lookup((byte)character);
            for (int row = 0; row < glyph.Height; row++)
            {
                for (int col = 0; col < glyph.Width; col++)
                {
                    int px = pen + glyph.OffsetX + col, py = y + glyph.OffsetY + row;
                    var actual = Pixel(rgb, px, py);
                    int value = Texel(font, glyph.U + col, glyph.V + row);
                    if (value == 0)
                    {
                        Assert.Equal((0, 0, 0), actual);
                        continue;
                    }
                    var expected = Modulate(Vram.Abgr1555ToRgb(WhiteRamp[value]), tint);
                    Assert.Equal(expected, actual);
                    drawn++;
                }
            }
            pen += glyph.Advance;
        }
        Assert.True(drawn > 0, "the glyph run drew nothing");
    }

    /// <summary>
    /// Reads one 4-bit texel of the uploaded bank bitmap directly out of <see cref="HudFont.Bitmap"/>:
    /// four pixels per 16-bit cell, pixel <c>u % 4</c> at nibble <c>(u % 4) * 4</c>.
    /// </summary>
    private static int Texel(HudFont font, int u, int v)
    {
        int offset = v * (font.Width / 2) + (u >> 2) * 2;
        int cell = font.Bitmap[offset] | (font.Bitmap[offset + 1] << 8);
        return (cell >> ((u & 3) * 4)) & 0xF;
    }

    private static (int R, int G, int B) Modulate((byte R, byte G, byte B, bool Transparent) texel,
        (int R, int G, int B) tint) =>
        (Math.Min(0xFF, texel.R * tint.R / 0x80),
         Math.Min(0xFF, texel.G * tint.G / 0x80),
         Math.Min(0xFF, texel.B * tint.B / 0x80));

    private static (int R, int G, int B) Pixel(byte[] rgb, int x, int y)
    {
        int offset = (y * LevelScene.Width + x) * 3;
        return (rgb[offset], rgb[offset + 1], rgb[offset + 2]);
    }
}
