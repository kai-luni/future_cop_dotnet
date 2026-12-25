namespace FutureCop.Assets;

/// <summary>
/// Framebuffer bridge for gPlayVideoFile's 0x24 conversion path. The host owns the actual display
/// pages: CaptureSelectedRgb555 reads the selected 320x256 page; PresentPreparedRgb888 presents
/// and copies the converted page to both movie buffers (gPlayVideoFile.c:203-225). After playback,
/// CaptureActiveRgb888 reads the page selected by gGetMovieActiveBufferIndex, and RestoreRgb555
/// displays and copies the result to both pages (gPlayVideoFile.c:252-258,282-308).
/// RGB888 is tightly packed R,G,B in row-major order, RGB555 uses R in bits 0-4.
/// </summary>
public interface IMovieVideoSurface
{
    ushort[] CaptureSelectedRgb555();
    void PresentPreparedRgb888(byte[] pixels);
    byte[] CaptureActiveRgb888();
    void RestoreRgb555(ushort[] pixels);
}

/// <summary>Conversions surrounding the movie demux (gPlayVideoFile.c:156-227,245-309).</summary>
public static class MovieVideoModes
{
    public const int Width = 0x140, Height = 0x100;
    private const int Pixels = Width * Height;

    /// <summary>Expand 320x256 RGB555 and optionally clear the central movie area.</summary>
    public static byte[] Prepare(ushort[] rgb555, int displayMode)
    {
        ArgumentNullException.ThrowIfNull(rgb555);
        if (rgb555.Length != Pixels) throw new ArgumentException("Expected a 320x256 RGB555 surface.", nameof(rgb555));
        var rgb888 = new byte[Pixels * 3];
        // gPlayVideoFile.c:181-202: unsigned x-0x20, rows 0x31..0xC0 inclusive.
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            if ((displayMode & 2) != 0 && (uint)(x - 0x20) < 0x100 && y >= 0x31 && y < 0xc1) continue;
            int c = rgb555[y * Width + x];
            int r = c & 31, g = (c >> 5) & 31, b = (c >> 10) & 31;
            int p = (y * Width + x) * 3;
            rgb888[p] = (byte)((r << 3) | (r >> 2));
            rgb888[p + 1] = (byte)((g << 3) | (g >> 2));
            rgb888[p + 2] = (byte)((b << 3) | (b >> 2));
        }
        return rgb888;
    }

    /// <summary>Pack the active 320x256 RGB888 movie page back to RGB555.</summary>
    public static ushort[] ConvertBack(byte[] rgb888)
    {
        ArgumentNullException.ThrowIfNull(rgb888);
        if (rgb888.Length != Pixels * 3) throw new ArgumentException("Expected a 320x256 RGB888 surface.", nameof(rgb888));
        var rgb555 = new ushort[Pixels];
        // gPlayVideoFile.c:269-281: discard the low three bits of each channel and bit 15.
        for (int i = 0; i < Pixels; i++)
        {
            int p = i * 3;
            rgb555[i] = (ushort)((rgb888[p] >> 3) | ((rgb888[p + 1] >> 3) << 5) | ((rgb888[p + 2] >> 3) << 10));
        }
        return rgb555;
    }
}

/// <summary>
/// Host framebuffer page-conversion bridge implementing <see cref="IMovieVideoSurface"/> for
/// <c>gPlayVideoFile</c>'s 0x24 path (<c>gPlayVideoFile.c:156-227,245-309</c>). Owns the two
/// 320x256 RGB555 display pages (<c>gGetSelectedLayer.c:25</c>, <c>gSelectFadeLayer.c:50-63</c>)
/// and the two 320x256 RGB888 movie pages (<c>gMovieSliceContext->unk114</c>,
/// <c>gMoviePresentFrame.c:45-48</c>, <c>gResetMovieFrameBuffers.c:57</c>,
/// <c>gMovieSliceFeedRows.c:138</c>).
/// </summary>
public sealed class MovieVideoPageSurface : IMovieVideoSurface
{
    private const int Pixels = MovieVideoModes.Width * MovieVideoModes.Height;
    private const int Rgb888Bytes = Pixels * 3;

    private readonly ushort[][] _rgb555Pages = { new ushort[Pixels], new ushort[Pixels] };
    private readonly byte[][] _rgb888Pages = { new byte[Rgb888Bytes], new byte[Rgb888Bytes] };
    private readonly Action<byte[]>? _onPresentRgb888;
    private readonly Action<ushort[]>? _onRestoreRgb555;

    public MovieVideoPageSurface(Action<byte[]>? onPresentRgb888 = null, Action<ushort[]>? onRestoreRgb555 = null)
    {
        _onPresentRgb888 = onPresentRgb888;
        _onRestoreRgb555 = onRestoreRgb555;
    }

    /// <summary>gSelectedLayer (D_8009F224, gGetSelectedLayer.c:25): 0 or 1.</summary>
    public int SelectedLayer { get; private set; }

    /// <summary>gMovieSliceContext->unk114 (gGetMovieActiveBufferIndex.c:25): 0 or 1.</summary>
    public int ActiveMoviePage { get; private set; }

    /// <summary>True between <see cref="PresentPreparedRgb888"/> and <see cref="RestoreRgb555"/>.</summary>
    public bool IsConversionActive { get; private set; }

    /// <summary>Number of CaptureSelectedRgb555 calls (gPlayVideoFile.c:179-185).</summary>
    public int SelectedCaptures { get; private set; }

    /// <summary>Number of PresentPreparedRgb888 calls (gPlayVideoFile.c:203-226).</summary>
    public int PreparedPresents { get; private set; }

    /// <summary>Number of decoded movie frames composited onto the RGB888 movie pages.</summary>
    public int MovieFramePresents { get; private set; }

    /// <summary>Number of CaptureActiveRgb888 calls (gPlayVideoFile.c:252-270).</summary>
    public int ActiveCaptures { get; private set; }

    /// <summary>Number of RestoreRgb555 calls (gPlayVideoFile.c:282-308).</summary>
    public int Restores { get; private set; }

    /// <summary>The RGB555 display page read by gPlayVideoFile.c:164-171 (page 1 - SelectedLayer).</summary>
    public ReadOnlySpan<ushort> DisplayedRgb555Page => _rgb555Pages[1 - SelectedLayer];

    /// <summary>One of the two 320x256 RGB555 display pages (0: y=0, 1: y=0x100).</summary>
    public ReadOnlySpan<ushort> Rgb555Page(int page) => _rgb555Pages[page & 1];

    /// <summary>One of the two 320x256 RGB888 movie pages (0: y=0, 1: y=0x100).</summary>
    public ReadOnlySpan<byte> Rgb888Page(int page) => _rgb888Pages[page & 1];

    /// <summary>
    /// The last presented 320x256 RGB888 movie page (page 1 - ActiveMoviePage, which
    /// gPlayVideoFile.c:252-259 reads back as rectC after gMoviePresentFrame flips unk114).
    /// </summary>
    public ReadOnlySpan<byte> LastPresentedRgb888Page => _rgb888Pages[1 - ActiveMoviePage];

    /// <summary>Sets gSelectedLayer (D_8009F224, gSelectFadeLayer.c:50): 0 or 1.</summary>
    public void SetSelectedLayer(int layer) => SelectedLayer = layer & 1;

    /// <summary>
    /// Writes a 320x256 RGB555 frame into the currently displayed page (1 - SelectedLayer, read by
    /// gPlayVideoFile.c:164-171).
    /// </summary>
    public void WriteDisplayedRgb555(ReadOnlySpan<ushort> pixels)
    {
        if (pixels.Length != Pixels)
            throw new ArgumentException("Expected a 320x256 RGB555 surface.", nameof(pixels));
        pixels.CopyTo(_rgb555Pages[1 - SelectedLayer]);
    }

    /// <summary>
    /// Packs a host RGB24 menu frame (e.g. 640x480 at scale 2 from FrontEndBackdrop.RenderMenuFrame
    /// or 320x240 at scale 1) into the currently displayed 320x256 RGB555 page (1 - SelectedLayer).
    /// Rows outside the visible menu height are cleared to 0.
    /// </summary>
    public void CaptureFromRgb24(ReadOnlySpan<byte> rgb, int width, int height, int scale = 1)
    {
        if (scale <= 0) throw new ArgumentOutOfRangeException(nameof(scale));
        if (width < 0 || height < 0 || rgb.Length < width * height * 3)
            throw new ArgumentException("RGB buffer too small for dimensions.", nameof(rgb));
        ushort[] dst = _rgb555Pages[1 - SelectedLayer];
        Array.Clear(dst, 0, dst.Length);
        int copyW = Math.Min(MovieVideoModes.Width, width / scale);
        int copyH = Math.Min(MovieVideoModes.Height, height / scale);
        for (int y = 0; y < copyH; y++)
        {
            int sy = y * scale;
            int dstRow = y * MovieVideoModes.Width;
            for (int x = 0; x < copyW; x++)
            {
                int p = (sy * width + x * scale) * 3;
                dst[dstRow + x] = (ushort)((rgb[p] >> 3) | ((rgb[p + 1] >> 3) << 5) | ((rgb[p + 2] >> 3) << 10));
            }
        }
    }

    /// <inheritdoc />
    public ushort[] CaptureSelectedRgb555()
    {
        // gPlayVideoFile.c:163-171: page = gGetSelectedLayer(); rectA.y = (page == 0) ? 0x100 : 0.
        SelectedCaptures++;
        int sourcePage = SelectedLayer == 0 ? 1 : 0;
        var copy = new ushort[Pixels];
        Array.Copy(_rgb555Pages[sourcePage], copy, Pixels);
        return copy;
    }

    /// <inheritdoc />
    public void PresentPreparedRgb888(byte[] pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (pixels.Length != Rgb888Bytes)
            throw new ArgumentException("Expected a 320x256 RGB888 surface.", nameof(pixels));
        // gPlayVideoFile.c:164-171,203-226: write converted page to rectB (page), present via
        // gSetMovieSlicePage(page) + gMoviePresentFrame(), then gMoveImage copies page -> 1 - page
        // so both RGB888 movie pages hold the prepared surround before gResetMovieFrameBuffers(0, 1)
        // zeroes unk114 (:229, gResetMovieFrameBuffers.c:57).
        int page = SelectedLayer;
        Buffer.BlockCopy(pixels, 0, _rgb888Pages[page], 0, Rgb888Bytes);
        Buffer.BlockCopy(pixels, 0, _rgb888Pages[1 - page], 0, Rgb888Bytes);
        ActiveMoviePage = 0;
        IsConversionActive = true;
        PreparedPresents++;
        _onPresentRgb888?.Invoke(_rgb888Pages[page]);
    }

    /// <summary>
    /// Composites one decoded MDEC frame onto the current 320x256 RGB888 movie page at (x, y)
    /// (gMovieSliceFeedRows.c:138 targets page unk114), presents that page, and flips
    /// unk114 = 1 - unk114 (gMoviePresentFrame.c:45-48). Pixels outside the frame rectangle keep the
    /// prepared RGB888 menu surround.
    /// </summary>
    public void PresentMovieFrame(MdecFrame frame, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(frame);
        int drawPage = ActiveMoviePage;
        byte[] target = _rgb888Pages[drawPage];
        for (int sy = 0; sy < frame.Height; sy++)
        {
            int dy = y + sy;
            if ((uint)dy >= MovieVideoModes.Height) continue;
            int srcRow = sy * frame.Width;
            int dstRow = dy * MovieVideoModes.Width;
            for (int sx = 0; sx < frame.Width; sx++)
            {
                int dx = x + sx;
                if ((uint)dx >= MovieVideoModes.Width) continue;
                int argb = frame.Argb[srcRow + sx];
                int p = (dstRow + dx) * 3;
                target[p] = (byte)(argb >> 16);
                target[p + 1] = (byte)(argb >> 8);
                target[p + 2] = (byte)argb;
            }
        }
        MovieFramePresents++;
        ActiveMoviePage = 1 - drawPage;
        _onPresentRgb888?.Invoke(target);
    }

    /// <inheritdoc />
    public byte[] CaptureActiveRgb888()
    {
        // gPlayVideoFile.c:252-259: mode = gGetMovieActiveBufferIndex(); rectC.y = (mode == 0) ? 0x100 : 0.
        ActiveCaptures++;
        int sourcePage = ActiveMoviePage == 0 ? 1 : 0;
        var copy = new byte[Rgb888Bytes];
        Buffer.BlockCopy(_rgb888Pages[sourcePage], 0, copy, 0, Rgb888Bytes);
        return copy;
    }

    /// <inheritdoc />
    public void RestoreRgb555(ushort[] pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (pixels.Length != Pixels)
            throw new ArgumentException("Expected a 320x256 RGB555 surface.", nameof(pixels));
        // gPlayVideoFile.c:252-259,282-308: load converted RGB555 into rectD (page mode),
        // gSelectFadeLayer(mode, 0), gMoveImage duplicates page mode -> page 1 - mode,
        // gSelectFadeLayer(1 - mode, 0).
        int mode = ActiveMoviePage;
        Array.Copy(pixels, _rgb555Pages[mode], Pixels);
        Array.Copy(pixels, _rgb555Pages[1 - mode], Pixels);
        SelectedLayer = 1 - mode;
        IsConversionActive = false;
        Restores++;
        _onRestoreRgb555?.Invoke(_rgb555Pages[mode]);
    }

    /// <summary>Clears the active-conversion guard if playback ended abnormally before RestoreRgb555.</summary>
    internal void EndConversion() => IsConversionActive = false;
}
