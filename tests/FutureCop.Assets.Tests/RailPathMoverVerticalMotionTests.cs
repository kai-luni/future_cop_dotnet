using FutureCop.Assets;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Ports <c>gStepPathMoverVerticalMotion</c> (<c>func_80050B54</c>),
/// <c>tests/host/leaf_runtime_harness.c:2518</c>.
/// </summary>
public sealed class RailPathMoverVerticalMotionTests
{
    private static RailPathMover CreateMover() => new()
    {
        StartY = 20,
        Dy = 0x100,
        Progress = 0x100,
        SegLength = 0x100,
        HeadOffset = 10,
        BaseSpeed = 100,
        TargetSpeed = 0x5555, // C obj +0x32: arrival speed record.
        HoldTimer = 0x7777,
        CurrentSpeed = 0, // Managed arrival marker for C state->changed.
        Flags = 0x11,
        X = 0x17700,
        Y = 1000,
        Z = -0x27700,
    };

    [Theory]
    [InlineData(100, 16, 1800)]
    [InlineData(200, 4, 1400)]
    public void ClimbBelowTargetWritesOnlyHeight(short speed, int delta, int expectedHeight)
    {
        var mover = CreateMover();
        mover.BaseSpeed = speed;

        Assert.Equal(1, mover.StepVerticalMotion(delta, UnexpectedGroundQuery));

        Assert.Equal(expectedHeight, mover.Y);
        Assert.Equal(0x11u, mover.Flags);
        Assert.Equal(0x7777, mover.HoldTimer);
        Assert.Equal(0x5555, mover.TargetSpeed);
        Assert.Equal(0, mover.CurrentSpeed);
    }

    [Theory]
    [InlineData(5000)]
    [InlineData(5530)]
    public void ClimbArrivalRecordsSpeedWithoutRewritingHeight(int height)
    {
        var mover = CreateMover();
        mover.Y = height;

        Assert.Equal(1, mover.StepVerticalMotion(16, UnexpectedGroundQuery));

        Assert.Equal(height, mover.Y);
        Assert.Equal(0x01u, mover.Flags);
        Assert.Equal(0, mover.HoldTimer);
        Assert.Equal(100, mover.TargetSpeed);
        Assert.Equal(1, mover.CurrentSpeed);
    }

    [Theory]
    [InlineData(5534, 5535, 0x11u)]
    [InlineData(5535, 5535, 0x01u)]
    public void ClimbUsesTheExactFixedPointTarget(int initialHeight, int expectedHeight, uint expectedFlags)
    {
        var mover = CreateMover();
        mover.Y = initialHeight;
        mover.BaseSpeed = 2;

        // The fixture's target is 5536. Advance by one unit.
        Assert.Equal(1, mover.StepVerticalMotion(1, UnexpectedGroundQuery));

        Assert.Equal(expectedHeight, mover.Y);
        Assert.Equal(expectedFlags, mover.Flags);
    }

    [Theory]
    [InlineData(6000, 5200)] // The fixture's positive child offset does not affect this step.
    [InlineData(5000, 4200)] // No child, so the target is the bare ground.
    public void DescentAboveTargetWritesSteppedHeight(int height, int expectedHeight)
    {
        var mover = CreateMover();
        mover.Flags = 0x40;
        mover.Y = height;

        StepDescent(mover);

        Assert.Equal(expectedHeight, mover.Y);
        Assert.Equal(0x40u, mover.Flags);
    }

    [Fact]
    public void DescentWithoutChildLandsOnGroundAndSetsFlag()
    {
        var mover = CreateMover();
        mover.Flags = 0x40;
        mover.Y = 4500;

        StepDescent(mover);

        Assert.Equal(4000, mover.Y);
        Assert.Equal(0x50u, mover.Flags);
    }

    [Theory]
    [InlineData(0, 5000, 4256)] // Child index 0: a = 0x10, b = 0x20.
    [InlineData(2, 2000, 1952)] // Child index 2: a = 0x100, b = 0x80.
    public void DescentLandingIncludesIndexedChildEntryOffset(short index, int height, int expectedHeight)
    {
        var mover = CreateMover();
        mover.Flags = 0x40;
        mover.Y = height;
        mover.ModelFrame = index;
        mover.ChildEntry = frame => frame switch
        {
            0 => ((short)0x10, (short)0x20),
            2 => ((short)0x100, (short)0x80),
            _ => throw new InvalidOperationException("Unexpected model frame."),
        };

        StepDescent(mover);

        Assert.Equal(expectedHeight, mover.Y);
        Assert.Equal(0x50u, mover.Flags);
    }

    [Fact]
    public void SpawnedRailMoverUsesModelBoundsNotThePathNodeIndex()
    {
        const int modelId = 30;
        const int pathId = 1;
        var model = new Model { Id = modelId };
        // gStepPathMoverVerticalMotion (func_80050B54) reads s16 at +2 and +8 of 3DBB frame 0.
        model.FrameBounds.Add(new short[] { 0, 0x10, 0, 0, 0x20, 0, 0, 0 });
        var spawner = new CsacUnitSpawner
        {
            ResolveModel = id => id == modelId ? model : null,
            QuerySurfaceHeight = (_, _, _) => 4000,
        };
        spawner.PathNetworks[pathId] = new PathNetwork(pathId, new[]
        {
            new PathNode { X = 1, Y = 16, Z = 1, Neighbor0 = 1 },
            new PathNode { X = 2, Y = 16, Z = 1 },
        });

        var source = new byte[0x54];
        source[0x34] = 0x40;
        source[0x38] = 0x10;
        var record = new EntityRecord(1, BuildOrderSpawner.TankEntityType, 256, 0, 256,
            0, 0x100, 1, EntityContainer.Csac, 0, 0, source, new int[3],
            new[] { new ResourceReference("Cobj", modelId), new ResourceReference("Cnet", pathId) });
        var slot = Assert.IsType<CsacSpawnerSlot>(spawner.Register(record, new CsacSpawnerParameters(-10, 4, 1, 4)));
        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(slot, 1));
        var mover = Assert.IsType<RailPathMover>(unit.RailMover);
        Assert.Equal(1, mover.CurIndex);
        mover.BaseSpeed = 100;

        unit.OnMessage(LiveObjectRegistry.MessageFrameTick, 16, 0);

        Assert.Equal(4256, unit.Y);
        Assert.Equal(0x50u, mover.Flags);
    }

    [Theory]
    [InlineData(0x01u)]
    [InlineData(0x20u)]
    [InlineData(0x50u)]
    public void UnmatchedModeDoesNotWriteMotionState(uint flags)
    {
        var mover = CreateMover();
        mover.Flags = flags;

        Assert.Equal(0, mover.StepVerticalMotion(16, UnexpectedGroundQuery));

        Assert.Equal(flags, mover.Flags);
        Assert.Equal(1000, mover.Y);
        Assert.Equal(0x7777, mover.HoldTimer);
        Assert.Equal(100, mover.BaseSpeed);
        Assert.Equal(0x5555, mover.TargetSpeed);
        Assert.Equal(0, mover.CurrentSpeed);
    }

    private static void StepDescent(RailPathMover mover)
    {
        var calls = new List<(int X, int Z, int Mode)>();

        int GroundHeight(int x, int z, int mode)
        {
            calls.Add((x, z, mode));
            return 4000;
        }

        Assert.Equal(1, mover.StepVerticalMotion(16, GroundHeight));
        Assert.Equal((0x17700, -0x27700, -1), Assert.Single(calls));
    }

    private static int UnexpectedGroundQuery(int x, int z, int mode) =>
        throw new InvalidOperationException("Only descent queries the ground.");
}
