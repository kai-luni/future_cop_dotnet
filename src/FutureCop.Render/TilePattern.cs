namespace FutureCop.Assets;

/// <summary>
/// Port of <c>gBuildTilePattern</c> (<c>func_800654F8</c>): builds the 256-byte terrain/minimap
/// shading ramp <c>D_800A2630</c> from an SLFX tile definition command word.
/// </summary>
public static class TilePattern
{
    /// <summary>
    /// <c>gBuildTilePattern</c> (<c>func_800654F8</c>): fills the 256-byte <paramref name="destination"/>
    /// table (<c>D_800A2630</c>) for command nibble 0 (animated 16x16 sine interference grid) or
    /// command nibble 1 (64x4 mirrored blend from <paramref name="source"/> <c>D_800A2730</c> and its
    /// <c>+0x100</c> plane). Unknown top nibbles leave <paramref name="destination"/> untouched.
    /// </summary>
    public static void BuildTilePattern(uint input, byte[] destination, byte[] source, int frameTime)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (destination.Length < 256)
            throw new ArgumentException("Destination buffer must be at least 256 bytes.", nameof(destination));

        switch (input >> 28)
        {
            case 0:
            {
                int n = (int)((input >> 16) & 15);
                int step = 0x100 << n;
                int y = step * 15;
                int mode = (int)((input >> 24) & 15);
                int shift = (int)(((input >> 20) & 15) + 8);
                int baseAngle = unchecked(frameTime * (int)(input & 255));
                int phase = (int)((input >> 8) & 255);
                int mask = (0x1000 << n) - 1;
                int outIdx = 0;

                while (y >= 0)
                {
                    int row = mode != 0 ? y : 0;
                    for (int x = step * 15; x >= 0; x -= step)
                    {
                        int a = (baseAngle + x + row) & mask;
                        int value = 0;
                        if (a < 0x1000)
                            value = RetailAngles.SineLookup(a) >> shift;
                        value += phase;
                        value = value < 0 ? 0 : (value > 255 ? 255 : value);
                        destination[outIdx++] = (byte)value;
                    }
                    y -= step;
                }
                break;
            }
            case 1:
            {
                ArgumentNullException.ThrowIfNull(source);
                if (source.Length < 0x200)
                    throw new ArgumentException("Source buffer must be at least 512 bytes for mode 1.", nameof(source));

                int baseVal = (int)((input >> 8) & 0xFF);
                int sh = (int)(input & 0xFF);
                baseVal <<= sh;

                int srcIdx = 0;
                int dstIdx = 0;
                for (int cnt = 0x40; cnt > 0; cnt--)
                {
                    int v0 = source[srcIdx];
                    int v1 = source[srcIdx + 1];
                    int v2 = source[srcIdx + 2];
                    int p0 = source[srcIdx + 0x100];
                    int v3 = source[srcIdx + 3];
                    int p1 = source[srcIdx + 0x101];
                    int p2 = source[srcIdx + 0x102];
                    int p3 = source[srcIdx + 0x103];

                    if (p0 < v0) v0 = p0 * 2 - v0;
                    if (p1 < v1) v1 = p1 * 2 - v1;
                    if (p2 < v2) v2 = p2 * 2 - v2;
                    if (p3 < v3) v3 = p3 * 2 - v3;

                    destination[dstIdx] = (byte)((baseVal + v0) >> sh);
                    destination[dstIdx + 1] = (byte)((baseVal + v1) >> sh);
                    destination[dstIdx + 2] = (byte)((baseVal + v2) >> sh);
                    destination[dstIdx + 3] = (byte)((baseVal + v3) >> sh);

                    srcIdx += 4;
                    dstIdx += 4;
                }
                break;
            }
        }
    }
}
