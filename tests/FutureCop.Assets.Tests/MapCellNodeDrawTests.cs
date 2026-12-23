using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 323: the map-cell layer of the environment pass, replayed against the original C compiled by
/// tests/host/map-cell-node/run.sh into tests/golden/map-cell-node.vectors:
/// <list type="bullet">
/// <item>cpyr lines: gLoadTextureChunksToVram.c + gBuildSpriteDescTable.c + gCountTrailingZeros.c run
/// on the CONFT Cpyr payload (records and FNV-1a hashes of the uploaded VRAM regions);</item>
/// <item>draw lines: gDrawMapCellNode.c with gTestFrustumMargin.c, gTestFrustumFixedNear.c,
/// gIsTriangleFrontFacing.c and gSinCos.c (nodes placed by gUpdateDynamicLightNode.c) - quad and
/// billboard paths, both packet layouts, ABR, backface, near/clip culls, split width, animated
/// records;</item>
/// <item>window lines: gDrawCellWindowObjects.c with gReapExpiredLightNodes.c (the node draw
/// recorded) - window walk order, key and subcell-mask gates, reap trigger.</item>
/// </list>
/// The GTE units (func_8001010C, func_8001047C) and the inline-asm divide of func_80049F4C are host
/// models in the harness (psx-spx semantics, the same model as <see cref="Gte"/>); every other line
/// is the unchanged original source.
/// </summary>
public sealed class MapCellNodeDrawTests
{
    internal static List<string[]> Vectors() =>
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "golden", "map-cell-node.vectors"))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToList();

    private static int Int(string s) => int.Parse(s);
    private static int Hex(string s) => Convert.ToInt32(s, 16);

    private static SpriteDescriptorTable CpyrTable(List<string[]> lines) =>
        new(lines.Where(t => t[0] == "cpyr" && t[1] == "rec")
            .Select(t => new SpriteDescriptorTable.Record((byte)Int(t[4]), (byte)Int(t[6]),
                t.Skip(8).Select(b => (byte)Hex(b)).ToArray()))
            .ToArray());

    /// <summary>
    /// gDrawMapCellNode (func_8004A048): every draw scenario of the harness, with the node, view and
    /// D_8009F77C record the original saw, emits the same 13 packet words or nothing.
    /// </summary>
    [Fact]
    public void DrawMapCellNodeMatchesTheOriginalC()
    {
        var lines = Vectors();
        var sprites = CpyrTable(lines);
        int drawn = 0, dropped = 0;
        foreach (var t in lines.Where(t => t.Length > 1 && t[1] == "idx"))
        {
            int At(string key) => Array.IndexOf(t, key);
            var node = new MapLightNode
            {
                SlotMarker = (short)Int(t[At("idx") + 1]),
                Flags = (byte)Hex(t[At("flags") + 1]),
                Red = (byte)Int(t[At("rgb") + 1]),
                Green = (byte)Int(t[At("rgb") + 2]),
                Blue = (byte)Int(t[At("rgb") + 3]),
                SpawnStamp = Int(t[At("c") + 1]),
                ScaleWord = unchecked((ushort)(short)Int(t[At("d") + 1])),
                Depth = Int(t[At("margin") + 1]),
            };
            for (int i = 0; i < 20; i++)
                node.Points[i] = (short)Int(t[At("pts") + 1 + i]);
            var rot = t.Skip(At("rot") + 1).Take(9).Select(s => (short)Int(s)).ToArray();
            var view = new MapCellView(Int(t[At("cam") + 1]), Int(t[At("cam") + 2]), Int(t[At("cam") + 3]),
                new Gte.Loaded(rot, 0, 0, 0), Int(t[At("h") + 1]), Int(t[At("ofx") + 1]),
                Int(t[At("ofy") + 1]), Int(t[At("players") + 1]), Int(t[At("ft") + 1]));
            // The harness table holds the CONFT records up to the scenario's record.
            Assert.True(-node.SlotMarker - 1 == Int(t[At("rec") + 1]), t[0]);
            uint[]? packet = MapCellNodeDraw.DrawMapCellNode(node, Int(t[At("cell") + 1]),
                Int(t[At("cell") + 2]), view, sprites);
            var expected = t.Skip(At("out") + 1).ToArray();
            if (expected.Length == 1 && expected[0] == "none")
            {
                Assert.True(packet is null, t[0]);
                dropped++;
            }
            else
            {
                Assert.True(packet is not null, t[0]);
                Assert.Equal(expected.Select(w => Convert.ToUInt32(w, 16)).ToArray(), packet!);
                drawn++;
            }
        }
        Assert.True(drawn >= 30 && dropped >= 10, $"drawn {drawn}, dropped {dropped}");
    }

    /// <summary>
    /// gDrawCellWindowObjects (func_8004A924): the 5x5 walk calls the node draw in the original order
    /// with the same absolute cells, skips expired keys and nodes whose subcell mask misses the window
    /// mask word, fires the reap (gReapExpiredLightNodes) only when D_8009F794 + 0x4B0 &lt; D_8009FAA4,
    /// and stores the new stamp.
    /// </summary>
    [Fact]
    public void CellWindowWalkMatchesTheOriginalC()
    {
        var lines = Vectors();
        int scenarios = 0;
        foreach (var setup in lines.Where(t => t.Length > 1 && t[1] == "setup"))
        {
            string name = setup[0];
            int At(string key) => Array.IndexOf(setup, key);
            var grid = new MapLightGrid();
            grid.Allocate(13, 15);
            int count = Int(setup[At("nodes") + 1]);
            var nodes = new MapLightNode[count];
            for (int i = 0; i < count; i++)
            {
                int b = At("nodes") + 2 + i * 7;
                nodes[i] = new MapLightNode { Cell = -1, Flags = (byte)Hex(setup[b + 5]), Key = Int(setup[b + 6]) };
                grid.UpdateNode(nodes[i], Int(setup[b]), Int(setup[b + 1]), Int(setup[b + 2]),
                    Int(setup[b + 3]), Int(setup[b + 3]), Int(setup[b + 4]), 0, 0);
            }
            grid.FrameTime = Int(setup[At("ft") + 1]);
            grid.LastCleanupTime = Int(setup[At("last") + 1]);
            int[] masks = setup.Skip(At("masks") + 1).Take(25).Select(Hex).ToArray();
            var calls = new List<string>();
            MapCellNodeDraw.WalkCellWindow(grid, Int(setup[At("origin") + 1]), Int(setup[At("origin") + 2]),
                masks, (node, cellZ, cellX) => calls.Add($"{Array.IndexOf(nodes, node)} {cellZ} {cellX}"));

            var mine = lines.Where(t => t[0] == name).ToList();
            Assert.Equal(mine.Where(t => t[1] == "call").Select(t => $"{t[2]} {t[3]} {t[4]}").ToList(), calls);
            Assert.Equal(Int(mine.Single(t => t[1] == "last")[2]), grid.LastCleanupTime);
            var freed = mine.Where(t => t[1] == "free").Select(t => Int(t[2])).ToHashSet();
            foreach (var t in mine.Where(t => t[1] == "linked"))
            {
                int i = Int(t[2]);
                bool linked = false;
                for (var n = grid.Head(nodes[i].Cell); n is not null; n = n.Next)
                    linked |= n == nodes[i];
                Assert.True(linked == (t[3] == "1"), $"{name} node {i}");
                Assert.Equal(!linked, freed.Contains(i));
            }
            scenarios++;
        }
        Assert.Equal(5, scenarios);
    }

    /// <summary>
    /// gLoadTextureChunksToVram + gBuildSpriteDescTable on the shipped CONFT Cpyr record: the same 10
    /// D_8009F77C records (frame count, shift, stamped frame bytes) and the same CLUT rows and 4-bit
    /// pixel block in VRAM as the original C produced from the same payload.
    /// </summary>
    [ConftFact]
    public void CpyrAtlasLoadMatchesTheOriginalC()
    {
        string mission = LevelSceneRetirementTests.FindMission()
            ?? throw new InvalidOperationException("Retail disc not found.");
        var lines = Vectors();
        var head = lines.Single(t => t[0] == "cpyr" && t[1] == "count");
        var vram = new Vram();
        var table = SpriteDescriptorTable.Load(File.ReadAllBytes(mission), vram);
        Assert.NotNull(table);
        Assert.Equal(Int(head[2]), table!.Count);
        Assert.Equal(Hex(head[4]), unchecked((int)Fnv(vram, 0x140, 0x1E0, 0x40, 0x20)));
        Assert.Equal(Hex(head[6]), unchecked((int)Fnv(vram, 0x140, 0, 0x40, 0x1E0)));
        var expected = CpyrTable(lines);
        for (int i = 0; i < table.Count; i++)
        {
            Assert.Equal(expected[i].Count, table[i].Count);
            Assert.Equal(expected[i].Shift, table[i].Shift);
            Assert.Equal(expected[i].Frames, table[i].Frames);
        }
    }

    private static uint Fnv(Vram vram, int x0, int y0, int w, int h)
    {
        uint hash = 2166136261u;
        for (int y = y0; y < y0 + h; y++)
            for (int x = x0; x < x0 + w; x++)
            {
                ushort cell = vram.ReadCell(x, y);
                hash = unchecked((hash ^ (uint)(cell & 0xFF)) * 16777619u);
                hash = unchecked((hash ^ (uint)(cell >> 8)) * 16777619u);
            }
        return hash;
    }
}
