using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Regression tests for the destination overload <see cref="EnemyMath.AddScaled(int[], int[], int, int[])"/>
/// (<c>src/game/utilities/gVectorAddScaled.c:34-69</c>) and the chained in-place vector updates
/// during an airborne type-0x25 hover dive (<c>gHandleTumblingFlyer.c:74-91</c>,
/// <c>gUpdateHoverEnemy.c:247-249,278-289</c>).
/// </summary>
public sealed class HoverDiveVectorTests
{
    [Fact]
    public void AddScaled_DestinationAliasReplaysCLeafCaseWithDistinctControl()
    {
        // tests/host/leaf_follow_b_harness.c:151-158: mid32(0x10000 * 1) = 1.
        int[] aliased = { 1, 2, 3 };
        int[] direction = { 0x10000, 0x10000, 0x10000 };

        EnemyMath.AddScaled(aliased, direction, 1, aliased);
        Assert.Equal(new[] { 2, 3, 4 }, aliased);
        Assert.Equal(new[] { 0x10000, 0x10000, 0x10000 }, direction);

        // Distinct-output control through the same destination overload.
        int[] baseVec = { 1, 2, 3 };
        int[] outVec = { 0, 0, 0 };
        EnemyMath.AddScaled(baseVec, direction, 1, outVec);
        Assert.Equal(new[] { 1, 2, 3 }, baseVec);
        Assert.Equal(new[] { 2, 3, 4 }, outVec);
        Assert.Equal(new[] { 0x10000, 0x10000, 0x10000 }, direction);
    }

    [Fact]
    public void AirborneType25Dive_EnterDeathTumbleThenTick_UpdatesInPlaceVectorsInDependencyOrder()
    {
        const int startX = 0x1000;
        const int startY = 0x20000;
        var enemy = new HoverEnemy
        {
            Type = 0x25,
            FA = 0,
            F4 = 0x2000,
            F68 = 0x10000,
            Pos = new[] { startX, startY, 0 },
            Dir = new[] { 0x10000, 0, 0 },
        };

        // gHandleTumblingFlyer.c:74-91: type 0x25 skips the 10/16 gate, sets state 3,
        // DC = (Dir * F4) >> 16 = (8192, 0, 0), and draws three spin rates (0x800 -> 0).
        int[] entryDraws = { 0x800, 0x800, 0x800 };
        int entryIndex = 0;
        bool entered = HoverEnemyTick.EnterDeathTumble(enemy, () => entryDraws[entryIndex++]);

        Assert.True(entered);
        Assert.Equal(3, entryIndex);
        Assert.Equal(3, enemy.FA);
        Assert.Equal(8192, enemy.DC[0]);
        Assert.Equal(new[] { 0, 0, 0 }, enemy.E8);

        // gUpdateHoverEnemy.c:247-249,278-289 with dt=4 (c3 = 4 << 8 = 1024) and next draw 3:
        // 1. ground + (f68 >> 1) < pos.y (0 + 0x8000 < 0x20000) -> stays airborne in state 3
        // 2. E8 = E8 + mid32(DC * -0x400) -> E8.x = 0 + ((8192 * -1024) >> 16) = -128; draw 3 -> E8.y -= 0
        // 3. DC = DC + mid32(E8 * c3) -> DC.x = 8192 + ((-128 * 1024) >> 16) = 8190
        // 4. Pos = Pos + mid32(DC * c3) -> dPos.x = (8190 * 1024) >> 16 = 127
        var world = new DiveWorld(groundHeight: 0, nextRandom: 3);
        HoverEnemyTick.Tick(enemy, 4, world);

        Assert.Equal(1, world.RandomDraws);
        Assert.Equal(3, enemy.FA);
        Assert.Equal(-128, enemy.E8[0]);
        Assert.Equal(8190, enemy.DC[0]);
        Assert.Equal(127, enemy.Pos[0] - startX);
    }

    private sealed class DiveWorld : IHoverEnemyWorld
    {
        private readonly int _groundHeight;
        private readonly int _nextRandom;
        public int RandomDraws { get; private set; }

        public DiveWorld(int groundHeight, int nextRandom)
        {
            _groundHeight = groundHeight;
            _nextRandom = nextRandom;
        }

        public int NextRandom()
        {
            RandomDraws++;
            return _nextRandom;
        }

        public int GetGroundHeight(int[] pos) => _groundHeight;
        public int SampleHeightBilinear(int[] pos) => throw new NotSupportedException();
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
