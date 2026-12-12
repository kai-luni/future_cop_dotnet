namespace FutureCop.Assets;

/// <summary>
/// Positional world-sound math of the retail PS1 platform sound path:
/// gApproximateLength2 (func_8001A074), gRotateVector2Q16 (func_8001A578) over gSinCos
/// (func_8001846C, <see cref="RetailAngles.SinCos"/>), gComputeSpatialSoundAttenuation
/// (func_800458E8, single-listener case 1 and the two-listener case 2 of the split frame, both
/// with the stereo pan flag set) and
/// gComputeSpatialSoundPan (func_800460D4, single- and two-listener branches).
/// </summary>
public static class SpatialSound
{
    /// <summary>2D XZ distances above this are rejected as inaudible (func_800458E8.c:107,133).</summary>
    public const int MaxAudibleDistance = 0x1FFFF;
    /// <summary>Linear attenuation spans this many world units (RAW macro, func_800458E8.c:30).</summary>
    public const int AttenuationFullRange = 0x20000;
    /// <summary>Center pan (func_800458E8.c:91,103; gComputeSpatialSoundPan.c:50).</summary>
    public const int CenterPan = 0x40;
    /// <summary>Per-listener center pan in two-listener mode (gComputeSpatialSoundPan.c:46-47).</summary>
    public const int SplitHalfCenterPan = 0x20;
    /// <summary>Per-listener maximum pan in two-listener mode (gComputeSpatialSoundPan.c:46-47).</summary>
    public const int SplitHalfMaxPan = 0x40;
    /// <summary>Maximum pan value (gComputeSpatialSoundPan.c:48,50).</summary>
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

    /// <summary>One computed spatial mix: func_800458E8's Mix458 for single- and two-listener frames.</summary>
    /// <param name="Audible">False when the source is beyond <see cref="MaxAudibleDistance"/>.</param>
    /// <param name="Volume">Distance-attenuated master volume (s8 like mix-&gt;volume).</param>
    /// <param name="Pan">Center pan before <see cref="ComputePan(SpatialMix, int, int?, int)"/>, or the resolved pan.</param>
    /// <param name="PanFromListener">True when the stereo pan flag cleared the mix flag (mix[2] == 0) for
    /// <see cref="ComputePan(SpatialMix, int, int?, int)"/> (gSoundModeFlag != 0 branch of func_800458E8.c:117-122,154-159).</param>
    /// <param name="Dx">Listener-0 relative source delta X (mix-&gt;dx0).</param>
    /// <param name="Dz">Listener-0 relative source delta Z (mix-&gt;dz0).</param>
    /// <param name="Dx1">Listener-1 relative source delta X (mix-&gt;dx1).</param>
    /// <param name="Dz1">Listener-1 relative source delta Z (mix-&gt;dz1).</param>
    public readonly record struct SpatialMix(
        bool Audible, int Volume, int Pan, bool PanFromListener, int Dx, int Dz, int Dx1 = 0, int Dz1 = 0);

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
    /// func_800458E8 gComputeSpatialSoundAttenuation, case gSoundSpatialMode == 2 (the split
    /// frame, gComputeSpatialSoundAttenuation.c:125-161): the source is measured against both live
    /// listener records (D_800A1920[0]/[1], gRunGameFrameLoop.c:143-168) and is rejected only when
    /// both distances exceed <see cref="MaxAudibleDistance"/> (func_800458E8.c:146). Both relative
    /// vectors (<see cref="SpatialMix.Dx"/>/<see cref="SpatialMix.Dz"/> and
    /// <see cref="SpatialMix.Dx1"/>/<see cref="SpatialMix.Dz1"/>) are retained so
    /// <see cref="ComputeSplitPan"/> pans from both views; the mix takes the greater of the two
    /// attenuated volumes (func_800458E8.c:153). The 2P non-positional origin mix of the same C
    /// branch (func_800458E8.c:88-101) is <see cref="ComputeOrigin"/> (todo 220).
    /// </summary>
    public static SpatialMix ComputeAttenuation(int sourceX, int sourceZ, int listenerX, int listenerZ,
        int secondListenerX, int secondListenerZ, int masterVolume)
    {
        if (sourceX == 0 && sourceZ == 0)
            return new SpatialMix(true, masterVolume, CenterPan, false, 0, 0);

        int dx = sourceX - listenerX;
        int dz = sourceZ - listenerZ;
        int dx1 = sourceX - secondListenerX;
        int dz1 = sourceZ - secondListenerZ;
        int d0 = ApproxLength2(dx, dz);
        int d1 = ApproxLength2(dx1, dz1);
        if (d0 > MaxAudibleDistance && d1 > MaxAudibleDistance)
            return new SpatialMix(false, 0, CenterPan, false, dx, dz, dx1, dz1);

        int value0 = Attenuate(d0, masterVolume);
        int value1 = Attenuate(d1, masterVolume);
        // func_800458E8.c:153: volume = value1 - (((value1 - value0) >> 31) & (value1 - value0)),
        // the mask picking the greater attenuated volume of the two listener records.
        int difference = value1 - value0;
        int volume = value1 - ((difference >> 31) & difference);
        // Stereo pan enabled: mix->flag = 0, so func_800460D4 computes the split pan from both views.
        return new SpatialMix(true, (sbyte)volume, CenterPan, true, dx, dz, dx1, dz1);
    }

    /// <summary>
    /// func_800458E8 gComputeSpatialSoundAttenuation, (0, 0) non-positional origin branch
    /// (gComputeSpatialSoundAttenuation.c:88-101): full master volume, the mix flag set so
    /// gComputeSpatialSoundPan (gComputeSpatialSoundPan.c:40-55) never recomputes the pan, and the
    /// pan taken from the owner entity's signed data +0xC1 mode byte when the frame has two
    /// listeners (D_8009F734 == 2) and the stereo pan flag is set (D_8009F730 != 0): mode 0 is hard
    /// left, mode 1 is hard right, every other mode stays centred. An ownerless call (arg3 == 0,
    /// gPlayPositionalSoundEffect.c:39) is always centred.
    /// (origin pan of owner-carrying cues other than death/gauge: todo 225)
    /// </summary>
    /// <param name="masterVolume">D_8009F330 gMusicVolume, written to mix-&gt;volume.</param>
    /// <param name="ownerMode">The owner entity's data +0xC1 byte (PlayerUnit.SlotC1 of the
    /// emitting player), or null when the effect carries no owner.</param>
    /// <param name="spatialMode">D_8009F734 gSoundSpatialMode.</param>
    /// <param name="stereoSoundMode">D_8009F730 gSoundModeFlag.</param>
    public static SpatialMix ComputeOrigin(int masterVolume, sbyte? ownerMode, int spatialMode,
        bool stereoSoundMode)
    {
        int pan = CenterPan;
        if (spatialMode == 2 && stereoSoundMode && ownerMode is sbyte mode)
        {
            pan = mode switch
            {
                0 => 0,
                1 => MaxPan,
                _ => CenterPan,
            };
        }
        return new SpatialMix(true, masterVolume, pan, false, 0, 0);
    }

    /// <summary>
    /// ATTEN_SC of the func_800458E8 macros (func_800458E8.c:20-25): RAW is the linear fall of
    /// the master volume across <see cref="AttenuationFullRange"/> world units in 32-bit
    /// wraparound, floored at 0 and saturated to the master volume when the subtraction overflows
    /// (OVER_SC). Only the case-2 branch of the C uses this formula; case 1 keeps its own form.
    /// </summary>
    private static int Attenuate(int distance, int masterVolume)
    {
        unchecked
        {
            if (distance < 0) return masterVolume;                          // RAW: d < 0
            int span = distance <= AttenuationFullRange ? distance : AttenuationFullRange;
            int scaled = (span * masterVolume) >> 17;
            if (masterVolume < masterVolume - scaled) return masterVolume;   // OVER_SC
            int raw = masterVolume - scaled;                                // RAW
            return raw < 0 ? 0 : raw;                                       // ATTEN_SC
        }
    }

    private static int SinglePanFromRotatedX(int rotatedX) =>
        Math.Clamp((rotatedX >> 10) + CenterPan, 0, MaxPan);

    private static int SplitHalfPanFromRotatedX(int rotatedX) =>
        Math.Clamp((rotatedX >> 11) + SplitHalfCenterPan, 0, SplitHalfMaxPan);

    /// <summary>
    /// func_800460D4 gComputeSpatialSoundPan, single-listener branch (gComputeSpatialSoundPan.c:50-51):
    /// rotates the listener-relative delta by the listener yaw and clamps (x &gt;&gt; 10) + 0x40 into [0, 0x7F].
    /// </summary>
    public static int ComputePan(int dx, int dz, int listenerAngle)
    {
        RotateVector2Q16(listenerAngle, ref dx, ref dz);
        return SinglePanFromRotatedX(dx);
    }

    /// <summary>
    /// func_800460D4 gComputeSpatialSoundPan, two-listener branch (gComputeSpatialSoundPan.c:44-48):
    /// rotates each listener-relative delta by its own view yaw via <c>func_8001A578</c>, clamps
    /// (x &gt;&gt; 11) + 0x20 into [0, 0x40] per listener, and clamps the sum into [0, 0x7F].
    /// </summary>
    public static int ComputeSplitPan(int dx0, int dz0, int listenerAngle,
        int dx1, int dz1, int secondListenerAngle)
    {
        RotateVector2Q16(listenerAngle, ref dx0, ref dz0);
        RotateVector2Q16(secondListenerAngle, ref dx1, ref dz1);
        return Math.Clamp(SplitHalfPanFromRotatedX(dx0) + SplitHalfPanFromRotatedX(dx1), 0, MaxPan);
    }

    /// <summary>
    /// func_800460D4 gComputeSpatialSoundPan (gComputeSpatialSoundPan.c:40-55): computes the stereo
    /// pan when <see cref="SpatialMix.PanFromListener"/> is true (mix[2] == 0) and clears it
    /// (mix[2] = 1); an already computed mix is returned unchanged.
    /// </summary>
    public static SpatialMix ComputePan(SpatialMix mix, int listenerAngle,
        int? secondListenerAngle = null, int spatialMode = 1)
    {
        if (!mix.PanFromListener)
            return mix;

        int dx0 = mix.Dx, dz0 = mix.Dz;
        int dx1 = mix.Dx1, dz1 = mix.Dz1;
        RotateVector2Q16(listenerAngle, ref dx0, ref dz0);
        int pan;
        if (spatialMode == 2 && secondListenerAngle is int angle1)
        {
            RotateVector2Q16(angle1, ref dx1, ref dz1);
            pan = Math.Clamp(SplitHalfPanFromRotatedX(dx0) + SplitHalfPanFromRotatedX(dx1), 0, MaxPan);
        }
        else
        {
            pan = SinglePanFromRotatedX(dx0);
        }
        return mix with { Pan = pan, PanFromListener = false, Dx = dx0, Dz = dz0, Dx1 = dx1, Dz1 = dz1 };
    }
}
