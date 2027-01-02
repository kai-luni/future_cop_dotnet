using FcMainMenu;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// gPlayMovieClip (func_80082DDC, gPlayMovieClip.c:39-62) as the front-end loop drives it
/// (gUpdateAndDrawFrontEndMenu.c:376-382). The menu-path checks need no disc: the archive path is a
/// nonexistent one, so the pending name resolves to nothing and the request must still reach the
/// player and fail soft.
/// </summary>
public class FrontEndMovieTests
{
    /// <summary>Instant clock: every frame deadline is already met, so no test waits for a movie.</summary>
    private sealed class InstantClock : IMovieClock
    {
        public int Resets;
        public uint Read() => 0x7fffffff;
        public void Wait() { }
        public void Reset() => Resets++;
    }

    private sealed class RecordingSink : IMovieFrameSink
    {
        public readonly List<(MovieDrawRequest Draw, MdecFrame Frame)> Frames = new();
        public readonly List<MovieDrawRequest> Begins = new(), Ends = new();
        public void Begin(MovieDrawRequest draw) => Begins.Add(draw);
        public void Present(MdecFrame frame) => Frames.Add((Begins[^1], frame));
        public void End(MovieDrawRequest draw) => Ends.Add(draw);
    }

    private const uint Down = 116, Enter = 36, Escape = 9;

    /// <summary>Main menu -> 2 PLAYER COOPERATIVE (gSelectCrimeWar2P) with the movie player attached.</summary>
    private static MenuFlow CooperativeEntry(TextWriter output, FrontEndMoviePlayer player)
    {
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, output, TextWriter.Null,
            enableLevelMovement: true)
        {
            FrontEndMovies = player,
        };
        flow.HandleKey(Down);
        Assert.Equal(1, flow.Menu.SelectedIndex);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        return flow;
    }

    // gSelectCrimeWar2P.c:61-65 sets the capture once, gUpdateAndDrawFrontEndMenu.c:381 plays it with
    // layout 1, :421-422 clears it - so re-entry requests nothing and the clip is played once.
    [Fact]
    public void PendingMovieReachesPlaybackOncePerLatch()
    {
        using var output = new StringWriter();
        var sink = new RecordingSink();
        var player = new FrontEndMoviePlayer("/nonexistent", sink, new InstantClock());
        var flow = CooperativeEntry(output, player);
        var pa = flow.FrontEnd;

        Assert.Equal("cwrules.wve", pa.PendingMovie);
        Assert.Equal(1, player.Plays.Count);
        FrontEndMoviePlay play = player.Plays[0];
        Assert.Equal("cwrules.wve", play.Name);
        Assert.Equal(FrontEndMovie.SmallLayout, play.Layout);
        // gPlayMovieClip.c:53-54: mode 0x26 at (0x20, 0x31) with 0x100 x 0x90.
        Assert.Equal(new MovieDrawRequest("Movies\\cwrules.wve", 0x26, 0x20, 0x31, 0x100, 0x90), play.Draw);
        // The disc carries no such resource here, so the draw still opens and closes and nothing decodes
        // (gPlayVideoFile.c:149-153 returns 0) - but the transition continues.
        Assert.Null(play.Path);
        Assert.Null(play.Result);
        Assert.Equal(new[] { play.Draw }, sink.Begins);
        Assert.Empty(sink.Frames);
        Assert.Equal(0, pa.DeferredTransition);   // :421 consumed by the transition 4 branch
        Assert.Equal(PrecinctAssaultMenus.PlayerSetup2P, pa.ActiveMenu);
        Assert.Contains("cwrules.wve", output.ToString());

        // Re-entry: the latch is set, gSelectCrimeWar2P clears the capture (:62), nothing is played.
        flow.HandleKey(Escape);
        Assert.Equal(MenuScreen.Main, flow.Screen);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        Assert.Null(pa.PendingMovie);
        Assert.Single(player.Plays);
        Assert.Single(sink.Begins);
    }

    // gHandleProfileListItem.c:189-194 captures the row's briefing movie for the deferred transition 1
    // and gUpdateAndDrawFrontEndMenu.c:376-382 plays it before the loadout opens.
    [Fact]
    public void HubRowMovieReachesPlaybackOnce()
    {
        using var output = new StringWriter();
        var sink = new RecordingSink();
        var player = new FrontEndMoviePlayer("/nonexistent", sink, new InstantClock());
        var flow = CooperativeEntry(output, player);
        flow.HandleKey(Enter);                    // player setup accept -> the Crime War hub
        flow.HandleKey(43);                       // P2 R1 ready
        Assert.Equal(MenuScreen.Hub, flow.Screen);

        flow.HandleKey(Enter);                    // row 0 opens the mission list
        flow.HandleKey(Enter);                    // func_8007B854 confirm of the selected row

        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        Assert.Equal("brfm2c.wve", flow.FrontEnd.PendingMovie);
        Assert.Equal(new[] { "cwrules.wve", "brfm2c.wve" }, player.Plays.Select(p => p.Name));
        Assert.All(player.Plays, p => Assert.Null(p.Result));
        Assert.Contains("brfm2c.wve", output.ToString());
    }

    // gPlayMovieClip.c:56-60: layouts 0 and 2 are the wide clip the boot path draws (mode 4 at 0, 0x18).
    [Fact]
    public void WideLayoutRequestIsTheBootGeometry()
    {
        var expected = new MovieDrawRequest("Movies\\MultiBrf.wve", 4, 0, 0x18, 0x140, 0xC0);
        Assert.Equal(expected, FrontEndMovie.Request("MultiBrf.wve", 0));
        Assert.Equal(expected, FrontEndMovie.Request("MultiBrf.wve", 2));
        // The same draw the boot intro issues (gGameMain.c:239-240), so the two paths share one geometry.
        Assert.Equal(BootMovieSequence.Requests()[1], FrontEndMovie.Request(BootMovieSequence.IntroMovieFilename, 0));
    }

    // A resource the disc does not carry still runs the draw of gDrawImageResource and stops there.
    [Fact]
    public void MissingResourceSkipsThePlaybackButRunsTheDraw()
    {
        var sink = new RecordingSink();
        var clock = new InstantClock();

        FrontEndMoviePlay play = FrontEndMovie.Play("/nonexistent", "cwrules.wve", FrontEndMovie.SmallLayout,
            sink, clock);

        Assert.Null(play.Path);
        Assert.Null(play.Result);
        Assert.Single(sink.Begins);
        Assert.Equal(play.Draw, sink.Ends[0]);
        Assert.Empty(sink.Frames);
        Assert.Equal(0, clock.Resets);            // no gInitMovieAudio without a gPlayVideoFile call
    }

    // The wide layout the boot sequence plays resolves through the same player when the resource exists.
    [RetailFact]
    public void ShippedRulesClipPlaysThroughThePortedPlayer()
    {
        string? archive = LevelTerrainTests.FindDisc() is { } root ? Path.Combine(root, "CW", "FE.MIS") : null;
        string? disc = BootMovieSequence.DiscFilesDirectory(archive);
        if (disc == null || !Directory.Exists(disc)) return;
        var sink = new RecordingSink();
        var clock = new InstantClock();
        var player = new FrontEndMoviePlayer(disc, sink, clock);

        FrontEndMoviePlay play = player.Play("cwrules.wve", FrontEndMovie.SmallLayout);

        Assert.NotNull(play.Path);
        Assert.Equal(1, clock.Resets);            // gInitMovieAudio zeroes the movie clock per playback
        Assert.NotNull(play.Result);
        Assert.True(play.Result!.FramesPresented > 0, "no frame was presented");
        Assert.Equal(play.Result.FramesPresented, sink.Frames.Count);
        // Every frame is presented into the small layout rectangle of gPlayMovieClip.c:54.
        Assert.All(sink.Frames, f =>
        {
            Assert.Equal(0x20, f.Draw.X);
            Assert.Equal(0x31, f.Draw.Y);
        });
        Assert.Equal(WveDemuxResult.Complete, play.Result.Result);
    }
}
