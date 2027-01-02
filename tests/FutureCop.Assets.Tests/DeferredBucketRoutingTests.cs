using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Kind to bucket routing of <c>gPrependSpawnNodeByKind</c> (<c>func_8003B44C</c>, <c>@leaf 8003B44C</c>,
/// vectors from <c>tests/host/leaf_final_harness.c:157-192</c> as run by <c>tests/host/leaf_final_test.sh</c>).
/// <c>gPrependSpawnNodeByKind.c:38-52</c> clears <c>node->next</c> first, maps kinds <c>0x5D, 0x59, 0x5C,
/// 0x5E, 0x5A, 0x57, 0x58</c> to indices <c>0..6</c> (the kind route overrides the caller's argument), and
/// only an unrecognised kind keeps the caller-supplied index. The selected head becomes the node and the
/// node links to the previous head of that same list, so older nodes keep their order.
/// The port's deliberate deviations (argument length validation, null guards in
/// <c>DeferredSpawnStreaming.cs:183-184</c>) have no C counterpart and are not asserted here.
/// </summary>
public sealed class DeferredBucketRoutingTests
{
    /// <summary>Harness table <c>kind_for_list[]</c>: element <c>i</c> must route to bucket <c>i</c>.</summary>
    private static readonly byte[] KindForList = { 0x5D, 0x59, 0x5C, 0x5E, 0x5A, 0x57, 0x58 };

    /// <summary>Caller fallback the harness passes for <c>kind_for_list[i]</c>: <c>(i + 1) % 7</c>.</summary>
    private static int CallerIndex(int kindIndex) => (kindIndex + 1) % DeferredSpawnStreaming.BucketCount;

    [Fact]
    public void BucketForKind_SevenKinds_OverrideTheDifferingCallerFallback()
    {
        Assert.Equal(7, DeferredSpawnStreaming.BucketCount);
        Assert.Equal(KindForList.Length, DeferredSpawnStreaming.BucketCount);
        for (int i = 0; i < KindForList.Length; i++)
        {
            byte kind = KindForList[i];
            int callerIndex = CallerIndex(i);
            // The argument alone would select a different list, so the kind route must win.
            Assert.NotEqual(i, callerIndex);
            Assert.True(DeferredSpawnStreaming.IsSupportedKind(kind));
            Assert.Equal(i, DeferredSpawnStreaming.BucketForKind(kind, callerIndex));
            Assert.Equal(i, DeferredSpawnStreaming.BucketForKind(kind, i == 0 ? 6 : 0));
        }
    }

    [Fact]
    public void PrependSpawnNodeByKind_SevenKinds_LinkToOwnOldHeadAndLeaveOtherHeadsUntouched()
    {
        var tails = new DeferredSpawnObjectNode[DeferredSpawnStreaming.BucketCount];
        var inserted = new DeferredSpawnObjectNode[DeferredSpawnStreaming.BucketCount];
        var heads = new DeferredSpawnObjectNode?[DeferredSpawnStreaming.BucketCount];
        for (int i = 0; i < tails.Length; i++)
        {
            tails[i] = new DeferredSpawnObjectNode();
            heads[i] = tails[i];
            inserted[i] = new DeferredSpawnObjectNode
            {
                Kind = KindForList[i],
                // Stale incoming link into the next bucket, as in the harness.
                Next = tails[(i + 1) % tails.Length],
            };
        }

        for (int i = 0; i < inserted.Length; i++)
        {
            DeferredSpawnStreaming.PrependSpawnNodeByKind(inserted[i], heads, CallerIndex(i));
            Assert.Same(tails[i], inserted[i].Next);
            for (int j = 0; j < heads.Length; j++)
                Assert.Same(j <= i ? inserted[j] : tails[j], heads[j]);
        }
    }

    [Fact]
    public void PrependSpawnNodeByKind_UnknownKind_UsesCallerFallbackAndKeepsOlderOrder()
    {
        var tail = new DeferredSpawnObjectNode();
        var middle = new DeferredSpawnObjectNode { Kind = KindForList[6] };
        var heads = new DeferredSpawnObjectNode?[DeferredSpawnStreaming.BucketCount];
        heads[6] = tail;
        // Kind 0x58 routes to bucket 6 although the caller passes 0.
        DeferredSpawnStreaming.PrependSpawnNodeByKind(middle, heads, CallerIndex(6));
        Assert.Same(middle, heads[6]);
        Assert.Same(tail, middle.Next);

        var unknown = new DeferredSpawnObjectNode { Kind = 0x56, Next = tail };
        DeferredSpawnStreaming.PrependSpawnNodeByKind(unknown, heads, fallbackIndex: 6);

        Assert.Same(unknown, heads[6]);
        Assert.Same(middle, unknown.Next);
        // The two older nodes stay linked behind the new head in their original order.
        Assert.Same(tail, middle.Next);
        Assert.Null(tail.Next);
        for (int j = 0; j < heads.Length - 1; j++) Assert.Null(heads[j]);
    }

    [Fact]
    public void PrependSpawnNodeByKind_EmptyDestination_ClearsIncomingStaleNext()
    {
        var stale = new DeferredSpawnObjectNode();
        var heads = new DeferredSpawnObjectNode?[DeferredSpawnStreaming.BucketCount];
        var node = new DeferredSpawnObjectNode { Kind = 0x56, Next = stale };

        DeferredSpawnStreaming.PrependSpawnNodeByKind(node, heads, fallbackIndex: 0);

        Assert.Same(node, heads[0]);
        Assert.Null(node.Next);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void UnknownKind_HonoursEveryCallerSuppliedFallback(int fallbackIndex)
    {
        const byte unknown = 0x56;
        Assert.False(DeferredSpawnStreaming.IsSupportedKind(unknown));
        Assert.Equal(fallbackIndex, DeferredSpawnStreaming.BucketForKind(unknown, fallbackIndex));

        var heads = new DeferredSpawnObjectNode?[DeferredSpawnStreaming.BucketCount];
        var node = new DeferredSpawnObjectNode { Kind = unknown };
        DeferredSpawnStreaming.PrependSpawnNodeByKind(node, heads, fallbackIndex);
        Assert.Same(node, heads[fallbackIndex]);
        for (int j = 0; j < heads.Length; j++)
            if (j != fallbackIndex) Assert.Null(heads[j]);
    }
}
