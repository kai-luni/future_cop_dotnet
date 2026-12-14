using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 253: the rail-mover ground registration of <c>gInitRailMoverEntity</c>
/// (<c>gInitRailMoverEntity.c:124-126</c>, <c>func_800378BC</c>).
/// <para>
/// The C test is the entity flag word alone: <c>if (self-&gt;flags &amp; 0x4000) gRegisterGroundObject(self, 0)</c>.
/// It sits after <c>gInitRailSegment</c> (<c>:104</c>) but does not depend on it, and it runs for every
/// dispatch type whose message-2 arm starts with <c>gHandleType5Entity</c>
/// (<c>800382B4.c</c> <c>L80038318</c>): type 5 directly, type 20
/// (<c>gSetupMountedTurretCarrier.c:73</c>), type 26 (<c>gSetupType26Entity.c:68</c>) and type 28
/// (<c>gInitType28Entity.c:53</c>).
/// </para>
/// <para>
/// NO shipped record reaches it: the census test below walks every Cact and Csac record of every CW
/// and PA mission and finds no type-5/20/26/28 record carrying <c>0x4000</c>. The registration cases
/// here are therefore clearly marked synthetic: they spawn a manufactured Csac record through the real
/// <see cref="CsacUnitSpawner.TrySpawn"/> and read the ground table through
/// <see cref="MapObjectRegistry.ProbeGroundObjects"/> (<c>func_8006320C</c>), after the production
/// active-set cull (<see cref="EntityWorld.CullActive"/>) set <c>0x20000000</c> - no test writes a flag.
/// Removing the registration call turns every <c>WithFlag</c> case red.
/// </para>
/// </summary>
public sealed class RailMoverGroundRegistrationTests
{
    private const uint RailFlag = 0x4000;

    /// <summary>
    /// One 3DBB record (count 1, so the first box is not skipped): centre (0, 16, 0), half sizes
    /// (1, 4, 1) in 16-unit cells -> a 32-unit square top at (16 + 4) &lt;&lt; 4 = 320 local units;
    /// short 7 (obj+0x6E) supplies the ground probe radius.
    /// </summary>
    private static Model SingleBoxModel(short probeRadius = 0x40)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write(ChunkReader.TagValue("Cobj"));
        writer.Write(new byte[52]);
        writer.Write(ChunkReader.TagValue("4DGI"));
        writer.Write(16);
        writer.Write(0);
        writer.Write(0x08000000 | 1);
        writer.Write(ChunkReader.TagValue("3DBB"));
        writer.Write(16 + 16);
        writer.Write(1);
        writer.Write(-1);
        foreach (short value in new short[] { 0, 16, 0, 1, 4, 1, 0, probeRadius })
            writer.Write(value);
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, bytes.ToArray());
            return Assert.Single(new MisFile(path).Models);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>CLI tACT record of a Csac spawner template; <paramref name="flags"/> is source +0x14.</summary>
    private static EntityRecord Record(int type, uint flags) =>
        new(0x31, type, 0x100000, 0x10000, 0x200000, flags, 0x100, 2, EntityContainer.Csac, 0, 0,
            new byte[0x54], Array.Empty<int>(), new[] { new ResourceReference("Cobj", 30) });

    /// <summary>A world point 0x100 below the top face of the model's first box, mapped through the pose.</summary>
    private static Vec3 BoxTopProbe(Model model, GroundObjectPose pose)
    {
        short[] box = model.FrameBounds[0];
        int[] loop = pose.Basis;
        int W(int j) => MechMath.Fmul(box[0] << 4, loop[j]) +
            MechMath.Fmul((box[1] + box[4]) << 4, loop[3 + j]) + MechMath.Fmul(box[2] << 4, loop[6 + j]);
        return new Vec3(pose.X + W(0), pose.Y + W(1), pose.Z + W(2));
    }

    /// <summary>
    /// The synthetic Csac unit of one of the four class-5 dispatch types, spawned through the real
    /// spawner and the real active-set cull, returns the hit <c>func_8006320C</c> reports for the
    /// ground entry its message-2 arm registered - or null when the arm registered nothing.
    /// </summary>
    private static GroundObjectHit? SpawnAndProbe(int type, uint flags, out SpawnedCsacUnit unit)
    {
        var model = SingleBoxModel();
        var registry = new MapObjectRegistry();
        registry.InitMissionSpawnState();
        registry.LiveObjects.Allocate();
        registry.ResolveModel = _ => model;
        registry.GroundHeight = _ => 0;
        var world = new EntityWorld();
        var spawner = new CsacUnitSpawner(registry, new RetailRandom(0x1234), world) { ResolveModel = _ => model };
        Assert.NotNull(spawner.Register(Record(type, flags), CsacSpawnerParameters.Default));
        unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(Assert.Single(spawner.Slots), 0));

        // gCullActiveEntitiesSolo (8004DF28.c:141-143): the only writer of 0x20000000.
        world.CullActive(unit.X, unit.Z);
        Assert.Equal(0x20000000u, unit.Flags & 0x20000000u);
        return registry.ProbeGroundObjects(BoxTopProbe(model, unit.GroundObjectPose()));
    }

    [Theory]
    [InlineData(0x05)] // gHandleType5Entity directly (800382B4.c L80038318)
    [InlineData(0x14)] // gSetupMountedTurretCarrier.c:73
    [InlineData(0x1A)] // gSetupType26Entity.c:68
    [InlineData(0x1C)] // gInitType28Entity.c:53
    public void SyntheticCsacClassFiveSetup_RegistersTheUnitAsGroundObjectOnlyWithFlag4000(int type)
    {
        // Synthetic: no shipped record of these types carries 0x4000 (census test below), so the flag is
        // manufactured here and the case is identified as synthetic in its name.
        var hit = SpawnAndProbe(type, RailFlag, out var gated);
        Assert.NotNull(hit);
        Assert.Same(gated, hit!.Value.Surface);
        Assert.Equal(0, hit.Value.Id); // gRegisterGroundObject(self, 0)

        // The same record without the flag keeps its live slot but registers no ground object: the arm
        // is the +0x24 flag word, not the dispatch type (gInitRailMoverEntity.c:124-126).
        Assert.Null(SpawnAndProbe(type, 0, out var plain));
        Assert.NotNull(plain);
    }

    /// <summary>
    /// The census behind "synthetic": every Cact and Csac record of every shipped CX and PA mission,
    /// counted per container and type. Types 5/20/26/28 exist in the shipped data, so the negative
    /// below is not vacuous - but not one of them carries <c>0x4000</c>, which is why the registration
    /// above has no shipped regression.
    /// </summary>
    [RetailFact]
    public void NoShippedClassFiveRecordCarriesFlag4000()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var counted = new Dictionary<(EntityContainer Container, int Type), int>();
        var missions = 0;
        var gated = new List<string>();
        foreach (string dir in new[] { "CW", "PA" })
        {
            foreach (string path in Directory.GetFiles(Path.Combine(disc, dir), "*.MIS").OrderBy(p => p))
            {
                missions++;
                foreach (var record in MissionEntities.Load(new MisFile(path)))
                {
                    if (record.Type is not (5 or 20 or 26 or 28)) continue;
                    var key = (record.Container, record.Type);
                    counted[key] = counted.GetValueOrDefault(key) + 1;
                    if ((record.Flags & RailFlag) != 0)
                        gated.Add($"{Path.GetFileName(path)} {record.Container} type {record.Type} id {record.Id}");
                }
            }
        }

        Assert.Empty(gated);
        Assert.True(missions >= 14, $"only {missions} missions were read");
        // Both containers and all four dispatch types are present in the shipped data.
        Assert.All(new[] { 5, 20, 26, 28 }, type => Assert.True(
            counted.GetValueOrDefault((EntityContainer.Cact, type)) +
            counted.GetValueOrDefault((EntityContainer.Csac, type)) > 0,
            $"no shipped record of type {type}"));
        Assert.True(counted.GetValueOrDefault((EntityContainer.Csac, 26)) > 0);
        Assert.True(counted.GetValueOrDefault((EntityContainer.Csac, 20)) > 0);
    }
}
