using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 334 (remaining arm): the production wiring of the func_800620D8 pair-test adapter
/// <see cref="CollisionGridPairs.TestEntityPairCollision"/> (src/FutureCop.Game/CollisionGridPairs.cs:279)
/// through the real cell producer <see cref="PlayerCollisionCandidates.Update"/>
/// (func_80062FB4: the gather, the grid step and the func_80062614 sweep, which dispatches each
/// admitted pair to the whole of func_800620D8 - the :76-90 append and then the :91-100 narrow
/// phase with the message-11 exchange, PlayerCollisionCandidates.cs:176-182 at this base).
/// <para>
/// Every arm but the null-argument and same-entity ones drives the real producer
/// (<see cref="PlayerCollisionCandidates.Update"/>) with a collision list, a clip session and a
/// coverage view, and asserts the consumer outcome on the receiving entities themselves - message
/// and target identity, not method presence or mock calls. The dispatch of a rejected pair is
/// witnessed by the message-10 approvals the traversal asks for
/// (gProcessCellCollisionPairs.c:50-51), so a silent consumer is proven to have been reached.
/// </para>
/// <para>
/// Arm census against the original C (gTestEntityPairCollision.c at reference
/// b0b3084dbdc67f316ce746b6da90429d120397e7): the C embeds the coord in the object and has no
/// world parameter, so the null-world and null-coordinate arms are port boundary arms; it has no
/// self-pair guard, and the port's D_800A8F90 build lists each entity once, so the same-entity arm
/// is pinned at the adapter boundary too. The round-8 traversal cases themselves stay in
/// <see cref="CollisionGridPairTraversalTests"/>; this suite adds only the producer-to-consumer
/// path.
/// </para>
/// </summary>
public sealed class EntityPairCollisionProductionTests
{
    /// <summary>The ground anchor both view words sit on; entities placed at it land in cell
    /// (column 8, row 8) of the 20x20 clip grid of a one-player mode-0 session.</summary>
    private const int Base = 0x100000;

    /// <summary>
    /// A list member that records the messages it receives with the partner identity. Message 10
    /// answers <see cref="Approve10"/> (the rec_callback stand-in of the round-8 harness);
    /// message 11 is recorded and answers 0.
    /// </summary>
    private sealed class PairProbe : LiveEntity
    {
        public override int RecordId => 0;
        public override int DispatchType => 5;
        public override (int X, int Z) GroundPosition => (Coord?.X ?? 0, Coord?.Z ?? 0);

        public List<(int Message, LiveEntity? Partner)> Received { get; } = new();

        public int Approve10 { get; set; } = 1;

        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            if (message == 10 && data is LiveEntity partner10)
            {
                Received.Add((10, partner10));
                return Approve10;
            }
            if (message == 11 && data is LiveEntity partner11)
            {
                Received.Add((11, partner11));
                return 0;
            }
            return BaseHandler(message, this, world, data);
        }
    }

    /// <summary>Runs the real producer over the given list entries and returns its outputs.</summary>
    private static (PlayerCollisionCandidates Candidates, CollisionCellGrid Grid) Run(
        params (LiveEntity Entity, CollisionCoord Coord)[] entries)
    {
        var world = new EntityWorld();
        var list = new List<CollisionListEntry>();
        foreach (var (entity, coord) in entries)
        {
            if (entity.RuntimeId <= 0) world.Spawn(entity);
            list.Add(new CollisionListEntry(entity, coord));
        }
        var candidates = new PlayerCollisionCandidates();
        var masks = Enumerable.Repeat(0xFFFF, 25).ToArray();
        var view0 = new CollisionView(new CameraGroundAnchorPair(Base, Base), masks);
        var session = new CollisionGridSession(0, 1, 60, 60, 2);
        var grid = candidates.Update(world, list, session, view0, default);
        return (candidates, grid);
    }

    private static PairProbe Probe(uint flags, int x = Base, int z = Base, int radius = 0x100) =>
        new() { Flags = flags, Coord = new CollisionCoord(x, 0, z, radius, 0x10, 0x10) };

    private static void AssertSingleMessage10(PairProbe probe, LiveEntity partner)
    {
        var entry = Assert.Single(probe.Received);
        Assert.Equal(10, entry.Message);
        Assert.Same(partner, entry.Partner);
    }

    [Fact]
    public void NullWorldThrowsAtTheAdapterBoundary()
    {
        // The producer always passes its live world, so this arm is pinned at the adapter
        // boundary: gTestEntityPairCollision.c has no world parameter at all - the port adds one
        // for the message dispatch and refuses a null one (CollisionGridPairs.cs:281-283).
        var world = new EntityWorld();
        var probe = new PairProbe();
        Assert.Throws<ArgumentNullException>(() =>
            CollisionGridPairs.TestEntityPairCollision(null!, probe, probe, 0x200));
        Assert.Throws<ArgumentNullException>(() =>
            CollisionGridPairs.TestEntityPairCollision(world, null!, probe, 0x200));
        Assert.Throws<ArgumentNullException>(() =>
            CollisionGridPairs.TestEntityPairCollision(world, probe, null!, 0x200));
    }

    [Fact]
    public void MismatchedKindAppendsNoTargetButExchangesMessage11()
    {
        // Through the real producer. The combined word carries the append pair 0x40000040 and
        // the :75 bit 0x200, but neither side is the type-1 owner gTestEntityPairCollision.c:77-78
        // selects, so the append finds no player bucket to write - retail would index the +0xAC
        // word of another class here, and the port has no counterpart (RecordPair). The message
        // half does not check the kind, so the colliding pair still exchanges message 11 with
        // the partner as the data (:98-100).
        var p1 = Probe(0x40000200);
        var p2 = Probe(0x40);
        var (candidates, grid) = Run((p1, p1.Coord!.Value), (p2, p2.Coord!.Value));

        Assert.Equal(2, grid.NodeCount);
        Assert.Equal(0, candidates[0].Count);                       // no target: mismatched kind
        Assert.Equal(0, candidates[1].Count);
        var hit1 = Assert.Single(p1.Received);                      // ... but the message half ran
        Assert.Equal(11, hit1.Message);
        Assert.Same(p2, hit1.Partner);
        var hit2 = Assert.Single(p2.Received);
        Assert.Equal(11, hit2.Message);
        Assert.Same(p1, hit2.Partner);
    }

    [Fact]
    public void SameEntityExchangesMessage11WithItselfAtTheAdapterBoundary()
    {
        // gTestEntityPairCollision.c:35-108 has no self-pair guard: a pair (a, a) runs the narrow
        // phase on the one coord and exchanges message 11 with itself (:98-100). The producer
        // cannot create this arm - the port's D_800A8F90 build lists each entity once
        // (LevelScene.BuildCollisionList census: world.Active, the registry, the captain proxy
        // and the player slots are each unique) - so it is pinned at the adapter boundary.
        var world = new EntityWorld();
        var probe = Probe(0x200);
        CollisionGridPairs.TestEntityPairCollision(world, probe, probe, 0x200);

        Assert.Equal(2, probe.Received.Count);
        Assert.All(probe.Received, r =>
        {
            Assert.Equal(11, r.Message);
            Assert.Same(probe, r.Partner);
        });
    }

    [Fact]
    public void NonCollidingPairDispatchesButDeliversNothing()
    {
        // Through the real producer: both entities enter the same cell, the traversal dispatches
        // the pair - witnessed by the message-10 approvals their 0x800000 gate flags ask for,
        // gProcessCellCollisionPairs.c:50-51 - and the broad phase rejects it
        // (gTestEntityPairCollision.c:58-59: dist - radius = 0x4E00 >= 0x4000), so no message 11
        // and no candidate target follow.
        var p1 = Probe(0x800200);
        var p2 = Probe(0x800200, x: Base + 0x5000);
        var (candidates, grid) = Run((p1, p1.Coord!.Value), (p2, p2.Coord!.Value));

        Assert.Equal(2, grid.NodeCount);
        AssertSingleMessage10(p1, p2);                              // dispatch witnesses
        AssertSingleMessage10(p2, p1);
        Assert.Equal(0, candidates[0].Count);
        Assert.Equal(0, candidates[1].Count);
    }

    [Fact]
    public void NullCoordinateStopsTheMessageHalfAtTheAdapter()
    {
        // Through the real producer: the gather places an entity by its list coord, so an entity
        // whose own PairCoord is null still enters the grid and the traversal dispatches its pair
        // (witnessed by the message-10 approvals); the adapter's null-coordinate gate
        // (CollisionGridPairs.cs:287, the port assumption CollisionCellGrid.Insert documents)
        // then stops the message half. The C embeds the coord in the object
        // (gTestEntityPairCollision.c:4), so it has no such arm; the port models an absent coord
        // record as null.
        var withCoord = Probe(0x800200);
        var withoutCoord = new PairProbe { Flags = 0x800200 };     // PairCoord null
        var entryCoord = new CollisionCoord(Base, 0, Base, 0x100, 0x10, 0x10);
        var (candidates, grid) = Run((withCoord, withCoord.Coord!.Value), (withoutCoord, entryCoord));

        Assert.Equal(2, grid.NodeCount);
        AssertSingleMessage10(withCoord, withoutCoord);             // dispatch witnesses
        AssertSingleMessage10(withoutCoord, withCoord);
        Assert.Equal(0, candidates[0].Count);
        Assert.Equal(0, candidates[1].Count);

        // The same arm directly at the adapter boundary: no throw, no message.
        var world = new EntityWorld();
        var probe = new PairProbe { Flags = 0x200 };
        CollisionGridPairs.TestEntityPairCollision(world, probe, withCoord, 0x200);
        Assert.Empty(probe.Received);
    }

    [Fact]
    public void RejectedPairDeliversNoMessage()
    {
        // Through the real producer: the pair passes the :75 gate and the broad phase
        // (dist - radius = -0x1000 < 0x4000, d = -0x1000 < 0) but the width box rejects it
        // (gTestEntityPairCollision.c:92: dist 0x3000 >= (w1 + w2) << 4 = 0x200), so the narrow
        // phase never runs and no message 11 follows; the message-10 approvals witness the
        // dispatch.
        var p1 = Probe(0x800200, radius: 0x2000);
        var p2 = Probe(0x800200, x: Base + 0x3000, radius: 0x2000);
        var (candidates, grid) = Run((p1, p1.Coord!.Value), (p2, p2.Coord!.Value));

        Assert.Equal(2, grid.NodeCount);
        AssertSingleMessage10(p1, p2);                              // dispatch witnesses
        AssertSingleMessage10(p2, p1);
        Assert.Equal(0, candidates[0].Count);
        Assert.Equal(0, candidates[1].Count);
    }

    [Fact]
    public void Flag0x40Without0x200ProducesNoTarget()
    {
        // Through the real producer: the combined word carries the partner append bit 0x40 and
        // reaches the pair test on the traversal's other mask bit 0x2000 alone, but
        // gTestEntityPairCollision.c:75 gates both halves on 0x200 - the :76-90 append sits
        // inside it - so the pair produces no candidate target and no message 11, while the
        // message-10 approvals witness the dispatch.
        var p1 = Probe(0x802040);                                   // gate | 0x2000 | 0x40
        var p2 = Probe(0x800000);                                   // gate only
        var (candidates, grid) = Run((p1, p1.Coord!.Value), (p2, p2.Coord!.Value));

        Assert.Equal(2, grid.NodeCount);
        AssertSingleMessage10(p1, p2);                              // dispatch witnesses
        AssertSingleMessage10(p2, p1);
        Assert.Equal(0, candidates[0].Count);
        Assert.Equal(0, candidates[1].Count);
    }

    [Fact]
    public void PlayerPairAppendsTheTargetWithPartnerIdentity()
    {
        // Through the real producer: the player slot carries 0x40000000 and the :75 bit 0x200,
        // the partner carries the append bit 0x40, and the colliding coords put d below 0x1800,
        // so :76-90 appends the partner to the player's bucket with its +0x08 id and the partner
        // itself (gTestEntityPairCollision.c:86-89). The message half stops at the adapter's
        // null-coordinate gate: the player slot carries no PairCoord at this base (the gather
        // places it from the walker body), as the PlayerCollisionCandidates class remark
        // documents.
        var player = new PlayerUnit(77, 0, 0, 0, 100) { SlotC1 = 0, Flags = 0x40000200, RuntimeId = 77 };
        var partner = Probe(0x40);
        var playerCoord = new CollisionCoord(Base, 0, Base, 0x100, 0x10, 0x10);
        var (candidates, grid) = Run((player, playerCoord), (partner, partner.Coord!.Value));

        Assert.Equal(2, grid.NodeCount);
        var bucket = candidates[0];
        Assert.Equal(1, bucket.Count);
        Assert.Equal(partner.RuntimeId, bucket.Entries[0].Id);
        Assert.Same(partner, bucket.Entries[0].Target);
        Assert.Empty(partner.Received);             // no gate flags asked, no message 11 delivered
    }
}
