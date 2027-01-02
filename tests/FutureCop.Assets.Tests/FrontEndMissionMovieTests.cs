using FcMainMenu;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The mission-movie callers of the retail main-menu item table (D_8009BBF8): entry 2 "CASE
/// REVIEWS" is func_80079FE0 (gPlayCrimeWarMissionMovies.c:37-58) over the eight entries of
/// D_8009B724, entry 5 "VICTORY PARADES" is func_8007A0A4 (gPlayPrecinctMissionMovies.c:34-55)
/// over the five entries of D_8009B72C. Both play each record's nonzero +0x08 reel movie through
/// gPlayMovieClip with layout 2, abort the loop when D_8009F4E0 is set, and play the D_80011E60
/// credits movie with layout 0 when nothing aborted. The port's static MainMenu table keeps both
/// entries disabled (func_8007A168's enable lives outside this task's allowed paths), so the
/// callers are driven directly, the same way the selector tests drive gSelectCrimeWar2P.
/// </summary>
public class FrontEndMissionMovieTests
{
    private sealed class NullSink : IMovieFrameSink
    {
        public void Begin(MovieDrawRequest draw) { }
        public void Present(MdecFrame frame) { }
        public void End(MovieDrawRequest draw) { }
    }

    /// <summary>Deterministic clock: each wait advances one 1024-tick frame deadline interval.</summary>
    private sealed class VirtualClock : IMovieClock
    {
        public uint Now;
        public uint Read() => Now;
        public void Wait() => Now += 1024;
        public void Reset() => Now = 0;
    }

    /// <summary>Frame sink that counts the presented frames so the pad poll can time its press.</summary>
    private sealed class CountingSink : IMovieFrameSink
    {
        public int Presented;
        public void Begin(MovieDrawRequest draw) { }
        public void Present(MdecFrame frame) => Presented++;
        public void End(MovieDrawRequest draw) { }
    }

    private static MenuFlow NewFlow(TextWriter output) =>
        new("/nonexistent/CW/FE.MIS", SceneKind.Level, output, TextWriter.Null, enableLevelMovement: true);

    private static string DiscFiles()
    {
        string? disc = LevelTerrainTests.FindDisc();
        if (disc == null || !Directory.Exists(disc))
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return null!;
        }
        return disc;
    }

    // func_80079FE0 over D_8009B724 = { 9, 11, 5, 1, 13, 4, 2, 0 }: the eight Crime War records'
    // +0x08 reel movies in table order, then the D_80011E60 credits movie with layout 0.
    [Fact]
    public void CrimeWarMissionMoviesPlayEveryReelMovieThenTheCredits()
    {
        using var output = new StringWriter();
        var flow = NewFlow(output);
        flow.FrontEndMovies = new FrontEndMoviePlayer("/nonexistent", new NullSink(), new VirtualClock());

        flow.PlayCrimeWarMissionMovies(3);

        string[] expected =
        {
            "pom2c.wve", "pom3a.wve", "pom3b.wve", "poov.wve",
            "pom1a1.wve", "poun.wve", "polax.wve", "pom4a1.wve", "credits.wve"
        };
        Assert.Equal(expected, flow.FrontEndMovies.Plays.Select(p => p.Name).ToArray());
        // gPlayMovieClip(val, 2) for the list (:47), gPlayMovieClip(credits, 0) after it (:55).
        Assert.Equal(new[] { 2, 2, 2, 2, 2, 2, 2, 2, 0 }, flow.FrontEndMovies.Plays.Select(p => p.Layout).ToArray());
        // The nonexistent disc root resolves nothing (gPlayVideoFile.c:149-153 returns 0), but
        // every request is recorded and every clip ran the gPlayMovieClip.c:44-59 guards.
        Assert.All(flow.FrontEndMovies.Plays, p => Assert.Null(p.Path));
        Assert.False(flow.MovieAbortFlag);
        Assert.True(flow.AudioPlaybackEnabled);
        Assert.Equal(-1, flow.OverlayDelay);
    }

    // func_8007A0A4 over D_8009B72C = { 3, 7, 10, 15, 6 }: the five front-end records' reel movies,
    // then the same credits movie.
    [Fact]
    public void PrecinctMissionMoviesWalkTheFiveEntryFrontEndList()
    {
        using var output = new StringWriter();
        var flow = NewFlow(output);
        flow.FrontEndMovies = new FrontEndMoviePlayer("/nonexistent", new NullSink(), new VirtualClock());

        flow.PlayPrecinctMissionMovies(3);

        string[] expected = { "poconft.wve", "poslim.wve", "pohk.wve", "poovmp.wve", "pojoke.wve", "credits.wve" };
        Assert.Equal(expected, flow.FrontEndMovies.Plays.Select(p => p.Name).ToArray());
        Assert.Equal(new[] { 2, 2, 2, 2, 2, 0 }, flow.FrontEndMovies.Plays.Select(p => p.Layout).ToArray());
        Assert.False(flow.MovieAbortFlag);
    }

    // Both loops gate on arg0 == 3 (gPlayCrimeWarMissionMovies.c:42, gPlayPrecinctMissionMovies.c:39):
    // any other action leaves the player untouched.
    [Fact]
    public void NonConfirmActionPlaysNothing()
    {
        using var output = new StringWriter();
        var flow = NewFlow(output);
        flow.FrontEndMovies = new FrontEndMoviePlayer("/nonexistent", new NullSink(), new VirtualClock());

        flow.PlayCrimeWarMissionMovies(1);
        flow.PlayCrimeWarMissionMovies(4);
        flow.PlayPrecinctMissionMovies(0);
        Assert.Empty(flow.FrontEndMovies.Plays);
    }

    // gMovieStreamDemux.c:102-113: a newly pressed Cross at video chunk 4 or later aborts the demux
    // and sets D_8009F4E0; the loop returns at gPlayCrimeWarMissionMovies.c:48-50 and the credits
    // check at :54 sees the flag set, so no further clip is requested. The poll reports the Cross
    // word (BootMovieSequence.SkipPadWord) once four frames have presented, which is a new press
    // against the all-zero pad mask the earlier polls left.
    [RetailFact]
    public void AbortingClipStopsTheLoopAndSkipsTheCredits()
    {
        string disc = DiscFiles();
        using var output = new StringWriter();
        var flow = NewFlow(output);
        var sink = new CountingSink();
        flow.FrontEndMovies = new FrontEndMoviePlayer(disc, sink, new VirtualClock())
        {
            PollPad = port => port == 0 && sink.Presented >= 4 ? BootMovieSequence.SkipPadWord : 0u
        };

        flow.PlayCrimeWarMissionMovies(3);

        FrontEndMoviePlay play = Assert.Single(flow.FrontEndMovies.Plays);
        Assert.Equal("pom2c.wve", play.Name);
        Assert.NotNull(play.Path);
        Assert.Equal(WveDemuxResult.Aborted, play.Result!.Result);
        Assert.Equal(4, play.Result.FramesPresented);
        Assert.True(flow.MovieAbortFlag);
        // The loop returned after the first clip: no second reel movie and no credits movie.
    }
}
