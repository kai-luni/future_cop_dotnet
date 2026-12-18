using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 182: the pair coordinate (<c>obj + 0x5C</c> position with <c>+0x68/+0x6C/+0x6E</c> radius,
/// height and width) carries the model instance's <em>committed</em> 3DBB frame record. The three
/// bound words start on record 0 (func_80013AF0, asm 0x80013B08-0x80013B44) and every frame commit
/// replaces them from <c>frames[frame]</c> (gSetModelFrame.c:70-76), which the flyer tick
/// (gUpdateHoverEnemy.c:162-165) and the type-11 handler (gHandleType11EntityMessages.c:91-96) call
/// after advancing the track. The drone half of the todo is a data negative: the 3DBB records are
/// part-major (<c>Model.CollisionPartStride</c>), CONFT's drone model 56 holds one frame per part,
/// and its model table carries no AnmD clip.
/// </summary>
public sealed class TurretSkyCaptainFrameRecordTests
{
    private const string Conft = "PA/CONFT.MIS";

    /// <summary>Sky Captain entity type (gGetEntityHandlerForType.c): the drone record type.</summary>
    private const int SkyCaptainType = 0x25;

    /// <summary>CONFT's animated Cact type-11 record on model 28 (todo 228).</summary>
    private const int AnimatedType11Record = 245;

    private static (int Radius, int Height, int Width) Triple(Model model, int frame) =>
        (model.FrameBounds[frame][6] << 4, (short)(ushort)model.FrameBounds[frame][4],
            (short)(ushort)model.FrameBounds[frame][7]);

    private static int FramesPerPart(Model model) => Math.Max(1, model.CollisionPartStride / 16);

    /// <summary>
    /// The coordinate of a model instance at a frame binds radius, height and width from that frame's
    /// record, as gSetModelFrame.c:70-76 rewrites them on every frame change. CONFT's player model 15
    /// changes all three over its 371 frames (4528/189/211 at frame 0), and so does the Cact model 49
    /// the type-0x63 prop uses. Before the fix both kept the first record at every frame.
    /// </summary>
    [MissionFact(Conft)]
    public void ModelCoordTakesTheBoundsOfTheCommittedFrame()
    {
        string mission = RetailMissions.Find(Conft)!;
        var file = new MisFile(mission);
        foreach (var (modelId, frame) in new[] { (15, 1), (15, 200), (49, 10) })
        {
            var model = file.Models.Single(m => m.Id == modelId);
            var first = Triple(model, 0);
            var committed = Triple(model, frame);
            Assert.NotEqual(first, committed);
            var coord = CollisionCoord.FromModel(0, 0, 0, model, frame);
            Assert.Equal(committed, (coord.Radius, coord.Height, coord.Width));
            // The base record the init path (func_80013AF0) binds is untouched and still frame 0.
            Assert.Equal(first, Triple(model, 0));
            Assert.Equal(first, (CollisionCoord.FromFrameBounds(0, 0, 0, model.FrameBounds).Radius,
                CollisionCoord.FromFrameBounds(0, 0, 0, model.FrameBounds).Height,
                CollisionCoord.FromFrameBounds(0, 0, 0, model.FrameBounds).Width));
        }
    }

    /// <summary>
    /// The pair coordinate of the animated type-11 actor follows the frame the production tick
    /// committed. CONFT record 245 on model 28 is a measured negative for the todo's frame-record
    /// bullet: the records are part-major (stride 6 frames, 2 parts) and part 0's six records all hold
    /// 6704/380/175, so the triples the clip (AnmD 0..5, duration 20) sweeps never differ. The second
    /// part's record (6096/380/16) is not a frame of this instance.
    /// </summary>
    [MissionFact(Conft)]
    public void AnimatedType11PairBoundsFollowTheCommittedFrameRecord()
    {
        string mission = RetailMissions.Find(Conft)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var actor = scene.Entities!.Units.OfType<CactType11Entity>().Single(e => e.RecordId == AnimatedType11Record);
        var model = actor.Model;
        Assert.Equal(2, model.CollisionPartCount);
        Assert.Equal(6, FramesPerPart(model));
        Assert.Equal((6704, 380, 175), Triple(model, 0));
        for (int frame = 0; frame < 6; frame++)
            Assert.Equal(Triple(model, 0), Triple(model, frame));

        // Keep the actor inside EntityWorld.ActiveRange so the frame's gBroadcastEntityMessage(6, dt, 0)
        // reaches it, as AnimatedType11ActorTests does.
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (actor.X, actor.Y, actor.Z);

        bool advanced = false;
        for (int i = 0; i < 60; i++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
            int frame = actor.Animation.Frame;
            advanced |= frame > 0;
            var pair = actor.PairCoord!.Value;
            Assert.Equal(Triple(model, frame), (pair.Radius, pair.Height, pair.Width));
        }
        Assert.True(advanced, "the clip never advanced through the production frame loop");
    }

    /// <summary>
    /// The committed frame of a Sky Captain drone cannot leave 0 unless its model carries an AnmD clip
    /// table (gInitHoverEnemy.c:279-281 installs the <c>+0x120</c> track only from a non-zero
    /// <c>model + 0x10</c>; gAdvanceAnimTrack.c:110-112 returns without clips and gSetModelFrame.c:70-72
    /// then returns on the unchanged frame). Seventeen of the eighteen shipped type-0x25 records have
    /// no clip table and one frame per 3DBB part, so frame 0 is their only record. JOKE.MIS record 164
    /// is the exception: model 63 carries clips and seven frames per part, which the port cannot
    /// advance yet (open item in the todo).
    /// </summary>
    [RetailFact]
    public void ShippedDroneModelsCarryOneFramePerPart()
    {
        string disc = LevelTerrainTests.FindDisc() ?? throw new InvalidOperationException("Retail disc tree is absent");
        var clipped = new List<string>();
        int records = 0;
        foreach (string path in Directory.EnumerateFiles(disc, "*.MIS", SearchOption.AllDirectories)
                     .OrderBy(p => p, StringComparer.Ordinal))
        {
            var file = new MisFile(path);
            foreach (var record in MissionEntities.Load(file).Where(r => r.Type == SkyCaptainType))
            {
                records++;
                var model = file.Models.Single(m => m.Id == record.Model());
                if (model.AnimationClips.Count == 0)
                {
                    Assert.Equal(1, FramesPerPart(model));
                    continue;
                }
                clipped.Add($"{Path.GetFileName(path)}:{record.Id} model {record.Model()} frames={FramesPerPart(model)}");
            }
        }
        Assert.Equal(18, records);
        Assert.Equal(new[] { "JOKE.MIS:164 model 63 frames=7" }, clipped.ToArray());
    }

    /// <summary>
    /// Through the production turret-to-drone contact of <see cref="TurretSkyCaptainDamageTests"/> the
    /// drone's committed frame stays 0 and its pair coordinate keeps the first record
    /// (10736/181/646), which is what <see cref="ShippedDroneModelsCarryOneFramePerPart"/> predicts
    /// from gUpdateHoverEnemy.c:162-165. Model 56's second record (7840/103/479) belongs to part 1.
    /// </summary>
    [ConftFact]
    public void DronePairBoundsStayAtTheFirstRecordThroughTheProductionContact()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var spawner = scene.CsacSpawner!;
        spawner.GatePredicate = (slot, _) => slot.Record.Id == 26;
        var sky = scene.SkyCaptain!;
        var target = sky.Target!;
        var drone = sky.Drone!;
        var model = scene.ModelById(sky.ModelId)!;
        Assert.Equal(2, model.CollisionPartCount);
        Assert.Equal(1, FramesPerPart(model));
        Assert.Equal((10736, 181, 646), Triple(model, 0));

        Assert.True(spawner.ApplyCommandById(26, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        var linked = (LinkedTurretPlacement)spawner.SpawnedUnits.Single(u => u.RecordId == 26).LinkedTurret!;
        short start = target.Health;
        var muzzle = linked.ReferenceVertex;
        int fx = linked.TurretPose.W[6], fz = linked.TurretPose.W[8];

        bool inFlight = false;
        for (int frame = 0; frame < 900 && target.Health == start; frame++)
        {
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = muzzle.X + (fx * 0x8000 >> 16);
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = muzzle.Y;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = muzzle.Z + (fz * 0x8000 >> 16);
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            if (scene.EnemyFire!.ShotCount > 0 && target.Health == start) inFlight = true;
            Assert.Equal(0, drone.Body.F12C);
            var pair = target.PairCoord!.Value;
            Assert.Equal((10736, 181, 646), (pair.Radius, pair.Height, pair.Width));
        }
        Assert.True(inFlight, "no bolt was ever in flight; the sample proves nothing");
        // The contact still lands, so the sampled run is the real turret trajectory.
        Assert.Equal(start - 100, target.Health);
    }

    /// <summary>
    /// The drone's own attack slots never ask for a mode-3 search, the only mode that traces the
    /// seeker's <c>+0x5C</c> (gFindTargetEntity.c:156-158): every shipped type-0x25 record names
    /// descriptor search byte 1 (nearest, no line-of-sight ray), class 4 and filter value 1
    /// (80060668.c:77-107 copies +0x04 into slot +0x07, +0x05 into +0x06 and +0x06 into +0x08). The
    /// seeker-side attack-world view therefore cannot change a drone search result in retail data.
    /// </summary>
    [RetailFact]
    public void ShippedDroneSlotsUseTheNearestSearchOnly()
    {
        string disc = LevelTerrainTests.FindDisc() ?? throw new InvalidOperationException("Retail disc tree is absent");
        var modes = new SortedSet<int>();
        int slots = 0;
        foreach (string path in Directory.EnumerateFiles(disc, "*.MIS", SearchOption.AllDirectories)
                     .OrderBy(p => p, StringComparer.Ordinal))
        {
            var file = new MisFile(path);
            foreach (var record in MissionEntities.Load(file).Where(r => r.Type == SkyCaptainType))
            {
                foreach (int offset in new[] { 0x24, 0x58, 0x68 })
                {
                    slots++;
                    modes.Add(record.U8(offset + 4));       // SearchF04 -> slot +0x07
                    Assert.Equal(4, record.U8(offset + 5)); // TargetClassF05 -> slot +0x06
                    Assert.Equal(1, record.U8(offset + 6)); // RangeF06 -> slot +0x08 filter value
                }
            }
        }
        Assert.Equal(54, slots);
        Assert.Equal(new[] { 1 }, modes.ToArray());

        // The live scene carries the same three modes after the production spawn.
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var drone = scene.SkyCaptain!.Drone!;
        Assert.Equal(1, drone.BodySlot.Mode07);
        Assert.Equal(1, drone.Slot0.Mode07);
        Assert.Equal(1, drone.Slot1.Mode07);
    }
}
