using System.Buffers.Binary;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class HoverWanderTargetTests
{
    // PS1 e057e56, leaf_century_b_harness.c:269-294 (func_800320E4).
    [Theory]
    [InlineData(3, 1)]
    [InlineData(1, 0x25)]
    public void BlockedPick_PreservesTargetWithoutDrawingRandom(byte state, byte kind)
    {
        var enemy = NewEnemy();
        enemy.FA = state;
        enemy.Type = kind;
        var random = new RandomSequence();

        HoverEnemyInit.PickWanderTarget(enemy, random.Next);

        Assert.Equal(new[] { -1, -1, -1 }, enemy.DC);
        Assert.Equal(0, random.Draws);
    }

    [Fact]
    public void ActivePick_CopiesBaseYAndAppliesRetailFixtureOffsets()
    {
        var enemy = NewEnemy();
        var random = new RandomSequence(0x500, 0x500);

        HoverEnemyInit.PickWanderTarget(enemy, random.Next);

        Assert.Equal(2000, enemy.DC[1]);
        Assert.Equal(1000 + 0x100, enemy.DC[0]);
        Assert.Equal(3000 + 0x200, enemy.DC[2]);
        Assert.Equal(2, random.Draws);
    }

    [Fact]
    public void Init_WithRandomPlacement_PicksBeforeAndAfterDrawingHeading()
    {
        var random = new RandomSequence(0x405, 0x3FD, 0, 0xD03, 0x3F9);

        var enemy = HoverEnemyInit.Create(RandomPlacementRecord(1, 1), null, random.Next);

        Assert.Equal(new[] { 1005, 2000, 2994 }, enemy.Pos);
        Assert.Equal(new[] { 0, 0, 0x10000 }, enemy.Dir);
        Assert.Equal(new[] { 1259, 2000, 2986 }, enemy.DC);
        Assert.Equal(5, random.Draws);
    }

    [Theory]
    [InlineData(3, 1)]
    [InlineData(1, 0x25)]
    public void Init_BlockedPicks_DrawOnlyHeading(byte state, byte kind)
    {
        var random = new RandomSequence(0);

        var enemy = HoverEnemyInit.Create(RandomPlacementRecord(state, kind), null, random.Next);

        Assert.Equal(state, enemy.FA);
        Assert.Equal(new[] { 1000, 2000, 3000 }, enemy.Pos);
        Assert.Equal(new[] { 0, 0, 0 }, enemy.DC);
        Assert.Equal(1, random.Draws);
    }

    [Fact]
    public void Tick_ExpiredTimer_PicksBeforeDrawingNewPursueTimer()
    {
        var enemy = NewEnemy();
        enemy.FA = 0;
        enemy.F100 = 0;
        enemy.FE = 1024;
        var random = new RandomSequence(0xD03, 0x3F9, 0x35);

        HoverEnemyTick.Tick(enemy, 1, new TickWorld(random));

        Assert.Equal(new[] { 1259, 2000, 2986 }, enemy.DC);
        Assert.Equal(1, enemy.FA);
        Assert.Equal(1024 + 0x35, enemy.F100);
        Assert.Equal(3, random.Draws);
    }

    [Fact]
    public void Tick_StaleTargetId_ReplacesWanderPointAndDropsTrackedTarget()
    {
        var enemy = NewEnemy();
        enemy.C8 = new HoverEnemyHit { Id = 2 };
        enemy.CC = 1;
        var random = new RandomSequence(0xD03, 0x3F9);

        HoverEnemyTick.Tick(enemy, 1, new TickWorld(random));

        Assert.Equal(new[] { 1259, 2000, 2986 }, enemy.DC);
        Assert.Null(enemy.C8);
        Assert.Equal(99, enemy.F100);
        Assert.Equal(2, random.Draws);
    }

    [Fact]
    public void Tick_OutsideHomeSpread_PicksBeforeDrawingNewWanderTimer()
    {
        var enemy = NewEnemy();
        enemy.FA = 0;
        enemy.Pos[0] = enemy.D0X + ((enemy.F10E + 1) << 8);
        var random = new RandomSequence(0xD03, 0x3F9, 0x91A);

        HoverEnemyTick.Tick(enemy, 1, new TickWorld(random));

        Assert.Equal(new[] { 1259, 2000, 2986 }, enemy.DC);
        Assert.Equal(1, enemy.FA);
        Assert.Equal(0x4B0 + 0x11A, enemy.F100);
        Assert.Equal(3, random.Draws);
    }

    [Fact]
    public void Tick_StaleTargetDuringDive_DropsTrackedTargetWithoutReplacingDiveVector()
    {
        var enemy = NewEnemy();
        enemy.FA = 3;
        enemy.C8 = new HoverEnemyHit { Id = 2 };
        enemy.CC = 1;
        var random = new RandomSequence();
        // Hit ground this tick to avoid the separate airborne tumble RNG.
        var world = new TickWorld(random) { GroundHeight = enemy.Pos[1] };

        HoverEnemyTick.Tick(enemy, 1, world);

        Assert.Null(enemy.C8);
        Assert.Equal(5, enemy.FA);
        Assert.Equal(new[] { -1, -1, -1 }, enemy.DC);
        Assert.Equal(0, random.Draws);
    }

    [Fact]
    public void Tick_Kind25_SkipsStaleTargetHandling()
    {
        var enemy = NewEnemy();
        enemy.Type = 0x25;
        var target = new HoverEnemyHit { Id = 2 };
        enemy.C8 = target;
        enemy.CC = 1;
        var random = new RandomSequence();

        HoverEnemyTick.Tick(enemy, 1, new TickWorld(random));

        Assert.Same(target, enemy.C8);
        Assert.Equal(new[] { -1, -1, -1 }, enemy.DC);
        Assert.Equal(0, random.Draws);
    }

    private static HoverEnemy NewEnemy() => new()
    {
        Type = 1,
        FA = 1,
        Pos = new[] { 1000, 2000, 3000 },
        D0X = 1000,
        D4Y = 2000,
        D8Z = 3000,
        F10E = 8,
        F10C = 16,
        DC = new[] { -1, -1, -1 },
        F100 = 100,
        F102 = 100,
        F10A = short.MinValue,
        F116 = -1,
    };

    private static EntityRecord RandomPlacementRecord(byte state, byte kind)
    {
        var source = new byte[0x54];
        source[0x38] = state;
        source[0x39] = 1; // Pick a wander point for initial placement.
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(0x48), 16 << 5);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(0x4A), 8 << 5);
        return new EntityRecord(1, kind, 1000, 2000, 3000, 0, 1, 0,
            EntityContainer.Csac, 0, 0, source, Array.Empty<int>(), Array.Empty<ResourceReference>());
    }

    private sealed class RandomSequence
    {
        private readonly int[] _values;
        public int Draws { get; private set; }

        public RandomSequence(params int[] values) => _values = values;

        public int Next()
        {
            Assert.True(Draws < _values.Length, $"Unexpected RNG draw #{Draws + 1}.");
            return _values[Draws++];
        }
    }

    private sealed class TickWorld : IHoverEnemyWorld
    {
        private readonly RandomSequence _random;

        public TickWorld(RandomSequence random) => _random = random;

        public int GroundHeight { get; init; }
        public int NextRandom() => _random.Next();
        public int SampleHeightBilinear(int[] pos) => 0;
        public int GetGroundHeight(int[] pos) => GroundHeight;
        public HoverEnemyHit? FindTargetEntity(HoverEnemy o) => throw new NotSupportedException();
        public void StepAttackScheduler(HoverEnemy o, int dt) => throw new NotSupportedException();
        public void SpawnEntitySlotTypes(int tableIndex, HoverEnemy o, RetireOwnerRecord? arg2, int arg3, int arg4) =>
            throw new NotSupportedException();
        public void FlagQuartileChange(HoverEnemy o, int previousHealth) => throw new NotSupportedException();
        public int SessionWord13() => throw new NotSupportedException();
        public int FrameTime() => throw new NotSupportedException();
        public void RunDeathScript(HoverEnemy o) => throw new NotSupportedException();
        public bool IsPlayerBlockClass(int id) => throw new NotSupportedException();
        public void CreditPlayerKill() => throw new NotSupportedException();
        public void AdvanceAnimation(HoverEnemy o, int dt) => throw new NotSupportedException();
    }
}
