using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;
using static FutureCop.Assets.Tests.CameraOverrideTestRig;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 316: the rail of a type-80 object. Target-directed links (<c>gSelectNextPathNode.c:94-119</c>
/// with <c>gFindTargetEntity</c>) and the matrix and reference vertex of the turn at a dead end
/// (<c>gStepPathMover.c:252-256</c>, <c>gOrientEntityBasis.c:64-102</c>).
/// </summary>
public sealed class CameraOverrideRailTests
{
    /// <summary>
    /// A junction with one link towards the player and one away from him, reached from message 6 of the
    /// frame walk. Filter 1 with value 1 names the player (dispatch type 1); mode 1 scores a link by the
    /// dot product with the target direction, mode 9 negates it (<c>gSelectNextPathNode.c:180-207</c>).
    /// Side, mode and slot order vary, so neither a fixed slot nor the random mode 0 gives all results.
    /// </summary>
    /// <remarks>
    /// The junction is one link ahead because the link chosen at the spawn cannot be target-directed:
    /// <c>gInitRailSegment.c:237</c> selects it before the range word +0x2E is written.
    /// </remarks>
    [ConftTheory]
    [InlineData(1, -0x30, false, 2)]
    [InlineData(1, -0x30, true, 2)]
    [InlineData(1, 0x30, false, 3)]
    [InlineData(1, 0x30, true, 3)]
    [InlineData(9, -0x30, false, 3)]
    [InlineData(9, -0x30, true, 3)]
    [InlineData(9, 0x30, false, 2)]
    [InlineData(9, 0x30, true, 2)]
    public void RailTakesTheLinkTowardsOrAwayFromItsTarget(byte mode, int playerCells, bool swapped, int expected)
    {
        var scene = Scene();
        Frame(scene);
        var body = scene.Walker!;
        int cx = (body.X >> 8) - playerCells, cz = body.Z >> 8, cy = body.Y >> 8;
        var network = new PathNetwork(PathId, new[]
        {
            Node(cx, cz + 4, cy, 1),
            Node(cx, cz, cy, swapped ? 3 : 2, swapped ? 2 : 3),
            Node(cx - 8, cz, cy),
            Node(cx + 8, cz, cy),
        });
        var unit = Spawn(scene, Record(scene, cx << 8, body.Y, (cz + 4) << 8, new byte[] { 0, 0, 1, 0 },
            new Rail(Speed: 3000, Accel: 30000, Mode: mode, TargetArg: 1, Range: 0x1000), network));
        Assert.Equal(1, unit.RailMover!.CurIndex);
        for (int i = 0; i < 60 && unit.RailMover.CurIndex == 1; i++) Frame(scene);
        Assert.Equal(expected, unit.RailMover.CurIndex);
    }

    /// <summary>
    /// <c>gFindTargetEntity.c:113-163</c> for the mover's call: ids at or below 0 and flag bit 0 are
    /// skipped, the first of two equally near entries stays (<c>:152</c>, <c>r &gt;= bestVal</c>), the
    /// range is exclusive (<c>gCheckTargetRangeAndCone</c>), and an unknown filter finds nothing.
    /// </summary>
    [Fact]
    public void TargetTableOrderAndFiltersFollowTheRetailSearch()
    {
        static RailTargetCandidate Entry(string name, int id, int x, uint flags = 0, int word14 = 5, int team = 2) =>
            new(name, word14, 7, 3, team, flags, new RailTarget(() => id, () => (x, 0)));
        var first = Entry("first", 10, 0x4000);
        var second = Entry("second", 11, -0x4000);
        var retired = Entry("retired", 0, 0x100);
        var excluded = Entry("excluded", 12, 0x100, flags: 1);
        var near = Entry("near", 13, 0x2000, word14: 0x4005, team: 4);
        RailTarget? Find(int type, int value, int range, params RailTargetCandidate[] table) =>
            RailTargetSearch.FindNearest("self", (0, 0), table, type, value, range);

        Assert.Same(first.Target, Find(1, 7, 0x10000, retired, excluded, first, second));
        Assert.Same(second.Target, Find(1, 7, 0x10000, retired, excluded, second, first));
        Assert.Same(near.Target, Find(1, 7, 0x10000, first, near, second));
        Assert.Same(first.Target, Find(2, 5, 0x10000, near, first));
        Assert.Same(near.Target, Find(3, 3, 0x10000, first, near));
        Assert.Same(first.Target, Find(4, 2, 0x10000, near, first));
        Assert.Same(near.Target, Find(5, 1 << 4, 0x10000, first, near));
        Assert.Same(near.Target, Find(7, 0, 0x10000, first, near));
        Assert.Null(Find(8, 7, 0x10000, first));
        Assert.Null(Find(1, 7, 0x2000, near));
        Assert.Null(RailTargetSearch.FindNearest("near", (0, 0), new[] { near }, 1, 7, 0x10000));
    }

    /// <summary>
    /// A dead end with flag 0x400 rebuilds the matrix from the turned yaw and hands it to
    /// <c>gOrientEntityBasis</c>, whose flag word is the rail's +0x78 on this class: the z component of
    /// the way back. The routes below reach each of its arms; the words behind the block are chosen
    /// (<see cref="SpawnedCsacUnit.CameraSlotTail"/>) so that every arm leaves a matrix of its own.
    /// </summary>
    [ConftTheory]
    [MemberData(nameof(DeadEnds))]
    public void DeadEndTurnRebuildsBasisAndReferenceVertex(int dx, int dz, int arm)
    {
        var scene = Scene();
        Frame(scene);
        var body = scene.Walker!;
        int model = scene.CsacSpawner!.Slots.Select(s => s.Record.Model()).First(id =>
            id != 0 && scene.CsacSpawner.ResolveModel!(id) is { FrameBounds.Count: > 0 } m
            && (m.FrameBounds[0][0] | m.FrameBounds[0][1] | m.FrameBounds[0][2]) != 0);
        int cx = body.X >> 8, cz = body.Z >> 8, cy = (body.Y >> 8) + 4;
        var network = new PathNetwork(PathId, new[] { Node(cx, cz, cy, 1), Node(cx + dx, cz + dz, cy, 0) });
        // Flag 1 lets gSelectNextPathNode.c:153 return to the node it came from.
        var unit = Spawn(scene, Record(scene, cx << 8, body.Y, cz << 8, new byte[] { 0, 0, 1, 0 },
            new Rail(Flags: 0x401, Speed: 3000, Accel: 30000), network, model));
        var tail = new SpawnedCsacUnit.CameraSlotTail(0x155, 0x40, 0x20, 0x8000, 0, 0xDDB4);
        unit.SlotTail = tail;
        var rail = unit.RailMover!;
        var identity = new[] { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 };
        Assert.Equal(identity, unit.CameraBasis);

        var before = new Vec3(unit.X, unit.Y, unit.Z);
        for (int i = 0; i < 200 && rail.CurIndex == 1; i++)
        {
            Assert.Equal(identity, unit.CameraBasis);
            before = new Vec3(unit.X, unit.Y, unit.Z);
            Frame(scene);
        }
        Assert.Equal(0, rail.CurIndex);

        uint flags = unchecked((uint)rail.Dir[2]);
        int reached = (flags & 0x300) switch { 0x300 => 0, 0x200 => 1, 0x100 => 2, _ => flags >> 30 != 0 ? 3 : 4 };
        Assert.Equal(arm, reached);
        var expected = new int[9];
        switch (arm)
        {
            case 0: case 2:                                                  // :65-68, :75-90
                expected = new[] { tail.Z148, 0, -tail.X140, 0, 0x10000, 0, tail.X140, 0, tail.Z148 };
                break;
            case 1:                                                          // :70-74
                // The way there: gBuildRotationMatrix((yaw + 0x800) & 0xFFF, 0, 0) has the up row (0, 1, 0).
                var normal = MechGround.Probe(scene.Map, before).Normal!.Value;
                int[] up = { normal.X >> 2, (normal.Y + 0x30000) >> 2, normal.Z >> 2 };
                int[] row0 = new int[3], row2 = new int[3];
                MechMath.GteCross(up, new[] { tail.X140, tail.Y144, tail.Z148 }, row0);
                MechMath.Normalize(row0);
                MechMath.GteCross(row0, up, row2);
                expected = row0.Concat(up).Concat(row2).ToArray();
                break;
            case 3:                                                          // :94, +0xB0/+0xB4
                MechWalker.RotationMatrix(tail.Yaw12A, (ushort)-dx, -dz, expected);
                break;
            default:                                                         // :92, :95
                MechWalker.RotationMatrix(tail.Yaw12A, tail.Pitch130, tail.Roll136, expected);
                break;
        }
        Assert.Equal(expected, unit.CameraBasis);
        // gHandleCameraOverrideMsg.c:109-117: message 6 ends with frame vertex 0 through that matrix.
        var vertex = unit.Model!.FrameBounds[0];
        var world = Gte.TransformWorld(Gte.Load(new Gte.Mat(expected, unit.X, unit.Y, unit.Z)),
            vertex[0], vertex[1], vertex[2]);
        Assert.Equal(world, (unit.CameraReferenceVertex.X, unit.CameraReferenceVertex.Y, unit.CameraReferenceVertex.Z));
    }

    public static TheoryData<int, int, int> DeadEnds => new()
    {
        { 9, -3, 0 }, { 8, -4, 1 }, { 9, -9, 2 }, { 0, 4, 3 }, { 4, 0, 4 },
    };

    /// <summary>
    /// The rail flag word is the +0xDC the handler tests: a route that ends sets bit 0x40
    /// (<c>gStepPathMover.c:199-207</c>) and message 6 drops the focus it owns
    /// (<c>gHandleCameraOverrideMsg.c:122-128</c>) without retiring the object.
    /// </summary>
    [RetailFact]
    public void FocusEndsWithItsRoute()
    {
        var scene = Scene();
        Frame(scene);
        var body = scene.Walker!;
        int cx = body.X >> 8, cz = body.Z >> 8, cy = body.Y >> 8;
        var network = new PathNetwork(PathId, new[] { Node(cx, cz, cy, 1), Node(cx + 8, cz, cy) });
        var unit = Spawn(scene, Record(scene, cx << 8, body.Y, cz << 8, new byte[] { 0, 0, 1, 0 },
            new Rail(Speed: 3000, Accel: 30000), network));
        Assert.Same(unit, scene.CameraOverrideFocus);
        Frame(scene);
        Assert.Same(unit, scene.CameraOverrideFocus);
        for (int i = 0; i < 60 && (unit.CameraRailFlags & 0x40) == 0; i++) Frame(scene);
        Assert.NotEqual(0u, unit.CameraRailFlags & 0x40);
        Assert.Null(scene.CameraOverrideFocus);
        Assert.NotEqual(0, unit.RuntimeId);
        Frame(scene);
        Assert.Null(scene.CameraOverrideFocus);
    }
}
