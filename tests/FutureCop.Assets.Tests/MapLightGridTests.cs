using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 323: the kind-0x5D map-light grid (<see cref="MapLightGrid"/>), ported from
/// gAllocLightGrid.c, gSpawnDynamicLightEffect.c, gSpawnDynamicLightNode.c, gUpdateDynamicLightNode.c,
/// gFreeLightGridNode.c, gReapExpiredLightNodes.c and gBuildSubcellMask.c. The update math (cell
/// placement, depth key, five corner points, 4x4 subcell mask, bucket relink order) is pinned
/// against the unchanged C units compiled by tests/host/map-light-grid/run.sh into
/// tests/golden/map-light-grid.vectors (gUpdateDynamicLightNode.c, gBuildSubcellMask.c,
/// gBuildRotationMatrix.c, gTransformS16PointArray.c, gSinCos.c with the retail D_8009A234 sine
/// table; grid 13 x 15 as func_80063DC8 sizes it for PA/CONFT.MIS). The production test fires the
/// CONFT Square laser (slot 0, id 0x00, column 0x14) and follows its light node through the grid.
/// </summary>
public sealed class MapLightGridTests
{
    private static List<string[]> VectorLines() =>
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "golden", "map-light-grid.vectors"))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToList();

    private static int Int(string s) => int.Parse(s);
    private static int Hex(string s) => Convert.ToInt32(s, 16);

    private static MapLightGrid NewGrid()
    {
        var grid = new MapLightGrid();
        grid.Allocate(13, 15);
        return grid;
    }

    private static List<MapLightNode> Chain(MapLightGrid grid, int bucket)
    {
        var nodes = new List<MapLightNode>();
        for (var n = grid.Head(bucket); n is not null; n = n.Next)
            nodes.Add(n);
        return nodes;
    }

    /// <summary>
    /// Replays every scenario of tests/golden/map-light-grid.vectors against the port: the update
    /// inputs drive <see cref="MapLightGrid.UpdateNode"/> on a fresh 13 x 15 grid (the relink
    /// family shares one grid and its nodes across steps, like the C driver), and the mask
    /// scenarios drive <see cref="MapLightGrid.BuildSubcellMask"/> directly.
    /// </summary>
    [Fact]
    public void UpdateNodeAndSubcellMaskMatchTheHostCUnitVectors()
    {
        var grids = new Dictionary<string, MapLightGrid>();
        var pending = new Dictionary<string, MapLightNode>();
        MapLightGrid? relinkGrid = null;
        var relinkNodes = new Dictionary<char, MapLightNode>();

        foreach (var t in VectorLines())
        {
            string name = t[0];
            if (t[1] == "in" && t.Length > 10 && t[10] == "flags")
            {
                // <name> in <x> <z> <y> <w> <d> <angle> <arg7> <arg8> flags <hex> key <dec>
                int x = Int(t[2]), z = Int(t[3]), y = Int(t[4]), w = Int(t[5]), d = Int(t[6]);
                int angle = Int(t[7]), arg7 = Int(t[8]), arg8 = Int(t[9]);
                byte flags = (byte)Hex(t[11]);
                int key = Int(t[13]);
                MapLightGrid grid;
                MapLightNode node;
                if (name.StartsWith("relink-", StringComparison.Ordinal))
                {
                    relinkGrid ??= NewGrid();
                    char id = name["relink-".Length];
                    if (!relinkNodes.TryGetValue(id, out node!))
                    {
                        node = new MapLightNode { Cell = -1, Flags = flags, Key = key };
                        relinkNodes[id] = node;
                    }
                    grid = relinkGrid;
                }
                else
                {
                    grid = NewGrid();
                    node = new MapLightNode { Cell = -1, Flags = flags, Key = key };
                    grids[name] = grid;
                }
                grid.UpdateNode(node, x, z, y, w, d, angle, arg7, arg8);
                pending[name] = node;
            }
            else if (t[1] == "in")
            {
                // <name> in <x> <y> <left> <right> <top> <bottom> mask <hex>
                Assert.Equal("mask", t[8]);
                int mask = MapLightGrid.BuildSubcellMask(Int(t[2]), Int(t[3]), Int(t[4]),
                    Int(t[5]), Int(t[6]), Int(t[7]));
                Assert.Equal(Hex(t[9]), mask);
            }
            else if (t[1] == "cell")
            {
                // <name> cell <dec> depth <dec> mask <hex> flags <hex> p0 <x> <y> <z> ... p4 ...
                var node = pending[name];
                Assert.Equal(Int(t[2]), (int)node.Cell);
                Assert.Equal(Int(t[4]), node.Depth);
                Assert.Equal(Hex(t[6]), (int)node.SubcellMask);
                Assert.Equal(Hex(t[8]), (int)node.Flags);
                for (int i = 0; i < 5; i++)
                {
                    int b = 9 + i * 4;
                    Assert.Equal("p" + i, t[b]);
                    var p = node.Point(i);
                    Assert.Equal(Int(t[b + 1]), (int)p.X);
                    Assert.Equal(Int(t[b + 2]), (int)p.Y);
                    Assert.Equal(Int(t[b + 3]), (int)p.Z);
                }
            }
            else if (t[1] == "chain")
            {
                // <name> chain <bucket> [<key> ...]
                MapLightGrid grid = name.StartsWith("relink-", StringComparison.Ordinal)
                    ? relinkGrid! : grids[name];
                var keys = Chain(grid, Int(t[2])).Select(n => n.Key).ToList();
                Assert.Equal(t.Skip(3).Select(Int).ToList(), keys);
            }
            else
            {
                throw new InvalidDataException("unexpected vector line: " + string.Join(' ', t));
            }
        }
    }

    /// <summary>
    /// gSpawnDynamicLightNode.c:108-115 gates: both extent words below 0x40 reject the request,
    /// an unallocated grid rejects it, and gSpawnDynamicLightEffect.c:54-56 rejects an unknown
    /// descriptor id; a valid request takes the pool and places the node (:142-185).
    /// </summary>
    [Fact]
    public void SpawnFromRequestAppliesTheRetailGatesAndNodeFields()
    {
        var grid = NewGrid();
        var square = new LightRequest(6, 0x50, 0x50, 0x5A, 835, 0xF001, 0, -1, -1,
            127, 32, 32, (583664, 13360, 741382));

        MapLightNode? spawned = grid.SpawnFromRequest(square, (583664, 13360, 741382));
        Assert.NotNull(spawned);
        var node = spawned!;
        Assert.Equal(-6, (int)node.SlotMarker);          // ~index 5 (id 6), gSpawnDynamicLightEffect.c:56
        Assert.Equal(-1, node.Key);                      // length = rate 1 * scale -1
        Assert.Equal(0x5A, (int)node.Flags);
        Assert.Equal(127, (int)node.Red);
        Assert.Equal(32, (int)node.Green);
        Assert.Equal(32, (int)node.Blue);
        Assert.Equal(0xFFFF, node.ScaleWord);            // u16 read of the s16 scale -1
        Assert.Equal(57, (int)node.Cell);
        Assert.Equal(0x500, node.Depth);
        Assert.Equal(0x0200, (int)node.SubcellMask);

        Assert.Null(grid.SpawnFromRequest(square with { Width = 0x30, Depth = 0x30 },
            (583664, 13360, 741382)));                   // both extents below 0x40
        Assert.Null(grid.SpawnFromRequest(square with { PoolId = 99 },
            (583664, 13360, 741382)));                   // unknown descriptor id
        var unallocated = new MapLightGrid();
        Assert.Null(unallocated.SpawnFromRequest(square, (583664, 13360, 741382)));
    }

    /// <summary>
    /// gReapExpiredLightNodes.c:49-77: buckets walk from last to first; along a bucket the walk
    /// stops at the first node with a negative key or flag 0x40 set, and every node with a key at
    /// or below the frame stamp before that is unlinked and returned to the pool. Kind-0x5D
    /// object lights always carry 0x40 (request kind | 0x40), so the reap never walks them - they
    /// are released by gFreeLightGridNode at message 10; the reap covers the nodes without the
    /// bit (emitter particle lights, request kind 0x16).
    /// </summary>
    [Fact]
    public void ReapExpiredFreesDueNodesAndStopsAtNegativeKeysAndFlag40()
    {
        var grid = NewGrid();
        grid.FrameTime = 10;
        // Cell 0: [flag40(key 5), due(key 3), due(key 7)] - inserted head-first because every
        // key is non-negative (gUpdateDynamicLightNode.c:120-123), so the flag-0x40 head stops
        // the walk and nothing in this bucket is reaped.
        var due7 = new MapLightNode { Cell = -1, Flags = 0x16, Key = 7 };
        var due3 = new MapLightNode { Cell = -1, Flags = 0x16, Key = 3 };
        var flag40 = new MapLightNode { Cell = -1, Flags = 0x40, Key = 5 };
        grid.UpdateNode(due7, 100000, 100000, 8992, 0x500, 0x500, 0, 0, 0);
        grid.UpdateNode(due3, 100000, 100000, 8992, 0x500, 0x500, 0, 0, 0);
        grid.UpdateNode(flag40, 100000, 100000, 8992, 0x500, 0x500, 0, 0, 0);
        // Cell 42: a single due node (head unlink).
        var due42 = new MapLightNode { Cell = -1, Flags = 0x16, Key = 4 };
        grid.UpdateNode(due42, 400000, 500000, 8992, 0x500, 0x500, 0, 0, 0);
        // Cell 27: a negative-key node (never reaped, gReapExpiredLightNodes.c:51).
        var persistent = new MapLightNode { Cell = -1, Flags = 0x16, Key = -1 };
        grid.UpdateNode(persistent, 300000, 200000, 6992, 0x500, 0x500, 0, 0, 0);
        // Cell 15: [not-yet-due(key 12), due(key 2)] - the head survives, the node behind it is
        // unlinked through the predecessor search.
        var due2 = new MapLightNode { Cell = -1, Flags = 0x16, Key = 2 };
        var due12 = new MapLightNode { Cell = -1, Flags = 0x16, Key = 12 };
        grid.UpdateNode(due2, 200000, 300000, 8992, 0x500, 0x500, 0, 0, 0);
        grid.UpdateNode(due12, 200000, 300000, 8992, 0x500, 0x500, 0, 0, 0);

        grid.ReapExpired();

        Assert.Equal(new[] { 5, 3, 7 }, Chain(grid, 0).Select(n => n.Key).ToArray());
        Assert.Empty(Chain(grid, 42));
        Assert.Equal(new[] { -1 }, Chain(grid, 27).Select(n => n.Key).ToArray());
        Assert.Equal(new[] { 12 }, Chain(grid, 15).Select(n => n.Key).ToArray());
    }

    /// <summary>
    /// gFreeLightGridNode.c:43-58: a non-negative cell unlinks the node (head replacement or
    /// predecessor search) and the node always returns to the pool; the message-10 release of
    /// gHandleLightObjectMsg.c:77-83.
    /// </summary>
    [Fact]
    public void FreeNodeUnlinksHeadAndMiddleAndReturnsToThePool()
    {
        var grid = NewGrid();
        var a = new MapLightNode { Cell = -1, Flags = 0x5A, Key = -1 };
        var b = new MapLightNode { Cell = -1, Flags = 0x5A, Key = -2 };
        var c = new MapLightNode { Cell = -1, Flags = 0x5A, Key = -3 };
        grid.UpdateNode(a, 400000, 500000, 8992, 0x500, 0x500, 0, 0, 0);
        grid.UpdateNode(b, 400000, 500000, 8992, 0x500, 0x500, 0, 0, 0);
        grid.UpdateNode(c, 400000, 500000, 8992, 0x500, 0x500, 0, 0, 0);
        Assert.Equal(new[] { a, b, c }, Chain(grid, 42));   // negative keys tail-append in order

        grid.FreeNode(b);
        Assert.Equal(new[] { a, c }, Chain(grid, 42));
        grid.FreeNode(a);
        Assert.Equal(new[] { c }, Chain(grid, 42));
        grid.FreeNode(c);
        Assert.Empty(Chain(grid, 42));

        // A node that was never placed (cell -1) still returns to the pool without touching a
        // bucket, and the pool reuses freed nodes (capacity 0x180, gInitMapLighting.c:44).
        var stray = new MapLightNode { Cell = -1, Flags = 0x5A, Key = -1 };
        grid.FreeNode(stray);
        var request = new LightRequest(6, 0x50, 0x50, 0x5A, 835, 0xF001, 0, -1, -1,
            127, 32, 32, (583664, 13360, 741382));
        MapLightNode? rented = grid.SpawnFromRequest(request, (583664, 13360, 741382));
        Assert.NotNull(rented);
        Assert.Same(stray, rented);
    }

    /// <summary>
    /// Production path: firing the CONFT Square laser (slot 0, id 0x00) spawns the column-0x14
    /// kind-0x5D light object, whose retained request materializes as a D_8009F780 grid node
    /// through gSpawnDynamicLightEffect / gSpawnDynamicLightNode. The node enters the cell
    /// (z &gt;&gt; 17) + 13 * (x &gt;&gt; 17) with the corner points and subcell mask the host C
    /// produces for the same inputs (the square-spawn-sized vector), stays placed while the effect
    /// lives (the per-frame gUpdateObjectLights re-placement with the stepped size and angle
    /// words), and is unlinked by gFreeLightGridNode when the effect retires
    /// (gHandleLightObjectMsg.c:77-83).
    /// </summary>
    [ConftFact]
    public void SquareMuzzleLightEntersTheGridAndIsFreedWhenTheEffectRetires()
    {
        string mission = LevelSceneRetirementTests.FindMission()
            ?? throw new InvalidOperationException("Retail disc not found.");
        var scene = new LevelScene(mission);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        MapLightGrid? sceneGrid = weapons.MapLightGrid;
        Assert.NotNull(sceneGrid);
        var grid = sceneGrid!;
        Assert.Equal(13, grid.Width);
        Assert.Equal(15, grid.Height);
        Assert.Equal(0x00, weapons.RecordOf(0)!.Id);
        Assert.Equal(0x14, weapons.RecordOf(0)!.HalfA.SecondaryColumn);
        weapons.Slots.Timers[0] = 0;
        WeaponEffectSpawn? spawn = null;
        for (int frame = 0; frame < 9 && spawn is null; frame++)
        {
            scene.AdvanceSoloFrame(5, 1, 0x04000000, AnalogPad.Digital);
            spawn = weapons.EffectSpawns.FirstOrDefault(e => e.Column == 0x14);
        }
        Assert.NotNull(spawn);
        Assert.Equal(LightObjectEffect.SpawnKind, spawn!.Kind);
        var node = Assert.Single(spawn.LightNodes!);
        MapLightNode? placed = node.MapLightNode;
        Assert.NotNull(placed);
        var light = placed!;

        // The observed production spawn position is the square-spawn-sized vector's input, so the
        // node state must equal the host-C output line for that scenario (the placement size 93
        // the retail spawn stores over object->unk12 at gSpawnObjectFromTable.c:380 gives the
        // request extent 186 and the spawn scale 2976).
        Assert.Equal((583664, 13360, 741382), (spawn.X, spawn.Y, spawn.Z));
        var vector = VectorLines().Single(t => t[0] == "square-spawn-sized" && t[1] == "cell");
        Assert.Equal(Int(vector[2]), (int)light.Cell);
        Assert.Equal(Int(vector[4]), light.Depth);
        Assert.Equal(Hex(vector[6]), (int)light.SubcellMask);
        Assert.Equal(Hex(vector[8]), (int)light.Flags);
        for (int i = 0; i < 5; i++)
        {
            int b = 9 + i * 4;
            var p = light.Point(i);
            Assert.Equal(Int(vector[b + 1]), (int)p.X);
            Assert.Equal(Int(vector[b + 2]), (int)p.Y);
            Assert.Equal(Int(vector[b + 3]), (int)p.Z);
        }
        Assert.Equal(-1, light.Key);
        Assert.Equal(-6, (int)light.SlotMarker);
        int cell = (spawn.Z >> 17) + grid.Width * (spawn.X >> 17);
        Assert.Equal((int)light.Cell, cell);
        Assert.Contains(light, Chain(grid, cell));

        // The per-frame gUpdateObjectLights re-placement (gUpdateObjectLights.c:64-98,:119) keeps the
        // node in its cell while the effect lives - the record's src+0x3C word is 0, so :69-76
        // leave the position static - while the size (:77) and angle (:78-82) words step. Each
        // frame's node state equals the host-C output of the matching square-update vector.
        for (int frame = 1; frame <= 3; frame++)
        {
            scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
            var step = VectorLines().Single(t => t[0] == $"square-update-{frame}" && t[1] == "cell");
            Assert.Equal(Int(step[2]), (int)light.Cell);
            Assert.Equal(Int(step[4]), light.Depth);
            Assert.Equal(Hex(step[6]), (int)light.SubcellMask);
            for (int i = 0; i < 5; i++)
            {
                int b = 9 + i * 4;
                var p = light.Point(i);
                Assert.Equal(Int(step[b + 1]), (int)p.X);
                Assert.Equal(Int(step[b + 2]), (int)p.Y);
                Assert.Equal(Int(step[b + 3]), (int)p.Z);
            }
            Assert.Contains(light, Chain(grid, cell));
        }

        // After the effect's lifetime the scene retires the spawn and gFreeLightGridNode
        // unlinks the light from its bucket.
        for (int frame = 0; frame < 60 && weapons.EffectSpawns.Any(e => e.Column == 0x14); frame++)
            scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        Assert.DoesNotContain(weapons.EffectSpawns, e => e.Column == 0x14);
        Assert.DoesNotContain(node, weapons.LightObjectNodes);
        Assert.DoesNotContain(light, Chain(grid, cell));
    }

    /// <summary>
    /// Production path of the draw: the CONFT Square muzzle light, placed in the D_8009F780 grid by the
    /// spawn chain, is drawn by the environment pass through gDrawCellWindowObjects -&gt; gDrawMapCellNode
    /// (gDrawViewLayers.c:69-70) on every rendered frame while the effect lives, and draws nothing once
    /// the effect retired. The first rendered frame's eye, rotation, cell and clock are exactly the
    /// square-draw-sized scenario of tests/golden/map-cell-node.vectors: the spawn frame runs no
    /// integration (gRunEntityWorldTick.c:103 vs :109-112), so it shows the placement-size geometry
    /// with the unstepped 127/32/32; the second rendered frame equals square-draw-sized-u1 after
    /// one gUpdateObjectLights.c integration. A control render without the map-cell layer shows
    /// that the packet reaches the rasterizer and changes only pixels inside its quad.
    /// </summary>
    [ConftFact]
    public void SquareMuzzleLightDrawsThroughTheCellWindowWhileAliveAndNotAfterExpiry()
    {
        string mission = LevelSceneRetirementTests.FindMission()
            ?? throw new InvalidOperationException("Retail disc not found.");
        var scene = new LevelScene(mission);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        var grid = weapons.MapLightGrid!;
        weapons.Slots.Timers[0] = 0;
        WeaponEffectSpawn? spawn = null;
        for (int frame = 0; frame < 9 && spawn is null; frame++)
        {
            scene.AdvanceSoloFrame(5, 1, 0x04000000, AnalogPad.Digital);
            spawn = weapons.EffectSpawns.FirstOrDefault(e => e.Column == 0x14);
        }
        Assert.NotNull(spawn);
        Assert.Equal(LightObjectEffect.SpawnKind, spawn!.Kind);
        var light = Assert.Single(spawn.LightNodes!).MapLightNode;
        Assert.NotNull(light);
        int cell = light!.Cell;
        Assert.Contains(light, Chain(grid, cell));

        scene.Render(new LevelCamera());
        string[] golden = MapCellNodeDrawTests.Vectors().Single(t => t[0] == "square-draw-sized");
        var rotation = Gte.Load(scene.LastView!.Value with { Tx = 0, Ty = 0, Tz = 0 });
        int at = Array.IndexOf(golden, "cam");
        Assert.Equal((Int(golden[at + 1]), Int(golden[at + 2]), Int(golden[at + 3])), scene.Eye);
        at = Array.IndexOf(golden, "rot");
        Assert.Equal(golden.Skip(at + 1).Take(9).Select(Int).ToArray(), rotation.R.Select(r => (int)r).ToArray());
        at = Array.IndexOf(golden, "ft");
        Assert.Equal(Int(golden[at + 1]), grid.FrameTime);
        at = Array.IndexOf(golden, "cell");
        Assert.Equal(cell, Int(golden[at + 1]) + grid.Width * Int(golden[at + 2]));
        uint[] expected = golden.Skip(Array.IndexOf(golden, "out") + 1).Select(w => Convert.ToUInt32(w, 16)).ToArray();
        // The spawn frame runs no gUpdateObjectLights integration (gRunEntityWorldTick.c:103
        // updates the active bucket before the :109-112 pending drain), so the first rendered
        // frame is the spawn state: the placement-size geometry (extent 186 -> scale 2976) with
        // the unstepped request colour 127/32/32 - exactly the host-C square-draw-sized packet.
        var packet = Assert.Single(scene.MapCellNodePackets);
        Assert.Equal(expected, packet);
        Assert.Equal(0x3E20207Fu, packet[1]);

        // Control: the same frame without the map-cell layer differs only inside the quad.
        byte[] lit = (byte[])scene.Rgb.Clone();
        scene.MapCellNodesDisabledForTests = true;
        scene.Render(new LevelCamera());
        scene.MapCellNodesDisabledForTests = false;
        Assert.Empty(scene.MapCellNodePackets);
        int minX = Math.Min(Math.Min(X(packet[2]), X(packet[5])), Math.Min(X(packet[8]), X(packet[11])));
        int maxX = Math.Max(Math.Max(X(packet[2]), X(packet[5])), Math.Max(X(packet[8]), X(packet[11])));
        int minY = Math.Min(Math.Min(Y(packet[2]), Y(packet[5])), Math.Min(Y(packet[8]), Y(packet[11])));
        int maxY = Math.Max(Math.Max(Y(packet[2]), Y(packet[5])), Math.Max(Y(packet[8]), Y(packet[11])));
        int changed = 0;
        for (int p = 0; p < lit.Length / 3; p++)
        {
            if (lit[p * 3] == scene.Rgb[p * 3] && lit[p * 3 + 1] == scene.Rgb[p * 3 + 1] && lit[p * 3 + 2] == scene.Rgb[p * 3 + 2])
                continue;
            changed++;
            int px = p % LevelScene.Width, py = p / LevelScene.Width;
            Assert.InRange(px, minX, maxX);
            Assert.InRange(py, minY, maxY);
        }
        Assert.True(changed > 0, "the map-cell packet changed no rendered pixels");

        // One frame later the admitted node has run its first gUpdateObjectLights.c integration
        // (dt = 5: :77 size 93 -> 96 -> scale 3072, :78-82 angle -4095 -> -4089, :84-96 colour
        // 127/32/32 -> 118/29/29); the full packet equals the host-C square-draw-sized-u1 output.
        scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        string[] goldenU1 = MapCellNodeDrawTests.Vectors().Single(t => t[0] == "square-draw-sized-u1");
        at = Array.IndexOf(goldenU1, "ft");
        Assert.Equal(Int(goldenU1[at + 1]), grid.FrameTime);
        uint[] expectedU1 = goldenU1.Skip(Array.IndexOf(goldenU1, "out") + 1).Select(w => Convert.ToUInt32(w, 16)).ToArray();
        scene.Render(new LevelCamera());
        Assert.Contains(scene.MapCellNodePackets, p => p.SequenceEqual(expectedU1));
        Assert.Equal(0x3E1D1D76u, expectedU1[1]);

        // Every rendered frame while the first light lives carries its current colour. The
        // geometry evolves with the stepped size/angle words - pinned per frame by the
        // square-update grid vectors and by the MapCellNodeDrawTests replay against the original
        // C draw - so this loop tracks the colour words only.
        int aliveFrames = 0;
        for (int frame = 0; frame < 60 && weapons.LightObjectNodes.Contains(spawn.LightNodes![0]); frame++)
        {
            scene.Render(new LevelCamera());
            uint colour = 0x3E000000u | (uint)light.Red | ((uint)light.Green << 8) | ((uint)light.Blue << 16);
            Assert.Contains(scene.MapCellNodePackets, p =>
                new[] { 1, 4, 7, 10 }.All(i => p[i] == colour));
            aliveFrames++;
            scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        }
        Assert.True(aliveFrames > 1);

        // After every column-0x14 light retired the cell window draws nothing.
        for (int frame = 0; frame < 120 && weapons.EffectSpawns.Any(e => e.Column == 0x14); frame++)
            scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        Assert.DoesNotContain(weapons.EffectSpawns, e => e.Column == 0x14);
        Assert.DoesNotContain(light, Chain(grid, cell));
        scene.Render(new LevelCamera());
        Assert.Empty(scene.MapCellNodePackets);
    }

    private static int X(uint xy) => (short)(xy & 0xFFFF);
    private static int Y(uint xy) => (short)(xy >> 16);
}
