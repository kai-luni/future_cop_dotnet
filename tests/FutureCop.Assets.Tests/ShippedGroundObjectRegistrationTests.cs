using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 123: the <c>gRegisterGroundObject</c> (<c>func_8006314C</c>) sites that shipped records
/// actually reach, each driven from the real CW archive through the scene loader
/// (<c>LevelScene.EnableObjectives</c>) and the production active-set cull of
/// <c>LevelScene.AdvanceSoloFrame</c> (<c>CullActiveSolo</c>: <c>EntityWorld.CullActive</c> +
/// <c>MapObjectRegistry.CullActiveElevators</c>, <c>gCullActiveEntitiesSolo.c:141-143</c>).
/// Census of every shipped MIS (record walk of <c>MissionEntities.Parse</c>):
/// <list type="bullet">
/// <item>type 12, <c>gHandlePlacedPropMsg.c:86</c> (unconditional): CW 22 records (M2C 13).</item>
/// <item>type 25, <c>gInitMoverObject.c:195</c> (<c>obj +0xA2 &amp; 4</c>, the options byte copied
///   from st +0x25 at <c>:138</c>): M3B Cact 26/72/73 (0x04) and OV Cact 28/128/179/180/276/431/443/647 (0x05).</item>
/// <item>linked prop, <c>gInitObjectFromDef.c:399-401</c> (<c>st-&gt;unk40 &amp; 0x10</c>): only M4A1
///   Cact type-6 record 163 (+0x40 = 0x14).</item>
/// <item>rail mover, <c>gInitRailMoverEntity.c:124-126</c> (entity flags <c>&amp; 0x4000</c>, reached for
///   types 5/20/26/28 through <c>gHandleType5Entity</c> message 2): no shipped record of those
///   types carries 0x4000, so it has no shipped test here.</item>
/// </list>
/// Every test probes the registry with <c>func_8006320C</c> (<c>ProbeGroundObjects</c>) and asserts the
/// hit surface is the loaded object, so removing the site's registration call turns the hit into a
/// miss. No test writes the flag word: the first frame with the walker out of range clears
/// <c>0x20000000</c> (miss), the next frame with the walker on the object sets it (hit).
/// </summary>
public sealed class ShippedGroundObjectRegistrationTests
{
    private const string M2C = "CW/M2C.MIS";
    private const string M3B = "CW/M3B.MIS";
    private const string M4A1 = "CW/M4A1.MIS";

    /// <summary>
    /// One production frame with zero walker steps (the attached test body carries no animation
    /// tracks, as in LinkedPropPlacementTests): the entity tick, message 6 and the active-set cull
    /// still run, centred on the walker.
    /// </summary>
    private static void Frame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 0, 0, AnalogPad.Digital);

    /// <summary>Attaches the player body the active-set cull is centred on (<c>CullActiveSolo</c>).</summary>
    private static void PlaceWalker(LevelScene scene, int x, int z) =>
        scene.AttachWalker(new MechBody { X = x, Y = LevelGround.Height(scene.Map, x, 0x100000, z, out _), Z = z, Form = 0 });

    /// <summary>
    /// A world point 0x100 below the top face of the first box <c>func_8006320C</c> tests
    /// (<c>8006320C.c:61-67</c>: the first box is skipped when the table holds two or more), mapped
    /// from model space through the pose the registered entry itself reads (world_j =
    /// sum_i Fmul(l_i, m[3i+j]) + t_j, the inverse of the probe's view transform).
    /// </summary>
    private static Vec3 BoxTopProbe(Model model, GroundObjectPose pose)
    {
        int index = model.CollisionPartCount >= 2 ? model.CollisionPartStride >> 4 : 0;
        short[] box = model.FrameBounds[index];
        return ModelToWorld(pose, box[0] << 4, ((box[1] + box[4]) << 4) - 0x100, box[2] << 4);
    }

    /// <summary>Maps a model-space point to world space through the pose the entry reads (see <see cref="BoxTopProbe"/>).</summary>
    private static Vec3 ModelToWorld(GroundObjectPose pose, int lx, int ly, int lz)
    {
        int[] basis = pose.Basis;
        int W(int j) => MechMath.Fmul(lx, basis[j]) + MechMath.Fmul(ly, basis[3 + j]) + MechMath.Fmul(lz, basis[6 + j]);
        return new Vec3(pose.X + W(0), pose.Y + W(1), pose.Z + W(2));
    }

    /// <summary>
    /// <c>gLoadActorChunk</c> -> <c>gHandleLinkedPropEntity</c> message 2 -> <c>gInitObjectFromDef</c>:
    /// the shipped M4A1 Cact type-6 record 163 carries st +0x40 = 0x14, so <c>:399-401</c> registers it
    /// as ground object 0 (<c>CactLinkedPropLoader.LoadFromRecords</c>). This is also the cull-coupling
    /// regression on shipped data: the entry reads the entity's live +0x24 word (<c>8006320C.c:56</c>),
    /// a miss while the cull keeps <c>0x20000000</c> clear and a hit after the cull sets it.
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1Record163_LinkedPropUnk40Bit10_RegistersAtLoad_AndHitsOnlyWhileTheCullKeepsItActive()
    {
        var scene = new LevelScene(RetailMissions.Find(M4A1)!) { EnableCsacSpawner = true };
        scene.EnableFiring();
        var prop = Assert.Single(scene.Entities!.Units.OfType<CactLinkedPropEntity>(), e => e.RecordId == 163);
        Assert.Equal(6, prop.Record.Type);
        Assert.Equal(0x14, prop.Record.U8(0x40));
        Assert.Equal(0x20, prop.Placement.PropFlags & 0x20); // :401 obj->unkDF |= 0x20
        var model = Assert.IsType<Model>(prop.Placement.Model);

        // Walker far away: the production cull clears 0x20000000 and the entry is a miss.
        PlaceWalker(scene, prop.X + EntityWorld.ActiveRange * 4, prop.Z);
        Frame(scene);
        Assert.Equal(0u, prop.Flags & 0x20000000u);
        var probe = BoxTopProbe(model, prop.GroundObjectPose());
        Assert.Null(scene.ObjectRegistry.ProbeGroundObjects(probe));

        // Walker on the prop: the same pass sets 0x20000000 and the very same entry hits.
        PlaceWalker(scene, prop.X, prop.Z);
        Frame(scene);
        Assert.Equal(0x20000000u, prop.Flags & 0x20000000u);
        probe = BoxTopProbe(model, prop.GroundObjectPose());
        var hit = Assert.IsType<GroundObjectHit>(scene.ObjectRegistry.ProbeGroundObjects(probe));
        Assert.Same(prop, hit.Surface);
        Assert.Equal(0, hit.Id);

        // A shipped type-6 neighbour without the bit (+0x40 = 0x04) loads without an entry.
        var plain = scene.Entities.Units.OfType<CactLinkedPropEntity>()
            .First(e => e.Record.Type == 6 && (e.Record.U8(0x40) & 0x10) == 0 && e.Placement.Model is not null);
        PlaceWalker(scene, plain.X, plain.Z);
        Frame(scene);
        Assert.Equal(0x20000000u, plain.Flags & 0x20000000u);
        var plainProbe = BoxTopProbe(plain.Placement.Model!, plain.GroundObjectPose());
        Assert.NotSame(plain, scene.ObjectRegistry.ProbeGroundObjects(plainProbe)?.Surface);
    }

    /// <summary>
    /// The probe radius of shipped record 163 is pinned at its edge. <c>func_80013AF0</c> writes
    /// frame-0 word 7 to the +0x6E halfword at 0x80013B44 and <c>func_8006320C</c> reads it with
    /// <c>lh 0x46(obj + 0x28)</c> at 0x80063284, shifting it left by four itself (0x8006328C), so the
    /// entry's radius is 2522 &lt;&lt; 4 = 40352 and <c>func_8001A750(centre, pos) &gt;= 40352</c> rejects.
    /// Box 3 (model centre (1, 267, 276), half-extent (329, 204, 1268), all &lt;&lt; 4) is the only box
    /// reaching that far from the frame-0 centre (16, 6336, 22432); the anchor (4510, top - 0x100,
    /// -15672) lies about 40350 from it with margins of 768 in x and 200 in z. The prop yaws on its
    /// tick, so the two probes keep the anchor's world z offset from the live +0x5C centre and set the
    /// world x offset so that <c>func_8001A750</c> = |dz| + |dx| - (|dx| &gt;&gt; 1) is exactly 40351 (hit)
    /// and 40352 (miss); they are two units apart, both inside box 3. The radius comes from the frame
    /// table, not from the pose under test: a pose with any narrower radius misses at 40351, any wider
    /// one hits at 40352.
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1Record163_ProbeRadiusIsFrame0Word7_HitsAtDistance40351_MissesAt40352()
    {
        var scene = new LevelScene(RetailMissions.Find(M4A1)!) { EnableCsacSpawner = true };
        scene.EnableFiring();
        var prop = Assert.Single(scene.Entities!.Units.OfType<CactLinkedPropEntity>(), e => e.RecordId == 163);
        var model = Assert.IsType<Model>(prop.Placement.Model);
        Assert.Equal(new short[] { 1, 396, 1402, 792, 496, 2394, 2570, 2522 }, model.FrameBounds[0]);
        Assert.Equal(new short[] { 1, 267, 276, 329, 204, 1268, 1326, 1310 }, model.FrameBounds[3]);
        PlaceWalker(scene, prop.X, prop.Z);
        Frame(scene);
        Assert.Equal(0x20000000u, prop.Flags & 0x20000000u);

        const int radius = 2522 << 4;
        var pose = prop.GroundObjectPose();
        var anchor = ModelToWorld(pose, 16 + 4494, ((267 + 204) << 4) - 0x100, -15672);
        int dz = anchor.Z - pose.Center.Z, sx = Math.Sign(anchor.X - pose.Center.X);
        Assert.InRange(Math.Abs(anchor.X - pose.Center.X), 1, Math.Abs(dz) - 1); // |dx| < |dz|
        int half = radius - 1 - Math.Abs(dz);                                    // (|dx| + 1) >> 1 at 40351
        var inside = new Vec3(pose.Center.X + sx * 2 * half, anchor.Y, pose.Center.Z + dz);
        var edge = new Vec3(pose.Center.X + sx * (2 * half + 2), anchor.Y, pose.Center.Z + dz);
        Assert.Equal(radius - 1, ApproxDistanceXz(pose.Center, inside));
        Assert.Equal(radius, ApproxDistanceXz(pose.Center, edge));

        Assert.Equal(model.FrameBounds[0][7], pose.Radius);   // 0x80013B44 -> 0x80063284
        Assert.Same(prop, Assert.IsType<GroundObjectHit>(scene.ObjectRegistry.ProbeGroundObjects(inside)).Surface);
        Assert.Null(scene.ObjectRegistry.ProbeGroundObjects(edge));
    }

    /// <summary>The fixture's copy of <c>func_8001A750</c> (8001A750.c:33-53), used only to place the probes.</summary>
    private static int ApproxDistanceXz(Vec3 a, Vec3 b)
    {
        int x = Math.Abs(a.X - b.X), z = Math.Abs(a.Z - b.Z);
        return x + z - (Math.Min(x, z) >> 1);
    }

    /// <summary>
    /// <c>gHandleMoverEntityMsg.c:42-43</c> -> <c>gInitMoverObject.c:195</c>: the shipped M3B type-25
    /// movers 26/72/73 carry the options byte st +0x25 = 0x04 and register ground object 0 at scene
    /// load (<c>MapObjectRegistry.CreateMissionObject</c>); the other two M3B movers carry no bit 4 and
    /// register nothing. The type-25 gate is the +0xA2 options byte, not the +0x24 flag word that the
    /// type-5 rail-mover gate (<c>gInitRailMoverEntity.c:124</c>, 0x4000) tests.
    /// </summary>
    [MissionFact(M3B)]
    public void ShippedM3BMovers_OptionBit4_RegisterAtLoad_AndHitOnlyWhileTheCullKeepsThemActive()
    {
        var scene = new LevelScene(RetailMissions.Find(M3B)!);
        scene.EnableObjectives();
        var movers = scene.ObjectRegistry.Movers;
        Assert.Equal(5, movers.Count);
        var gated = movers.Where(m => (m.Options & 4) != 0).OrderBy(m => m.Record.Id).ToList();
        Assert.Equal(new[] { 26, 72, 73 }, gated.Select(m => m.Record.Id));

        foreach (var mover in gated)
        {
            var model = Assert.IsType<Model>(mover.Model);
            PlaceWalker(scene, mover.X + EntityWorld.ActiveRange * 4, mover.Z);
            Frame(scene);
            Assert.Equal(0u, mover.ObjectFlags & 0x20000000u);
            Assert.Null(scene.ObjectRegistry.ProbeGroundObjects(BoxTopProbe(model, mover.GroundPose())));

            PlaceWalker(scene, mover.X, mover.Z);
            Frame(scene);
            Assert.Equal(0x20000000u, mover.ObjectFlags & 0x20000000u);
            var hit = Assert.IsType<GroundObjectHit>(
                scene.ObjectRegistry.ProbeGroundObjects(BoxTopProbe(model, mover.GroundPose())));
            Assert.Same(mover, hit.Surface);
            Assert.Equal(0, hit.Id);
        }

        foreach (var mover in movers.Where(m => (m.Options & 4) == 0))
        {
            if (mover.Model is not { CollisionPartCount: > 0 } model) continue;
            PlaceWalker(scene, mover.X, mover.Z);
            Frame(scene);
            Assert.NotSame(mover, scene.ObjectRegistry.ProbeGroundObjects(BoxTopProbe(model, mover.GroundPose()))?.Surface);
        }
    }

    /// <summary>
    /// <c>gHandlePlacedPropMsg.c:86</c>: every shipped M2C type-12 prop registers on message 2,
    /// keyed by its tACT +0x2A byte (<c>PlacedProp.GroundKind</c>), and is a hit only while the cull keeps it active.
    /// </summary>
    [MissionFact(M2C)]
    public void ShippedM2CPlacedProps_RegisterAtLoad_AndHitOnlyWhileTheCullKeepsThemActive()
    {
        var scene = new LevelScene(RetailMissions.Find(M2C)!);
        scene.EnableObjectives();
        var props = scene.ObjectRegistry.PlacedProps;
        Assert.Equal(13, props.Count);
        var prop = props[0];
        var model = Assert.IsType<Model>(prop.Model);

        PlaceWalker(scene, prop.X + EntityWorld.ActiveRange * 4, prop.Z);
        Frame(scene);
        Assert.Equal(0u, prop.ObjectFlags & 0x20000000u);
        var probe = BoxTopProbe(model, prop.GroundPose());
        Assert.Null(scene.ObjectRegistry.ProbeGroundObjects(probe));

        PlaceWalker(scene, prop.X, prop.Z);
        Frame(scene);
        Assert.Equal(0x20000000u, prop.ObjectFlags & 0x20000000u);
        probe = BoxTopProbe(model, prop.GroundPose());
        var hit = Assert.IsType<GroundObjectHit>(scene.ObjectRegistry.ProbeGroundObjects(probe));
        Assert.Same(prop, hit.Surface);
        Assert.Equal(prop.GroundKind, hit.Id);
    }

    /// <summary>
    /// Todo 123, box base index (<c>8006320C.c:61</c>: <c>offset = (t-&gt;index &lt;&lt; 4) + 8</c> with
    /// <c>t-&gt;index</c> = <c>lh(obj + 0x70)</c>). Census of that halfword over the shipped ground
    /// objects, walker parked on each object, 120 production frames apiece, all 14 loadable shipped
    /// missions: the 22 type-12 props (M2C 13, OV 3, M1A1 2, M3B 2, LAX1 1, M3A 1), the ten
    /// option-bit-4 movers (M3B 26/72/73, OV 28/128/179/180/276/431/443/647) and the single registered
    /// Cact linked prop (M4A1 163) never left frame 0. Models 18/53/99 carry several boxes, so a
    /// non-zero index would have changed which box the walk visits. The animation that could move
    /// the index is live in the same archives - M4A1 type-8 record 162 (model 50, 12 boxes) swings
    /// 0..11 and M3A type-6 records 211/213/214 (model 70, 15 boxes) swing 0..9 - but none of them
    /// carries tACT +0x40 bit 0x10, so none is registered. The non-zero base itself is therefore
    /// pinned by the synthetic entry regression
    /// (<see cref="GroundObjectQueryTests.LiveEntry_BoxWalkStartsAtThePoseFrameIndex_NotAtFrameZero"/>);
    /// this test records the negative census and proves it is not vacuous.
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1Record163_FrameIndexStaysZero_AndTheAnimatingNeighbourIsNotRegistered()
    {
        var scene = new LevelScene(RetailMissions.Find(M4A1)!) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        var prop = Assert.Single(scene.Entities!.Units.OfType<CactLinkedPropEntity>(), e => e.RecordId == 163);
        var model = Assert.IsType<Model>(prop.Placement.Model);
        Assert.Equal(5, model.FrameBounds.Count);
        // No clip table, so func_80044B34 (gUpdatePropTick.c:294) cannot move the track and
        // func_800175F8 (gSetModelFrame.c:70-76) early-returns on the unchanged frame.
        Assert.Empty(model.AnimationClips);
        Assert.Null(prop.Animation);

        PlaceWalker(scene, prop.X, prop.Z);
        for (int tick = 0; tick < 40; tick++)
        {
            Frame(scene);
            Assert.Equal(0, prop.GroundObjectPose().Frame);   // obj +0x70
        }
        var hit = Assert.IsType<GroundObjectHit>(
            scene.ObjectRegistry.ProbeGroundObjects(BoxTopProbe(model, prop.GroundObjectPose())));
        Assert.Same(prop, hit.Surface);
        Assert.Equal(0, hit.Id);

        // The animation that could move the base is live in this mission, and it is not registered.
        var neighbour = Assert.Single(scene.Entities.Units.OfType<CactLinkedPropEntity>(), e => e.RecordId == 162);
        Assert.Equal(8, neighbour.Record.Type);
        Assert.Equal(0x23, neighbour.Record.U8(0x40));
        Assert.Equal(0, neighbour.Record.U8(0x40) & 0x10);
        Assert.Equal(12, neighbour.Placement.Model!.FrameBounds.Count);
        Assert.True(neighbour.Animation is { IsAnimated: true });
        PlaceWalker(scene, neighbour.X, neighbour.Z);
        int frame = 0;
        for (int tick = 0; tick < 120 && frame == 0; tick++)
        {
            Frame(scene);
            frame = neighbour.Animation!.Frame;
        }
        Assert.NotEqual(0, frame);
        var neighbourProbe = BoxTopProbe(neighbour.Placement.Model, neighbour.GroundObjectPose());
        Assert.NotSame(neighbour, scene.ObjectRegistry.ProbeGroundObjects(neighbourProbe)?.Surface);
    }
}
