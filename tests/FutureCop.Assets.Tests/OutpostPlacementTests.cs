using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Captured-tower symptom: the captured type-0x24 outpost family of CONFT.MIS. Retail spawns the pair through
/// gInitObjectFromDef (func_8002C584): the type-11 child part from aRSL entry 1 at the record
/// position with the tACT +0x46 yaw (<c>gInitType11Entity.c:139-148,170-180</c>), then the
/// outpost object itself on that part's vertex 0 under the tACT +0x38 heading
/// (<c>gInitObjectFromDef.c:364-369,385-386</c>, <c>gTransformPartVertex</c> func_80017668).
/// </summary>
public sealed class OutpostPlacementTests
{
    private const string Conft = "PA/CONFT.MIS";

    /// <summary>CONFT type-0x24 record the capture tests use (the odd-turret report, todo 230).</summary>
    private const int Outpost113 = 113;

    private sealed record RecordedTriangle(
        int X0, int Y0, int U0, int V0,
        int X1, int Y1, int U1, int V1,
        int X2, int Y2, int U2, int V2,
        ushort Tpage, ushort Clut, bool Semi);

    private sealed class RecordingSink : IPrimitiveSink
    {
        public List<RecordedTriangle> Textured { get; } = new();

        public void TexturedTriangle(
            int x0, int y0, int u0, int v0, byte r0, byte g0, byte b0,
            int x1, int y1, int u1, int v1, byte r1, byte g1, byte b1,
            int x2, int y2, int u2, int v2, byte r2, byte g2, byte b2,
            ushort tpage, ushort clut, bool semi) =>
            Textured.Add(new RecordedTriangle(x0, y0, u0, v0, x1, y1, u1, v1, x2, y2, u2, v2, tpage, clut, semi));

        public void FlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue) { }

        public void FlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue, int abr) { }

        public void SemiTransparentFlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue, int abr) { }
    }

    private static LevelScene OpenConftScene()
    {
        string mission = RetailMissions.Find(Conft)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        return scene;
    }

    private static void StepFrame(LevelScene scene, PadButtons buttons)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        uint translated = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
        scene.HeldButtons = buttons;
        scene.HeldPadWord = translated;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, translated, AnalogPad.Digital);
    }

    /// <summary>The textured triangles of <paramref name="model"/> the draw path emits at a matrix.</summary>
    private static List<RecordedTriangle> ExpectedTriangles(LevelScene scene, Model model, Gte.Mat matrix)
    {
        var sink = new RecordingSink();
        var previous = scene.Sink;
        scene.Sink = sink;
        try
        {
            var verts = model.Vertices[1];
            var projected = new ScreenVertex[verts.Count];
            if (model.IsScripted)
                ScriptRender.Project(model, verts, 0, matrix, LevelScene.Focal, 160 << 16, 120 << 16, 1, projected);
            else
                ModelRender.Project(Gte.Load(matrix), verts, LevelScene.Focal, 160 << 16, 120 << 16, 1, projected);
            var widths = model.Widths.TryGetValue(1, out var w) ? w.ToArray() : Array.Empty<short>();
            foreach (var face in ModelRender.WalkTextured(model.Polygons, projected, widths, 0xFF, 0, 0))
                scene.DrawModelFace(face, model);
            return sink.Textured;
        }
        finally
        {
            scene.Sink = previous;
        }
    }

    /// <summary>
    /// The captured pair is the outpost platform (aRSL Cobj 0, model 31) on top of the shaft the
    /// type-11 child part (aRSL Cobj 1, model 32) draws, not two models at the record origin: the
    /// production Render stream emits the platform at the child's part-0 vertex (vertex 24, the
    /// shaft top at +510) under the tACT +0x38 heading and the shaft at the record position under
    /// the tACT +0x46 yaw. The expected matrices come from the C transcription in
    /// <see cref="LinkedTurretTrackingTests.Ps1"/> (gBuildRotationMatrix, func_80010750 +
    /// func_80010234), never from <see cref="CaptureObjective.SpawnPoses"/>.
    /// </summary>
    [ConftFact]
    public void ConftOutpost_DrawsThePlatformOnTheChildPartVertex_UnderTheAuthoredYaws()
    {
        string mission = RetailMissions.Find(Conft)!;
        var shipped = MissionEntities.Parse(File.ReadAllBytes(mission))
            .Single(r => r.Container == EntityContainer.Csac && r.Type == CaptureObjective.EntityType
                && r.Id == Outpost113);
        Assert.Equal(31, shipped.Model());
        Assert.Equal(32, shipped.Model(1));
        // tACT +0x38 heading and +0x46 child angle of this record (the two yaw sources).
        Assert.Equal(0x0800, shipped.U16(0x38));
        Assert.Equal(0x0400, shipped.U16(0x46));
        // +0x44 slope flag and +0x3A lift of the child: the yaw-only branch with no height offset.
        Assert.Equal(0, shipped.U8(0x44) & 1);
        Assert.Equal(0, unchecked((short)shipped.U16(0x3A)) << 4);

        var scene = OpenConftScene();
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == Outpost113);
        Assert.Equal(unchecked((short)shipped.U16(0x38)), outpost.Heading);
        Assert.Equal(unchecked((short)shipped.U16(0x46)), outpost.ChildAngle);

        var platform = scene.ModelById(outpost.ModelId)!;
        var shaft = scene.ModelById(outpost.ChildModelId)!;
        Assert.NotEmpty(shaft.Vertices[1]);

        // C oracle: the child's yaw basis and its part-0 vertex (gTransformPartVertex reads the low
        // byte of 4DGI word 9), then the platform's heading matrix at that transformed vertex.
        int[] shaftBasis = LinkedTurretTrackingTests.Ps1.Rotation(shipped.U16(0x46), 0, 0);
        int[] platformBasis = LinkedTurretTrackingTests.Ps1.Rotation(shipped.U16(0x38), 0, 0);
        int part0 = (byte)shaft.Header[9];
        Assert.Equal(24, part0);
        var shaftVertex = shaft.Vertices[1][part0];
        Assert.Equal(0, shaftVertex.X);
        Assert.Equal(510, shaftVertex.Y);
        Assert.Equal(0, shaftVertex.Z);
        var (px, py, pz) = LinkedTurretTrackingTests.Ps1.Transform(
            (outpost.X, outpost.Y, outpost.Z), shaftBasis, shaftVertex.X, shaftVertex.Y, shaftVertex.Z);
        Assert.True(py > outpost.Y, "the platform origin must sit above the shaft's own origin");

        // The port's own pose agrees with that transcription.
        var (childPose, parentPose) = outpost.SpawnPoses(shaft);
        Assert.Equal((outpost.X, outpost.Y, outpost.Z), (childPose.Tx, childPose.Ty, childPose.Tz));
        Assert.Equal(shaftBasis, childPose.W);
        Assert.Equal((px, py, pz), (parentPose.Tx, parentPose.Ty, parentPose.Tz));
        Assert.Equal(platformBasis, parentPose.W);

        // Hold the walker next to the outpost so the pair is in view, and freeze texture flipbooks.
        // Pin the controlled caller camera (fixture inspection of outpost placement, not chase-spring settling).
        scene.UseOrbitElevationAndBoomForTests = true;
        scene.TextureAnimationsDisabled = true;
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (outpost.X + 0x2000, outpost.Y, outpost.Z);
        var camera = new LevelCamera(0.0, 20.0, 0x1800);
        for (int i = 0; i < 5; i++) StepFrame(scene, PadButtons.None);
        Assert.Equal(0, outpost.CaptureMode);

        var sink = new RecordingSink();
        scene.Sink = sink;
        scene.Render(camera);
        var view = scene.LastView!.Value;

        var expectedPlatform = ExpectedTriangles(scene, platform,
            scene.PlacedMatrix(px, py, pz, view, platformBasis));
        var expectedShaft = ExpectedTriangles(scene, shaft,
            scene.PlacedMatrix(outpost.X, outpost.Y, outpost.Z, view, shaftBasis));
        Assert.NotEmpty(expectedPlatform);
        Assert.NotEmpty(expectedShaft);
        foreach (var triangle in expectedPlatform.Concat(expectedShaft))
            Assert.Contains(triangle, sink.Textured);

        // The old placement - the platform unrotated at the record origin - is not drawn: its
        // origin is 510 units too low. The shaft's own +0x46 yaw is invisible in the raster because
        // model 32 is symmetric under a quarter turn, which is why only the platform carries a
        // negative here; the shaft's positive check above still pins its position.
        foreach (var triangle in ExpectedTriangles(scene, platform,
                     scene.PlacedMatrix(outpost.X, outpost.Y, outpost.Z, view)))
            Assert.DoesNotContain(triangle, sink.Textured);

        // Nothing here changes the pose: the spawn yaw equals the heading and no shipped record turns
        // or fires (see the data census below), so 120 further frames keep the same draw.
        for (int i = 0; i < 120; i++) StepFrame(scene, PadButtons.None);
        var after = new RecordingSink();
        scene.Sink = after;
        scene.Render(camera);
        scene.Sink = null;
        foreach (var triangle in expectedPlatform.Concat(expectedShaft))
            Assert.Contains(triangle, after.Textured);
        Assert.Equal(0, outpost.ModelUvOffset);
    }

    /// <summary>
    /// Data census for the "they do not turn and do not fire" half of the captured-tower symptom, not executed
    /// behaviour: every shipped type-0x24 record carries nothing retail could act on.
    /// <para>
    /// Turning: tACT +0x38 seeds both the heading (obj+0xEC) and the yaw (obj+0xF2,
    /// <c>gInitObjectFromDef.c:364-369</c>), so the message-6 fallback aim equals the current yaw.
    /// The records steer with the fixed target at obj+0xB8 (tACT +0x40 bit 0, <c>:372</c>), which the
    /// spawn clears (<c>80060668</c> slot +0x18/+0x1C); the 1500-tick own search of
    /// <c>gUpdatePropTick.c:192-233</c> is skipped by that same bit.
    /// </para>
    /// <para>
    /// Firing: the obj+0xA0 slot is installed from tACT +0x24 with key 3 (a loaded definition,
    /// <c>gInitAttackSchedulerSlot.c</c>), but its search is class 4 with value 10
    /// (<c>gAcquireAttackTarget.c</c> -> <c>gFindTargetEntity.c:130</c>, type 4 compares candidate
    /// +0x18, the team byte), and no entity of a Precinct Assault match carries team 10 - the
    /// capture path writes 1 and 2 only (<c>gTryCaptureObjective.c:197-200</c>).
    /// </para>
    /// </summary>
    [ConftFact]
    public void ConftOutpost_ShippedDataHasNothingToTurnToOrFireAt()
    {
        string mission = RetailMissions.Find(Conft)!;
        byte[] bytes = File.ReadAllBytes(mission);
        var records = MissionEntities.Parse(bytes)
            .Where(r => r.Type == CaptureObjective.EntityType)
            .ToList();
        Assert.Equal(32, records.Count);

        foreach (var record in records)
        {
            Assert.Equal(EntityContainer.Csac, record.Container);
            Assert.Equal(31, record.Model());
            Assert.Equal(32, record.Model(1));
            // tACT +0x40: fixed target (bit 0), pitch (bit 1) and steering (bit 2); no spin bit 8.
            Assert.Equal(0x07, record.U8(0x40));
            // tACT +0x24: key 3, flag word 0x0206 (bit 0x4000 and 0x100 clear), search class 4 and
            // filter value 10, mode 3, range word 0x1800, cone word 0x1000, retry rate 0x20.
            Assert.Equal(3, unchecked((short)record.U16(0x24)));
            Assert.Equal(0x0206, record.U16(0x26));
            Assert.Equal(4, record.U8(0x29));
            Assert.Equal(10, record.U8(0x2A));
            Assert.Equal(3, record.U8(0x28));
            Assert.Equal(0x1000, record.U16(0x2C));
            Assert.Equal(0x1000, record.U16(0x2E));
            Assert.Equal(0x1800, record.U16(0x30));
            Assert.Equal(0x20, record.U16(0x32));
        }

        // The attack definition the slot resolves to is loaded and enabled, so the shipped data - not
        // a missing table entry - is what keeps the scheduler from firing.
        var definitions = AttackDefinitionLoader.LoadFromMission(bytes);
        var definition = definitions.Entries.Single(d => d.Key == 3);
        Assert.NotEqual(0, definition.Type);
        Assert.NotEqual(0, definition.W02);

        // No team-10 entity exists for the acquisition filter to find.
        var scene = OpenConftScene();
        Assert.DoesNotContain(scene.Entities!.Units, u => u.Team18 == 10);
    }
}
