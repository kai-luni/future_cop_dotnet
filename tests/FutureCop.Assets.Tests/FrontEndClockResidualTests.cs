using FcMainMenu;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The Crime War cooperative entry's clock residuals on the production menu driver: scene frames advance D_8009FA2C
/// (gFrameCallback.c:60 adds 5 per vblank whatever the screen state), a front-end button change
/// resets D_8009F870 to the counter + 9000 (gUpdateAndDrawFrontEndMenu.c:163-166), and the
/// D_8009F874 slice cache reads back in the compositor's cache check (gComposeScreenSlices.c:64)
/// with gPlayMovieClip.c:58 invalidating it after every clip.
/// </summary>
public class FrontEndClockResidualTests
{
    private const uint Down = 116, Enter = 36, P2Ready = 43;
    private const double FrameSeconds = 1.0 / 60.0;

    private sealed class NullSink : IMovieFrameSink
    {
        public void Begin(MovieDrawRequest draw) { }
        public void Present(MdecFrame frame) { }
        public void End(MovieDrawRequest draw) { }
    }

    private sealed class NullClock : IMovieClock
    {
        public uint Read() => 0u;
        public void Wait() { }
        public void Reset() { }
    }

    private static MenuFlow NewFlow(TextWriter output) =>
        new("/nonexistent/CW/FE.MIS", SceneKind.Level, output, TextWriter.Null, enableLevelMovement: true);

    private static string FrontEndPath()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc == null ? null : Path.Combine(disc, "CW", "FE.MIS");
        if (path == null || !File.Exists(path))
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return null!;
        }
        return path;
    }

    /// <summary>
    /// The live menu path of the cooperative entry down to the started mission (the
    /// CrimeWarSplitFrameTests route): main menu Down -> cooperative setup -> both players ready ->
    /// the non-split hub -> row 0 (m2c) -> the loadout -> CW/M2C.MIS. No state is written by hand.
    /// </summary>
    private static MenuFlow StartedCooperativeMission(string frontEndPath)
    {
        var flow = new MenuFlow(frontEndPath, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        flow.HandleKey(Down);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        flow.HandleKey(P2Ready);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        flow.HandleKey(P2Ready);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        return flow;
    }

    // gFrameCallback.c:60 runs on every vblank whatever the screen state, so a scene frame adds
    // FrameTickStep to D_8009FA2C exactly like a front-end frame does; the menu key drives before
    // the scene start advanced nothing (no frame ran), and the scene loop does not run the
    // front-end menu update, so scene keys take no gUpdateAndDrawFrontEndMenu.c:166 reset.
    [RetailFact]
    public void SceneFramesAdvanceTheFrameTickCounter()
    {
        var flow = StartedCooperativeMission(FrontEndPath());
        Assert.Equal(0, flow.FrameTickCounter);
        for (int i = 0; i < 3; i++) flow.Advance(FrameSeconds);
        Assert.Equal(3 * MenuFlow.FrameTickStep, flow.FrameTickCounter);

        flow.IdleDeadline = 777;
        flow.HandleKey(Enter);
        Assert.Equal(777, flow.IdleDeadline);
    }

    // gUpdateAndDrawFrontEndMenu.c:163-166: on the front-end menu loop a button change resets
    // D_8009F870 to the frame counter + 9000 - on the press and on the release alike, because both
    // change the polled pad word.
    [Fact]
    public void FrontEndButtonChangesResetTheIdleDeadline()
    {
        using var output = new StringWriter();
        var flow = NewFlow(output);
        flow.AdvanceFrontEnd(FrameSeconds);
        flow.AdvanceFrontEnd(FrameSeconds);
        Assert.Equal(2 * MenuFlow.FrameTickStep, flow.FrameTickCounter);

        flow.IdleDeadline = 424242;
        flow.HandleKey(Down);
        Assert.Equal(2 * MenuFlow.FrameTickStep + 9000, flow.IdleDeadline);

        flow.AdvanceFrontEnd(FrameSeconds);
        flow.HandleKeyRelease(Down);
        Assert.Equal(3 * MenuFlow.FrameTickStep + 9000, flow.IdleDeadline);
    }

    // The D_8009F874 slice-cache read of gComposeScreenSlices.c:64 on the production compose seam:
    // a repeat request for the cached descriptor returns the held picture without the archive, and
    // the gPlayMovieClip.c:58 reset after a clip forces the re-compose on the next request.
    [RetailFact]
    public void MovieClipResetInvalidatesTheComposedSliceCache()
    {
        string mis = FrontEndPath();
        using var output = new StringWriter();
        var flow = new MenuFlow(mis, SceneKind.Level, output, TextWriter.Null, enableLevelMovement: true);

        // First compose: cache miss, uploads the slices and caches the index (:66).
        FrontEndBackdrop? first = flow.ComposeMenuBackdrop(mis, FrontEndBackdrop.MainMenuDescriptor);
        Assert.NotNull(first);
        Assert.Equal(FrontEndBackdrop.MainMenuDescriptor, flow.OverlayDelay);

        // Same descriptor again: the :64 cache read hits and returns the held picture even though
        // the archive path is now nonexistent - no re-upload happened.
        FrontEndBackdrop? hit = flow.ComposeMenuBackdrop("/nonexistent/FE.MIS", FrontEndBackdrop.MainMenuDescriptor);
        Assert.Same(first, hit);

        // A clip through the live menu (the cooperative entry's cwrules.wve, missing from this
        // disc root) still runs the gPlayMovieClip guards, and :58 drops the cache.
        flow.FrontEndMovies = new FrontEndMoviePlayer("/nonexistent", new NullSink(), new NullClock());
        flow.HandleKey(Down);
        flow.HandleKey(Enter);
        Assert.Equal(-1, flow.OverlayDelay);

        // The next request is a miss again: the nonexistent archive can no longer be served from
        // the cache, and the real archive composes afresh.
        Assert.Null(flow.ComposeMenuBackdrop("/nonexistent/FE.MIS", FrontEndBackdrop.MainMenuDescriptor));
        Assert.NotNull(flow.ComposeMenuBackdrop(mis, FrontEndBackdrop.MainMenuDescriptor));
    }

    // A compose that cannot load its archive caches nothing: the word keeps its previous value, so
    // a later request for the same descriptor is still a miss rather than a hit on nothing.
    [Fact]
    public void FailedComposeLeavesTheSliceCacheUntouched()
    {
        using var output = new StringWriter();
        var flow = NewFlow(output);
        Assert.Equal(-1, flow.OverlayDelay);
        Assert.Null(flow.ComposeMenuBackdrop("/nonexistent/FE.MIS", FrontEndBackdrop.MainMenuDescriptor));
        Assert.Equal(-1, flow.OverlayDelay);
    }
}
