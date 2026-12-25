using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Facing evidence for the five purchase-pad signs that does not need a retail frame capture: the
/// signs are <c>Csac</c> type-11 entities whose orientation the spawn init writes as an explicit yaw
/// matrix (<c>gInitType11Entity.c:171-180</c>, <c>gSinCos</c> <c>func_8001846C</c> over tACT +0x26),
/// and these tests assert that the geometry <see cref="LevelScene.Render"/> actually submits for each
/// sign is the projection of that sign's own model through exactly that C basis.
/// <para>
/// The basis is transcribed here from the C, not read back from the port: the rows are
/// <c>[cos, 0, -sin; 0, 0x10000, 0; sin, 0, cos]</c> over <see cref="RetailAngles.SinCos"/> of the
/// record's yaw word, which is line for line <c>:171-180</c> of the C. The view matrix is the one the
/// renderer publishes for the frame (<see cref="LevelScene.LastView"/>), i.e. the C's
/// <c>gSetCameraRotation</c> (<c>func_80017860</c>) / <c>gBuildViewMatrix</c> (<c>func_80017860</c>)
/// composition, and the projection uses the frame's OFX/OFY and focal exactly as the draw does.
/// </para>
/// <para>
/// What this pins is the facing the C gives a sign: every corner of every submitted face is the
/// projection of one of the sign's own vertices under the C's yaw matrix, and no other quarter turn
/// of the same model explains a single submitted face - so the drawn face set is the heading at
/// +0x26 and not the identity fallback, not a mirror heading, and not another sign's yaw. The matrix
/// composition itself (<see cref="ScriptRender.Compose"/> / <see cref="Gte.Load"/>) is anchored
/// separately by the qemu C oracle on the scene nodes that carry the same +-0x10000 matrices
/// (<c>ConftModel62Nodes_MatchRetailComposedCameraSpaceAndProjectedRender</c>). A per-pixel
/// comparison against a captured retail frame is still missing and stays in the todo as the playtest
/// item.
/// </para>
/// </summary>
public sealed class PurchasePadSignFacingTests
{
    private static string Mission() => LevelSceneRetirementTests.FindMission()!;

    /// <summary>
    /// The yaw basis <c>gInitType11Entity.c:171-180</c> writes for tACT +0x26 = <paramref name="yaw"/>:
    /// <c>rows[0] = (cos, 0, -sin)</c>, <c>rows[1] = (0, 0x10000, 0)</c>,
    /// <c>rows[2] = (sin, 0, cos)</c> with <c>(sin, cos) = gSinCos(yaw)</c> (<c>func_8001846C</c>,
    /// 4096 steps per turn, 16.16 results).
    /// </summary>
    private static int[] Type11YawBasis(int yaw)
    {
        var (sin, cos) = RetailAngles.SinCos(yaw);
        return new[] { cos, 0, -sin, 0, 0x10000, 0, sin, 0, cos };
    }

    /// <summary>
    /// The four home-base signs spawn from the <c>Cfun</c> timer pair once the score word passes 49:
    /// T30 (tEXT 0x342) bursts spawners 50/52 and T31 (0x358) bursts 54/56 through op 60
    /// (<c>gInterpretEntityScript.c:395-397</c> -> <c>gApplyRegisteredSpawnerCommand.c:57-91</c>).
    /// No test hook drives the gate - the score words are pinned at 50 while
    /// <see cref="LevelScene.AdvanceSoloFrame"/> runs the real timer walk - and each sign's authored
    /// yaw at tACT +0x26 (0x800, 0x400, 0x000, 0xC00) has to be the heading its drawn faces show.
    /// </summary>
    [RetailFact]
    public void ConftHomeBaseSigns_SubmitTheProjectionOfTheirAuthoredYawBasis()
    {
        var scene = new LevelScene(Mission()) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        // Keep the Sky Captain from spending out of the shared bank mid-test.
        scene.SkyCaptain!.Drone!.Ai.TickTimer = 600;
        var spawner = scene.CsacSpawner!;
        var pad = scene.PurchasePads!.FindPad(47)!;

        // The pads only receive their commands inside the solo cull, so stand on the P1 heavy pad.
        scene.AttachWalker(new MechBody { X = pad.WorldX, Y = pad.WorldY, Z = pad.WorldZ, Form = 0 });
        for (int i = 0; i < 1525 / RetailClock.TicksPerFrame + 100; i++)
        {
            scene.Objectives!.Score.Score[0] = 50;
            scene.Objectives!.Score.Score[1] = 50;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        }

        var file = new MisFile(Mission());
        scene.DrawMech = false;
        var yaws = new Dictionary<int, int>();
        foreach (int id in new[] { 50, 52, 54, 56 })
        {
            var slot = spawner.Slots.Single(s => s.Record.Id == id);
            Assert.Equal(0x0B, slot.Record.Type);
            Assert.Equal(0, (int)slot.Record.U8(0x25)); // flag & 1 clear: the explicit yaw matrix
            yaws[id] = slot.Record.U16(0x26);
        }
        Assert.Equal(new[] { 0x800, 0x400, 0x000, 0xC00 }, new[] { 50, 52, 54, 56 }.Select(id => yaws[id]).ToArray());

        foreach (int id in new[] { 50, 52, 54, 56 })
        {
            var sign = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == id));
            Assert.Equal(11, sign.EntityType);
            AssertSubmittedFacesAreTheYawProjection(scene, sign, yaws[id], file);
        }
    }

    /// <summary>
    /// The outpost signs are not timer driven: capturing CONFT's outpost trigger 152 runs its RPNS
    /// slot-0 script, which bursts <c>Csac 146</c> and <c>49</c> with command 0x47. Both carry yaw
    /// 0x400 at tACT +0x26 (models 27 and 33), so both must submit the 0x400 projection of their own
    /// model - two different models, one heading.
    /// </summary>
    [RetailFact]
    public void ConftOutpostSigns_SubmitTheProjectionOfTheirAuthoredYawBasis()
    {
        var scene = new LevelScene(Mission()) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var outpost = scene.PurchasePads!.FindPad(152)!;
        scene.Objectives!.Score.Score[0] = 500;
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (outpost.WorldX, outpost.WorldY, outpost.WorldZ);

        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.L1);      // capture phase 1
        Frame(scene, PadButtons.L1);      // the capture script bursts the signs
        Frame(scene, PadButtons.None);
        for (int i = 0; i < 3; i++) Frame(scene, PadButtons.None);

        Assert.True(outpost.IsRetired, "the outpost capture script did not run");
        var spawner = scene.CsacSpawner!;
        var file = new MisFile(Mission());
        scene.DrawMech = false;
        foreach (int id in new[] { 146, 49 })
        {
            var slot = spawner.Slots.Single(s => s.Record.Id == id);
            Assert.Equal(0x400, slot.Record.U16(0x26));
            Assert.Equal(0, (int)slot.Record.U8(0x25));
            var sign = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == id));
            Assert.Equal(11, sign.EntityType);
            AssertSubmittedFacesAreTheYawProjection(scene, sign, 0x400, file);
        }
    }

    /// <summary>
    /// One solo frame of the live production path with the given pad buttons.
    /// </summary>
    private static void Frame(LevelScene scene, PadButtons buttons)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        uint translated = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
        scene.HeldButtons = buttons;
        scene.HeldPadWord = translated;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, translated, AnalogPad.Digital);
    }

    /// <summary>
    /// Asserts that the faces <see cref="LevelScene.Render"/> submitted for <paramref name="sign"/>
    /// are the projection of that sign's model through the C's yaw basis for
    /// <paramref name="yaw"/>, and that the three other quarter turns cannot explain a single one of
    /// those faces.
    /// </summary>
    private static void AssertSubmittedFacesAreTheYawProjection(
        LevelScene scene, SpawnedCsacUnit sign, int yaw, MisFile file)
    {
        var faces = SubmittedFaces(scene, sign);
        Assert.NotEmpty(faces);
        var projected = ProjectedCorners(scene, sign, yaw, file);
        Assert.True(projected.Count > 0, $"model {sign.ModelId} projected nothing");
        foreach (var (x0, y0, x1, y1, x2, y2) in faces)
        {
            Assert.Contains((x0, y0), projected);
            Assert.Contains((x1, y1), projected);
            Assert.Contains((x2, y2), projected);
        }

        foreach (int other in new[] { yaw + 0x400, yaw + 0x800, yaw + 0xC00 })
        {
            var wrong = ProjectedCorners(scene, sign, other & 0xFFF, file);
            Assert.DoesNotContain(faces, f =>
                wrong.Contains((f.X0, f.Y0)) && wrong.Contains((f.X1, f.Y1)) && wrong.Contains((f.X2, f.Y2)));
        }
    }

    /// <summary>
    /// The screen corners <paramref name="sign"/>'s model projects to under the C yaw basis for
    /// <paramref name="yaw"/>: <see cref="LevelScene.UnitBasisOf"/> is deliberately not used here, the
    /// basis comes from <see cref="Type11YawBasis"/>, and the placement is the one
    /// <see cref="LevelScene"/> applies to a Csac unit (the unit's world position relative to the
    /// pass origin, <c>(x - origin) &gt;&gt; 4 &lt;&lt; 4</c>).
    /// </summary>
    private static List<(int X, int Y)> ProjectedCorners(
        LevelScene scene, SpawnedCsacUnit sign, int yaw, MisFile file)
    {
        var model = file.Models.Single(m => m.Id == sign.ModelId);
        int frame = Math.Max(0, (int)(sign.Animation?.Frame ?? 0));
        var verts = model.Vertices[model.IsScripted ? 1 : frame + 1];
        var local = new Gte.Mat(Type11YawBasis(yaw),
            ((sign.X - scene.MechWorld.X) >> 4) << 4,
            ((sign.Y - scene.MechWorld.Y) >> 4) << 4,
            ((sign.Z - scene.MechWorld.Z) >> 4) << 4);
        var projected = ModelRender.Project(
            Gte.Load(ScriptRender.Compose(local, scene.LastView!.Value)),
            verts,
            LevelScene.Focal, (LevelScene.Width / 2) << 16, (LevelScene.Height / 2) << 16, 1);
        return projected
            .Select(p => ((int)(short)(p.Xy & 0xFFFF), (int)(short)(p.Xy >> 16)))
            .Distinct()
            .ToList();
    }

    /// <summary>
    /// The faces <see cref="LevelScene.Render"/> emitted for one spawned sign, each normalised to
    /// corner order. The frame is drawn twice under the same camera - once with the sign inside the
    /// Csac unit loop (which is the draw retail gives a type-11 entity,
    /// <c>gEntityBaseHandler.c:83-87</c>) and once with its runtime id cleared, the state retirement
    /// leaves (<c>8004D958.c:59</c>) and the loop skips - so the difference is exactly that unit's
    /// geometry and nothing here rebuilds or guesses the draw matrix.
    /// </summary>
    private static List<(int X0, int Y0, int X1, int Y1, int X2, int Y2)> SubmittedFaces(
        LevelScene scene, SpawnedCsacUnit sign)
    {
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        scene.AttachWalker(new MechBody { X = sign.X, Y = sign.Y, Z = sign.Z - 2500, Form = 0 });
        var previousSink = scene.Sink;
        int runtimeId = sign.RuntimeId;
        try
        {
            var drawn = new CapturedTriangles();
            scene.Sink = drawn;
            scene.Render(camera);
            var frame = drawn.Triangles.ToList();

            var skipped = new CapturedTriangles();
            scene.Sink = skipped;
            sign.RuntimeId = 0;
            scene.Render(camera);
            var others = skipped.Triangles.ToList();

            var faces = new List<(int X0, int Y0, int X1, int Y1, int X2, int Y2)>();
            foreach (var triangle in frame)
            {
                if (others.Remove(triangle)) continue;
                var corners = new[] { triangle.A, triangle.B, triangle.C }
                    .OrderBy(p => p.Y).ThenBy(p => p.X).ToArray();
                faces.Add((corners[0].X, corners[0].Y, corners[1].X, corners[1].Y, corners[2].X, corners[2].Y));
            }
            faces.Sort();
            return faces;
        }
        finally
        {
            sign.RuntimeId = runtimeId;
            scene.Sink = previousSink;
        }
    }

    private sealed class CapturedTriangles : IPrimitiveSink
    {
        public List<((int X, int Y) A, (int X, int Y) B, (int X, int Y) C)> Triangles { get; } = new();

        public void TexturedTriangle(
            int x0, int y0, int u0, int v0, byte r0, byte g0, byte b0,
            int x1, int y1, int u1, int v1, byte r1, byte g1, byte b1,
            int x2, int y2, int u2, int v2, byte r2, byte g2, byte b2,
            ushort tpage, ushort clut, bool semi) =>
            Triangles.Add(((x0, y0), (x1, y1), (x2, y2)));

        public void FlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue) =>
            Triangles.Add(((x0, y0), (x1, y1), (x2, y2)));

        public void SemiTransparentFlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue, int abr)
        {
        }
    }
}
