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

    /// <summary>
    /// <c>gStepMapTileAnimations</c> (<c>func_80063568</c>): steps the <c>D_8009FA04</c>
    /// <see cref="ScTaMapTileAnimationList"/> entry list and then ticks the <c>D_800A2730</c>
    /// mode-1 counter table.
    /// </summary>
    public static void StepMapTileAnimations(
        ScTaMapTileAnimationList? animations,
        byte[] state,
        int dt,
        Func<uint> nextRandom)
    {
        ArgumentNullException.ThrowIfNull(nextRandom);
        animations?.Step(dt, nextRandom);
        StepMapTileAnimations(state, dt, nextRandom);
    }

    /// <summary>
    /// The counter half of <c>gStepMapTileAnimations</c> (<c>func_80063568</c>): one frame of the
    /// mode-1 source table <c>D_800A2730</c>. While the SLFX flag <paramref name="state"/>[0x201]
    /// (<c>D_800A2931</c>) is zero the table is left alone. Otherwise the frame delta plus the
    /// stored byte [0x200] is divided by four, truncating toward zero, into the step; the step is
    /// subtracted from the 256 counters [0..0xFF] in order, and each one that went negative draws
    /// <c>func_80019668() &amp; 0x3F</c>, stores <c>that + 0x40</c> in the reload plane
    /// [0x100..0x1FF] and continues from twice that value. Byte [0x200] then keeps the low two bits
    /// of the step itself, which is what the retail code writes (800638AC-800638C8), not the
    /// remainder of the sum. Use the <see cref="StepMapTileAnimations(ScTaMapTileAnimationList?, byte[], int, Func{uint})"/>
    /// overload to step the <c>D_8009FA04</c> <c>ScTA</c> entry-list half alongside this counter loop.
    /// </summary>
    /// <param name="state">The 0x202-byte table: counters, reload values, remainder byte, SLFX flag.</param>
    /// <param name="dt">The frame delta in retail clock ticks (<c>gFrameDelta</c>).</param>
    /// <param name="nextRandom"><c>func_80019668</c>.</param>
    public static void StepMapTileAnimations(byte[] state, int dt, Func<uint> nextRandom)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(nextRandom);
        if (state.Length < 0x202)
            throw new ArgumentException("State buffer must be at least 0x202 bytes.", nameof(state));
        if (state[0x201] == 0) return;

        int sum = dt + state[0x200];
        int step = (sum >= 0 ? sum : sum + 3) >> 2;
        state[0x200] = (byte)(step & 3);
        for (int i = 0; i < 0x100; i++)
        {
            int value = state[i] - step;
            if (value < 0)
            {
                int reload = (int)(nextRandom() & 0x3F) + 0x40;
                state[i + 0x100] = (byte)reload;
                value = reload << 1;
            }
            state[i] = (byte)value;
        }
    }
}
