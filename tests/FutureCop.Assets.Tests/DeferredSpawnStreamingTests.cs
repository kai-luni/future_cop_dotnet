using System.Buffers.Binary;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Parity tests for deferred spawn streaming:
/// <list type="bullet">
/// <item><description><c>@leaf 8003FE90</c> (<c>gRetireDeferredNodes</c>, <c>leaf_follow_a_harness.c:740-783</c>)</description></item>
/// <item><description><c>gStreamDeferredSpawns</c> (<c>func_8003FF7C</c>, <c>gStreamDeferredSpawns.c:132-216</c>)</description></item>
/// <item><description><c>gSpawnDeferredNode</c> (<c>func_8003FE0C</c>, <c>gSpawnDeferredNode.c:55-68</c>)</description></item>
/// <item><description><c>gRunEntityWorldTick</c> (<c>func_8003F570</c>, <c>gRunEntityWorldTick.c:106-113</c>)</description></item>
/// </list>
/// </summary>
public sealed class DeferredSpawnStreamingTests
{
    /// <summary>
    /// Builds a synthetic <c>tACT</c> spawn-record payload (<c>+0x04</c> kind, <c>+0x08..+0x10</c> pos,
    /// <c>+0x14</c> column, <c>+0x15</c> child, <c>+0x16</c> sound, <c>+0x20</c>/<c>+0x24</c>/<c>+0x32</c>).
    /// Synthetic scenario builder for unit-level streaming tests.
    /// </summary>
    private static byte[] SyntheticSpawnRecord(
        byte column,
        byte kind = 0x57,
        byte child = 0,
        byte sound = 0,
        int x = 0,
        int y = 0,
        int z = 0,
        int unk20 = 0,
        int unk24 = 0,
        short unk28 = -1,
        short unk2A = 0,
        ushort flags32 = 0)
    {
        var data = new byte[0x50];
        data[0x04] = kind;
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x08), x);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x0C), y);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x10), z);
        data[0x14] = column;
        data[0x15] = child;
        data[0x16] = sound;
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x20), unk20);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x24), unk24);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(0x28), unk28);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(0x2A), unk2A);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x32), flags32);
        return data;
    }

    private static LevelScene StartConftScene()
    {
        string path = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(path);
        scene.EnableMechMovement();
        scene.EnableObjectives();
        return scene;
    }

    [Fact]
    public void Leaf8003FE90_RetireDeferredNodes_UnlinksAcrossSevenBucketsBeforeNotificationAndClearsOnlyLowFlagBit()
    {
        // Exact @leaf 8003FE90 vector from tests/host/leaf_follow_a_harness.c:740-783.
        var target = new DeferredSpawnNode(column: 0x10, row: 0, owner: null, cachedOwnerId: 0)
        {
            Flags = 0xA7,
        };
        var other = new DeferredSpawnNode(column: 0x11, row: 0, owner: null, cachedOwnerId: 0)
        {
            Flags = 0x63,
        };
        var matching = new DeferredSpawnModelAnchor(target, column: 0x10, row: 0);
        var notMatching = new DeferredSpawnModelAnchor(other, column: 0x11, row: 0);

        var bucketHeads = new DeferredSpawnObjectNode?[DeferredSpawnStreaming.BucketCount];
        var retiredOrder = new List<DeferredSpawnObjectNode>();
        int badMessage = 0;
        int notDetached = 0;
        int flagClearedEarly = 0;

        void Callback(int message, DeferredSpawnObjectNode node, int arg2, int arg3)
        {
            retiredOrder.Add(node);
            if (message != 10 || arg2 != 0 || arg3 != 0)
                badMessage++;
            if (node.Next is not null)
                notDetached++;
            if ((node.Owner!.Target!.Flags & 1) == 0)
                flagClearedEarly++;
        }

        var nodes = new DeferredSpawnObjectNode[6];
        for (int i = 0; i < nodes.Length; i++)
        {
            nodes[i] = new DeferredSpawnObjectNode
            {
                Owner = matching,
                Callback = Callback,
            };
        }

        nodes[0].Next = nodes[1];
        nodes[1].Next = nodes[2];
        nodes[2].Next = nodes[3];
        nodes[1].Owner = notMatching;
        nodes[4].Owner = notMatching;
        bucketHeads[0] = nodes[0];
        bucketHeads[3] = nodes[4];
        bucketHeads[6] = nodes[5];

        DeferredSpawnStreaming.RetireDeferredNodes(target, bucketHeads);

        Assert.Same(nodes[1], bucketHeads[0]);
        Assert.Null(nodes[1].Next);
        Assert.Same(nodes[4], bucketHeads[3]);
        Assert.Null(nodes[4].Next);
        Assert.Null(bucketHeads[6]);

        Assert.Equal(4, retiredOrder.Count);
        Assert.Same(nodes[0], retiredOrder[0]);
        Assert.Same(nodes[2], retiredOrder[1]);
        Assert.Same(nodes[3], retiredOrder[2]);
        Assert.Same(nodes[5], retiredOrder[3]);
        Assert.Equal(0, badMessage);
        Assert.Equal(0, notDetached);
        Assert.Equal(0, flagClearedEarly);
        Assert.Equal((byte)0xA6, target.Flags);
        Assert.Equal((byte)0x63, other.Flags);

        // Second retirement must not re-notify and cleared bit 0 remains clear.
        DeferredSpawnStreaming.RetireDeferredNodes(target, bucketHeads);
        Assert.Equal(4, retiredOrder.Count);
        Assert.Equal((byte)0xA6, target.Flags);
    }

    [Fact]
    public void SyntheticRangeThreshold_Inclusive0x1FFFF_GroundYZero_AndFixedPointVectorMath()
    {
        // Synthetic scenario: kind-0x57 cell marked with flag 4 in bank 0.
        var registry = new MapObjectRegistry();
        registry.InitMissionSpawnState();
        registry.SpawnTableRow = 0;
        Assert.NotNull(registry.InstallSpawnRecord(SyntheticSpawnRecord(column: 0x20, kind: 0x57, unk20: 0)));
        registry.MarkSpawnRecordChains(0);
        Assert.Equal(4, registry.GetCellFlags(0, 0x20) & 5);

        const int anchorX = 500_000;
        const int anchorZ = 750_000;
        var anchors = new[] { (anchorX, anchorZ) };

        // Start 1 unit outside inclusive 0x1FFFF along X: must not spawn.
        var owner = new MapOccupancySubject
        {
            Id = 1,
            DeferSpawnWord = 10,
            X = anchorX + 0x20000,
            Y = 0,
            Z = anchorZ,
        };
        Assert.Equal(0, registry.TrySpawnAtOwner(owner, column: 0x20, arg2: null, row: 0, arg4: 0));
        var wrapper = Assert.Single(registry.DeferredSpawnNodes);

        registry.StepDeferredSpawns(anchors);
        Assert.False(wrapper.IsLive);
        Assert.Equal(0, registry.ListHeads[5]);

        // Exactly 0x1FFFF along X (inclusive boundary): spawns into bucket 5 (kind 0x57).
        owner.X = anchorX + 0x1FFFF;
        registry.StepDeferredSpawns(anchors);
        Assert.True(wrapper.IsLive);
        var liveObj = Assert.Single(registry.GetSpawnBucketNodes(5));
        Assert.Equal((byte)0x20, liveObj.Column);

        // Step again at 0x1FFFF: must not duplicate the live instance.
        registry.StepDeferredSpawns(anchors);
        Assert.Same(liveObj, Assert.Single(registry.GetSpawnBucketNodes(5)));

        // Ground anchor Y is always 0: moving owner Y to 0x20000 at (anchorX, anchorZ) exits range and retires.
        owner.X = anchorX;
        owner.Y = 0x20000;
        registry.StepDeferredSpawns(anchors);
        Assert.False(wrapper.IsLive);
        Assert.Empty(registry.GetSpawnBucketNodes(5));
        Assert.True(wrapper.IsLinked);

        // Moving owner Y to 0x1FFFF re-enters range and respawns.
        owner.Y = 0x1FFFF;
        registry.StepDeferredSpawns(anchors);
        Assert.True(wrapper.IsLive);
        Assert.Equal(1, registry.ListHeads[5]);

        // Fixed-point retail gVectorLength3D check vs Euclidean:
        // delta = (92682, 0, 92682) -> Euclidean sqrt(2)*92682 = 131072.14 > 0x1FFFF,
        // whereas MechMath.VectorLength3D(92682, 0, 92682) == 131058 <= 0x1FFFF (still in range!).
        Assert.Equal(131058, MechMath.VectorLength3D(92682, 0, 92682));
        owner.X = anchorX + 92682;
        owner.Y = 0;
        owner.Z = anchorZ + 92682;
        registry.StepDeferredSpawns(anchors);
        Assert.True(wrapper.IsLive);
        Assert.Single(registry.GetSpawnBucketNodes(5));
    }

    [Fact]
    public void SyntheticPositionSelection_UsesOwnerElseFlag4PlacementElseCellDefinition()
    {
        // Synthetic scenario: three bank-0 cells at distinct positions.
        var registry = new MapObjectRegistry();
        registry.InitMissionSpawnState();
        registry.SpawnTableRow = 0;
        Assert.NotNull(registry.InstallSpawnRecord(SyntheticSpawnRecord(
            column: 0x30, kind: 0x5D, x: 100_000, y: 0, z: 100_000, unk20: 0, unk28: 0, unk2A: 10)));
        Assert.NotNull(registry.InstallSpawnRecord(SyntheticSpawnRecord(
            column: 0x31, kind: 0x59, x: 900_000, y: 0, z: 900_000, unk20: 0)));
        Assert.NotNull(registry.InstallSpawnRecord(SyntheticSpawnRecord(
            column: 0x32, kind: 0x5C, x: 100_000, y: 0, z: 100_000, unk20: 0)));
        registry.MarkSpawnRecordChains(0);

        var anchors = new[] { (100_000, 100_000) };

        // 1. Owner present (outside range even though definition is at anchor): owner wins.
        var farOwner = new MapOccupancySubject { Id = 1, DeferSpawnWord = 7, X = 400_000, Y = 0, Z = 400_000 };
        var ownerNode = registry.QueueDeferredSpawnRequest(
            0x30, 0, farOwner, new DeferredSpawnPlacement { X = 100_000, Y = 0, Z = 100_000, Flags = 4 });

        // 2. Owner null + placement has bit 2 (flags & 4): placement wins over far cell definition.
        var placement = new DeferredSpawnPlacement { X = 100_000, Y = 0, Z = 100_000, Flags = 4 };
        var placementNode = registry.QueueDeferredSpawnRequest(0x31, 0, owner: null, placement);

        // 3. Owner null + placement lacks bit 2 (flags == 0): falls back to cell definition at anchor.
        var cellFallbackNode = registry.QueueDeferredSpawnRequest(
            0x32, 0, owner: null, new DeferredSpawnPlacement { X = 900_000, Y = 0, Z = 900_000, Flags = 0 });

        registry.StepDeferredSpawns(anchors);

        Assert.False(ownerNode.IsLive);
        Assert.True(placementNode.IsLive);
        Assert.True(cellFallbackNode.IsLive);
        Assert.Equal(0, registry.ListHeads[0]); // 0x5D skipped (owner out of range)
        Assert.Equal(1, registry.ListHeads[1]); // 0x59 spawned via placement
        Assert.Equal(1, registry.ListHeads[2]); // 0x5C spawned via cell definition

        // Clear bit 2 on placement -> falls back to far cell definition (900_000) and retires!
        placement.Flags = 0;
        registry.StepDeferredSpawns(anchors);
        Assert.False(placementNode.IsLive);
        Assert.Equal(0, registry.ListHeads[1]);
        Assert.Equal(1, registry.ListHeads[2]);
    }

    [Fact]
    public void SyntheticStaleOwnerId_UnlinksAndFreesWrapperWithoutRetiringBuckets()
    {
        // Synthetic scenario: three queued wrappers (head, middle, tail); middle and head become stale.
        var registry = new MapObjectRegistry();
        registry.InitMissionSpawnState();
        registry.SpawnTableRow = 0;
        Assert.NotNull(registry.InstallSpawnRecord(SyntheticSpawnRecord(column: 0x40, kind: 0x57, unk20: 0)));
        Assert.NotNull(registry.InstallSpawnRecord(SyntheticSpawnRecord(column: 0x41, kind: 0x58, unk20: 0)));
        Assert.NotNull(registry.InstallSpawnRecord(SyntheticSpawnRecord(
            column: 0x42, kind: 0x5A, unk20: 0, unk28: 0, unk2A: 1)));
        registry.MarkSpawnRecordChains(0);

        var ownerTail = new MapOccupancySubject { Id = 1, DeferSpawnWord = 101, X = 0, Y = 0, Z = 0 };
        var ownerMid = new MapOccupancySubject { Id = 2, DeferSpawnWord = 202, X = 0, Y = 0, Z = 0 };
        var ownerHead = new MapOccupancySubject { Id = 3, DeferSpawnWord = 303, X = 0, Y = 0, Z = 0 };

        registry.TrySpawnAtOwner(ownerTail, 0x40, null, 0, 0);
        registry.TrySpawnAtOwner(ownerMid, 0x41, null, 0, 0);
        registry.TrySpawnAtOwner(ownerHead, 0x42, null, 0, 0);

        // Newest-first: [ownerHead, ownerMid, ownerTail].
        var headNode = registry.DeferredSpawnNodes[0];
        var midNode = registry.DeferredSpawnNodes[1];
        var tailNode = registry.DeferredSpawnNodes[2];

        var anchors = new[] { (0, 0) };
        registry.StepDeferredSpawns(anchors);
        Assert.Equal(1, registry.ListHeads[5]); // 0x57
        Assert.Equal(1, registry.ListHeads[6]); // 0x58
        Assert.Equal(1, registry.ListHeads[4]); // 0x5A

        int retiredCallbacks = 0;
        foreach (var bucket in new[] { 4, 5, 6 })
            registry.GetSpawnBucketNodes(bucket)[0].Callback = (_, _, _, _) => retiredCallbacks++;

        // Mutate head and middle owner ids -> stale wrappers unlinked & freed without calling gRetireDeferredNodes.
        ownerHead.DeferSpawnWord = 999;
        ownerMid.DeferSpawnWord = 0;

        registry.StepDeferredSpawns(anchors);

        Assert.False(headNode.IsLinked);
        Assert.False(midNode.IsLinked);
        Assert.True(tailNode.IsLinked);
        var remaining = Assert.Single(registry.DeferredSpawnNodes);
        Assert.Same(tailNode, remaining);
        Assert.Same(ownerTail, Assert.Single(registry.DeferredSpawnRequests).Owner);

        // Per gStreamDeferredSpawns.c:155-165, stale unlink skips gRetireDeferredNodes.
        Assert.Equal(0, retiredCallbacks);
        Assert.Equal(1, registry.ListHeads[4]);
        Assert.Equal(1, registry.ListHeads[5]);
        Assert.Equal(1, registry.ListHeads[6]);
    }

    [ConftFact]
    public void RetailConftScene_OutsideInsideOutsideAndReentry_UsesRealObjectListsAndNoDuplicate()
    {
        // Retail CONFT.MIS fixture: column 0x16 (row 0, kind 0x5D) chains to 0x17 (row 0, kind 0x5E);
        // both carry flag 4 from gMarkSpawnRecordChains, so spawning registers real nodes in
        // D_800A1070[0] and D_800A1070[3].
        var scene = StartConftScene();
        var reg = scene.ObjectRegistry;
        Assert.Equal(4, reg.GetCellFlags(0, 0x16) & 5);
        Assert.Equal(4, reg.GetCellFlags(0, 0x17) & 5);
        Assert.Empty(reg.DeferredSpawnRequests);
        Assert.All(reg.ListHeads, count => Assert.Equal(0, count));

        var anchor = Assert.Single(scene.CurrentViewGroundAnchors);
        var owner = new MapOccupancySubject
        {
            Id = 5001,
            DeferSpawnWord = 42,
            X = anchor.X + 0x20000, // 1 unit outside inclusive 0x1FFFF
            Y = 0,
            Z = anchor.Z,
        };

        // 1. Producer parks request without immediate spawn (Todo 174 contract retained).
        Assert.Equal(0, reg.TrySpawnAtOwner(owner, column: 0x16, arg2: null, row: 0, arg4: 0));
        Assert.Single(reg.DeferredSpawnRequests);
        var wrapper = Assert.Single(reg.DeferredSpawnNodes);
        Assert.False(wrapper.IsLive);
        Assert.Equal(0, reg.ListHeads[0]);
        Assert.Equal(0, reg.ListHeads[3]);

        // 2. Production tick outside range -> nothing created.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.False(wrapper.IsLive);
        Assert.Equal(0, reg.ListHeads[0]);
        Assert.Equal(0, reg.ListHeads[3]);

        // 3. Move inside inclusive threshold (0x1FFFF) and step production frame -> real bucket nodes appear.
        owner.X = anchor.X + 0x1FFFF;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.True(wrapper.IsLive);
        Assert.Single(reg.DeferredSpawnRequests); // D_8009F30C keeps the request node
        var rootObj = Assert.Single(reg.GetSpawnBucketNodes(0));
        var childObj = Assert.Single(reg.GetSpawnBucketNodes(3));
        Assert.Equal((byte)0x16, rootObj.Column);
        Assert.Equal((byte)0x5D, rootObj.Kind);
        Assert.Equal((byte)0x17, childObj.Column);
        Assert.Equal((byte)0x5E, childObj.Kind);
        Assert.Same(wrapper, rootObj.Owner!.Target);
        Assert.Same(rootObj.Owner, childObj.Owner);

        var retiredEvents = new List<(int Message, DeferredSpawnObjectNode Node, bool WasLiveDuringCallback)>();
        rootObj.Callback = (msg, node, _, _) => retiredEvents.Add((msg, node, wrapper.IsLive));
        childObj.Callback = (msg, node, _, _) => retiredEvents.Add((msg, node, wrapper.IsLive));

        // 4. Step again inside range -> must NOT duplicate the live instances.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.Same(rootObj, Assert.Single(reg.GetSpawnBucketNodes(0)));
        Assert.Same(childObj, Assert.Single(reg.GetSpawnBucketNodes(3)));
        Assert.Empty(retiredEvents);

        // 5. Move outside range and step production frame -> gRetireDeferredNodes unlinks buckets 0 & 3.
        owner.X = anchor.X + 0x20000;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.False(wrapper.IsLive);
        Assert.True(wrapper.IsLinked); // D_8009F30C wrapper stays dormant for later re-entry
        Assert.Single(reg.DeferredSpawnRequests);
        Assert.Equal(0, reg.ListHeads[0]);
        Assert.Equal(0, reg.ListHeads[3]);
        Assert.Empty(reg.GetSpawnBucketNodes(0));
        Assert.Empty(reg.GetSpawnBucketNodes(3));
        Assert.Equal(2, retiredEvents.Count);
        Assert.Same(rootObj, retiredEvents[0].Node);
        Assert.Same(childObj, retiredEvents[1].Node);
        Assert.All(retiredEvents, ev =>
        {
            Assert.Equal(10, ev.Message);
            Assert.True(ev.WasLiveDuringCallback);
            Assert.Null(ev.Node.Next);
        });

        // 6. Re-enter range -> dormant node spawns again cleanly.
        owner.X = anchor.X + 0x1FFFF;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.True(wrapper.IsLive);
        Assert.Equal(1, reg.ListHeads[0]);
        Assert.Equal(1, reg.ListHeads[3]);
    }

    [ConftFact]
    public void RetailConftScene_SecondPlayerAnchorRescuesDormantAndLiveNodesInSplitScreen()
    {
        var scene = StartConftScene();
        scene.EnableSecondPlayer();
        var reg = scene.ObjectRegistry;

        // Place P1 and P2 far apart and step one split frame so SecondChaseCamera projects
        // P2's ground anchor at the new position.
        var p1 = scene.Walker!;
        var p2 = scene.SecondPlayer!;
        p2.X = p1.X + 0x80000;
        p2.Z = p1.Z;
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

        var p2Anchor = scene.ViewGroundAnchorTable[1].ToXZ();
        var anchors = scene.CurrentViewGroundAnchors;
        Assert.Equal(2, anchors.Count);
        Assert.Equal(p2Anchor, anchors[1]);
        Assert.NotEqual((p2.X, p2.Z), p2Anchor);

        // Place deferred owner on CONFT flag-4 cell 0x1F (row 0, kind 0x57 -> bucket 5) out of P1's range
        // but on view 1's exact inclusive 0x1FFFF boundary.
        var owner = new MapOccupancySubject
        {
            Id = 5002,
            DeferSpawnWord = 77,
            X = p2Anchor.X + 0x1FFFF,
            Y = 0,
            Z = p2Anchor.Z,
        };
        Assert.Equal(0, reg.TrySpawnAtOwner(owner, column: 0x1F, arg2: null, row: 0, arg4: 0));
        var wrapper = Assert.Single(reg.DeferredSpawnNodes);

        // Split frame: P1 rejects (> 0x1FFFF), P2's projected view-1 anchor rescues (<= 0x1FFFF).
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Equal(p2Anchor, scene.ViewGroundAnchorTable[1].ToXZ());
        Assert.True(wrapper.IsLive);
        Assert.Equal(1, reg.ListHeads[5]);

        // Shift P2 by 1 unit in -X so view 1's projected anchor moves to owner.X - 0x20000 -> node retires.
        p2.X -= 1;
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Equal(owner.X - 0x20000, scene.ViewGroundAnchorTable[1].X);
        Assert.False(wrapper.IsLive);
        Assert.Equal(0, reg.ListHeads[5]);
    }

    [ConftFact]
    public void RetailConftScene_LiveEntityRetirement_DropsStaleDeferredWrapper()
    {
        var scene = StartConftScene();
        var reg = scene.ObjectRegistry;
        var entity = scene.Objectives!.Objectives[0];
        Assert.True(entity.RuntimeId > 0);

        // Arm a real CONFT flag-4 cell (0x1F, kind 0x57) onto a live CaptureObjective entity.
        entity.SlotIndex = 0x90;
        reg.SetSlotDescriptor(0x90, new SlotSpawnDescriptor(ColumnKind: 0x1F, SpawnColumn: 0));
        Assert.Equal(4, reg.GetCellFlags(0, 0x1F) & 5);

        // Park via QueueOrApplyEntityOccupancy (ScreenState is ImmediatePlay -> ApplyPrimaryOccupancy).
        Assert.True(reg.QueueOrApplyEntityOccupancy(entity));
        var wrapper = Assert.Single(reg.DeferredSpawnNodes);
        Assert.Equal(entity.RuntimeId, wrapper.CachedOwnerId);

        // Position P1 at the outpost so the request materializes first.
        scene.Walker!.X = entity.X;
        scene.Walker.Z = entity.Z;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.True(wrapper.IsLive);
        Assert.Equal(1, reg.ListHeads[5]);

        // Retire the live entity through EntityWorld (SweepRetired zeroes entity.RuntimeId).
        entity.HandleMessage(4, scene.Entities!, null);
        scene.Entities!.SweepRetired();
        Assert.Equal(0, entity.RuntimeId);

        // Next production frame sees active->unk08 (0) != cached id and unlinks/frees the wrapper.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.False(wrapper.IsLinked);
        Assert.Empty(reg.DeferredSpawnNodes);
        Assert.Empty(reg.DeferredSpawnRequests);
    }

    [ConftFact]
    public void RetailConftScene_GroundAnchorUsesZeroHeightEvenWhenWalkerIsElevated()
    {
        var scene = StartConftScene();
        var reg = scene.ObjectRegistry;

        // Elevate player Y above 0x1FFFF and settle the spring-follow eye through production frames.
        // ViewGroundAnchors still anchors at ground height y = 0 (min(unk54, 0) in gUpdateCameraAnchor),
        // so (anchor.X, 0x20000, anchor.Z) is out of range while (anchor.X, 0x1FFFF, anchor.Z) is inside.
        scene.Walker!.Y = 0x20000;
        for (int i = 0; i < 60 && scene.ChaseCamera.FollowHeight != scene.Walker.Y; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.Equal(scene.Walker.Y, scene.ChaseCamera.FollowHeight);

        var anchor = scene.ViewGroundAnchorTable[0].ToXZ();
        Assert.Equal(anchor, Assert.Single(scene.CurrentViewGroundAnchors));
        Assert.NotEqual((scene.Walker.X, scene.Walker.Z), anchor);

        var owner = new MapOccupancySubject
        {
            Id = 5003,
            DeferSpawnWord = 88,
            X = anchor.X,
            Y = 0x20000,
            Z = anchor.Z,
        };
        Assert.Equal(0, reg.TrySpawnAtOwner(owner, column: 0x1F, arg2: null, row: 0, arg4: 0));
        var wrapper = Assert.Single(reg.DeferredSpawnNodes);

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.Equal(anchor, scene.ViewGroundAnchorTable[0].ToXZ());
        Assert.False(wrapper.IsLive);
        Assert.Equal(0, reg.ListHeads[5]);

        owner.Y = 0x1FFFF;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.Equal(anchor, scene.ViewGroundAnchorTable[0].ToXZ());
        Assert.True(wrapper.IsLive);
        Assert.Equal(1, reg.ListHeads[5]);
    }
}
