using System.Buffers.Binary;

namespace FutureCop.Assets;

/// <summary>
/// Retail front-end menu background picture, read from the streamed <c>Cmdc</c> image blocks of
/// <c>CW/FE.MIS</c>. Port of the menu-backdrop half of <c>gComposeScreenSlices</c>
/// (<c>func_800826AC</c>, src/game/gpu-2d-hud/gComposeScreenSlices.c, asm/us/main.s:132425).
/// </summary>
/// <remarks>
/// Retail draw call: <c>gUpdateAndDrawFrontEndMenu</c> (<c>func_80078DD0</c>) calls the
/// three-load fragment <c>func_800826A0</c> at 0x80079CA8 (asm/us/main.s:122589); the fragment
/// loads <c>D_8009F874</c> (gOverlayDelay), <c>D_8009F875</c> (gMenuBackdropIndex) and falls
/// through into <c>func_800826AC</c> (asm/us/main.s:132416-132425). The active menu descriptor
/// supplies the backdrop index: <c>gActivateMenuPanel.c:83</c> copies descriptor +3 into
/// D_8009F875 and +4 into D_8009F876 (the upload flag). <c>gSetupFrontEndMenus.c:159-162</c>
/// gives the main menu descriptor <c>D_800A3808</c> <c>unk03 = 1</c>; <c>gInitMenuDescriptor.c:58</c>
/// leaves <c>unk04 = 0</c>, so the main menu composes descriptor 1 with upload mode 0.
/// <para>
/// Descriptor 1 of <c>D_8009B32C</c> (asm/us/main.s:162124): word 0 = 0x01000002
/// (count 2, two-pass 0, dim flag 1), block ids 3 and 4 (t at +4 = 3, +8 = 4).
/// <c>gComposeScreenSlices.c:59-111</c> uploads block 3 through <c>func_800861E4</c> at VRAM
/// (0x140, 0) and block 4 at (0x140, 0x100), then emits two 160x240 textured sprites at
/// (0, 0) and (0xA0, 0) with tpages 0x105 and 0x115 and grey 0x60 modulation
/// (<c>gComposeScreenSlices.c:120-167</c>; dim flag 1 selects 0x60).
/// </para>
/// <para>
/// Each <c>Cmdc</c> block is streamed in <c>FE.MIS</c> (CW/FE.MIS offsets: block 3 record tag
/// 0xFCE8 = 64744, block 4 record tag 0x13A9C = 80540); its payload is <c>func_800861E4</c>'s input:
/// u16 width (160), u16 height (256), then the block stream decoded by
/// <c>gMovieDecodeVlcStream</c> (<c>func_80089BBC</c>). Mode 0 calls <c>gMovieSetScaleMode(0)</c>
/// (gMovieSetScaleMode.c:52-58: strip step 2, scale 2) and <c>gMdecStartDecode</c> with value 2,
/// which sets MDEC command bit 27 (15-bit output) and bit 25 (mask bit, 0x8000 on every texel;
/// asm/us/main.s:155996-156022).
/// </para>
/// </remarks>
public sealed class FrontEndBackdrop
{
    /// <summary>Retail front-end internal resolution (the sprites are 160x240 halves).</summary>
    public const int Width = 320, Height = 240;

    /// <summary>Launcher window resolution (retail doubles the 320x240 frame).</summary>
    public const int DisplayWidth = 640, DisplayHeight = 480;

    /// <summary>The launcher's flat fill, used only when no backdrop archive is available.</summary>
    public const int FlatFill = 0x10182e;

    /// <summary>Backdrop descriptor of the main menu (<c>D_800A3808</c> +3 = 1).</summary>
    public const int MainMenuDescriptor = 1;

    /// <summary>One entry of the backdrop descriptor table <c>D_8009B32C</c> (asm/us/main.s:162124).</summary>
    public readonly record struct Descriptor(int Count, int TwoPass, int Dim, int FirstBlock, int SecondBlock);

    /// <summary>
    /// <c>D_8009B32C</c> verbatim: word 0 packs u16 count, s8 two-pass flag, s8 dim flag; then the
    /// two block ids. Main-menu entry 1 = (2, 0, 1, 3, 4).
    /// </summary>
    public static readonly Descriptor[] Descriptors =
    {
        new(2, 0, 0, 1, 2),
        new(2, 0, 1, 3, 4),
        new(2, 1, 0, 7, 8),
        new(1, 1, 1, 9, 0),
        new(2, 1, 0, 12, 8),
        new(1, 1, 1, 9, 0),
        new(2, 0, 0, 10, 11),
        new(2, 1, 1, 13, 8),
        new(2, 1, 1, 15, 16),
        new(1, 1, 1, 0, 14),
        new(2, 0, 0, 17, 18),
        new(2, 0, 0, 21, 22),
        new(2, 0, 0, 19, 20),
        new(2, 0, 0, 19, 20),
    };

    private readonly ushort[] _screen; // 320x240 15-bit texels (bit 15 set), composed from blocks
    private readonly int _dim;         // sprite modulation colour: 0x60 or 0x80

    private FrontEndBackdrop(ushort[] screen, int dim, int descriptorIndex)
    {
        _screen = screen;
        _dim = dim;
        DescriptorIndex = descriptorIndex;
    }

    /// <summary>Descriptor index this picture was composed from.</summary>
    public int DescriptorIndex { get; }

    /// <summary>Composed 320x240 VRAM texels (15-bit, mask bit 0x8000).</summary>
    public ReadOnlySpan<ushort> Screen => _screen;

    /// <summary>
    /// Loads and composes the backdrop for <paramref name="descriptorIndex"/> from an <c>FE.MIS</c>
    /// archive, or returns <c>null</c> when the archive is missing or has no such blocks (the
    /// launcher then keeps its flat fill).
    /// </summary>
    public static FrontEndBackdrop? TryLoad(string? misPath, int descriptorIndex = MainMenuDescriptor)
    {
        if (string.IsNullOrEmpty(misPath)) return null;
        try
        {
            return FromMis(File.ReadAllBytes(misPath), descriptorIndex);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Composes the backdrop from archive bytes; throws <see cref="InvalidDataException"/> if a block is missing.</summary>
    public static FrontEndBackdrop FromMis(byte[] archive, int descriptorIndex = MainMenuDescriptor)
    {
        if ((uint)descriptorIndex >= (uint)Descriptors.Length)
            throw new InvalidDataException("Backdrop descriptor index out of range.");
        var descriptor = Descriptors[descriptorIndex];
        // gComposeScreenSlices.c:59-61: the one-pass layout (two-pass flag 0) uses the descriptor
        // itself as the record index and one 12-byte record; only that layout is needed for the
        // main menu and the other single-pass screens, the two-pass records are left unported.
        if (descriptor.TwoPass != 0)
            throw new InvalidDataException("Two-pass backdrop descriptors are not ported.");
        if (descriptor.Count != 2)
            throw new InvalidDataException("A one-pass backdrop needs two slice records.");

        var screen = new ushort[Width * Height];
        var table = WveVlcTable.BuildDefault();
        int[] blocks = { descriptor.FirstBlock, descriptor.SecondBlock };
        for (int half = 0; half < 2; half++)
        {
            // gComposeScreenSlices.c:91-108: each record's block is uploaded to VRAM
            // (0x140, half * 0x100) with width 160 height 256; the sprite pass below samples
            // rows 0..239 of each half.
            var picture = DecodeBlock(archive, blocks[half], table);
            if (picture.Width != 160 || picture.Height != 256)
                throw new InvalidDataException($"Backdrop block {blocks[half]} is {picture.Width}x{picture.Height}, expected 160x256.");
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < 160; x++)
                {
                    int argb = picture.Argb[y * picture.Width + x];
                    int r = (argb >> 16) & 0xFF, g = (argb >> 8) & 0xFF, b = argb & 0xFF;
                    // Mode 0 (gMdecStartDecode bit 27 set, bit 25 set): 15-bit output with the mask bit.
                    screen[y * Width + half * 160 + x] = (ushort)(0x8000 | ((b >> 3) << 10) | ((g >> 3) << 5) | (r >> 3));
                }
            }
        }

        // gComposeScreenSlices.c:120: gDescriptorTable[gOverlayDelay].b ? 0x60 : 0x80.
        return new FrontEndBackdrop(screen, descriptor.Dim != 0 ? 0x60 : 0x80, descriptorIndex);
    }

    /// <summary>
    /// First read of a backdrop block in a MIS archive: <c>Cmdc</c> record <paramref name="index"/>
    /// streamed payload (u16 width, u16 height, compressed block stream).
    /// </summary>
    private static MdecFrame DecodeBlock(byte[] archive, int index, WveVlcTable table)
    {
        byte[]? payload = ReadStreamedResource(archive, "Cmdc", index);
        if (payload == null) throw new InvalidDataException($"Backdrop block Cmdc {index} not found.");
        if (payload.Length < 4) throw new InvalidDataException("Truncated backdrop block.");
        int width = BinaryPrimitives.ReadUInt16LittleEndian(payload);
        int height = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(2));
        // Same input layout as CanmPortraitBank.DecodeFrame: the compressed stream follows the
        // 4-byte width/height header; the bit reservoir refills one word ahead.
        int words = (payload.Length - 4) / 2 + WveVideoFrame.ReadAheadBytes / 2;
        var input = new ushort[words];
        for (int i = 0; i < (payload.Length - 4) / 2; i++)
            input[i] = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(4 + i * 2));
        var frame = MdecFrameDecoder.DecodeDecoderOutput(WveBlockDecoder.Decode(table, input), width, height);
        if (frame.Status != MdecDecodeStatus.Complete)
            throw new InvalidDataException($"Backdrop block {index} decode ended with {frame.Status}.");
        return frame;
    }

    /// <summary>Finds one streamed SHOC/SHDR record by tag name and record index and reassembles it.</summary>
    private static byte[]? ReadStreamedResource(byte[] archive, string tag, int index)
    {
        uint tagValue = ChunkReader.TagValue(tag);
        uint shoc = ChunkReader.TagValue("SHOC");
        uint shdr = ChunkReader.TagValue("SHDR");
        for (int p = 24; p + 12 <= archive.Length; p += 4)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(p)) != tagValue ||
                BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(p - 24)) != shoc ||
                BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(p - 8)) != shdr ||
                BinaryPrimitives.ReadInt32LittleEndian(archive.AsSpan(p + 4)) != index)
                continue;
            int length = BinaryPrimitives.ReadInt32LittleEndian(archive.AsSpan(p + 8));
            byte[]? payload = MisFile.ReassembleStreamedPayload(archive, p - 24, length);
            if (payload != null) return payload;
        }
        return null;
    }

    /// <summary>
    /// Production menu-frame raster: fills the frame with the flat fill, then draws the composed
    /// backdrop picture over it (two 160x240 sprites doubled to the 640x480 window; the PS1 GPU
    /// shows the 160x240 halves at 2x). <paramref name="backdrop"/> null leaves the flat fill.
    /// </summary>
    public static void RenderMenuFrame(byte[] rgb, FrontEndBackdrop? backdrop)
    {
        if (rgb.Length < DisplayWidth * DisplayHeight * 3)
            throw new ArgumentException("The frame buffer must hold 640x480 RGB.", nameof(rgb));
        byte fillR = (byte)((FlatFill >> 16) & 0xFF), fillG = (byte)((FlatFill >> 8) & 0xFF), fillB = (byte)(FlatFill & 0xFF);
        for (int i = 0; i < DisplayWidth * DisplayHeight; i++)
        {
            rgb[i * 3] = fillR;
            rgb[i * 3 + 1] = fillG;
            rgb[i * 3 + 2] = fillB;
        }
        if (backdrop != null) backdrop.Draw(rgb);
    }

    /// <summary>
    /// gComposeScreenSlices.c:120-167: two 160x240 textured sprites at (0, 0) and (0xA0, 0), each
    /// modulated by the grey colour <see cref="_dim"/> (0x60 for the main menu). Texels expand
    /// from 5 to 8 bits by bit replication and are scaled by colour/0x80.
    /// </summary>
    private void Draw(byte[] rgb)
    {
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                ushort texel = _screen[y * Width + x];
                int r5 = texel & 0x1F, g5 = (texel >> 5) & 0x1F, b5 = (texel >> 10) & 0x1F;
                byte r = Modulate((r5 << 3) | (r5 >> 2));
                byte g = Modulate((g5 << 3) | (g5 >> 2));
                byte b = Modulate((b5 << 3) | (b5 >> 2));
                for (int dy = 0; dy < 2; dy++)
                {
                    int o = ((y * 2 + dy) * DisplayWidth + x * 2) * 3;
                    rgb[o] = r; rgb[o + 1] = g; rgb[o + 2] = b;
                    rgb[o + 3] = r; rgb[o + 4] = g; rgb[o + 5] = b;
                }
            }
        }
    }

    private byte Modulate(int component) => (byte)Math.Min(255, (component * _dim) >> 7);
}
