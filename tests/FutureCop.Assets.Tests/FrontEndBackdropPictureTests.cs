using System.Buffers.Binary;
using FcMainMenu;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 275: the front-end main-menu background picture. Retail's menu draw
/// (<c>gUpdateAndDrawFrontEndMenu</c> func_80078DD0, jal func_800826A0 at asm/us/main.s:122589)
/// runs <c>gComposeScreenSlices</c> (<c>func_800826AC</c>) with the main descriptor's backdrop index
/// 1 (<c>gSetupFrontEndMenus.c:159</c>, <c>gActivateMenuPanel.c:83</c>). Descriptor 1 of
/// <c>D_8009B32C</c> (asm/us/main.s:162124) = count 2, two-pass 0, dim 1, blocks 3 and 4, decoded from
/// the streamed <c>Cmdc</c> records of <c>CW/FE.MIS</c> and drawn as two 160x240 sprites at
/// (0,0)/(0xA0,0) with 0x60 modulation, doubled to the 640x480 display.
/// </summary>
public sealed class FrontEndBackdropPictureTests
{
    private static string Disc(string relative) =>
        Path.Combine(Environment.GetEnvironmentVariable("FC_RETAIL_DISC") ?? "build/disc/files", relative);

    private static byte[] Block(string misPath, int index)
    {
        byte[] archive = File.ReadAllBytes(misPath);
        uint tag = ChunkReader.TagValue("Cmdc"), shoc = ChunkReader.TagValue("SHOC"), shdr = ChunkReader.TagValue("SHDR");
        for (int p = 24; p + 12 <= archive.Length; p += 4)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(p)) != tag ||
                BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(p - 24)) != shoc ||
                BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(p - 8)) != shdr ||
                BinaryPrimitives.ReadInt32LittleEndian(archive.AsSpan(p + 4)) != index) continue;
            int length = BinaryPrimitives.ReadInt32LittleEndian(archive.AsSpan(p + 8));
            byte[]? payload = MisFile.ReassembleStreamedPayload(archive, p - 24, length);
            if (payload != null) return payload;
        }
        throw new InvalidDataException($"Cmdc {index} not found in {misPath}");
    }

    private static MdecFrame Decode(byte[] payload)
    {
        int width = BinaryPrimitives.ReadUInt16LittleEndian(payload);
        int height = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(2));
        int count = (payload.Length - 4) / 2 + WveVideoFrame.ReadAheadBytes / 2;
        var words = new ushort[count];
        for (int i = 0; i < (payload.Length - 4) / 2; i++)
            words[i] = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(4 + i * 2));
        return MdecFrameDecoder.DecodeDecoderOutput(WveBlockDecoder.Decode(WveVlcTable.BuildDefault(), words), width, height);
    }

    private static byte Modulate(int component, int dim) => (byte)Math.Min(255, (component * dim) >> 7);

    [RetailFact]
    public void MainMenuFrameDrawsBackdropBlocks3And4Dimmer()
    {
        Assert.Equal(new FrontEndBackdrop.Descriptor(2, 0, 1, 3, 4), FrontEndBackdrop.Descriptors[FrontEndBackdrop.MainMenuDescriptor]);

        string mis = Disc("CW/FE.MIS");
        var backdrop = FrontEndBackdrop.TryLoad(mis);
        Assert.NotNull(backdrop);
        Assert.Equal(FrontEndBackdrop.MainMenuDescriptor, backdrop!.DescriptorIndex);

        var rgb = new byte[FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight * 3];
        Array.Fill(rgb, (byte)0x5A); // the production path must overwrite every byte
        FrontEndBackdrop.RenderMenuFrame(rgb, backdrop);

        // Independent decode of the two streamed Cmdc blocks (3 = left 160 columns, 4 = right half).
        var left = Decode(Block(mis, 3));
        var right = Decode(Block(mis, 4));
        Assert.Equal((160, 256), (left.Width, left.Height));
        Assert.Equal((160, 256), (right.Width, right.Height));
        Assert.Equal(MdecDecodeStatus.Complete, left.Status);
        Assert.Equal(MdecDecodeStatus.Complete, right.Status);

        int flatR = (FrontEndBackdrop.FlatFill >> 16) & 0xFF;
        int flatG = (FrontEndBackdrop.FlatFill >> 8) & 0xFF;
        int flatB = FrontEndBackdrop.FlatFill & 0xFF;
        int compared = 0, fromRecord = 0, fromFlat = 0;
        for (int y = 0; y < FrontEndBackdrop.DisplayHeight; y++)
        {
            int sourceY = y / 2;
            for (int x = 0; x < FrontEndBackdrop.DisplayWidth; x++)
            {
                int screenX = x / 2;
                var picture = screenX < 160 ? left : right;
                int argb = picture.Argb[sourceY * picture.Width + (screenX % 160)];
                int r5 = ((argb >> 16) & 0xFF) >> 3, g5 = ((argb >> 8) & 0xFF) >> 3, b5 = (argb & 0xFF) >> 3;
                byte er = Modulate((r5 << 3) | (r5 >> 2), 0x60);
                byte eg = Modulate((g5 << 3) | (g5 >> 2), 0x60);
                byte eb = Modulate((b5 << 3) | (b5 >> 2), 0x60);
                int o = (y * FrontEndBackdrop.DisplayWidth + x) * 3;
                Assert.Equal((er, eg, eb), (rgb[o], rgb[o + 1], rgb[o + 2]));
                Assert.NotEqual(0x5A, rgb[o]);
                compared++;
                if (rgb[o] == flatR && rgb[o + 1] == flatG && rgb[o + 2] == flatB) fromFlat++; else fromRecord++;
            }
        }
        // The frame is mostly the decoded picture, not the 0x10182e fill: the draw was not disabled.
        Assert.Equal(FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight, compared);
        Assert.True(fromRecord > compared * 3 / 4, $"only {fromRecord}/{compared} pixels differ from the flat fill");
        Assert.True(fromFlat < compared / 2, $"{fromFlat}/{compared} pixels still equal the flat fill");
    }

    /// <summary>
    /// Exact 168-byte <c>D_8009B32C</c> table from <c>SLUS_007.39</c> offset <c>0x8BB2C</c>
    /// (<c>asm/us/main.s:162124-162166</c>): 14 entries of <c>{ u16 n; s8 a; s8 b; u32 t[2]; }</c>
    /// (<c>gComposeScreenSlices.c:8</c>).
    /// </summary>
    private static readonly uint[] ShippedD8009B32CWords =
    {
        0x00000002u, 0x00000001u, 0x00000002u, //  0: (2, 0, 0,  1,  2)
        0x01000002u, 0x00000003u, 0x00000004u, //  1: (2, 0, 1,  3,  4)
        0x00010002u, 0x00000007u, 0x00000008u, //  2: (2, 1, 0,  7,  8)
        0x01010001u, 0x00000009u, 0x00000000u, //  3: (1, 1, 1,  9,  0)
        0x00010002u, 0x0000000Cu, 0x00000008u, //  4: (2, 1, 0, 12,  8)
        0x01010001u, 0x00000009u, 0x00000000u, //  5: (1, 1, 1,  9,  0)
        0x00000002u, 0x0000000Au, 0x0000000Bu, //  6: (2, 0, 0, 10, 11)
        0x01010002u, 0x0000000Du, 0x00000008u, //  7: (2, 1, 1, 13,  8)
        0x01010002u, 0x0000000Fu, 0x00000010u, //  8: (2, 1, 1, 15, 16)
        0x01010001u, 0x00000000u, 0x0000000Eu, //  9: (1, 1, 1,  0, 14)
        0x00000002u, 0x00000011u, 0x00000012u, // 10: (2, 0, 0, 17, 18)
        0x00000002u, 0x00000015u, 0x00000016u, // 11: (2, 0, 0, 21, 22)
        0x00000002u, 0x00000013u, 0x00000014u, // 12: (2, 0, 0, 19, 20)
        0x00000002u, 0x00000013u, 0x00000014u, // 13: (2, 0, 0, 19, 20)
    };

    private static byte[] ShippedD8009B32CBytes()
    {
        var bytes = new byte[ShippedD8009B32CWords.Length * 4];
        for (int i = 0; i < ShippedD8009B32CWords.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), ShippedD8009B32CWords[i]);
        return bytes;
    }

    private static FrontEndBackdrop.SliceImage SyntheticSlice(int width, int height, int tag)
    {
        var argb = new int[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                // Distinct 5-bit-aligned channels per (tag, x, y) so any coordinate/order/modulation
                // mismatch is immediately visible in both 15-bit screen texels and 640x480 RGB.
                int r = (((tag * 5 + (x >> 2)) & 0x1F) << 3);
                int g = (((tag * 7 + (y >> 2)) & 0x1F) << 3);
                int b = (((tag * 11 + ((x + y) >> 3)) & 0x1F) << 3);
                argb[y * width + x] = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
            }
        }
        return new FrontEndBackdrop.SliceImage(width, height, argb);
    }

    private static ushort ToMaskedRgb555(int argb)
    {
        int r = (argb >> 16) & 0xFF, g = (argb >> 8) & 0xFF, b = argb & 0xFF;
        return (ushort)(0x8000 | ((b >> 3) << 10) | ((g >> 3) << 5) | (r >> 3));
    }

    [Fact]
    public void DescriptorTableMatchesShippedD8009B32CBytes()
    {
        byte[] raw = ShippedD8009B32CBytes();
        Assert.Equal(14 * 12, raw.Length);
        Assert.Equal(14, FrontEndBackdrop.Descriptors.Length);

        var twoPassIndices = new List<int>();
        for (int i = 0; i < 14; i++)
        {
            int o = i * 12;
            int n = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(o));
            int a = unchecked((sbyte)raw[o + 2]);
            int b = unchecked((sbyte)raw[o + 3]);
            int t0 = (int)BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(o + 4));
            int t1 = (int)BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(o + 8));
            Assert.Equal(new FrontEndBackdrop.Descriptor(n, a, b, t0, t1), FrontEndBackdrop.Descriptors[i]);
            if (a != 0) twoPassIndices.Add(i);
        }
        Assert.Equal(new[] { 2, 3, 4, 5, 7, 8, 9 }, twoPassIndices);
    }

    [Fact]
    public void PlanSlicesMatchesRetailPassOrderAndVramCoordinates()
    {
        // Single-pass main menu (descriptor 1: a=0, blocks 3 and 4).
        var single = FrontEndBackdrop.PlanSlices(1);
        Assert.Equal(
            new[]
            {
                new FrontEndBackdrop.SliceUpload(0, 1, 0, 3, 0, 0),
                new FrontEndBackdrop.SliceUpload(0, 1, 1, 4, 0, 0),
            },
            single);
        Assert.Equal((0x140, 0x000, 0, 0), (single[0].VramX, single[0].VramY, single[0].ScreenX, single[0].ScreenY));
        Assert.Equal((0x140, 0x100, 160, 0), (single[1].VramX, single[1].VramY, single[1].ScreenX, single[1].ScreenY));

        // Two-pass two-block (descriptor 2: 1P loadout, a=1, b=0, blocks 7 and 8).
        var twoBoth = FrontEndBackdrop.PlanSlices(2);
        Assert.Equal(
            new[]
            {
                new FrontEndBackdrop.SliceUpload(0, 1, 0, 3, 0, 0),
                new FrontEndBackdrop.SliceUpload(0, 1, 1, 4, 0, 0),
                new FrontEndBackdrop.SliceUpload(1, 2, 0, 7, 0x20, 0x31),
                new FrontEndBackdrop.SliceUpload(1, 2, 1, 8, 0x00, 0x31),
            },
            twoBoth);
        Assert.Equal((0x160, 0x031, 32, 49), (twoBoth[2].VramX, twoBoth[2].VramY, twoBoth[2].ScreenX, twoBoth[2].ScreenY));
        Assert.Equal((0x140, 0x131, 160, 49), (twoBoth[3].VramX, twoBoth[3].VramY, twoBoth[3].ScreenX, twoBoth[3].ScreenY));

        // Two-pass left-only (descriptor 3: 2P mission select, n=1, a=1, b=1, blocks 9 and 0).
        var twoLeft = FrontEndBackdrop.PlanSlices(3);
        Assert.Equal(
            new[]
            {
                new FrontEndBackdrop.SliceUpload(0, 1, 0, 3, 0, 0),
                new FrontEndBackdrop.SliceUpload(0, 1, 1, 4, 0, 0),
                new FrontEndBackdrop.SliceUpload(1, 3, 0, 9, 0x20, 0x31),
            },
            twoLeft);

        // Two-pass right-only (descriptor 9: n=1, a=1, b=1, blocks 0 and 14).
        var twoRight = FrontEndBackdrop.PlanSlices(9);
        Assert.Equal(
            new[]
            {
                new FrontEndBackdrop.SliceUpload(0, 1, 0, 3, 0, 0),
                new FrontEndBackdrop.SliceUpload(0, 1, 1, 4, 0, 0),
                new FrontEndBackdrop.SliceUpload(1, 9, 1, 14, 0x00, 0x31),
            },
            twoRight);

        // Retail gComposeScreenSlices.c:105 guard (if n == tab[e].n): missing one block of a
        // 2-block pass-1 descriptor skips pass 1 while still uploading pass 0's base slices.
        var partialPass1 = FrontEndBackdrop.PlanSlices(2, blockId => blockId != 8);
        Assert.Equal(
            new[]
            {
                new FrontEndBackdrop.SliceUpload(0, 1, 0, 3, 0, 0),
                new FrontEndBackdrop.SliceUpload(0, 1, 1, 4, 0, 0),
            },
            partialPass1);
    }

    [Theory]
    [InlineData(2, 7, 8, 0x80)]
    [InlineData(3, 9, 0, 0x60)]
    [InlineData(4, 12, 8, 0x80)]
    [InlineData(5, 9, 0, 0x60)]
    [InlineData(7, 13, 8, 0x60)]
    [InlineData(8, 15, 16, 0x60)]
    [InlineData(9, 0, 14, 0x60)]
    public void TwoPassComposeAppliesBaseThenOverlayAndRequestedModulation(
        int descriptorIndex, int overlayLeftId, int overlayRightId, int expectedModulation)
    {
        var baseLeft = SyntheticSlice(160, 256, 1);
        var baseRight = SyntheticSlice(160, 256, 2);
        var overlayLeft = overlayLeftId != 0 ? SyntheticSlice(128, 144, 3) : default;
        var overlayRight = overlayRightId != 0 ? SyntheticSlice(128, 144, 4) : default;

        var loadedIds = new List<int>();
        var backdrop = FrontEndBackdrop.Compose(descriptorIndex, blockId =>
        {
            loadedIds.Add(blockId);
            if (blockId == 3) return baseLeft;
            if (blockId == 4) return baseRight;
            if (overlayLeftId != 0 && blockId == overlayLeftId) return overlayLeft;
            if (overlayRightId != 0 && blockId == overlayRightId) return overlayRight;
            throw new InvalidDataException($"Unexpected block id {blockId}");
        });

        var expectedOrder = new List<int> { 3, 4 };
        if (overlayLeftId != 0) expectedOrder.Add(overlayLeftId);
        if (overlayRightId != 0) expectedOrder.Add(overlayRightId);
        Assert.Equal(expectedOrder, loadedIds);
        Assert.Equal(descriptorIndex, backdrop.DescriptorIndex);
        Assert.Equal(expectedModulation, backdrop.Modulation);

        // Verify all 320x240 texels in Screen (mask bit 0x8000, exact overlay boundaries).
        var screen = backdrop.Screen;
        int overlayPixels = 0, basePixels = 0;
        for (int y = 0; y < FrontEndBackdrop.Height; y++)
        {
            for (int x = 0; x < FrontEndBackdrop.Width; x++)
            {
                bool inLeftOverlay = overlayLeftId != 0 && x >= 32 && x < 160 && y >= 49 && y < 193;
                bool inRightOverlay = overlayRightId != 0 && x >= 160 && x < 288 && y >= 49 && y < 193;
                int expectedArgb;
                if (inLeftOverlay)
                {
                    expectedArgb = overlayLeft.Argb[(y - 49) * 128 + (x - 32)];
                    overlayPixels++;
                }
                else if (inRightOverlay)
                {
                    expectedArgb = overlayRight.Argb[(y - 49) * 128 + (x - 160)];
                    overlayPixels++;
                }
                else if (x < 160)
                {
                    expectedArgb = baseLeft.Argb[y * 160 + x];
                    basePixels++;
                }
                else
                {
                    expectedArgb = baseRight.Argb[y * 160 + (x - 160)];
                    basePixels++;
                }
                ushort expectedTexel = ToMaskedRgb555(expectedArgb);
                ushort actualTexel = screen[y * FrontEndBackdrop.Width + x];
                Assert.True((actualTexel & 0x8000) != 0);
                Assert.Equal(expectedTexel, actualTexel);
            }
        }
        int expectedOverlayCount = ((overlayLeftId != 0 ? 1 : 0) + (overlayRightId != 0 ? 1 : 0)) * 128 * 144;
        Assert.Equal(expectedOverlayCount, overlayPixels);
        Assert.Equal(FrontEndBackdrop.Width * FrontEndBackdrop.Height - expectedOverlayCount, basePixels);

        // Verify RenderMenuFrame doubles the 320x240 composed screen with the requested descriptor's modulation.
        var rgb = new byte[FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight * 3];
        FrontEndBackdrop.RenderMenuFrame(rgb, backdrop);
        (int sx, int sy)[] probes = { (0, 0), (31, 49), (32, 49), (159, 192), (160, 49), (287, 192), (288, 49), (319, 239) };
        foreach (var (sx, sy) in probes)
        {
            ushort texel = screen[sy * FrontEndBackdrop.Width + sx];
            int r5 = texel & 0x1F, g5 = (texel >> 5) & 0x1F, b5 = (texel >> 10) & 0x1F;
            byte er = Modulate((r5 << 3) | (r5 >> 2), expectedModulation);
            byte eg = Modulate((g5 << 3) | (g5 >> 2), expectedModulation);
            byte eb = Modulate((b5 << 3) | (b5 >> 2), expectedModulation);
            for (int dy = 0; dy < 2; dy++)
            {
                for (int dx = 0; dx < 2; dx++)
                {
                    int o = ((sy * 2 + dy) * FrontEndBackdrop.DisplayWidth + (sx * 2 + dx)) * 3;
                    Assert.Equal((er, eg, eb), (rgb[o], rgb[o + 1], rgb[o + 2]));
                }
            }
        }
    }

    [RetailFact]
    public void ShippedSlusDescriptorTableMatchesPinnedD8009B32CBytes()
    {
        string slusPath = Environment.GetEnvironmentVariable("FUTURECOP_SLUS") ?? Disc("SLUS_007.39");
        byte[] slus = File.ReadAllBytes(slusPath);
        byte[] expected = ShippedD8009B32CBytes();
        Assert.Equal(expected, slus.AsSpan(0x8BB2C, expected.Length).ToArray());
    }

    [RetailFact]
    public void RetailTwoPassDescriptorsComposeOverBaseBlocksFromFeMis()
    {
        string mis = Disc("CW/FE.MIS");
        var baseLeft = Decode(Block(mis, 3));
        var baseRight = Decode(Block(mis, 4));
        Assert.Equal((160, 256), (baseLeft.Width, baseLeft.Height));
        Assert.Equal((160, 256), (baseRight.Width, baseRight.Height));

        var decodedCache = new Dictionary<int, MdecFrame>();
        MdecFrame GetOverlay(int id)
        {
            if (!decodedCache.TryGetValue(id, out var frame))
            {
                frame = Decode(Block(mis, id));
                Assert.Equal((128, 144), (frame.Width, frame.Height));
                Assert.Equal(MdecDecodeStatus.Complete, frame.Status);
                decodedCache[id] = frame;
            }
            return frame;
        }

        int[] twoPassDescriptors = { 2, 3, 4, 5, 7, 8, 9 };
        var rgb = new byte[FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight * 3];
        foreach (int idx in twoPassDescriptors)
        {
            var desc = FrontEndBackdrop.Descriptors[idx];
            Assert.NotEqual(0, desc.TwoPass);
            var backdrop = FrontEndBackdrop.TryLoad(mis, idx);
            Assert.NotNull(backdrop);
            Assert.Equal(idx, backdrop!.DescriptorIndex);
            int expectedDim = desc.Dim != 0 ? 0x60 : 0x80;
            Assert.Equal(expectedDim, backdrop.Modulation);

            var overlayLeft = desc.FirstBlock != 0 ? GetOverlay(desc.FirstBlock) : null;
            var overlayRight = desc.SecondBlock != 0 ? GetOverlay(desc.SecondBlock) : null;

            FrontEndBackdrop.RenderMenuFrame(rgb, backdrop);
            int differedFromBase = 0;
            for (int sy = 0; sy < FrontEndBackdrop.Height; sy++)
            {
                for (int sx = 0; sx < FrontEndBackdrop.Width; sx++)
                {
                    int baseArgb = sx < 160
                        ? baseLeft.Argb[sy * 160 + sx]
                        : baseRight.Argb[sy * 160 + (sx - 160)];
                    int expectedArgb = baseArgb;
                    if (overlayLeft != null && sx >= 32 && sx < 160 && sy >= 49 && sy < 193)
                        expectedArgb = overlayLeft.Argb[(sy - 49) * 128 + (sx - 32)];
                    else if (overlayRight != null && sx >= 160 && sx < 288 && sy >= 49 && sy < 193)
                        expectedArgb = overlayRight.Argb[(sy - 49) * 128 + (sx - 160)];

                    ushort expectedTexel = ToMaskedRgb555(expectedArgb);
                    Assert.Equal(expectedTexel, backdrop.Screen[sy * FrontEndBackdrop.Width + sx]);
                    if (expectedTexel != ToMaskedRgb555(baseArgb)) differedFromBase++;

                    int r5 = expectedTexel & 0x1F, g5 = (expectedTexel >> 5) & 0x1F, b5 = (expectedTexel >> 10) & 0x1F;
                    byte er = Modulate((r5 << 3) | (r5 >> 2), expectedDim);
                    byte eg = Modulate((g5 << 3) | (g5 >> 2), expectedDim);
                    byte eb = Modulate((b5 << 3) | (b5 >> 2), expectedDim);
                    int o = ((sy * 2) * FrontEndBackdrop.DisplayWidth + (sx * 2)) * 3;
                    Assert.Equal((er, eg, eb), (rgb[o], rgb[o + 1], rgb[o + 2]));
                }
            }
            Assert.True(differedFromBase > 1000, $"descriptor {idx}: pass 1 only changed {differedFromBase} pixels over descriptor 1");
        }
    }

    [Fact]
    public void NoArchiveKeepsTheFlatFill()
    {
        var rgb = new byte[FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight * 3];
        FrontEndBackdrop.RenderMenuFrame(rgb, null);
        int r = (FrontEndBackdrop.FlatFill >> 16) & 0xFF, g = (FrontEndBackdrop.FlatFill >> 8) & 0xFF, b = FrontEndBackdrop.FlatFill & 0xFF;
        for (int i = 0; i < FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight; i++)
            Assert.Equal((r, g, b), (rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2]));
        Assert.Null(FrontEndBackdrop.TryLoad(null));
        Assert.Null(FrontEndBackdrop.TryLoad(Path.Combine(Path.GetTempPath(), "fc-missing-" + Guid.NewGuid().ToString("N") + ".MIS")));
    }
}

/// <summary>
/// Todo 275 panel wiring: the backdrop descriptor each launcher panel screen picks
/// (<see cref="MenuFlow.BackdropDescriptorFor"/>, the retail menu descriptor's +3/unk03 of
/// gSetupFrontEndMenus.c copied into D_8009F875 by gActivateMenuPanel.c:82-85), the flat fallback
/// without an archive, and the non-main panels composed from the shipped CW/FE.MIS.
/// </summary>
public sealed class FrontEndBackdropPanelMappingTests
{
    private static string Disc(string relative) =>
        Path.Combine(Environment.GetEnvironmentVariable("FC_RETAIL_DISC") ?? "build/disc/files", relative);

    [Theory]
    [InlineData(MenuScreen.Main, 1, 1)]   // D_800A3808 unk03 = 1 (gSetupFrontEndMenus.c:159)
    [InlineData(MenuScreen.Main, 2, 1)]
    [InlineData(MenuScreen.Setup, 1, 1)] // D_800A37A8 unk03 = 1 (:164)
    [InlineData(MenuScreen.Setup, 2, 3)] // D_800A37D8 unk03 = 3 (:173)
    [InlineData(MenuScreen.Hub, 1, 1)]    // D_800A38C8/D_800A3898/D_800A3868 unk03 = 1 (:197,190,182)
    [InlineData(MenuScreen.Hub, 2, 1)]
    [InlineData(MenuScreen.Audio, 1, 1)]  // D_800A3778 unk03 = 1 (:215)
    [InlineData(MenuScreen.Audio, 2, 1)]
    [InlineData(MenuScreen.Loadout, 1, 2)] // D_800A3628 unk03 = 2 (:220)
    [InlineData(MenuScreen.Loadout, 2, 4)] // D_800A3658 unk03 = 4 (:227)
    public void PanelScreenPicksItsRetailDescriptor(MenuScreen screen, int players, int expected)
    {
        Assert.Equal(expected, MenuFlow.BackdropDescriptorFor(screen, players));
        Assert.InRange(expected, 0, FrontEndBackdrop.Descriptors.Length - 1);
    }

    [Theory]
    [InlineData(MenuScreen.Scene, 1)]
    [InlineData(MenuScreen.Scene, 2)]
    [InlineData(MenuScreen.Results, 1)]
    [InlineData(MenuScreen.Results, 2)]
    [InlineData(MenuScreen.Quit, 1)]
    public void ScreensWithoutRetailBackdropStayFlat(MenuScreen screen, int players) =>
        Assert.Null(MenuFlow.BackdropDescriptorFor(screen, players));

    [Fact]
    public void TwoPlayerPanelsPickTwoPassDescriptors()
    {
        // The two-pass backdrops retail composes for the other panels (todo 275): 2P player setup
        // picks descriptor 3, the loadouts pick 2 (1P) and 4 (2P); all are two-pass entries of
        // D_8009B32C, while the 1P setup, hub and audio panels share the single-pass descriptor 1.
        foreach (var (screen, players) in new[] { (MenuScreen.Setup, 2), (MenuScreen.Loadout, 1), (MenuScreen.Loadout, 2) })
        {
            int descriptor = MenuFlow.BackdropDescriptorFor(screen, players)!.Value;
            Assert.NotEqual(0, FrontEndBackdrop.Descriptors[descriptor].TwoPass);
        }
        foreach (var (screen, players) in new[] { (MenuScreen.Setup, 1), (MenuScreen.Hub, 1), (MenuScreen.Hub, 2), (MenuScreen.Audio, 1) })
        {
            int descriptor = MenuFlow.BackdropDescriptorFor(screen, players)!.Value;
            Assert.Equal(FrontEndBackdrop.MainMenuDescriptor, descriptor);
            Assert.Equal(0, FrontEndBackdrop.Descriptors[descriptor].TwoPass);
        }
    }

    [Fact]
    public void MissingArchiveKeepsEveryPanelBackdropFlat()
    {
        string missing = Path.Combine(Path.GetTempPath(), "fc-missing-" + Guid.NewGuid().ToString("N") + ".MIS");
        foreach (var (screen, players) in new[] {
            (MenuScreen.Setup, 1), (MenuScreen.Setup, 2), (MenuScreen.Hub, 1), (MenuScreen.Hub, 2),
            (MenuScreen.Audio, 1), (MenuScreen.Loadout, 1), (MenuScreen.Loadout, 2) })
        {
            int descriptor = MenuFlow.BackdropDescriptorFor(screen, players)!.Value;
            Assert.Null(FrontEndBackdrop.TryLoad(null, descriptor));
            Assert.Null(FrontEndBackdrop.TryLoad(missing, descriptor));
        }
        // The null backdrop the launcher passes on these paths renders the unchanged flat fill.
        var rgb = new byte[FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight * 3];
        FrontEndBackdrop.RenderMenuFrame(rgb, null);
        int r = (FrontEndBackdrop.FlatFill >> 16) & 0xFF, g = (FrontEndBackdrop.FlatFill >> 8) & 0xFF, b = FrontEndBackdrop.FlatFill & 0xFF;
        for (int i = 0; i < FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight; i++)
            Assert.Equal((r, g, b), (rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2]));
    }

    [RetailFact]
    public void PanelDescriptorsComposeFromShippedFeMis()
    {
        string mis = Disc("CW/FE.MIS");
        var rgb = new byte[FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight * 3];
        int flatR = (FrontEndBackdrop.FlatFill >> 16) & 0xFF;
        int flatG = (FrontEndBackdrop.FlatFill >> 8) & 0xFF;
        int flatB = FrontEndBackdrop.FlatFill & 0xFF;

        var main = FrontEndBackdrop.TryLoad(mis, FrontEndBackdrop.MainMenuDescriptor);
        Assert.NotNull(main);

        foreach (var (screen, players) in new[] {
            (MenuScreen.Setup, 1), (MenuScreen.Setup, 2), (MenuScreen.Hub, 1), (MenuScreen.Hub, 2),
            (MenuScreen.Audio, 1), (MenuScreen.Audio, 2), (MenuScreen.Loadout, 1), (MenuScreen.Loadout, 2) })
        {
            int? mapped = MenuFlow.BackdropDescriptorFor(screen, players);
            Assert.NotNull(mapped);
            var backdrop = FrontEndBackdrop.TryLoad(mis, mapped.Value);
            Assert.NotNull(backdrop);
            Assert.Equal(mapped.Value, backdrop!.DescriptorIndex);
            var desc = FrontEndBackdrop.Descriptors[mapped.Value];
            Assert.Equal(desc.Dim != 0 ? FrontEndBackdrop.DimModulation : FrontEndBackdrop.FullModulation,
                backdrop.Modulation);

            // The composed panel frame is the decoded picture, not the 0x10182e flat fill.
            FrontEndBackdrop.RenderMenuFrame(rgb, backdrop);
            int fromPicture = 0;
            for (int i = 0; i < FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight; i++)
                if (rgb[i * 3] != flatR || rgb[i * 3 + 1] != flatG || rgb[i * 3 + 2] != flatB) fromPicture++;
            Assert.True(fromPicture > FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight * 3 / 4,
                $"{screen}/{players}: only {fromPicture} pixels differ from the flat fill");

            if (desc.TwoPass != 0)
            {
                // A two-pass panel must not silently show the main-menu picture: pass 1 overlays its
                // inset blocks over the descriptor-1 base (gComposeScreenSlices.c:94-117).
                int differedFromMain = 0;
                for (int i = 0; i < FrontEndBackdrop.Width * FrontEndBackdrop.Height; i++)
                    if (backdrop.Screen[i] != main!.Screen[i]) differedFromMain++;
                Assert.True(differedFromMain > 1000,
                    $"{screen}/{players}: pass 1 changed only {differedFromMain} pixels over descriptor 1");
            }
        }
    }
}
