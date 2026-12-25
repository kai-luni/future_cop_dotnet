using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 334: transfer of the round-8 QEMU cases of both collision-list traversals -
/// tests/host/leaf_entity_r8_harness.c, test_800623FC (:426-488) and test_80062504 (:491-536) -
/// to the managed production path, plus reachable producer -&gt; consumer tests over the real
/// grid step of gBuildSingleViewObjectGrid (func_80062C3C) and gBuildDualViewObjectListsAndGrid
/// (func_80062874).
/// <para>
/// The traversal vectors are transferred at the traversal boundary
/// (<see cref="CollisionGridPairs.ProcessCellCollisionPairs"/> /
/// <see cref="CollisionGridPairs.ProcessAdjacentCellCollisionPairs"/>, which take the cell node
/// lists directly): the harness walks raw object buffers whose id word is zero and which can
/// carry flag 0x4, and both reach the pair test there - retail gates neither at the traversal.
/// The producer-side gates (positive +0x08 id, the flag-4 skip, hit-or-0x100) stay in
/// <see cref="CollisionCellGrid"/>, where gBuildSingleViewObjectGrid.c:99,136-143 and
/// gBuildDualViewObjectListsAndGrid.c:128,257-258 keep them, and the producer -&gt; consumer
/// tests below drive exactly that path with the inputs the producers admit.
/// </para>
/// <para>
/// The probes are the managed counterpart of the harness's zeroed obj buffers with their
/// rec_callback stand-in (leaf_entity_r8_harness.c:408-421): the walked objects are inputs, the
/// service under test is the production code of src/FutureCop.Game/CollisionGridPairs.cs.
/// Expectations are transcribed from the harness FCK_EQ/expect lines cited per case.
/// </para>
/// </summary>
public class CollisionGridPairTraversalTests
{
    // ---- fixtures (the harness's obj buffers, Link lists and call log) ----------------------

    private sealed class PairLog
    {
        public readonly record struct Entry(string Kind, LiveEntity Self, LiveEntity Other, uint Flags);

        public List<Entry> Entries { get; } = new();

        public void Callback(LiveEntity self, LiveEntity other) => Entries.Add(new("callback", self, other, 0));

        public void Message11(LiveEntity self, LiveEntity other) => Entries.Add(new("message11", self, other, 0));

        public void Pair(LiveEntity a, LiveEntity b, uint flags) => Entries.Add(new("pair", a, b, flags));

        /// <summary>The rec_pair stand-in of leaf_entity_r8_harness.c:138-142.</summary>
        public CollisionPairTest Recorder => (_, a, b, flags) => Pair(a, b, flags);
    }

    /// <summary>
    /// A walked object: the harness's zeroed obj word buffer with rec_callback at +0x04. The id
    /// word (+0x08) stays 0 unless the test spawns the probe into an <see cref="EntityWorld"/>,
    /// exactly like init_objects (:408-421); the +0x24 flags are set per case.
    /// </summary>
    private sealed class PairProbe : LiveEntity
    {
        private readonly PairLog _log;

        public PairProbe(PairLog log) => _log = log;

        public override int RecordId => 0;                       // harness: the zeroed +0x14 word
        public override int DispatchType => 0;                   // harness: the zeroed +0x16 byte
        public override (int X, int Z) GroundPosition => (Coord?.X ?? 0, Coord?.Z ?? 0);

        /// <summary>The rec_callback verdict (:215-221): approve unless the case denies or clears.</summary>
        public Func<PairProbe, LiveEntity, int>? Message10 { get; set; }

        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            if (message == 10 && data is LiveEntity partner)
            {
                _log.Callback(this, partner);
                return Message10?.Invoke(this, partner) ?? 1;    // rec_callback: self != deny_self
            }
            if (message == 11 && data is LiveEntity other)
            {
                _log.Message11(this, other);
                return 0;
            }
            return BaseHandler(message, this, world, data);
        }
    }

    /// <summary>init_objects (:408-421): four zeroed objects with the given +0x24 flags.</summary>
    private static PairProbe[] Objects(PairLog log, params uint[] flags) =>
        flags.Select(f => new PairProbe(log) { Flags = f }).ToArray();

    /// <summary>The harness's Link chain (:405, :431-433): a list in the given object order.</summary>
    private static CollisionGridNode List(params LiveEntity[] objects)
    {
        CollisionGridNode? head = null;
        for (int i = objects.Length - 1; i >= 0; i--)
            head = new CollisionGridNode(objects[i], head);
        return head!;
    }

    private static void AssertPair(PairLog.Entry e, LiveEntity a, LiveEntity b, uint flags)
    {
        Assert.Equal("pair", e.Kind);
        Assert.Same(a, e.Self);
        Assert.Same(b, e.Other);
        Assert.Equal(flags, e.Flags);
    }

    private static void AssertCallback(PairLog.Entry e, LiveEntity self, LiveEntity other)
    {
        Assert.Equal("callback", e.Kind);
        Assert.Same(self, e.Self);
        Assert.Same(other, e.Other);
    }

    private static void AssertMessage11(PairLog.Entry e, LiveEntity self, LiveEntity other)
    {
        Assert.Equal("message11", e.Kind);
        Assert.Same(self, e.Self);
        Assert.Same(other, e.Other);
    }

    // ---- test_800623FC (leaf_entity_r8_harness.c:426-488) -----------------------------------

    [Fact]
    public void SameCell_MaskCarriedByFirstObjectFiltersThirdPair()
    {
        // harness :435-440: init_objects(0x200, 0x1, 0x4, 0); pair (1,2) is filtered. Object 2
        // carries flag 0x4 and still reaches the pair test here - the traversal boundary the lead
        // decision authorises; the producer gate of flag 4 is proven below at the producer.
        var log = new PairLog();
        var obj = Objects(log, 0x200, 0x1, 0x4);
        CollisionGridPairs.ProcessCellCollisionPairs(List(obj[0], obj[1], obj[2]), new EntityWorld(), log.Recorder);
        Assert.Equal(2, log.Entries.Count);                     // FCK_EQ(ncalls, 2, "two of three pairs pass")
        AssertPair(log.Entries[0], obj[0], obj[1], 0x201);      // expect(0, C_PAIR, O(0), O(1), 0x201)
        AssertPair(log.Entries[1], obj[0], obj[2], 0x204);      // expect(1, C_PAIR, O(0), O(2), 0x204)
    }

    [Fact]
    public void SameCell_MaskCarriedByLastObjectOnly()
    {
        // harness :442-447: init_objects(0, 0, 0x2000, 0).
        var log = new PairLog();
        var obj = Objects(log, 0, 0, 0x2000);
        CollisionGridPairs.ProcessCellCollisionPairs(List(obj[0], obj[1], obj[2]), new EntityWorld(), log.Recorder);
        Assert.Equal(2, log.Entries.Count);                     // FCK_EQ(ncalls, 2)
        AssertPair(log.Entries[0], obj[0], obj[2], 0x2000);     // expect(0, C_PAIR, O(0), O(2), 0x2000)
        AssertPair(log.Entries[1], obj[1], obj[2], 0x2000);     // expect(1, C_PAIR, O(1), O(2), 0x2000)
    }

    [Fact]
    public void SameCell_ApprovalOrderLeftThenRightThenPair()
    {
        // harness :449-457: init_objects(0x800200, 0x800000, 0, 0).
        var log = new PairLog();
        var obj = Objects(log, 0x800200, 0x800000, 0);
        CollisionGridPairs.ProcessCellCollisionPairs(List(obj[0], obj[1], obj[2]), new EntityWorld(), log.Recorder);
        Assert.Equal(5, log.Entries.Count);                     // FCK_EQ(ncalls, 5)
        AssertCallback(log.Entries[0], obj[0], obj[1]);         // expect(0, C_CALLBACK, 10, O(0), O(1))
        AssertCallback(log.Entries[1], obj[1], obj[0]);         // expect(1, C_CALLBACK, 10, O(1), O(0))
        AssertPair(log.Entries[2], obj[0], obj[1], 0x800200);   // expect(2, C_PAIR, O(0), O(1), 0x800200)
        AssertCallback(log.Entries[3], obj[0], obj[2]);         // expect(3, C_CALLBACK, 10, O(0), O(2))
        AssertPair(log.Entries[4], obj[0], obj[2], 0x800200);   // expect(4, C_PAIR, O(0), O(2), 0x800200)
    }

    [Fact]
    public void SameCell_LeftVetoEndsBothOfItsPairs()
    {
        // harness :459-465: init_objects(0x800200, 0x800000, 0, 0); deny_self = obj[0].
        var log = new PairLog();
        var obj = Objects(log, 0x800200, 0x800000, 0);
        obj[0].Message10 = (_, _) => 0;                         // rec_callback: self == deny_self
        CollisionGridPairs.ProcessCellCollisionPairs(List(obj[0], obj[1], obj[2]), new EntityWorld(), log.Recorder);
        Assert.Equal(2, log.Entries.Count);                     // FCK_EQ(ncalls, 2, "left veto ends both of its pairs")
        AssertCallback(log.Entries[0], obj[0], obj[1]);         // expect(0, C_CALLBACK, 10, O(0), O(1))
        AssertCallback(log.Entries[1], obj[0], obj[2]);         // expect(1, C_CALLBACK, 10, O(0), O(2))
    }

    [Fact]
    public void SameCell_RightVetoSuppressesOnlyItsPair()
    {
        // harness :466-471: init_objects(0x200, 0x800000, 0, 0); deny_self = obj[1].
        var log = new PairLog();
        var obj = Objects(log, 0x200, 0x800000, 0);
        obj[1].Message10 = (_, _) => 0;
        CollisionGridPairs.ProcessCellCollisionPairs(List(obj[0], obj[1], obj[2]), new EntityWorld(), log.Recorder);
        Assert.Equal(2, log.Entries.Count);                     // FCK_EQ(ncalls, 2, "right veto suppresses only its pair")
        AssertCallback(log.Entries[0], obj[1], obj[0]);         // expect(0, C_CALLBACK, 10, O(1), O(0))
        AssertPair(log.Entries[1], obj[0], obj[2], 0x200);      // expect(1, C_PAIR, O(0), O(2), 0x200)
    }

    [Fact]
    public void SameCell_RightFlagsRereadAfterLeftCallbackCombinedWordKept()
    {
        // harness :473-481: init_objects(0x800200, 0x800000, 0, 0); clear_partner = obj[0];
        // n[1].next = 0 (the list is obj0 -> obj1). rec_callback clears the partner's 0x800000
        // when self == clear_partner, so the right object no longer asks for approval, while the
        // combined word handed on is the one computed before the callback.
        var log = new PairLog();
        var obj = Objects(log, 0x800200, 0x800000, 0);
        obj[0].Message10 = (_, partner) =>
        {
            partner.Flags &= ~LiveEntity.PairGateFlag;          // W(other, 0x24) &= ~0x800000
            return 1;
        };
        CollisionGridPairs.ProcessCellCollisionPairs(List(obj[0], obj[1]), new EntityWorld(), log.Recorder);
        Assert.Equal(2, log.Entries.Count);                     // FCK_EQ(ncalls, 2, "partner no longer asks for approval")
        AssertCallback(log.Entries[0], obj[0], obj[1]);         // expect(0, C_CALLBACK, 10, O(0), O(1))
        AssertPair(log.Entries[1], obj[0], obj[1], 0x800200);   // expect(1, C_PAIR, O(0), O(1), 0x800200)
    }

    [Fact]
    public void SameCell_SingleObjectHasNoPair()
    {
        // harness :483-487: init_objects(0x2200, 0, 0, 0); n[0].next = 0.
        var log = new PairLog();
        var obj = Objects(log, 0x2200);
        CollisionGridPairs.ProcessCellCollisionPairs(List(obj[0]), new EntityWorld(), log.Recorder);
        Assert.Empty(log.Entries);                              // FCK_EQ(ncalls, 0, "single object")
    }

    // ---- test_80062504 (leaf_entity_r8_harness.c:491-536) -----------------------------------

    [Fact]
    public void Adjacent_FullProductInListOrder()
    {
        // harness :501-507: init_objects(0x200, 0x2000, 0x1, 0x2) over a[0..1] x b[0..1].
        var log = new PairLog();
        var obj = Objects(log, 0x200, 0x2000, 0x1, 0x2);
        CollisionGridPairs.ProcessAdjacentCellCollisionPairs(List(obj[0], obj[1]), List(obj[2], obj[3]),
            new EntityWorld(), log.Recorder);
        Assert.Equal(4, log.Entries.Count);                     // FCK_EQ(ncalls, 4, "every cross pair")
        AssertPair(log.Entries[0], obj[0], obj[2], 0x201);      // expect(0, C_PAIR, O(0), O(2), 0x201)
        AssertPair(log.Entries[1], obj[0], obj[3], 0x202);      // expect(1, C_PAIR, O(0), O(3), 0x202)
        AssertPair(log.Entries[2], obj[1], obj[2], 0x2001);     // expect(2, C_PAIR, O(1), O(2), 0x2001)
        AssertPair(log.Entries[3], obj[1], obj[3], 0x2002);     // expect(3, C_PAIR, O(1), O(3), 0x2002)
    }

    [Fact]
    public void Adjacent_OneByOneListsPairAcrossOnly()
    {
        // harness :509-514: init_objects(0x2200, 0x2200, 0, 0); a[1].next = 0; the call is
        // gProcessAdjacentCellCollisionPairs(&a[1], &b[1]) - one object per list.
        var log = new PairLog();
        var obj = Objects(log, 0x2200, 0x2200, 0, 0);
        CollisionGridPairs.ProcessAdjacentCellCollisionPairs(List(obj[1]), List(obj[3]),
            new EntityWorld(), log.Recorder);
        Assert.Single(log.Entries);                             // FCK_EQ(ncalls, 1, "one by one")
        AssertPair(log.Entries[0], obj[1], obj[3], 0x2200);     // expect(0, C_PAIR, O(1), O(3), 0x2200)
    }

    [Fact]
    public void Adjacent_MaskIsTestedBeforeTheCallbacks()
    {
        // harness :516-519: init_objects(0x800000, 0, 0x800000, 0) - no combined word carries 0x2200.
        var log = new PairLog();
        var obj = Objects(log, 0x800000, 0, 0x800000, 0);
        CollisionGridPairs.ProcessAdjacentCellCollisionPairs(List(obj[0], obj[1]), List(obj[2], obj[3]),
            new EntityWorld(), log.Recorder);
        Assert.Empty(log.Entries);                              // FCK_EQ(ncalls, 0, "mask is tested before the callbacks")
    }

    [Fact]
    public void Adjacent_ApprovalOrderAndVetoes()
    {
        // harness :521-529: init_objects(0x800200, 0, 0x800000, 0).
        var log = new PairLog();
        var obj = Objects(log, 0x800200, 0, 0x800000, 0);
        CollisionGridPairs.ProcessAdjacentCellCollisionPairs(List(obj[0], obj[1]), List(obj[2], obj[3]),
            new EntityWorld(), log.Recorder);
        Assert.Equal(5, log.Entries.Count);                     // FCK_EQ(ncalls, 5, "object 1 has no masked pair")
        AssertCallback(log.Entries[0], obj[0], obj[2]);         // expect(0, C_CALLBACK, 10, O(0), O(2))
        AssertCallback(log.Entries[1], obj[2], obj[0]);         // expect(1, C_CALLBACK, 10, O(2), O(0))
        AssertPair(log.Entries[2], obj[0], obj[2], 0x800200);   // expect(2, C_PAIR, O(0), O(2), 0x800200)
        AssertCallback(log.Entries[3], obj[0], obj[3]);         // expect(3, C_CALLBACK, 10, O(0), O(3))
        AssertPair(log.Entries[4], obj[0], obj[3], 0x800200);   // expect(4, C_PAIR, O(0), O(3), 0x800200)
    }

    [Fact]
    public void Adjacent_RightVetoDropsOnePair()
    {
        // harness :530-535: init_objects(0x800200, 0, 0x800000, 0); deny_self = obj[2].
        var log = new PairLog();
        var obj = Objects(log, 0x800200, 0, 0x800000, 0);
        obj[2].Message10 = (_, _) => 0;
        CollisionGridPairs.ProcessAdjacentCellCollisionPairs(List(obj[0], obj[1]), List(obj[2], obj[3]),
            new EntityWorld(), log.Recorder);
        Assert.Equal(4, log.Entries.Count);                     // FCK_EQ(ncalls, 4, "right veto drops one pair")
        AssertCallback(log.Entries[0], obj[0], obj[2]);
        AssertCallback(log.Entries[1], obj[2], obj[0]);
        AssertCallback(log.Entries[2], obj[0], obj[3]);         // expect(2, C_CALLBACK, 10, O(0), O(3))
        AssertPair(log.Entries[3], obj[0], obj[3], 0x800200);   // expect(3, C_PAIR, O(0), O(3), 0x800200)
    }

    // ---- producer -> consumer over the real grid step ----------------------------------------
    //
    // The grid step of gBuildSingleViewObjectGrid.c:99-160 / gBuildDualViewObjectListsAndGrid.c:
    // 128-290 places an entity by its +0x5C/+0x64 words: column = (+0x64 >> 15) - D_800A2970.x,
    // row = (+0x5C >> 15) - D_800A2970.z. CollisionCoord.X is the +0x5C word and .Z the +0x64
    // word, so the tests below place with X for the row and Z for the column.

    private static PairProbe SpawnedProbe(EntityWorld world, PairLog log, uint flags, int x, int z,
        int radius = 0x100, int height = 0x10, int width = 0x10)
    {
        var probe = new PairProbe(log)
        {
            Flags = flags,
            Coord = new CollisionCoord(x, 0, z, radius, height, width),
        };
        world.Spawn(probe);                                     // gSpawnQueuedEntity: a positive +0x08 id
        Assert.True(probe.RuntimeId > 0);
        return probe;
    }

    [Fact]
    public void Producer_AdmittedInputsReachConsumerInPrependOrder()
    {
        // Producer-admitted inputs (positive ids, flags 0x200/0x1/0x2000 - no flag 4) with a
        // coverage hit enter the grid (:137-143) and prepend (:153-160), so the cell list runs
        // newest first and the traversal visits the pairs in that list order.
        var world = new EntityWorld();
        var log = new PairLog();
        var grid = new CollisionCellGrid(x: 0, z: 0, width: 4, height: 4);
        var a = SpawnedProbe(world, log, 0x200, x: 0x8000, z: 0x8000);   // row 1, column 1
        var b = SpawnedProbe(world, log, 0x1, x: 0x8000, z: 0x8000);
        var c = SpawnedProbe(world, log, 0x2000, x: 0x8000, z: 0x8000);
        Assert.True(grid.InsertSingleView(a, coverageHit: true));
        Assert.True(grid.InsertSingleView(b, coverageHit: true));
        Assert.True(grid.InsertSingleView(c, coverageHit: true));
        Assert.Equal(3, grid.NodeCount);                        // D_8009F814
        var head = grid.CellHead(column: 1, row: 1);
        Assert.NotNull(head);
        CollisionGridPairs.ProcessCellCollisionPairs(head!, world, log.Recorder);
        Assert.Equal(3, log.Entries.Count);
        AssertPair(log.Entries[0], c, b, 0x2001);               // list c, b, a -> pairs (c,b), (c,a), (b,a)
        AssertPair(log.Entries[1], c, a, 0x2200);
        AssertPair(log.Entries[2], b, a, 0x201);
    }

    [Fact]
    public void Producer_Flag4StaysAtTheProducer()
    {
        // gBuildSingleViewObjectGrid.c:136 and gBuildDualViewObjectListsAndGrid.c:257 skip flag 4
        // before insertion, so the entity never reaches the traversal - unlike the traversal
        // boundary, where the same flags do reach the pair test (harness :436-440, transferred
        // above). The gate is the producer's, and it stays there.
        var world = new EntityWorld();
        var log = new PairLog();
        var grid = new CollisionCellGrid(x: 0, z: 0, width: 4, height: 4);
        var flagged = SpawnedProbe(world, log, 0x200 | 4, x: 0x8000, z: 0x8000);
        Assert.False(grid.InsertSingleView(flagged, coverageHit: true));
        Assert.False(grid.InsertDualView(flagged, coverageHit1: true, coverageHit2: true));
        Assert.Equal(0, grid.NodeCount);
        Assert.Null(grid.CellHead(column: 1, row: 1));
    }

    [Fact]
    public void Producer_SkipsNonPositiveId()
    {
        // gBuildSingleViewObjectGrid.c:99 / gBuildDualViewObjectListsAndGrid.c:128: an entry whose
        // +0x08 word is not positive is skipped - the harness's zeroed id words would not enter
        // the retail grid at all.
        var log = new PairLog();
        var grid = new CollisionCellGrid(x: 0, z: 0, width: 4, height: 4);
        var unspawned = new PairProbe(log)
        {
            Flags = 0x200,
            Coord = new CollisionCoord(0x8000, 0, 0x8000, 0x100, 0x10, 0x10),
        };
        Assert.Equal(0, unspawned.RuntimeId);
        Assert.False(grid.InsertSingleView(unspawned, coverageHit: true));
        Assert.False(grid.InsertDualView(unspawned, coverageHit1: true, coverageHit2: false));
        Assert.Equal(0, grid.NodeCount);
    }

    [Fact]
    public void Producer_HitOrFlag100Admission()
    {
        // gBuildSingleViewObjectGrid.c:137-143: without a coverage hit only flag 0x100 admits;
        // gBuildDualViewObjectListsAndGrid.c:258 takes either view's hit.
        var world = new EntityWorld();
        var log = new PairLog();
        var grid = new CollisionCellGrid(x: 0, z: 0, width: 4, height: 4);
        var noHit = SpawnedProbe(world, log, 0x200, x: 0x8000, z: 0x8000);
        Assert.False(grid.InsertSingleView(noHit, coverageHit: false));
        var flag100 = SpawnedProbe(world, log, 0x100 | 0x200, x: 0x8000, z: 0x8000);
        Assert.True(grid.InsertSingleView(flag100, coverageHit: false));
        var dual = SpawnedProbe(world, log, 0x200, x: 0x8000, z: 0x8000);
        Assert.False(grid.InsertDualView(dual, coverageHit1: false, coverageHit2: false));
        Assert.True(grid.InsertDualView(dual, coverageHit1: false, coverageHit2: true));
        Assert.Equal(2, grid.NodeCount);
    }

    [Fact]
    public void Producer_ClipRectBoundsAndCellPlacement()
    {
        // gBuildSingleViewObjectGrid.c:138-146: column = (+0x64 >> 15) - rect.x bounded by the
        // width, row = (+0x5C >> 15) - rect.z bounded by the height. The asymmetric placement
        // below pins which word feeds which axis.
        var world = new EntityWorld();
        var log = new PairLog();
        var grid = new CollisionCellGrid(x: 1, z: 2, width: 3, height: 2);
        // +0x5C word (X) = 3 << 15 -> row 1; +0x64 word (Z) = 1 << 15 -> column 0.
        var inside = SpawnedProbe(world, log, 0x200, x: 3 << 15, z: 1 << 15);
        Assert.True(grid.InsertSingleView(inside, coverageHit: true));
        Assert.NotNull(grid.CellHead(column: 0, row: 1));
        Assert.Null(grid.CellHead(column: 1, row: 0));
        // Column at the width and below the origin are rejected (:144).
        Assert.False(grid.InsertSingleView(SpawnedProbe(world, log, 0x200, x: 2 << 15, z: 4 << 15), coverageHit: true));
        Assert.False(grid.InsertSingleView(SpawnedProbe(world, log, 0x200, x: 2 << 15, z: 0), coverageHit: true));
        // Row at the height and below the origin are rejected (:146).
        Assert.False(grid.InsertSingleView(SpawnedProbe(world, log, 0x200, x: 4 << 15, z: 1 << 15), coverageHit: true));
        Assert.False(grid.InsertSingleView(SpawnedProbe(world, log, 0x200, x: 1 << 15, z: 1 << 15), coverageHit: true));
        Assert.Equal(1, grid.NodeCount);
    }

    [Fact]
    public void Producer_AdjacentCellsCartesianProduct()
    {
        // Two cells filled by the producer, then func_80062504 over their lists: the full product
        // in list order, the second-list cursor reset for each first-list object
        // (gProcessAdjacentCellCollisionPairs.c:62), and no pair inside one list.
        var world = new EntityWorld();
        var log = new PairLog();
        var grid = new CollisionCellGrid(x: 0, z: 0, width: 4, height: 4);
        var a1 = SpawnedProbe(world, log, 0x200, x: 0, z: 0);              // cell (0,0)
        var a2 = SpawnedProbe(world, log, 0x2000, x: 0, z: 0);            // cell (0,0), prepended
        var b1 = SpawnedProbe(world, log, 0x1, x: 0, z: 0x8000);          // cell (1,0)
        Assert.True(grid.InsertSingleView(a1, coverageHit: true));
        Assert.True(grid.InsertSingleView(a2, coverageHit: true));
        Assert.True(grid.InsertSingleView(b1, coverageHit: true));
        var first = grid.CellHead(column: 0, row: 0);
        var second = grid.CellHead(column: 1, row: 0);
        Assert.NotNull(first);
        Assert.NotNull(second);
        CollisionGridPairs.ProcessAdjacentCellCollisionPairs(first!, second!, world, log.Recorder);
        Assert.Equal(2, log.Entries.Count);
        AssertPair(log.Entries[0], a2, b1, 0x2001);           // first list runs a2, a1 (prepend)
        AssertPair(log.Entries[1], a1, b1, 0x201);
    }

    [Fact]
    public void Consumer_ProductionNarrowPhaseDeliversMessage11()
    {
        // The production func_800620D8 adapter end to end: a pair the producer admitted and the
        // traversal dispatched reaches EntityPairCollision and, on a hit, exchanges message 11
        // with the partner (gTestEntityPairCollision.c:98-100).
        var world = new EntityWorld();
        var log = new PairLog();
        var grid = new CollisionCellGrid(x: 0, z: 0, width: 4, height: 4);
        var hitA = SpawnedProbe(world, log, 0x200, x: 0x8000, z: 0x8000);
        var hitB = SpawnedProbe(world, log, 0x200, x: 0x8000, z: 0x8000);   // same cell, same spot
        Assert.True(grid.InsertSingleView(hitA, coverageHit: true));
        Assert.True(grid.InsertSingleView(hitB, coverageHit: true));
        CollisionGridPairs.ProcessCellCollisionPairs(grid.CellHead(column: 1, row: 1)!,
            world, CollisionGridPairs.TestEntityPairCollision);
        Assert.Equal(2, log.Entries.Count);
        AssertMessage11(log.Entries[0], hitB, hitA);             // list order: hitB was prepended
        AssertMessage11(log.Entries[1], hitA, hitB);
    }

    [Fact]
    public void Consumer_NarrowPhaseRejectsOutOfReachAndUnflaggedPairs()
    {
        // gTestEntityPairCollision.c:59 rejects a pair whose distance minus both radii reaches
        // 0x4000, and :75 gates the detailed test on combined flag 0x200 - a pair that passed the
        // traversal mask on the 0x2000 bit alone dispatches but delivers no message 11.
        var world = new EntityWorld();
        var log = new PairLog();
        var grid = new CollisionCellGrid(x: 0, z: 0, width: 4, height: 4);
        // Same cell (row 0, column 0), 0x7000 apart on the +0x5C word: out of reach (:59).
        var farA = SpawnedProbe(world, log, 0x200, x: 0, z: 0);
        var farB = SpawnedProbe(world, log, 0x200, x: 0x7000, z: 0);
        Assert.True(grid.InsertSingleView(farA, coverageHit: true));
        Assert.True(grid.InsertSingleView(farB, coverageHit: true));
        CollisionGridPairs.ProcessCellCollisionPairs(grid.CellHead(column: 0, row: 0)!,
            world, CollisionGridPairs.TestEntityPairCollision);
        Assert.Empty(log.Entries);
        // Colliding coords, but the combined word carries 0x2000 only: the traversal dispatches
        // (mask 0x2200) and the consumer's :75 gate stops the narrow phase.
        var gateA = SpawnedProbe(world, log, 0x2000, x: 0x8000, z: 0x8000);
        var gateB = SpawnedProbe(world, log, 0, x: 0x8000, z: 0x8000);
        Assert.True(grid.InsertSingleView(gateA, coverageHit: true));
        Assert.True(grid.InsertSingleView(gateB, coverageHit: true));
        CollisionGridPairs.ProcessCellCollisionPairs(grid.CellHead(column: 1, row: 1)!,
            world, (w, a, b, f) =>
            {
                log.Pair(a, b, f);
                CollisionGridPairs.TestEntityPairCollision(w, a, b, f);
            });
        Assert.Single(log.Entries);                             // the dispatch happened ...
        AssertPair(log.Entries[0], gateB, gateA, 0x2000);       // ... but no message 11 followed
    }
}
