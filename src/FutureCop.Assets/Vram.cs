using System.Buffers.Binary;

namespace FutureCop.Assets;

/// <summary>
/// Software model of the PS1 1024x512 16-bit VRAM used for texture pages and CLUT palettes.
/// </summary>
public sealed class Vram
{
    public const int Width = 1024;
    public const int Height = 512;

    private readonly ushort[] _cells = new ushort[Width * Height];

    /// <summary>Changes after a successful upload so texture consumers can invalidate their caches.</summary>
    public long Revision { get; private set; }

    /// <summary>Copies the cells for a consumer that must outlive access to the source.</summary>
    public Vram Copy()
    {
        var copy = new Vram();
        CopyTo(copy);
        return copy;
    }

    /// <summary>Copies the cells and revision to an existing snapshot buffer.</summary>
    public void CopyTo(Vram destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        _cells.CopyTo(destination._cells, 0);
        destination.Revision = Revision;
    }

    /// <summary>Backing 1024x512 VRAM cells for callers that hoist page/CLUT decoding out of pixel loops.</summary>
    public ReadOnlySpan<ushort> Cells => _cells;

    /// <summary>Reads a 16-bit little-endian cell at VRAM coordinates (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public ushort ReadCell(int x, int y)
    {
        if ((uint)x >= Width || (uint)y >= Height)
            throw new ArgumentOutOfRangeException(nameof(x), $"VRAM coordinate ({x}, {y}) out of range.");
        return _cells[y * Width + x];
    }

    /// <summary>
    /// Uploads a rectangle of 16-bit little-endian halfwords into VRAM at
    /// (<paramref name="x"/>, <paramref name="y"/>) with dimensions <paramref name="w"/> x <paramref name="h"/>.
    /// </summary>
    public void LoadRect(int x, int y, int w, int h, ReadOnlySpan<byte> source)
    {
        if (x < 0 || y < 0 || w < 0 || h < 0 || x + w > Width || y + h > Height)
            throw new ArgumentOutOfRangeException(nameof(x), $"VRAM rect ({x}, {y}, {w}, {h}) out of range.");
        int requiredBytes = w * h * 2;
        if (source.Length < requiredBytes)
            throw new ArgumentException($"Source span too small: {source.Length} < {requiredBytes}.", nameof(source));

        int srcOffset = 0;
        for (int row = 0; row < h; row++)
        {
            int dstRow = (y + row) * Width + x;
            for (int col = 0; col < w; col++)
            {
                _cells[dstRow + col] = BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(srcOffset, 2));
                srcOffset += 2;
            }
        }
        if (requiredBytes > 0) Revision++;
    }

    /// <summary>Decodes a packed PS1 texture page word into VRAM base coordinates and bit-depth code.</summary>
    public static (int PageX, int PageY, int DepthBits) DecodeTpage(ushort tpage)
    {
        int pageX = (tpage & 0x0F) * 64;
        int pageY = ((tpage >> 4) & 1) * 256;
        int depthBits = (tpage >> 7) & 3;
        return (pageX, pageY, depthBits);
    }

    /// <summary>Decodes a packed PS1 CLUT word into VRAM palette coordinates.</summary>
    public static (int ClutX, int ClutY) DecodeClut(ushort clut)
    {
        int clutX = (clut & 0x3F) * 16;
        int clutY = (clut >> 6) & 0x1FF;
        return (clutX, clutY);
    }

    /// <summary>
    /// Samples a raw 16-bit ABGR1555 texel from VRAM using packed <paramref name="tpage"/> and
    /// <paramref name="clut"/> words at page-local coordinates (<paramref name="u"/>, <paramref name="v"/>).
    /// </summary>
    /// <remarks>
    /// Texel and CLUT fetches wrap at the VRAM edges (x modulo 1024, y modulo 512) like the PS1 GPU's
    /// VRAM addressing, so a page in the last columns (for example tpage x = 960) samples column 0
    /// past x = 1023 instead of faulting. Retail-drawn texels never reach the edge; the GPU texture
    /// cache decodes whole 256x256 pages and therefore does.
    /// </remarks>
    public ushort SampleRaw(ushort tpage, ushort clut, int u, int v) => Sampler(tpage, clut).Sample(u, v);

    /// <summary>
    /// <see cref="SampleRaw"/> with the tpage and CLUT words decoded once, for callers that read many
    /// texels of one sprite.
    /// </summary>
    public TexelSampler Sampler(ushort tpage, ushort clut) => new(this, tpage, clut);

    /// <summary>The texel lookup of <see cref="SampleRaw"/> for one fixed tpage/CLUT pair.</summary>
    public readonly struct TexelSampler
    {
        private readonly Vram _vram;
        private readonly int _pageX, _pageY, _depthBits, _clutX, _clutY;

        internal TexelSampler(Vram vram, ushort tpage, ushort clut)
        {
            _vram = vram;
            (_pageX, _pageY, _depthBits) = DecodeTpage(tpage);
            (_clutX, _clutY) = DecodeClut(clut);
        }

        public ushort Sample(int u, int v)
        {
            int tx = u & 0xFF;
            int ty = v & 0xFF;

            switch (_depthBits)
            {
                case 0: // 4-bit CLUT
                {
                    ushort cell = _vram.ReadWrapped(_pageX + (tx >> 2), _pageY + ty);
                    int index = (cell >> ((tx & 3) * 4)) & 0x0F;
                    return _vram.ReadWrapped(_clutX + index, _clutY);
                }
                case 1: // 8-bit CLUT
                {
                    ushort cell = _vram.ReadWrapped(_pageX + (tx >> 1), _pageY + ty);
                    int index = (cell >> ((tx & 1) * 8)) & 0xFF;
                    return _vram.ReadWrapped(_clutX + index, _clutY);
                }
                default: // 15-bit direct (2 or 3)
                    return _vram.ReadWrapped(_pageX + tx, _pageY + ty);
            }
        }
    }

    internal ushort ReadWrapped(int x, int y) => _cells[(y & (Height - 1)) * Width + (x & (Width - 1))];

    /// <summary>Expands a 16-bit PS1 ABGR1555 colour to 8-bit RGB plus transparency flag (0x0000 = transparent).</summary>
    public static (byte R, byte G, byte B, bool Transparent) Abgr1555ToRgb(ushort raw)
    {
        if (raw == 0)
            return (0, 0, 0, true);
        int r5 = raw & 0x1F;
        int g5 = (raw >> 5) & 0x1F;
        int b5 = (raw >> 10) & 0x1F;
        return (
            (byte)((r5 << 3) | (r5 >> 2)),
            (byte)((g5 << 3) | (g5 >> 2)),
            (byte)((b5 << 3) | (b5 >> 2)),
            false);
    }

    /// <summary>Samples a texel and converts it to 8-bit RGB plus transparency flag.</summary>
    public (byte R, byte G, byte B, bool Transparent) SampleRgb(ushort tpage, ushort clut, int u, int v) =>
        Abgr1555ToRgb(SampleRaw(tpage, clut, u, v));
}
