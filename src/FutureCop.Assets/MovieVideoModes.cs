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
