using System.Buffers.Binary;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 275: the front-end main-menu background picture. Retail's menu draw
/// (<c>gUpdateAndDrawFrontEndMenu</c> func_80078DD0, jal func_800826A0 at asm/us/main.s:122589)
/// runs <c>gComposeScreenSlices</c> (<c>func_800826AC</c>) with the main descriptor's backdrop index
/// 1 (<c>gSetupFrontEndMenus.c:161</c>, <c>gActivateMenuPanel.c:83</c>). Descriptor 1 of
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
