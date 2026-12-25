using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Ports <c>gLoadPathNodePositions</c> (<c>func_800511E4</c>),
/// <c>tests/host/leaf_gameplay_harness.c:1093</c>.
/// </summary>
public sealed class PathNetworkPayloadTests
{
    private const int ExistingId = 41;
    private const int LoadedId = 42;
    private const int EmptyId = 43;

    [Fact]
    public void ParsesCountedEntriesUsingCoordinatesAndSignedHeightFromTheFixture()
    {
        byte[] payload = CreatePayload(5);
        byte[] original = (byte[])payload.Clone();
        var calls = new List<(int X, int Z, int Mode)>();

        int Query(int x, int z, int mode)
        {
            calls.Add((x, z, mode));
            return mode switch
            {
                -1 => 0x1234,
                -2 => -0x100,
                5 => 0x80,
                _ => throw new InvalidOperationException($"Unexpected surface mode {mode}."),
            };
        }

        var network = Assert.IsType<PathNetwork>(PathNetwork.ParsePayload(LoadedId, payload, Query));

        Assert.Equal(LoadedId, network.Id);
        Assert.Equal(new[] { (20 * 256, 10 * 256, -1), (-4 * 256, -3 * 256, -2), (2 * 256, 256, 5) }, calls);
        Assert.Collection(network.Nodes,
            node => AssertNode(node, 20, 0x12, 10, 0x44, (273, 68, 273), 0xA0),
            node => AssertNode(node, -4, -1, -3, 0x66, (409, 614, 409), 0x00),
            node => AssertNode(node, 2, 0, 1, 0x66, (409, 614, 409), 0xF0),
            node => AssertNode(node, 7, -1, 6, 0x66, (409, 614, 409), 0x50),
            node => AssertNode(node, 9, 16, 8, 0x66, (409, 614, 409), 0x00));
        // The port projects the C rewrites into new nodes. No sixth node is published
        // and no payload bytes, including fixture entry 5, are rewritten in place.
        Assert.Equal(original, payload);
    }

    [Fact]
    public void MissionLoadPublishesOneNetworkPerIdIncludingTheEmptyNetwork()
    {
        byte[] mission = MissionPacket(ExistingId, CreatePayload(0))
            .Concat(MissionPacket(LoadedId, CreatePayload(5)))
            .Concat(MissionPacket(EmptyId, CreatePayload(0)))
            .ToArray();
        var calls = new List<(int X, int Z, int Mode)>();

        var networks = PathNetwork.LoadFromMission(mission, (x, z, mode) =>
        {
            calls.Add((x, z, mode));
            return 0;
        });

        // Managed publication replaces the C slot table and its incrementing count.
        Assert.Equal(new[] { ExistingId, LoadedId, EmptyId }, networks.Keys.OrderBy(id => id));
        Assert.Empty(networks[ExistingId].Nodes);
        Assert.Equal(5, networks[LoadedId].Nodes.Length);
        Assert.Empty(networks[EmptyId].Nodes);
        Assert.Equal(new[] { (20 * 256, 10 * 256, -1), (-4 * 256, -3 * 256, -2), (2 * 256, 256, 5) }, calls);
    }

    [Fact]
    public void AlreadyLoadedFixtureReusesThePublishedNetwork()
    {
        byte[] mission = MissionPacket(LoadedId, CreatePayload(5));
        var published = new Dictionary<int, PathNetwork>();
        int queryCount = 0;

        // Fixture adapter only: the port has no Resource status/ack callbacks.
        PathNetwork Resolve(bool alreadyLoaded, Func<int, int, int, int> query)
        {
            if (!alreadyLoaded)
                published = PathNetwork.LoadFromMission(mission, query);
            return published[LoadedId];
        }

        var loaded = Resolve(alreadyLoaded: false, (_, _, _) =>
        {
            queryCount++;
            return 0;
        });
        var reused = Resolve(alreadyLoaded: true,
            (_, _, _) => throw new InvalidOperationException("Reuse must not query the surface."));

        Assert.Equal(3, queryCount);
        Assert.Same(loaded, reused);
        Assert.Single(published);
    }

    [Fact]
    public void ZeroCountReturnsAnEmptyNetworkWithoutQueryingTheSurface()
    {
        var network = Assert.IsType<PathNetwork>(PathNetwork.ParsePayload(EmptyId, CreatePayload(0),
            (_, _, _) => throw new InvalidOperationException("An empty payload must not query the surface.")));

        Assert.Equal(EmptyId, network.Id);
        Assert.Empty(network.Nodes);
    }

    private static void AssertNode(PathNode node, short x, short y, short z, byte flags,
        (int N0, int N1, int N2) neighbors, byte rewrittenFlags)
    {
        Assert.Equal((x, y, z), (node.X, node.Y, node.Z));
        // The rail selector uses payload +0x10 for the blocked flag and neighbors 0–2.
        Assert.Equal(flags, node.NodeFlags);
        Assert.Equal(neighbors, (node.Neighbor0, node.Neighbor1, node.Neighbor2));
        // The loader masks the low nibble at +0x14, not the one at +0x10.
        // The C fixture's byte at +0x15 (0x77) stays intact. The managed node
        // exposes the cleared occupancy and the high ten bits of that halfword,
        // but not bits 4 and 5.
        Assert.Equal(rewrittenFlags & 0xF, node.Occupancy);
        Assert.Equal((0x7700 | rewrittenFlags) >> 6, node.Neighbor3);
    }

    private static byte[] CreatePayload(short count)
    {
        var payload = new byte[0x14 + 12 * 6];
        Array.Fill(payload, (byte)0x44);
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x0E), count);
        WriteEntry(0, 0xAB, 10, 20, 0x0000);
        WriteEntry(1, 0x0F, -3, -4, 0x1231);
        WriteEntry(2, 0xF7, 1, 2, 0x0007);
        WriteEntry(3, 0x50, 6, 7, 0xFFF5);
        WriteEntry(4, 0x05, 8, 9, 0x0105);
        WriteEntry(5, 0x99, 1, 1, 0x0000);
        return payload;

        void WriteEntry(int index, byte flags, short z, short x, ushort typeHeight)
        {
            Span<byte> entry = payload.AsSpan(0x14 + index * 12, 12);
            entry[0] = flags;
            entry[1] = 0x77;
            BinaryPrimitives.WriteInt16LittleEndian(entry[2..], z);
            BinaryPrimitives.WriteInt16LittleEndian(entry[4..], x);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[6..], typeHeight);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], 0x66666666);
        }
    }

    private static byte[] MissionPacket(int id, byte[] payload)
    {
        const int headerLength = 0x30;
        const int dataHeaderLength = 0x14;
        var packet = new byte[headerLength + dataHeaderLength + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(packet, ChunkReader.TagValue("SHOC"));
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), headerLength);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(0x10), ChunkReader.TagValue("SHDR"));
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(0x18), ChunkReader.TagValue("Cnet"));
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(0x1C), id);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(0x20), payload.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(headerLength), ChunkReader.TagValue("SHOC"));
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(headerLength + 4), dataHeaderLength + payload.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(headerLength + 0x10), ChunkReader.TagValue("SDAT"));
        payload.CopyTo(packet.AsSpan(headerLength + dataHeaderLength));
        return packet;
    }
}
