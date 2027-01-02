using System.Buffers.Binary;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class RailDirectionParityTests
{
    [Fact]
    public void ThreeWordScalePreservesNegativeFractionAndTrailingWord()
    {
        // tests/host/leaf_hundred_a_harness.c:83,103-111 and
        // src/game/utilities/gVectorScaleInPlace.c:37-48: retain product bits 16..47.
        int[] vector = { 200003, -200003, 65536, -33 };

        EnemyMath.ScaleInPlace(0x18000, vector);
        Assert.Equal(new[] { 300004, -300005, 98304, -33 }, vector);

        EnemyMath.ScaleInPlace(0, vector);
        Assert.Equal(new[] { 0, 0, 0, -33 }, vector);
    }

    [Fact]
    public void DescendingSegmentInitializesDirectionFromSelectedNeighbor()
    {
        // Synthetic mode-zero record on cell (10,20,30), with one unblocked outgoing edge.
        var source = new byte[0x47];
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(0), 1);
        source[4] = 5;
        BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(8), 10 << 8);
        BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(0x0C), 20 << 8);
        BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(0x10), 30 << 8);
        var record = new EntityRecord(1, 5, 10 << 8, 20 << 8, 30 << 8, 0, 0, 0,
            EntityContainer.Csac, 0, 0, source, new[] { 0, 0, 0 }, Array.Empty<ResourceReference>());
        var network = new PathNetwork(1, new[]
        {
            new PathNode { X = 10, Y = 20, Z = 30, Neighbor0 = 1 },
            new PathNode { X = 13, Y = 18, Z = 37 },
        });
        var mover = new RailPathMover();

        mover.Initialize(record, network, () => 0);

        Assert.True(mover.IsInitialized);
        Assert.Same(network, mover.Network);
        Assert.Equal(0u, (mover.Flags >> 24) & 0xF);
        Assert.Equal(0, mover.OldIndex);
        Assert.Equal(1, mover.CurIndex);
        Assert.Equal((3, -2, 7), ((int)mover.Dx, (int)mover.Dy, (int)mover.Dz));

        // gVectorLength3D.c:38-44 and gApproximateLength2.c:33-59 give
        // XY length 934 and 3D length 2024, before the >> 8 narrowing.
        Assert.Equal(934, RailPathMover.ApproxLength2(3 << 8, -2 << 8));
        int length = RailPathMover.VectorLength3D(3 << 8, -2 << 8, 7 << 8);
        Assert.Equal(2024, length);
        Assert.Equal(7, mover.SegLength);
        // gInitRailSegment.c:252-264,297-301: divide by length >> 1, scale,
        // then copy the scaled Y direction to the cached pitch sine.
        Assert.Equal(2122019u, 0x80000000u / (uint)(length >> 1));
        Assert.Equal(new[] { 24867, -16579, 58023 }, mover.Dir);
        Assert.Equal(-16579, mover.SinPitch);
    }
}
