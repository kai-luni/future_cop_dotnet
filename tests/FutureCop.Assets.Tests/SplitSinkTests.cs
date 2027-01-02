using FcMainMenu;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 236: a two-player frame renders through an attached primitive sink. gRunSessionFrame.c:236-251
/// and :274-289 run one region pass per player, and gSubmitRenderFrame.c:251-264 opens each pass with
/// its own draw area ([0, 0xA0) for sub-screen 0, [0xA0, 0x140) for sub-screen 1, height 0xF0), so the
/// GPU path draws the same two sub-screens the software path rasterizes. The sessions come from the
/// real menu (CONFT, 2 PLAYER COMPETITIVE) and every frame is the production
/// <see cref="LevelScene.RenderSplit"/>.
/// </summary>
public sealed class SplitSinkTests
{
    private const double FrameSeconds = 0.033;
    private const int W = LevelScene.Width, H = LevelScene.Height, Half = 0xA0;

    /// <summary>The 2 PLAYER COMPETITIVE session of CONFT, settled for 30 frames.</summary>
    private static MenuFlow SplitSession()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        for (int i = 0; i < 30; i++) flow.Advance(FrameSeconds);
        Assert.NotNull(flow.Level!.SecondPlayer);
        return flow;
    }

    /// <summary>
    /// A sink that records the draw areas of the frame and how many primitives each one covers, in
    /// emission order. Every command it receives is one triangle of the software rasterizer's order.
    /// </summary>
    private sealed class RecordingSink : IPrimitiveSink
    {
        public readonly List<(int X0, int Y0, int X1, int Y1)> Areas = new();
        public readonly List<int> Counts = new();
        /// <summary>Primitives that arrived before the frame's first draw area command.</summary>
        public int BeforeFirstArea { get; private set; }

        public void SetDrawArea(int x0, int y0, int x1, int y1)
        {
            Areas.Add((x0, y0, x1, y1));
            Counts.Add(0);
        }

        private void Count()
        {
            if (Counts.Count == 0) BeforeFirstArea++;
            else Counts[^1]++;
        }

        public void TexturedTriangle(int x0, int y0, int u0, int v0, byte r0, byte g0, byte b0,
            int x1, int y1, int u1, int v1, byte r1, byte g1, byte b1,
            int x2, int y2, int u2, int v2, byte r2, byte g2, byte b2,
            ushort tpage, ushort clut, bool semi) => Count();

        public void FlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue) => Count();

        public void SemiTransparentFlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue, int abr) => Count();
    }

    /// <summary>
    /// The per-pass numbers the scene reports, so a sink frame can be compared with the software one.
    /// </summary>
    private static string PassKey(LevelScene scene, int pass)
    {
        var stats = scene.LastSplitPasses[pass]
            ?? throw new InvalidOperationException($"pass {pass} recorded nothing");
        return string.Join("|", stats.Pass.Player, stats.Pass.PlayerCount, stats.Pass.Ofx,
            stats.Pass.OffsetX, stats.Pass.ClipX0, stats.Pass.ClipX1,
            stats.VisibleCells, stats.TilePackets, stats.MechFaces, stats.PeriodicParticleTiles,
            stats.QueuedPrimitives, stats.DrawnSceneProps, stats.OtherMechFaces,
            string.Join(",", stats.DrawnSections),
            string.Join(",", stats.OtherMechParts.Select(p => $"{p.Model.Id}/{p.Frame}")));
    }

    [ConftFact]
    public void ConftSplitFrameRendersThroughTheSinkInsidePerPassDrawAreas()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        level.RenderSplit(flow.Camera, flow.SecondCamera);
        string softwareFirst = PassKey(level, 0), softwareSecond = PassKey(level, 1);

        var sink = new RecordingSink();
        level.Sink = sink;
        level.RenderSplit(flow.Camera, flow.SecondCamera);

        // One command per region pass, in pass order, with the sub-screen rectangle of
        // gSubmitRenderFrame.c:251-264: x = 0 / 0xA0, width 0xA0, height 0xF0.
        Assert.Equal(new[] { (0, 0, Half, H), (Half, 0, W, H) }, sink.Areas.ToArray());
        Assert.Equal(0, sink.BeforeFirstArea);
        Assert.Equal(2, sink.Counts.Count);
        Assert.True(sink.Counts[0] > 0, "pass 0 emitted no primitive");
        Assert.True(sink.Counts[1] > 0, "pass 1 emitted no primitive");

        // The sink frame runs the same two passes as the software frame: same pass geometry, same
        // per-pass primitive counts, same visible cells and drawn sections.
        Assert.Equal(softwareFirst, PassKey(level, 0));
        Assert.Equal(softwareSecond, PassKey(level, 1));
    }

    [ConftFact]
    public void SplitSinkEmitsEveryPrimitiveOfEachPassOnce()
    {
        var flow = SplitSession();
        var level = flow.Level!;

        var sink = new RecordingSink();
        level.Sink = sink;
        level.RenderSplit(flow.Camera, flow.SecondCamera);
        int[] queued = { level.LastSplitPasses[0]!.QueuedPrimitives, level.LastSplitPasses[1]!.QueuedPrimitives };
        var first = sink.Counts.ToArray();
        Assert.True(queued[0] > 0 && queued[1] > 0, "the split frame queued no primitive");

        // A second identical frame emits the same primitives again: the sink stream starts empty
        // because the host calls SceneCommandEmitter.BeginFrame, and nothing of pass 1 leaks into
        // pass 0's segment or the other way round.
        sink.Areas.Clear();
        sink.Counts.Clear();
        level.RenderSplit(flow.Camera, flow.SecondCamera);
        Assert.Equal(first, sink.Counts.ToArray());

        // Every queued primitive of a pass is a triangle pair or a triangle, so a pass never emits
        // fewer primitives than the model faces it queued for its own player.
        int faces = level.LastSplitPasses[0]!.MechFaces;
        Assert.True(first[0] >= faces, $"pass 0 emitted {first[0]} primitives for {faces} mech faces");
    }

    [ConftFact]
    public void SoloFrameThroughTheSinkCarriesNoDrawAreaCommand()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var sink = new RecordingSink();
        level.Sink = sink;
        level.Render(flow.Camera);

        // A solo frame is one region pass over the whole 320x240 screen (gSubmitRenderFrame.c:247-251
        // only builds a draw area for gPlayerCount >= 2 or a sub-screen pass), so every primitive
        // arrives before any draw area command and the solo stream is unchanged.
        Assert.Empty(sink.Areas);
        Assert.True(sink.BeforeFirstArea > 0, "the solo frame emitted no primitive");
        Assert.True(level.TilePackets > 0, "the solo frame drew no terrain");
    }
}
