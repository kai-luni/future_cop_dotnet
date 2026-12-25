using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The actor contact of todo 248 against the unchanged decomp units (tests/golden/mech-actor-contact.vectors,
/// printed under qemu by tests/host/mech/regen_actor_contact_vectors.sh): GRID is the producer of
/// D_800A8DC0, func_80062FB4 with its gathers, sweep, traversals and func_800620D8; ACTOR is the
/// consumer, func_8005220C with one player down to func_80061CAC, func_80058378 and func_80051EB8.
/// </summary>
public class PlayerCollisionCandidateTests
{
    public sealed record Vector(int Line, string Kind, Dictionary<string, int> In, Dictionary<string, int> Out)
    {
        public int I(string name, int fallback = 0) => In.TryGetValue(name, out int v) ? v : fallback;
    }

    private static readonly Lazy<List<Vector>> Vectors = new(() =>
    {
        var list = new List<Vector>();
        int n = 0;
        foreach (var raw in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "golden", "mech-actor-contact.vectors")))
        {
            n++;
            var tokens = raw.Split('#')[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0 || tokens[0] == "MIS") continue;
            int sep = Array.IndexOf(tokens, "->");
            static Dictionary<string, int> Map(string[] t) =>
                t.Select(x => x.Split('=')).ToDictionary(x => x[0], x => int.Parse(x[1]));
            list.Add(new Vector(n, tokens[0], Map(tokens[1..sep]), Map(tokens[(sep + 1)..])));
        }
        return list;
    });

    public static IEnumerable<object[]> Cases(string kind) =>
        Vectors.Value.Where(v => v.Kind == kind).Select(v => new object[] { v.Line });

    private static Vector At(int line) => Vectors.Value.Single(v => v.Line == line);

    // ---- GRID ------------------------------------------------------------------------------------

    /// <summary>grid_callback of the harness: message 10 answers 0 when (id &amp; 7) == 5.</summary>
    private sealed class GridActor : LiveEntity
    {
        public override int RecordId => RuntimeId;
        public override int DispatchType => 11;
        public override (int X, int Z) GroundPosition => (0, 0);
        public override int HandleMessage(int message, EntityWorld world, object? data) =>
            message == 10 && (RuntimeId & 7) == 5 ? 0 : 1;
    }

    /// <summary>The generator of grid_case in tests/host/mech/mech_harness.c, draw for draw.</summary>
    private static (List<CollisionListEntry> List, CollisionGridSession Session, CollisionView View0, CollisionView View1)
        GridCase(Vector v)
    {
        uint seed = (uint)v.I("seed");
        int Next(int n) { unchecked { seed = seed * 1103515245u + 12345u; return (int)((seed >> 16) & 0x7FFF) % n; } }
        int Offset(int spread) => ((Next(0x8000) * (spread >> 8)) >> 7) - spread / 2;
        int count = v.I("n"), players = v.I("pc"), spread = v.I("spread");
        int a0 = 0x108000 + Next(0x8000), a1 = 0x108000 + Next(0x8000);
        var anchors = new[] { a0, a1, a0 + v.I("vz"), a1 + v.I("vx") };
        int[] cells0 = Enumerable.Repeat(0xFFFF, 25).ToArray(), cells1 = Enumerable.Repeat(0xFFFF, 25).ToArray();
        for (int i = 0; i < 25 && v.I("holes") != 0; i++) { cells0[i] = Next(0x8000) << 1; cells1[i] = Next(0x8000) << 1; }
        uint[] bits = { 0x40, 0x40, 0x40, 0x800040, 0x140, 0x44, 0x2000, 0x200 };
        int first = Next(count - 1);
        var list = new List<CollisionListEntry>();
        for (int i = 0; i < count; i++)
        {
            int slot = i == first ? 0 : i == first + 1 && players == 2 ? 1 : -1;
            LiveEntity entity;
            CollisionCoord coord;
            int id = i + 1;
            if (slot >= 0)
            {
                entity = new PlayerUnit(id, 0, 0, 0, 100) { SlotC1 = (byte)slot, Flags = 0x40000308 };
                int x = anchors[slot * 2 + 1] + Next(0x4000), z = anchors[slot * 2] + Next(0x4000);
                coord = new CollisionCoord(x, 0, z, 1760, 0, 0);
            }
            else
            {
                int view = players == 2 ? Next(2) : 0;
                entity = new GridActor { Flags = bits[Next(8)] };
                int x = anchors[view * 2 + 1] + Offset(spread);
                int y = Next(0x2000) - 0x1000;
                int z = anchors[view * 2] + Offset(spread);
                coord = new CollisionCoord(x, y, z, Next(v.I("rad", 0x1000)), 0, 0);
                if (Next(16) == 0) id = 0;
            }
            entity.RuntimeId = id;
            list.Add(new CollisionListEntry(entity, coord));
        }
        return (list, new CollisionGridSession(v.I("mode"), players, 60, 60, 2),
            new CollisionView(new CameraGroundAnchorPair(anchors[0], anchors[1]), cells0),
            new CollisionView(new CameraGroundAnchorPair(anchors[2], anchors[3]), cells1));
    }

    /// <summary>func_80062FB4: the clip rectangle and both buckets, count byte and ring included.</summary>
    [Theory, MemberData(nameof(Cases), "GRID")]
    public void CandidateProducerMatchesRetail(int line)
    {
        var v = At(line);
        var (list, session, view0, view1) = GridCase(v);
        var candidates = new PlayerCollisionCandidates();

        var grid = candidates.Update(new EntityWorld(), list, session, view0, view1);

        Assert.Equal((v.Out["rx"], v.Out["ry"], v.Out["rw"], v.Out["rh"]), (grid.X, grid.Z, grid.Width, grid.Height));
        for (int player = 0; player < 2; player++)
        {
            var bucket = candidates[player];
            char name = player == 0 ? 'a' : 'b';
            Assert.Equal(v.Out["c" + player], bucket.Count);
            for (int i = 0; i < Math.Min((int)bucket.Count, 8); i++)
            {
                Assert.Equal(v.Out[name + i.ToString()], bucket.Entries[i].Id);
                Assert.Equal(bucket.Entries[i].Id, bucket.Entries[i].Target!.RuntimeId);
            }
        }
    }

    /// <summary>The vectors reach every clip mode, a hole in the coverage, both buckets and a wrapped ring.</summary>
    [Fact]
    public void ProducerVectorsReachEveryBranch()
    {
        var grid = Vectors.Value.Where(v => v.Kind == "GRID").ToList();
        foreach (var (pc, mode) in new[] { (1, 0), (2, 0), (1, 1), (2, 1) })
            Assert.Contains(grid, v => v.I("pc") == pc && v.I("mode") == mode && v.Out["c0"] > 1);
        Assert.Contains(grid, v => v.I("holes") == 1 && v.Out["c0"] > 1);
        Assert.Contains(grid, v => v.Out["c0"] > 8 && v.Out["a0"] != 0);
        Assert.Contains(grid, v => v.Out["c1"] > 8);
        Assert.Contains(grid, v => v.I("n") == 300 && v.Out["c0"] > 0);
    }

    /// <summary>A second frame without partners empties the buckets (gUpdateViewCollisionGrid.c:87-90).</summary>
    [Fact]
    public void EveryFrameClearsBothBuckets()
    {
        var v = Vectors.Value.First(x => x.Kind == "GRID" && x.Out["c0"] > 0 && x.Out["c1"] > 0);
        var (list, session, view0, view1) = GridCase(v);
        var candidates = new PlayerCollisionCandidates();
        candidates.Update(new EntityWorld(), list, session, view0, view1);
        Assert.True(candidates[0].Count > 0 && candidates[1].Count > 0);
        candidates.Update(new EntityWorld(), list.Where(e => e.Entity is PlayerUnit).ToList(), session, view0, view1);
        Assert.Equal((0, 0), ((int)candidates[0].Count, (int)candidates[1].Count));
    }

    // ---- ACTOR -----------------------------------------------------------------------------------

    /// <summary>The actor's model record: one 3DBB box, with or without the collision-part bit 27.</summary>
    private static Model ActorModel(Vector v)
    {
        var model = new Model
        {
            Header = new[] { v.I("part") != 0 ? 0x08010001u : 0x00010001u },
            CollisionPartCount = 1,
        };
        model.FrameBounds.Add(new short[] { 0, 0, 0, (short)v.I("ex"), (short)v.I("ey"), (short)v.I("ez"), 0, 0 });
        return model;
    }

    /// <summary>func_8005220C with one player and the harness's candidate (actor_case).</summary>
    [MechContactVector, MemberData(nameof(Cases), "ACTOR")]
    public void ActorContactMatchesRetail(int line)
    {
        var v = At(line);
        int sx = v.I("sx"), sy = v.I("sy"), sz = v.I("sz");
        var self = new MechBody
        {
            X = sx, Y = sy, Z = sz, ContactX = sx, ContactY = sy, ContactZ = sz,
            ContactRadius = 1760, ContactHeight = 294, ContactWidth = 25,
            FrameBounds = new[] { new short[] { 0, 0, 0, 0, 0, 0, (short)(v.I("pr") >> 4), 0 } },
        };
        new[] { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 }.CopyTo(self.Basis, 0);
        int[] basis = v.I("rot") != 0
            ? new[] { 0, 0, -0x10000, 0, 0x10000, 0, 0x10000, 0, 0 }
            : new[] { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 };
        int x = sx + v.I("dx"), y = sy + v.I("dy"), z = sz + v.I("dz");
        var coord = new CollisionCoord(x, y, z, v.I("ar"), v.I("ah"), v.I("aw"))
        {
            PartPose = new ModelPartPose(ActorModel(v), 0, new Gte.Mat(basis, x, y, z)),
        };
        var actor = new GridActor { RuntimeId = v.I("stale") != 0 ? 78 : 77 };
        var world = new MechWorld(LevelMap.FromMisFile(MechContactTests.FindMission()!))
        {
            FrameDelta = v.I("ft"),
            ContactTarget = target => new MechContactTarget(new MechEntityWords(77, (short)v.I("dmg"), v.I("fl")), coord),
        };
        for (int i = 0; i < v.I("cnt", 1); i++) world.Candidates[0].Append(actor.RuntimeId, actor);
        var hits = new List<(int Amount, int Source)>();
        world.PlayerHit = (_, amount, source) => hits.Add((amount, source));

        int ret = MechContact.CheckPlayerContactHits(self, world);

        Assert.Equal(v.Out["ret"], ret);
        Assert.Equal(ret, hits.Count);
        Assert.All(hits, h => Assert.Equal((v.Out["hd"], v.Out["hs"]), h));
        Assert.Equal((v.Out["ix"], v.Out["iz"]), (self.ImpulseX, self.ImpulseZ));
        Assert.Equal(v.Out["wall"], self.Wall);
        // :103-105 returns before the copy; every other call refreshes the info coord.
        Assert.Equal(v.I("cnt", 1) != 0, self.ContactCoord.HasValue);
    }

    [Fact]
    public void ActorVectorsReachBothPushBranches()
    {
        var actor = Vectors.Value.Where(v => v.Kind == "ACTOR").ToList();
        Assert.Contains(actor, v => (v.Out["mask"] & 1) != 0 && v.Out["ix"] != 0);      // mode 1, 2D branch
        Assert.Contains(actor, v => v.Out["mask"] != 0 && (v.Out["mask"] & 1) == 0);    // mode 3, part branch
        Assert.Contains(actor, v => v.Out["ret"] == 8);                                 // clamped to eight
    }
}
