namespace FutureCop.Assets;

/// <summary>
/// Quantises host frame seconds into whole retail ticks while carrying the fractional remainder
/// between frames (todo 138). func_8002703C caps each frame delta at 0x3C and func_8001EFF8 grows
/// the retail clocks by 5 per VSync, so one tick is a 1/300-second unit and a frame of
/// <c>seconds</c> maps to <c>seconds * <see cref="RetailClock.TicksPerSecond"/></c> ticks.
/// Truncating that product every frame — the old host formula
/// <c>(int)Math.Min(seconds * RetailClock.TicksPerSecond, 0x3C)</c> — loses the fraction (2.08
/// ticks at 144 Hz became 2, so a 3000-tick hold took ~10.4 s) and above 300 Hz it delivered 0
/// every frame, so a clock accumulated from dt never advanced and no deadline ever expired.
/// Carrying the fraction keeps the accumulated count on wall-clock time at any host refresh rate,
/// so <c>dt == 0</c> is never a permanent state.
/// </summary>
public static class FrameTickCarry
{
    /// <summary>
    /// The retail per-frame cap: gStepGameplayFrameTime.c clamps the frame delta at 0x3C, so a
    /// hitch longer than 12 VSyncs loses its excess. Retail behaviour, kept deliberately.
    /// </summary>
    public const int MaxFrameTicks = 0x3C;

    /// <summary>
    /// Adds <paramref name="seconds"/> * <see cref="RetailClock.TicksPerSecond"/> to the carried
    /// fraction and returns the whole-tick part, storing the new fraction back into
    /// <paramref name="carriedTicks"/>. A total above <see cref="MaxFrameTicks"/> delivers the cap
    /// and drops the excess, carry included.
    /// </summary>
    /// <param name="carriedTicks">Fractional ticks carried from the previous frame; updated in place.</param>
    /// <param name="seconds">
    /// Elapsed seconds of this host frame. Callers gate non-positive and non-finite values before
    /// calling; this helper adds whatever it is given.
    /// </param>
    public static int TakeFrameTicks(ref double carriedTicks, double seconds)
    {
        double total = carriedTicks + seconds * RetailClock.TicksPerSecond;
        if (total > MaxFrameTicks)
        {
            carriedTicks = 0; // the capped hitch loses its excess, as retail's capped step does
            return MaxFrameTicks;
        }
        int whole = (int)Math.Floor(total);
        carriedTicks = total - whole;
        return whole;
    }
}