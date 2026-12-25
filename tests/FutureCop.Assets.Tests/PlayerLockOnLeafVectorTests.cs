using FutureCop.Game;
using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Ports of the C host leaf checks in future-cop-lapd-ps1 tests/host/leaf_lock_on_harness.c to
/// <see cref="PlayerAim.Acquire"/>:
/// <list type="bullet">
/// <item>test_nearest_opponent (@leaf 8006C224, gFindNearestOpposingEntity.c:54-92) -> the
/// eligibility filters, the strict nearest scan and the exclusion inside Acquire.</item>
/// <item>test_player_lock_on (@leaf 8006C34C, gAcquirePlayerLockOnTarget.c:51-68) -> the
/// exclusion bookkeeping, the failed-cycle retention and the acquire cone boundary.</item>
/// </list>
/// Every expected value is copied verbatim from that harness, which asserts it against the
/// unchanged decomp units compiled with gcc 2.7.2 and run under qemu-mipsel; none was produced by
/// this port. The harness fills control->unk70 (exclusion), unk6C (target) and unk68 (id) directly;
/// PlayerAim keeps that state private, so the same states are reached through its public API and
/// the exclusion is observed through the scan it affects. Acquire's <c>automatic</c> is the mode
/// byte arg1: true is a nonzero byte (func_800588D4), false a zero low byte (gWeaponSlotInput).
/// The seeker's heading_x / alternate_x word is <see cref="MechBody.AxisX"/>.
/// </summary>
public sealed class PlayerLockOnLeafVectorTests
{
    private const int Q16 = 0x10000;
    private const int LockRange = 0x18000;
    private const int LockCone = 0xF9EE;

    private sealed class Opponent : LiveEntity
    {
        public Opponent(int x, int z)
        {
            X = x;
            Z = z;
        }

        public int X { get; set; }
        public int Z { get; set; }

        public override int RecordId => 0;

        public override int DispatchType => 0;

        public override (int X, int Z) GroundPosition => (X, Z);

        public override int HandleMessage(int message, EntityWorld world, object? data) => 0;
    }

    private static MechBody Seeker(int axisX = Q16) => new() { AxisX = axisX };

    private static (LiveEntity Entity, int Team, int Id) Foe(Opponent entity, int id, int team = 2) =>
        (entity, team, id);

    // func_8006C224: gFindNearestOpposingEntity.c:67-81 rejection filters and :86 strict nearest scan.
    [Fact]
    public void NearestOpponent_SkipsAllyInactiveFlaggedAndOutOfCone()
    {
        var body = Seeker();
        var seeker = new Opponent(0, 0);
        var ally = new Opponent(Q16 / 4, 0);
        var inactive = new Opponent(Q16 / 4, 0);
        var hidden = new Opponent(Q16 / 4, 0);
        var side = new Opponent(0, Q16 / 4);
        var far = new Opponent(Q16, 0);
        var near = new Opponent(Q16 / 2, 0);
        var tied = new Opponent(Q16 / 2, 0);
        var aim = new PlayerAim();

        aim.Acquire(body, 1, Array.Empty<(LiveEntity, int, int)>(), automatic: true);
        Assert.Null(aim.Target); // "empty candidate list has no target"

        var candidates = new[]
        {
            Foe(seeker, 80, 1), Foe(ally, 81, 1), Foe(inactive, 0), Foe(hidden, 83), Foe(side, 84),
            Foe(far, 85), Foe(near, 86), Foe(tied, 87),
        };
        foreach (uint rejected in new uint[] { 1, 4, 0x20000 })
        {
            hidden.Flags = rejected;
            aim.Acquire(body, 1, candidates, automatic: true);
            Assert.Same(near, aim.Target); // "ignore ally, zero id, each rejection flag and out-of-cone candidate"
        }

        hidden.Flags = 0x2;
        aim.Acquire(body, 1, candidates, automatic: true);
        Assert.Same(hidden, aim.Target); // "an unrelated flag does not exclude the closest opponent"
    }

    // func_8006C224: gFindNearestOpposingEntity.c:86 `result < bestDist` and :73 exclusion.
    [Fact]
    public void NearestOpponent_StrictTieOrderingAndExclusion()
    {
        var body = Seeker();
        var seeker = new Opponent(0, 0);
        var ally = new Opponent(Q16 / 4, 0);
        var inactive = new Opponent(Q16 / 4, 0);
        var hidden = new Opponent(Q16 / 4, 0);
        var side = new Opponent(0, Q16 / 4);
        var far = new Opponent(Q16, 0);
        var near = new Opponent(Q16 / 2, 0);
        var tied = new Opponent(Q16 / 2, 0);
        var aim = new PlayerAim();
        // The harness reaches these checks after its rejection-flag loop, which leaves 0x20000 set.
        hidden.Flags = 0x20000;
        (LiveEntity, int, int)[] List(int inactiveId) => new[]
        {
            Foe(seeker, 80, 1), Foe(ally, 81, 1), Foe(inactive, inactiveId), Foe(hidden, 83),
            Foe(side, 84), Foe(far, 85), Foe(near, 86), Foe(tied, 87),
        };

        aim.Acquire(body, 1, List(0), automatic: true);
        Assert.Same(near, aim.Target); // the first of two equally near opponents wins

        aim.Acquire(body, 1, List(0), automatic: false);
        Assert.Same(tied, aim.Target); // "excluding the first equally near opponent selects the second"

        aim.Acquire(body, 1, List(-1), automatic: false);
        Assert.Same(near, aim.Target); // "a negative id is also inactive"
    }

    // func_8006C224: gFindNearestOpposingEntity.c:86 with bestDist = maxDist; the port fixes the cap at
    // Range 0x18000, so the harness's "no eligible opponent strictly inside the range cap" case is
    // driven with the cap entity of test_player_lock_on (x == LOCK_RANGE, id 94).
    [Fact]
    public void NearestOpponent_RangeCapIsStrict()
    {
        var body = Seeker();
        var cap = new Opponent(LockRange, 0);
        var far = new Opponent(Q16, 0);
        var aim = new PlayerAim();

        aim.Acquire(body, 1, new[] { Foe(cap, 94) }, automatic: true);
        Assert.Null(aim.Target); // "distance exactly at the range cap is rejected"

        aim.Acquire(body, 1, new[] { Foe(cap, 94), Foe(far, 85) }, automatic: true);
        Assert.Same(far, aim.Target);
    }

    // func_8006C34C: gAcquirePlayerLockOnTarget.c:57-66 exclusion, cycling, id snapshot and retention.
    [Fact]
    public void PlayerLockOn_DropsStaleExclusionCyclesAndRetainsOnFailure()
    {
        var body = Seeker();
        var near = new Opponent(Q16 / 2, 0);
        var far = new Opponent(3 * Q16 / 4, 0);
        var other = new Opponent(Q16, 0);
        var cap = new Opponent(LockRange, 0);
        var aim = new PlayerAim();
        (LiveEntity, int, int)[] List(int farId) => new[] { Foe(cap, 94), Foe(far, farId), Foe(near, 92) };

        // The harness prefills control.exclude = &near with no target (unk6C = 0, unk68 = -7). The
        // port reaches that state when the locked target goes away after a cycle.
        aim.Acquire(body, 1, List(93), automatic: true);
        Assert.Same(near, aim.Target);
        aim.Acquire(body, 1, List(93), automatic: false);
        Assert.Same(far, aim.Target);
        aim.CheckIdentity(999);
        Assert.Null(aim.Target);

        aim.Acquire(body, 1, List(93), automatic: true);
        Assert.Same(near, aim.Target); // "initial acquisition drops stale exclusion"
        aim.CheckIdentity(92);
        Assert.Same(near, aim.Target); // "initial acquisition snapshots target id"

        aim.Acquire(body, 1, List(93), automatic: false);
        Assert.Same(far, aim.Target); // "a zero low byte cycles to the other opponent"
        aim.CheckIdentity(93);
        Assert.Same(far, aim.Target); // "cycling snapshots replacement id"

        aim.Acquire(body, 1, List(97), automatic: true);
        Assert.Same(far, aim.Target); // "nonzero mode uses the existing exclusion for this scan"
        aim.CheckIdentity(97);
        Assert.Same(far, aim.Target); // "reacquisition refreshes the id of the same slot"

        aim.Acquire(body, 1, List(97), automatic: true);
        Assert.Same(near, aim.Target); // "nonzero mode clears exclusion on success"

        aim.Acquire(body, 1, List(97), automatic: false);
        Assert.Same(far, aim.Target);
        aim.Acquire(body, 1, new[] { Foe(cap, 94), Foe(far, 97) }, automatic: false);
        Assert.Same(far, aim.Target); // "failed cycle preserves the previous target"
        aim.CheckIdentity(97);
        Assert.Same(far, aim.Target); // "failed cycle preserves the previous id"

        // "failed cycle still records the previous target": the harness reads control.exclude; here the
        // lingering exclusion of far lets the farther newcomer win a nonzero-mode scan.
        aim.Acquire(body, 1, new[] { Foe(cap, 94), Foe(other, 95), Foe(far, 97) }, automatic: true);
        Assert.Same(other, aim.Target);
    }

    // func_8006C34C: gAcquirePlayerLockOnTarget.c:60 cone 0xF9EE through func_8004E5F0; near at x = Q16 / 2
    // gives distance 0x8000, dot = AxisX >> 1 and score = (AxisX >> 1) << 1.
    [Theory]
    [InlineData(LockCone - 2, 0)] // "initial scan just outside the lock-on cone finds nothing"
    [InlineData(LockCone, 92)] // "initial scan exactly on the lock-on cone accepts the target"
    public void PlayerLockOn_ConeBoundary(int axisX, int expectedId)
    {
        var body = Seeker(axisX);
        var near = new Opponent(Q16 / 2, 0);
        var aim = new PlayerAim();

        aim.Acquire(body, 1, new[] { Foe(near, 92) }, automatic: true);
        if (expectedId == 0)
        {
            Assert.Null(aim.Target);
            return;
        }

        Assert.Same(near, aim.Target);
        aim.CheckIdentity(expectedId);
        Assert.Same(near, aim.Target); // "cone-boundary acquisition stores the id"
    }
}
