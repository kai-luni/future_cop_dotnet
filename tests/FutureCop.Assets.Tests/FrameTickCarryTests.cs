using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 138: the host frame-tick quantisation must carry its fractional remainder between frames.
/// The old MenuFlow formula <c>(int)Math.Min(seconds * RetailClock.TicksPerSecond, 0x3C)</c>
/// truncated every frame: at 144 Hz a 3000-tick hold took ~10.4 s (2880 ticks in 10 s of
/// simulated time) and above 300 Hz it delivered 0 every frame, so a clock accumulated from dt
/// never advanced and no deadline ever expired. The sequences asserted below are the exact
/// double-precision arithmetic of <see cref="FrameTickCarry"/> at seconds = 1/rate with 300 ticks
/// per second, in the helper's own operation order (300/144 = 2.0833..., 300/360 = 0.8333...).
/// </summary>
public sealed class FrameTickCarryTests
{
    /// <summary>
    /// 144 Hz for 10 s of simulated time (1440 frames of 1/144 s): each frame maps to 2.0833...
    /// ticks, so twelve 2-tick frames accumulate the carry until the thirteenth tips over to 3 —
    /// the carry made visible. Truncation alone delivers 2 every frame, 2880 ticks over the 10 s.
    /// </summary>
    [Fact]
    public void Carry_144Hz_TenSeconds_Accumulates3000Ticks()
    {
        double carry = 0;
        var firstFrames = new List<int>();
        int total = 0;
        for (int frame = 0; frame < 1440; frame++)
        {
            int ticks = FrameTickCarry.TakeFrameTicks(ref carry, 1.0 / 144.0);
            total += ticks;
            if (frame < 14) firstFrames.Add(ticks);
        }
        Assert.Equal(new[] { 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 3, 2 }, firstFrames);
        Assert.InRange(total, 2999, 3001); // 10 s * 300 ticks/s, +-1 tick of float drift
    }

    /// <summary>
    /// One second of wall-clock time at and above 300 Hz. Truncation alone yields 1 per frame at
    /// exactly 300 Hz and 0 at every higher rate — the clock stalls and no deadline ever expires;
    /// the carry keeps the total at one second of retail time (300 ticks) regardless.
    /// </summary>
    [Theory]
    [InlineData(300)]
    [InlineData(360)]
    [InlineData(1000)]
    public void Carry_OneSecondAtOrAbove300Hz_NeverStalls(int rate)
    {
        double carry = 0;
        int total = 0;
        for (int frame = 0; frame < rate; frame++)
            total += FrameTickCarry.TakeFrameTicks(ref carry, 1.0 / rate);
        Assert.NotEqual(0, total);
        Assert.InRange(total, 299, 301);
    }

    /// <summary>
    /// dt == 0 must not be a permanent state: 1/10000 s frames carry 0.03 ticks each, and the
    /// 34th frame is the first to deliver a whole tick (34 * 0.03 = 1.02). Truncation alone
    /// delivers 0 forever at this rate.
    /// </summary>
    [Fact]
    public void Carry_TinyFrames_EventuallyDeliverTicks()
    {
        double carry = 0;
        int firstDelivery = -1;
        int total = 0;
        for (int frame = 0; frame < 40; frame++)
        {
            int ticks = FrameTickCarry.TakeFrameTicks(ref carry, 1.0 / 10000.0);
            total += ticks;
            if (ticks > 0 && firstDelivery < 0) firstDelivery = frame;
        }
        Assert.Equal(33, firstDelivery); // zero-based index: the 34th frame carries over 1.0 tick
        Assert.Equal(1, total);
    }

    /// <summary>
    /// The 60 Hz retail path keeps its behaviour exactly: 1/60 s is 5.0 ticks with no fraction, so
    /// the carry stays zero and 600 frames deliver the full 3000 ticks.
    /// </summary>
    [Fact]
    public void Carry_SixtyHz_DeliversFiveTicksPerFrameWithoutDrift()
    {
        double carry = 0;
        int total = 0;
        for (int frame = 0; frame < 600; frame++)
            total += FrameTickCarry.TakeFrameTicks(ref carry, 1.0 / 60.0);
        Assert.Equal(0.0, carry);
        Assert.Equal(3000, total);
    }

    /// <summary>
    /// The 0x3C cap stays: gStepGameplayFrameTime.c clamps the frame delta at 0x3C, so a 1 s hitch
    /// (300 ticks) delivers the cap and loses the excess — retail behaviour, not a bug to fix.
    /// </summary>
    [Fact]
    public void Carry_HitchAboveTwelveVSyncs_CapsAt0x3C_AndDropsTheExcess()
    {
        double carry = 0;
        Assert.Equal(0x3C, FrameTickCarry.TakeFrameTicks(ref carry, 1.0));
        Assert.Equal(0.0, carry); // the capped hitch drops its excess, carry included
        Assert.Equal(5, FrameTickCarry.TakeFrameTicks(ref carry, 1.0 / 60.0)); // normal frames resume
    }
}