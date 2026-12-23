using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The launcher's composite scale (tools/FcMainMenu Program.cs <c>MenuWindow.Present</c>): the boot
/// movie and the menu draw into the 640x480 pixmap and XRender stretches it over the current window,
/// so a resize during playback has to reach the frame being presented. Todo 287.
/// </summary>
public class BootMovieRescaleTests
{
    /// <summary>The frame size of the launcher pixmap (Program.cs <c>const int width = 640, height = 480</c>).</summary>
    private const int FrameWidth = 640, FrameHeight = 480;

    [Fact]
    public void FrameSizedWindowCopiesOneToOneWithNearestFilter()
    {
        FrameScale scale = FrameScale.Compute(FrameWidth, FrameHeight, FrameWidth, FrameHeight);

        Assert.True(scale.IsOneToOne);
        Assert.Equal("nearest", scale.Filter);
        // A 1:1 composite samples exactly one source pixel per destination pixel.
        Assert.Equal(FrameScale.One, scale.ScaleX);
        Assert.Equal(FrameScale.One, scale.ScaleY);
        Assert.Equal(new[] { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 }, scale.Transform);
    }

    [Fact]
    public void EnlargedWindowResamplesBilinearlyWithTheSourceToTargetTransform()
    {
        // 1280x960 is the 2x window: the source transform halves, so half a frame pixel per window pixel.
        FrameScale scale = FrameScale.Compute(FrameWidth, FrameHeight, 1280, 960);

        Assert.False(scale.IsOneToOne);
        Assert.Equal("bilinear", scale.Filter);
        Assert.Equal(0x8000, scale.ScaleX);
        Assert.Equal(0x8000, scale.ScaleY);
        // The transform stays 16.16 fixed point: source/target = 640/1280 = 960/960 denominator.
        Assert.Equal(new[] { 0x8000, 0, 0, 0, 0x8000, 0, 0, 0, 0x10000 }, scale.Transform);

        // A non-uniform window scales each axis on its own (wider window, unchanged height).
        FrameScale wide = FrameScale.Compute(FrameWidth, FrameHeight, 1280, 480);
        Assert.Equal(0x8000, wide.ScaleX);
        Assert.Equal(0x10000, wide.ScaleY);
        Assert.Equal("bilinear", wide.Filter);
    }

    [Fact]
    public void ShrunkWindowResamplesBilinearlyWithTheInverseTransform()
    {
        // 320x240 is the half window: every window pixel covers two frame pixels.
        FrameScale scale = FrameScale.Compute(FrameWidth, FrameHeight, 320, 240);

        Assert.False(scale.IsOneToOne);
        Assert.Equal("bilinear", scale.Filter);
        Assert.Equal(FrameScale.One * 2, scale.ScaleX);
        Assert.Equal(FrameScale.One * 2, scale.ScaleY);

        // Non-exact ratios keep the integer 16.16 truncation of the original calculation.
        FrameScale odd = FrameScale.Compute(FrameWidth, FrameHeight, 641, 481);
        Assert.Equal((int)(((long)FrameWidth << 16) / 641), odd.ScaleX);
        Assert.Equal((int)(((long)FrameHeight << 16) / 481), odd.ScaleY);
        Assert.Equal("bilinear", odd.Filter);
    }

    [Fact]
    public void SizeRefreshFollowsTheResizeSignalNotTheFirstFrame()
    {
        // First frame: nothing measured yet, so Present must read the window geometry once.
        Assert.True(FrameScale.NeedsRefresh(sizeDirty: false, targetWidth: 0, targetHeight: 0));

        // Steady state: a measured size and no ConfigureNotify keeps the scale, so no re-read.
        Assert.False(FrameScale.NeedsRefresh(sizeDirty: false, FrameWidth, FrameHeight));

        // The resize signal alone (ConfigureNotify during the boot movie, _sizeDirty = true) drives the
        // refresh, at any target size and for both directions.
        Assert.True(FrameScale.NeedsRefresh(sizeDirty: true, FrameWidth, FrameHeight));
        Assert.True(FrameScale.NeedsRefresh(sizeDirty: true, 1280, 960));
        Assert.True(FrameScale.NeedsRefresh(sizeDirty: true, 320, 240));
    }

    [Fact]
    public void RescaledMovieFrameUsesTheMenuItemScale()
    {
        // The menu composite and a movie frame composite of the same window size share one scale, so
        // after the boot movie the menu stays at the size reached during playback.
        FrameScale duringMovie = FrameScale.Compute(FrameWidth, FrameHeight, 1600, 1200);
        FrameScale menuAfterwards = FrameScale.Compute(FrameWidth, FrameHeight, 1600, 1200);

        Assert.Equal(duringMovie, menuAfterwards);
        Assert.Equal((int)(((long)FrameWidth << 16) / 1600), duringMovie.ScaleX);
        Assert.Equal("bilinear", duringMovie.Filter);
    }
}

/// <summary>
/// The drain decision of the boot-movie resize pump (tools/FcMainMenu Program.cs
/// <c>MenuWindow.PumpResize</c>, whose event-kind filter is <see cref="ResizePump"/>): ConfigureNotify
/// (22) and Expose (12) leave the X queue, any other event stops the drain and stays queued for
/// TakeSkipKeyPress and Pump. Todo 287 residual: automated coverage of the pump's filter, without a
/// live display.
/// </summary>
public class BootMovieRescalePumpTests
{
    /// <summary>X event kind KeyPress (2): a skip-key event, must never be drained by the resize pump.</summary>
    private const int KeyPress = 2;

    /// <summary>
    /// Mirrors Program.cs <c>MenuWindow.PumpResize</c>: while the queue has a head event the pump
    /// decides; a drained event leaves the queue, any other event stops the drain and stays queued.
    /// Returns the drained kinds in order and the kinds left queued, in order.
    /// </summary>
    private static (List<int> Drained, List<int> Queued) RunPump(ResizePump pump, params int[] pending)
    {
        var queue = new List<int>(pending);
        var drained = new List<int>();
        while (queue.Count > 0 && pump.Next(queue[0]))
        {
            drained.Add(queue[0]);
            queue.RemoveAt(0);
        }
        return (drained, queue);
    }

    [Fact]
    public void ConfigureNotifyIsDrainedAndFlagsAResize()
    {
        Assert.Equal(22, ResizePump.ConfigureNotify);
        Assert.Equal(12, ResizePump.Expose);

        var pump = new ResizePump();
        (List<int> drained, List<int> queued) = RunPump(pump, ResizePump.ConfigureNotify);

        Assert.Equal(new List<int> { ResizePump.ConfigureNotify }, drained);
        Assert.Equal(0, queued.Count);
        Assert.Equal(1, pump.DrainedCount);
        Assert.True(pump.ResizeSeen);
    }

    [Fact]
    public void ExposeIsDrainedWithoutTheResizeFlag()
    {
        var pump = new ResizePump();
        (List<int> drained, List<int> queued) = RunPump(pump, ResizePump.Expose);

        Assert.Equal(new List<int> { ResizePump.Expose }, drained);
        Assert.Equal(0, queued.Count);
        Assert.Equal(1, pump.DrainedCount);
        Assert.False(pump.ResizeSeen);
    }

    [Fact]
    public void AKeyPressStopsTheDrainAndStaysQueued()
    {
        // A resize, then a key press, then an expose: the pump drains the resize, stops at the key
        // press (TakeSkipKeyPress and Pump still see it) and never reaches the expose behind it.
        var pump = new ResizePump();
        (List<int> drained, List<int> queued) =
            RunPump(pump, ResizePump.ConfigureNotify, KeyPress, ResizePump.Expose);

        Assert.Equal(new List<int> { ResizePump.ConfigureNotify }, drained);
        Assert.Equal(new List<int> { KeyPress, ResizePump.Expose }, queued);
        Assert.Equal(1, pump.DrainedCount);
        Assert.True(pump.ResizeSeen);
    }

    [Fact]
    public void AnEmptyQueueDrainsNothing()
    {
        var pump = new ResizePump();
        (List<int> drained, List<int> queued) = RunPump(pump);

        Assert.Equal(0, drained.Count);
        Assert.Equal(0, queued.Count);
        Assert.Equal(0, pump.DrainedCount);
        Assert.False(pump.ResizeSeen);
    }

    [Fact]
    public void SeveralDrainedEventsLeaveTheQueueInOrder()
    {
        // ConfigureNotify, Expose, ConfigureNotify all drain in queue order, and the resize is
        // reported once seen; expose-only runs drain without flagging a resize.
        var pump = new ResizePump();
        (List<int> drained, List<int> queued) = RunPump(pump,
            ResizePump.ConfigureNotify, ResizePump.Expose, ResizePump.ConfigureNotify);

        Assert.Equal(new List<int>
        {
            ResizePump.ConfigureNotify, ResizePump.Expose, ResizePump.ConfigureNotify
        }, drained);
        Assert.Equal(0, queued.Count);
        Assert.Equal(3, pump.DrainedCount);
        Assert.True(pump.ResizeSeen);

        var exposeOnly = new ResizePump();
        (List<int> exposeDrained, List<int> exposeQueued) =
            RunPump(exposeOnly, ResizePump.Expose, ResizePump.Expose);
        Assert.Equal(new List<int> { ResizePump.Expose, ResizePump.Expose }, exposeDrained);
        Assert.Equal(0, exposeQueued.Count);
        Assert.Equal(2, exposeOnly.DrainedCount);
        Assert.False(exposeOnly.ResizeSeen);
    }
}
