using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 193: the explicit layout cycle request of gUpdateHudLayoutMode (<c>func_800487CC</c>,
/// <c>gUpdateHudLayoutMode.c:34-62</c>) driven through <see cref="HudLayoutMode.Update"/>, which runs
/// the real advance predicate of gCheckHudLayoutNeedsAdvance (<c>func_80048790</c>,
/// <c>gCheckHudLayoutNeedsAdvance.c:33-47</c>) rather than a stubbed one. The C leaf vectors live in
/// <c>tests/host/leaf_engage_harness.c:617-655</c> (<c>@leaf 800487CC</c>), but that suite stubs the
/// probe; the zero-timer behaviour of the real probe is pinned by
/// <c>tests/host/leaf_follow_a_harness.c:151-163</c> (<c>@leaf 80048790</c>).
/// </summary>
/// <remarks>
/// The vectors below cover only the cycle request: no controller input is bound to
/// <see cref="HudLayoutMode.Update"/> by this test, and the frame-close caller
/// (<c>LevelScene.cs:1311-1320</c>, <c>gUpdateFrameCloseHud.c:47-50</c>) still passes 0. The
/// portrait-driven rise and expiry stay in <c>PortraitPlaybackTests</c>.
/// </remarks>
public class HudLayoutModeTests
{
    /// <summary>
    /// A layout parked at mode 1 with <paramref name="overlayTimer"/> already cached, built only
    /// through the C path: the rising edge of <c>:45-48</c> forces mode 2, one request wraps
    /// 2 -> 0 (<c>:54-61</c>), and a second request advances 0 -> 1.
    /// </summary>
    private static HudLayoutMode AtModeOne(int overlayTimer)
    {
        var layout = new HudLayoutMode();
        // :45-48 - a frame switch that differs from the cached timer forces mode 2 and cancels the
        // request, so nothing cycles on this call.
        layout.Update(0, overlayTimer, 4);
        Assert.Equal(2, layout.Mode);
        Assert.Equal(overlayTimer, layout.OverlayTimer);
        // :52-53 admits the request, :56-60 wraps 2 -> 3 -> 0 and the probe stops the loop there.
        layout.Update(1, overlayTimer, 4);
        Assert.Equal(0, layout.Mode);
        // Same switch is still active, so the edge of :45 does not fire and :54-61 steps once.
        layout.Update(1, overlayTimer, 4);
        Assert.Equal(1, layout.Mode);
        return layout;
    }

    /// <summary>
    /// Acceptance 1: from mode 0 a request in screen state 4 advances to mode 1, and the state-5
    /// guard of <c>:41-43</c> suppresses the next request so the mode stays at 1.
    /// </summary>
    [Fact]
    public void RequestAdvancesFromModeZeroAndStateFiveSuppressesIt()
    {
        var layout = new HudLayoutMode();
        Assert.Equal(0, layout.Mode);

        // :52-53 - the probe rejects mode 0, the low byte of the input requests the cycle, and
        // :56-60 steps 0 -> 1 where the probe fails again (mode 1 never advances, :44-45).
        layout.Update(1, 0, 4);
        Assert.Equal(1, layout.Mode);
        // :50 - the zero frame switch is cached, so the probe stays on the zero timer afterwards.
        Assert.Equal(0, layout.OverlayTimer);

        // :41-43 - gScreenState[0] == 5 zeroes the request before :52-53 sees it.
        layout.Update(1, 0, 5);
        Assert.Equal(1, layout.Mode);

        // The guard is keyed on the screen state, not on the input: leaving state 5 lets the same
        // request through again and the mode moves to 2 without a mode-2 loop (timer != 0 case is
        // the overlay test below, this one cycles through the probe's mode-2 rejection).
        layout.Update(1, 0, 4);
        Assert.Equal(0, layout.Mode);
    }

    /// <summary>
    /// Acceptance 1: only the low byte of the request counts. <c>0x100</c> outside state 5 requests
    /// nothing because <c>(u8)force</c> at <c>:41,:52</c> is zero.
    /// </summary>
    [Fact]
    public void OnlyTheLowByteOfTheRequestCycles()
    {
        var layout = new HudLayoutMode();
        layout.Update(1, 0, 4);
        Assert.Equal(1, layout.Mode);

        // :41 and :52 test the byte, so the high byte alone is not a request.
        layout.Update(0x100, 0, 4);
        Assert.Equal(1, layout.Mode);

        // A live overlay keeps the timer nonzero, so the probe of :38-42 rejects mode 2 and the
        // do-while of :54-61 stops after the single step 1 -> 2.
        var withOverlay = AtModeOne(7);
        withOverlay.Update(0x100, 7, 4);
        Assert.Equal(1, withOverlay.Mode);

        // The low byte of 0x101 is still a request, and outside state 5 it is honoured.
        withOverlay.Update(0x101, 7, 4);
        Assert.Equal(2, withOverlay.Mode);
        Assert.Equal(7, withOverlay.OverlayTimer);
    }

    /// <summary>
    /// Acceptance 2: from mode 1 a request arriving with a changed nonzero frame switch enters mode
    /// 2 through the edge of <c>:45-48</c>, caches that switch at <c>:50</c> and cancels the request,
    /// so the same call does not also cycle.
    /// </summary>
    [Fact]
    public void RisingOverlayEdgeForcesModeTwoAndCancelsTheRequest()
    {
        var layout = AtModeOne(7);
        Assert.Equal(1, layout.Mode);

        // The request would wrap 2 -> 0 if <c>:47</c> did not zero it; the mode staying at 2 is
        // exactly the cancellation.
        layout.Update(1, 9, 4);
        Assert.Equal(2, layout.Mode);
        Assert.Equal(9, layout.OverlayTimer);
    }

    /// <summary>
    /// Acceptance 2: with the forced switch still active, the next request cycles once and wraps
    /// mode 2 back to 0 (<c>:54-61</c>, one step because the cached timer is nonzero).
    /// </summary>
    [Fact]
    public void RequestWithSteadyOverlayWrapsModeTwoToZero()
    {
        var layout = AtModeOne(7);
        layout.Update(1, 9, 4);
        Assert.Equal(2, layout.Mode);
        Assert.Equal(9, layout.OverlayTimer);

        // Same switch: no edge at :45, so the request survives :50 and steps 2 -> 3 -> 0.
        layout.Update(1, 9, 4);
        Assert.Equal(0, layout.Mode);
        Assert.Equal(9, layout.OverlayTimer);
    }
}
