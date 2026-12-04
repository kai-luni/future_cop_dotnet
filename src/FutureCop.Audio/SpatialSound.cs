namespace FutureCop.Assets;

/// <summary>
/// Positional world-sound math of the retail PS1 platform sound path:
/// gApproximateLength2 (func_8001A074), gRotateVector2Q16 (func_8001A578) over gSinCos
/// (func_8001846C, <see cref="RetailAngles.SinCos"/>), gComputeSpatialSoundAttenuation
/// (func_800458E8, single-listener case 1 with the stereo pan flag set) and
/// gComputeSpatialSoundPan (func_800460D4, single-listener branch).
/// </summary>
public static class SpatialSound
{
    /// <summary>2D XZ distances above this are rejected as inaudible (func_800458E8.c:107,133).</summary>
    public const int MaxAudibleDistance = 0x1FFFF;
    /// <summary>Linear attenuation spans this many world units (RAW macro, func_800458E8.c:30).</summary>
    public const int AttenuationFullRange = 0x20000;
    /// <summary>Center pan (func_800458E8.c:91,103; gComputeSpatialSoundPan.c:38,42).</summary>
    public const int CenterPan = 0x40;
    /// <summary>Maximum pan value (gComputeSpatialSoundPan.c:38).</summary>
    public const int MaxPan = 0x7F;

    /// <summary>func_8001A074 gApproximateLength2: two-piece linear 2D length approximation.</summary>
    public static int ApproxLength2(int a, int b)
    {
        unchecked
        {
            if (a < 0) a = -a;
            if (b < 0) b = -b;
            if (a < b) (a, b) = (b, a);
            int sum = a + b;
            if ((a >> 1) < b)
            {
                sum = (sum << 6) + (sum << 3) + (sum << 1) + a + (b << 5);
                b = a - b;
                a = sum >> 7;
            }
            return a + (b >> 2) - (b >> 6);
        }
    }

    /// <summary>16.16 signed fixed-point multiply, the FMUL of func_8001A578.c.</summary>
    public static int Fmul(int a, int b) => unchecked((int)(((long)a * b) >> 16));

    /// <summary>
    /// func_8001A578 gRotateVector2Q16: rotates the 16.16 pair in place by a 4096-step angle,
    /// x' = x*cos - y*sin, y' = x*sin + y*cos.
    /// </summary>
    public static void RotateVector2Q16(int angle, ref int x, ref int y)
    {
        var (sin, cos) = RetailAngles.SinCos(angle);
        int px = x;
        x = Fmul(cos, px) - Fmul(sin, y);
        y = Fmul(sin, px) + Fmul(cos, y);
    }

    /// <summary>One computed spatial mix: func_800458E8's Mix458 for the single-listener case.</summary>
    /// <param name="Audible">False when the source is beyond <see cref="MaxAudibleDistance"/>.</param>
    /// <param name="Volume">Distance-attenuated master volume (s8 like mix-&gt;volume).</param>
    /// <param name="Pan">Center pan; only meaningful when <paramref name="PanFromListener"/> is false.</param>
    /// <param name="PanFromListener">True when the stereo pan flag cleared the pan for
    /// <see cref="ComputePan"/> (gSoundModeFlag != 0 branch of func_800458E8.c:121-127).</param>
    /// <param name="Dx">Listener-relative source delta X (mix-&gt;dx0).</param>
    /// <param name="Dz">Listener-relative source delta Z (mix-&gt;dz0).</param>
    public readonly record struct SpatialMix(
        bool Audible, int Volume, int Pan, bool PanFromListener, int Dx, int Dz);

    /// <summary>
    /// func_800458E8 gComputeSpatialSoundAttenuation, case gSoundSpatialMode == 1 with the stereo
    /// pan flag (D_8009F730) set: a (0, 0) source is non-positional (full volume, center pan,
    /// func_800458E8.c:88-101), otherwise the 2D XZ distance to the listener gates audibility and
    /// attenuates linearly over <see cref="AttenuationFullRange"/> world units.
    /// </summary>
    public static SpatialMix ComputeAttenuation(int sourceX, int sourceZ, int listenerX, int listenerZ,
        int masterVolume)
    {
        if (sourceX == 0 && sourceZ == 0)
            return new SpatialMix(true, masterVolume, CenterPan, false, 0, 0);

        int dx = sourceX - listenerX;
        int dz = sourceZ - listenerZ;
        int d0 = ApproxLength2(dx, dz);
        if (d0 > MaxAudibleDistance)
            return new SpatialMix(false, 0, CenterPan, false, dx, dz);

        // func_800458E8.c:112-120: scaled = (d0 * bound) >> 17 in 32-bit wraparound, then the
        // overflow-safe amount check; value starts at the low byte of the master volume.
        int bound = masterVolume;
        int scaled = unchecked((d0 * bound) >> 17);
        int amount = bound - scaled;
        int value;
        if (amount >= 0)
        {
            value = bound & 0xFF;
            if (!(bound < amount)) value -= scaled;
        }
        else
        {
            value = 0;
        }
        // Stereo pan enabled: mix-&gt;flag = 0, so the pan comes from ComputePan, not from here.
        return new SpatialMix(true, (sbyte)value, CenterPan, true, dx, dz);
    }

    /// <summary>
    /// func_800460D4 gComputeSpatialSoundPan, single-listener branch: rotates the listener-relative
    /// delta by the listener yaw and clamps (x &gt;&gt; 10) + 0x40 into [0, 0x7F].
    /// </summary>
    public static int ComputePan(int dx, int dz, int listenerAngle)
    {
        RotateVector2Q16(listenerAngle, ref dx, ref dz);
        return Math.Clamp((dx >> 10) + CenterPan, 0, MaxPan);
    }
}
