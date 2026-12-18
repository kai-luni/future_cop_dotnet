using System.Buffers.Binary;

namespace FutureCop.Assets;

/// <summary>
/// Retail front-end menu background picture, read from the streamed <c>Cmdc</c> image blocks of
/// <c>CW/FE.MIS</c>. Port of <c>gComposeScreenSlices</c>
/// (<c>func_800826AC</c>, src/game/gpu-2d-hud/gComposeScreenSlices.c, asm/us/main.s:132425).
/// </summary>
/// <remarks>
/// Retail draw call: <c>gUpdateAndDrawFrontEndMenu</c> (<c>func_80078DD0</c>) calls the
/// three-load fragment <c>func_800826A0</c> at 0x80079CA8 (asm/us/main.s:122589); the fragment
/// loads <c>D_8009F874</c> (gOverlayDelay), <c>D_8009F875</c> (gMenuBackdropIndex) and falls
/// through into <c>func_800826AC</c> (asm/us/main.s:132416-132425). The active menu descriptor
/// supplies the backdrop index: <c>gActivateMenuPanel.c:82-85</c> (and <c>gPopMenuPanel.c:53-55</c>)
/// copy descriptor +3 into D_8009F875 and +4 into D_8009F876 (the upload flag).
/// <c>gSetupFrontEndMenus.c:156-247</c> configures the single-pass main menu (<c>D_800A3808</c>
/// <c>unk03 = 1</c>) and the two-pass screens (<c>unk03 = 2</c> 1P loadout, <c>3</c> 2P mission
/// select, <c>4</c> 2P loadout, <c>5</c> transition); <c>gInitMenuDescriptor.c:62</c> leaves
/// <c>unk04 = 0</c> for all of them.
/// <para>
/// <c>D_8009B32C</c> (<c>gComposeScreenSlices.c:8-9</c>, <c>asm/us/main.s:162124-162166</c>) holds
/// 14 entries of <c>{ u16 n; s8 a; s8 b; u32 t[2]; }</c>.
/// Single-pass entries (<c>a == 0</c>, <c>gComposeScreenSlices.c:74-76</c>) run pass 0 on
/// <c>idx</c> at VRAM <c>(0x140, 0)</c> and <c>(0x140, 0x100)</c>.
/// Two-pass entries (<c>a != 0</c>, <c>gComposeScreenSlices.c:71-73,94-117</c>,
/// <c>asm/us/main.s:132454-132559</c>) run pass 0 on descriptor 1 (blocks 3 and 4 at VRAM
/// <c>(0x140, 0)</c> and <c>(0x140, 0x100)</c>), then pass 1 on <c>idx</c> overlaying any non-zero
/// slot onto the same VRAM pages at <c>(0x140 + 0x20, 0x31)</c> (left half, <c>h[6]=0x20, h[8]=0x31</c>)
/// and <c>(0x140, 0x100 + 0x31)</c> (right half, <c>r[6]=0, h[9]=0x31</c>); each pass uploads only
/// when its available non-zero slot count equals <c>tab[e].n</c> (<c>gComposeScreenSlices.c:105</c>).
/// Both passes use <c>gScreenUploadFlag</c> (<c>gComposeScreenSlices.c:112</c>, mode 0 for all
/// two-pass screens), and the two 160x240 sprites at <c>(0, 0)</c> and <c>(0xA0, 0)</c> (tpages
/// <c>0x105</c>/<c>0x115</c>) always take their grey modulation (<c>0x60</c> if <c>b != 0</c>,
/// <c>0x80</c> otherwise) from the requested descriptor <c>idx</c> (<c>gComposeScreenSlices.c:120-157</c>).
/// </para>
/// <para>
/// Each <c>Cmdc</c> block is streamed in <c>FE.MIS</c> (e.g. CW/FE.MIS block 3 record tag
/// 0xFCE8 = 64744, block 4 record tag 0x13A9C = 80540); its payload is <c>func_800861E4</c>'s input:
/// u16 width (160 for base halves, 128 for two-pass insets), u16 height (256 for base halves, 144
/// for two-pass insets), then the block stream decoded by <c>gMovieDecodeVlcStream</c>
/// (<c>func_80089BBC</c>). Mode 0 calls <c>gMovieSetScaleMode(0)</c>
/// (<c>gDecodeMdecFrameToVram.c:142-148</c>, <c>gMovieSetScaleMode.c:34-37</c>: strip step 2,
/// scale 2) and <c>gMdecStartDecode</c> with value 2 (<c>gMdecStartDecode.c:30-45</c>), which sets
/// MDEC command bit 27 (15-bit output) and bit 25 (mask bit, 0x8000 on every texel;
/// asm/us/main.s:155996-156022).
/// </para>
/// </remarks>
public sealed class FrontEndBackdrop
{
    /// <summary>Retail front-end internal resolution (the sprites are 160x240 halves).</summary>
    public const int Width = 320, Height = 240;

    /// <summary>One half-screen VRAM texture page dimensions (tpages 0x105 and 0x115).</summary>
    public const int HalfWidth = 160, HalfVramHeight = 256;

    /// <summary>Retail VRAM origins for the two half-pages (<c>gComposeScreenSlices.c:112-113</c>).</summary>
    public const int VramBaseX = 0x140, RightHalfVramY = 0x100;

    /// <summary>Pass-1 inset offsets inside each half-page (<c>gComposeScreenSlices.c:73,99</c>).</summary>
    public const int OverlayLeftOffsetX = 0x20, OverlayRightOffsetX = 0, OverlayOffsetY = 0x31;

    /// <summary>Launcher window resolution (retail doubles the 320x240 frame).</summary>
    public const int DisplayWidth = 640, DisplayHeight = 480;

    /// <summary>The launcher's flat fill, used only when no backdrop archive is available.</summary>
    public const int FlatFill = 0x10182e;

    /// <summary>Backdrop descriptor of the main menu (<c>D_800A3808</c> +3 = 1), also pass 0 of two-pass layouts (<c>gComposeScreenSlices.c:73</c>).</summary>
    public const int MainMenuDescriptor = 1;

    /// <summary>Retail sprite modulation colours from <c>gDescriptorTable[idx].b</c> (<c>gComposeScreenSlices.c:120</c>).</summary>
    public const int DimModulation = 0x60, FullModulation = 0x80;

    /// <summary>One entry of the backdrop descriptor table <c>D_8009B32C</c> (asm/us/main.s:162124).</summary>
    public readonly record struct Descriptor(int Count, int TwoPass, int Dim, int FirstBlock, int SecondBlock);

    /// <summary>
    /// One <c>gDecodeMdecFrameToVram</c> upload scheduled by <c>gComposeScreenSlices</c>
    /// (<c>src/game/gpu-2d-hud/gComposeScreenSlices.c:110-114</c>).
    /// </summary>
    public readonly record struct SliceUpload(
        int Pass,
        int DescriptorIndex,
        int Half,
        int BlockId,
        int LocalX,
        int LocalY)
    {
        /// <summary>Retail VRAM destination X: <c>s[1] + 0x140</c> (<c>gComposeScreenSlices.c:112</c>).</summary>
        public int VramX => VramBaseX + LocalX;

        /// <summary>Retail VRAM destination Y: <c>half * 0x100 + s[3]</c> (<c>gComposeScreenSlices.c:112-113</c>).</summary>
        public int VramY => Half * RightHalfVramY + LocalY;

        /// <summary>Screen destination X after the two 160x240 sprites at (0,0) and (0xA0,0).</summary>
        public int ScreenX => Half * HalfWidth + LocalX;

        /// <summary>Screen destination Y (rows 0..239 are sampled by the 160x240 sprites).</summary>
        public int ScreenY => LocalY;
    }

    /// <summary>Decoded ARGB pixel rectangle for one <c>Cmdc</c> slice block.</summary>
    public readonly record struct SliceImage(int Width, int Height, int[] Argb);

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

    /// <summary>Sprite modulation colour from <c>gDescriptorTable[idx].b</c> (0x60 when dimmed, 0x80 otherwise).</summary>
    public int Modulation => _dim;

    /// <summary>Composed 320x240 VRAM texels (15-bit, mask bit 0x8000).</summary>
    public ReadOnlySpan<ushort> Screen => _screen;

    /// <summary>
    /// Builds the ordered list of VRAM slice uploads that <c>gComposeScreenSlices</c>
    /// (<c>src/game/gpu-2d-hud/gComposeScreenSlices.c:70-118</c>, <c>asm/us/main.s:132450-132559</c>)
    /// performs for <paramref name="descriptorIndex"/>.
    /// </summary>
    public static SliceUpload[] PlanSlices(int descriptorIndex, Func<int, bool>? hasBlock = null)
    {
        if ((uint)descriptorIndex >= (uint)Descriptors.Length)
            throw new InvalidDataException("Backdrop descriptor index out of range.");

        // gComposeScreenSlices.c:70-76 (asm/us/main.s:132450-132470):
        // Two-pass entries (a != 0) run pass 0 on descriptor 1 (h[0] = 1) at (0, 0), then pass 1 on
        // idx (h[5] = idx) at y = 0x31 with x = 0x20 for half 0 and x = 0 for half 1.
        // Single-pass entries (a == 0) run only pass 0 on idx at (0, 0).
        bool twoPass = Descriptors[descriptorIndex].TwoPass != 0;
        int passCount = twoPass ? 2 : 1;
        Span<int> passDescriptors = stackalloc int[2];
        if (twoPass)
        {
            passDescriptors[0] = MainMenuDescriptor;
            passDescriptors[1] = descriptorIndex;
        }
        else
        {
            passDescriptors[0] = descriptorIndex;
        }

        var uploads = new List<SliceUpload>(4);
        Span<int> xOff = stackalloc int[2];
        Span<int> yOff = stackalloc int[2];
        for (int pass = 0; pass < passCount; pass++)
        {
            int passDescriptorIndex = passDescriptors[pass];
            var entry = Descriptors[passDescriptorIndex];
            int count = 0;

            // gComposeScreenSlices.c:70,73,94-104 (asm/us/main.s:132488-132516):
            // Each pass scans slots j = 0..1; non-zero published slots increment n and keep their
            // per-pass x offset (pass 0: 0; pass 1: 0x20 for j=0, 0 for j=1); zero/missing slots
            // record -1 and are skipped.
            yOff[0] = pass == 1 ? OverlayOffsetY : 0;
            yOff[1] = pass == 1 ? OverlayOffsetY : 0;
            for (int half = 0; half < 2; half++)
            {
                int blockId = half == 0 ? entry.FirstBlock : entry.SecondBlock;
                if (blockId != 0 && (hasBlock == null || hasBlock(blockId)))
                {
                    count++;
                    xOff[half] = pass == 1 ? (half == 0 ? OverlayLeftOffsetX : OverlayRightOffsetX) : 0;
                }
                else
                {
                    xOff[half] = -1;
                }
            }

            // gComposeScreenSlices.c:105-115 (asm/us/main.s:132521-132555):
            // A pass only uploads when its available slot count matches tab[e].n.
            if (count != entry.Count)
                continue;

            for (int half = 0; half < 2; half++)
            {
                if (xOff[half] == -1)
                    continue;
                int blockId = half == 0 ? entry.FirstBlock : entry.SecondBlock;
                uploads.Add(new SliceUpload(pass, passDescriptorIndex, half, blockId, xOff[half], yOff[half]));
            }
        }
        return uploads.ToArray();
    }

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
        var table = WveVlcTable.BuildDefault();
        return Compose(descriptorIndex, blockId =>
        {
            var picture = DecodeBlock(archive, blockId, table);
            return new SliceImage(picture.Width, picture.Height, picture.Argb);
        });
    }

    /// <summary>
    /// Composes a backdrop from already-decoded slice images in the retail order of
    /// <c>gComposeScreenSlices</c> (<c>src/game/gpu-2d-hud/gComposeScreenSlices.c:70-120</c>).
    /// </summary>
    public static FrontEndBackdrop Compose(int descriptorIndex, Func<int, SliceImage> loadBlock)
    {
        ArgumentNullException.ThrowIfNull(loadBlock);
        var uploads = PlanSlices(descriptorIndex);
        if (uploads.Length == 0)
            throw new InvalidDataException("Backdrop descriptor produced no slice uploads.");

        var descriptor = Descriptors[descriptorIndex];
        var screen = new ushort[Width * Height];
        foreach (var upload in uploads)
        {
            // gComposeScreenSlices.c:110-114: each scheduled block is uploaded to VRAM
            // (upload.VramX, upload.VramY); pass 0 fills the 160x256 half-pages and pass 1
            // overwrites the inset region inside the same half-pages.
            var picture = loadBlock(upload.BlockId);
            if (picture.Width <= 0 || picture.Height <= 0 ||
                picture.Argb == null || picture.Argb.Length < picture.Width * picture.Height ||
                upload.LocalX < 0 || upload.LocalY < 0 ||
                upload.LocalX + picture.Width > HalfWidth ||
                upload.LocalY + picture.Height > HalfVramHeight)
            {
                throw new InvalidDataException(
                    $"Backdrop block {upload.BlockId} ({picture.Width}x{picture.Height}) at half {upload.Half} ({upload.LocalX},{upload.LocalY}) is outside the 160x256 VRAM half-page.");
            }
            if (upload.Pass == 0 && (picture.Width != HalfWidth || picture.Height != HalfVramHeight))
            {
                throw new InvalidDataException(
                    $"Backdrop block {upload.BlockId} is {picture.Width}x{picture.Height}, expected {HalfWidth}x{HalfVramHeight}.");
            }
            BlitSlice(screen, picture, upload);
        }

        // gComposeScreenSlices.c:120 (asm/us/main.s:132561-132573):
        // gDescriptorTable[gOverlayDelay].b ? 0x60 : 0x80 — uses the requested descriptor's Dim
        // flag, even when pass 0 drew descriptor 1.
        return new FrontEndBackdrop(screen, descriptor.Dim != 0 ? DimModulation : FullModulation, descriptorIndex);
    }

    private static void BlitSlice(ushort[] screen, SliceImage picture, SliceUpload upload)
    {
        int screenX0 = upload.ScreenX;
        int screenY0 = upload.ScreenY;
        // gComposeScreenSlices.c:125-157: the two 160x240 sprites sample rows 0..239 of each half-page.
        int copyHeight = Math.Min(picture.Height, Height - screenY0);
        int copyWidth = Math.Min(picture.Width, HalfWidth - upload.LocalX);
        for (int py = 0; py < copyHeight; py++)
        {
            int srcRow = py * picture.Width;
            int dstRow = (screenY0 + py) * Width + screenX0;
            for (int px = 0; px < copyWidth; px++)
            {
                int argb = picture.Argb[srcRow + px];
                int r = (argb >> 16) & 0xFF, g = (argb >> 8) & 0xFF, b = argb & 0xFF;
                // Mode 0 (gMdecStartDecode bit 27 set, bit 25 set): 15-bit output with the mask bit.
                screen[dstRow + px] = (ushort)(0x8000 | ((b >> 3) << 10) | ((g >> 3) << 5) | (r >> 3));
            }
        }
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
