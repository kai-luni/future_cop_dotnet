using System.Buffers.Binary;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 313 residual: <see cref="Kind59GlowActor.UpdateLifecycle"/> re-entering
/// <c>gSpawnObjectFromTable</c> directly (<c>gUpdateSpawnNodeLifecycle.c:63-75</c>,
/// <c>gStepSpawnNodeTimers.c:60-144</c>, <c>gSpawnObjectFromTable.c:486-502</c>) for delayed
/// child spawns, periodic self-respawns, <c>Unk18</c> chain-depth propagation, <c>Flags1A &amp; 0x800</c>
/// repeat-end child triggers, <c>Flags0F &amp; 8</c> suspension past <c>Unk0C</c>, and shipped
/// CONFT records (bank 0 col <c>0x3D</c>-&gt;<c>0x3E</c>-&gt;<c>0x3F</c>, bank 1 col <c>0x9E</c>-&gt;<c>0x9F</c>).
/// </summary>
public sealed class Kind59ChildRespawnTests
{
    private sealed record LifecycleEvent(
        int Tick, byte Column, byte Kind, int StepResult, SpawnedTableObject Root,
        short SpawnUnk04, sbyte SpawnUnk07, byte SpawnFlags0F);

    private static string Mission() => LevelSceneRetirementTests.FindMission()
        ?? throw new InvalidOperationException("Retail disc not found.");

    private static byte[] MakeKind59Payload(
        byte column, byte childColumn = 0, ushort flags32 = 0,
        int unk20 = 32768, int unk24 = 0, sbyte unk28 = -1, ushort unk2A = 0, ushort unk2C = 0)
    {
        var p = new byte[0x58];
        p[0x04] = Kind59GlowActor.SpawnKind;
        p[0x14] = column;
        p[0x15] = childColumn;
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(0x20), unk20);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(0x24), unk24);
        p[0x28] = unchecked((byte)unk28);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(0x2A), unk2A);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(0x2C), unk2C);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(0x32), flags32);
        BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(0x34), 0x80);
        p[0x36] = 8;
        return p;
    }

    private static List<LifecycleEvent> StepUntilAllRetired(
        Kind59GlowActor root, SpawnTableFactory factory, (int X, int Z)[] anchors, int dt, int maxFrames)
    {
        var events = new List<LifecycleEvent>();
        int currentTick = 0;
        var active = new List<Kind59GlowActor> { root };

        void Wire(Kind59GlowActor actor)
        {
            actor.SpawnFactory = factory;
            actor.ViewGroundAnchors = anchors;
            actor.OnLifecycleSpawned = (created, stepResult) =>
            {
                var g = created[0].GlowActor;
                events.Add(new LifecycleEvent(currentTick, created[0].Type, created[0].Record.Kind,
                    stepResult, created[0],
                    g?.Unk04 ?? 0, g?.Unk07 ?? 0, g?.Flags0F ?? 0));
                foreach (var item in created)
                {
                    if (item.GlowActor is { } childGlow && !active.Contains(childGlow))
                        active.Add(childGlow);
                }
            };
        }

        Wire(root);
        for (int frame = 1; frame <= maxFrames && active.Count > 0; frame++)
        {
            currentTick += dt;
            for (int i = active.Count - 1; i >= 0; i--)
            {
                var actor = active[i];
                if (!actor.AdvanceFrame(dt, factory.ParticlePoolState))
                    active.RemoveAt(i);
            }
        }
        return events;
    }

    /// <summary>
    /// Production-path regression: constructs a kind-0x59 record with child column <c>0x11</c>,
    /// delay 100 (<c>unk24 = 21846</c>), interval 30 (<c>unk2A = 410</c>), repeat 3 (<c>unk28 = 3</c>),
    /// and cap <c>Unk18 = 2</c> (<c>unk2C = 2</c>), spawns it via <see cref="SpawnTableFactory.SpawnTypeAtOwner"/>,
    /// ticks the production lifecycle, and asserts exact spawn times, counts, ordering, and
    /// <c>gUpdateSpawnNodeLifecycle.c:63-75</c> post-spawn clamping and <c>Unk18</c> propagation.
    /// </summary>
    [Fact]
    public void DelayedAndPeriodicKind59RespawnsFollowUpdateSpawnNodeLifecycle()
    {
        var parentRec = new SpawnTableRecord(Kind59GlowActor.SpawnKind, 0x10, 0x11, 0,
            MakeKind59Payload(0x10, childColumn: 0x11, unk20: 32768, unk24: 21846, unk2A: 410, unk28: 3, unk2C: 2));
        var childRec = new SpawnTableRecord(Kind59GlowActor.SpawnKind, 0x11, 0x12, 0,
            MakeKind59Payload(0x11, childColumn: 0x12, unk20: 32768, unk24: 4369, unk2A: 0, unk28: -1, unk2C: 0));
        var grandRec = new SpawnTableRecord(Kind59GlowActor.SpawnKind, 0x12, 0x00, 0,
            MakeKind59Payload(0x12, childColumn: 0x00, unk20: 32768));

        var factory = new SpawnTableFactory(new[] { parentRec, childRec, grandRec });
        var anchors = new[] { (0x1000, 0x3000) };
        var initial = new List<SpawnedTableObject>();
        var outcome = factory.SpawnTypeAtOwner(0x10, 0, (0x1000, 0x200, 0x3000), anchors, initial);
        Assert.Equal(SpawnAtOwnerOutcome.Created, outcome);
        // gSpawnObjectFromTable.c:490: unk24 != 0 suppresses immediate child spawn at creation.
        Assert.Single(initial);
        var root = Assert.IsType<Kind59GlowActor>(initial[0].GlowActor);
        Assert.Equal(100, root.Unk04);
        Assert.Equal(30, root.IntervalTicks);
        Assert.Equal((sbyte)3, root.Unk07);
        Assert.Equal(150, root.Unk0C);

        // Consume initial actor from PendingGlowActors so subsequent pending entries measure UpdateLifecycle only.
        Assert.Single(factory.DrainPendingGlowActors());

        var events = StepUntilAllRetired(root, factory, anchors, RetailClock.TicksPerFrame, maxFrames: 100);

        // Interval 30 with dt=5 fires at t=30 -> Flags0F |= 4 -> clone 1 at t=35;
        // interval 2 fires at t=60 -> clone 2 at t=65; interval 3 at t=90 sets Unk07 = -1 (no 3rd clone);
        // delay 100 fires child 0x11 at t=100 (gStepSpawnNodeTimers.c:66-112).
        Assert.Equal(3, events.Count);
        Assert.Equal(new[] { (35, 0x10, 1), (65, 0x10, 1), (100, 0x11, 0) },
            events.Select(e => (e.Tick, (int)e.Column, e.StepResult)).ToArray());

        // PendingGlowActors received the exact same 3 spawned Kind59GlowActors in order.
        var pending = factory.DrainPendingGlowActors();
        Assert.Equal(3, pending.Length);
        Assert.Equal(new byte[] { 0x10, 0x10, 0x11 }, pending.Select(a => a.Column).ToArray());

        // gUpdateSpawnNodeLifecycle.c:67-74: periodic clones (stepResult == 1) copy Unk18 and are
        // clamped to single-shot (Unk07 = -1, Unk04 = -1, IntervalTicks = 0, Flags0F |= 2, Flags1A &= 0xF7FF).
        for (int i = 0; i < 2; i++)
        {
            var clone = Assert.IsType<Kind59GlowActor>(events[i].Root.GlowActor);
            Assert.Equal((ushort)2, clone.Unk18);
            Assert.Equal((sbyte)-1, clone.Unk07);
            Assert.Equal((short)-1, clone.Unk04);
            Assert.Equal((short)0, clone.IntervalTicks);
            Assert.NotEqual(0, clone.Flags0F & 2);
            Assert.Equal(0, clone.Flags1A & 0x800);
            Assert.True(clone.IsRetired);
            Assert.True(clone.IsFreed);
        }

        // gUpdateSpawnNodeLifecycle.c:67: delayed child (stepResult == 0) receives decremented Unk18 = 1,
        // keeps its own timers (not clamped by :68-74), and suppresses grandchild 0x12 when its Unk18 hits 0.
        var child = Assert.IsType<Kind59GlowActor>(events[2].Root.GlowActor);
        Assert.Equal((ushort)0, child.Unk18); // decremented from 1 -> 0 when 0x11 reached Unk04 <= 0
        Assert.True(child.IsRetired);
        Assert.True(root.IsRetired);

        // When parent starts with Unk18 = 3, child receives Unk18 = 2 and successfully spawns grandchild 0x12 at t = 120.
        var uncappedParent = new SpawnTableRecord(Kind59GlowActor.SpawnKind, 0x10, 0x11, 0,
            MakeKind59Payload(0x10, childColumn: 0x11, unk20: 32768, unk24: 21846, unk2A: 410, unk28: 3, unk2C: 3));
        var factory2 = new SpawnTableFactory(new[] { uncappedParent, childRec, grandRec });
        var initial2 = new List<SpawnedTableObject>();
        Assert.Equal(SpawnAtOwnerOutcome.Created,
            factory2.SpawnTypeAtOwner(0x10, 0, (0x1000, 0x200, 0x3000), anchors, initial2));
        var root2 = initial2[0].GlowActor!;
        var events2 = StepUntilAllRetired(root2, factory2, anchors, RetailClock.TicksPerFrame, maxFrames: 100);
        Assert.Equal(new[] { (35, 0x10, 1), (65, 0x10, 1), (100, 0x11, 0), (120, 0x12, 0) },
            events2.Select(e => (e.Tick, (int)e.Column, e.StepResult)).ToArray());
    }

    /// <summary>
    /// Verifies same-tick collision ordering (<c>Unk04</c> preempts <c>Flags0F &amp; 4</c> per
    /// <c>gStepSpawnNodeTimers.c:66-89</c>), <c>Flags1A &amp; 0x800</c> repeat-end child firing
    /// (<c>gStepSpawnNodeTimers.c:99-107</c>, <c>gUpdateSpawnNodeLifecycle.c:73</c>), <c>Flags0F &amp; 8</c>
    /// suspension past <c>Unk0C</c> (<c>gUpdateSpawnNodeLifecycle.c:58-61,76-84</c>), bank-1 row routing
    /// (<c>(Flags10 &gt;&gt; 1) &amp; 1</c>), and the <c>gSpawnObjectFromTable</c> distance gate.
    /// </summary>
    [Fact]
    public void OrderingCollisionFlags0x800SuspensionAndDistanceGateMatchC()
    {
        // 1. Same-tick collision: interval 25 sets Flags0F |= 4 at t=25; delay 30 fires Unk04 at t=30,
        //    deferring the periodic clone to t=35 (gStepSpawnNodeTimers.c:83 checks *flag == 0).
        var collisionRec = new SpawnTableRecord(Kind59GlowActor.SpawnKind, 0x20, 0x21, 0,
            MakeKind59Payload(0x20, childColumn: 0x21, unk20: 32768, unk24: 6554, unk2A: 342, unk28: 2));
        var child21 = new SpawnTableRecord(Kind59GlowActor.SpawnKind, 0x21, 0x00, 0,
            MakeKind59Payload(0x21, unk20: 32768));
        var anchors = new[] { (0, 0) };
        var factory = new SpawnTableFactory(new[] { collisionRec, child21 });
        var initial = new List<SpawnedTableObject>();
        Assert.Equal(SpawnAtOwnerOutcome.Created, factory.SpawnTypeAtOwner(0x20, 0, (0, 0, 0), anchors, initial));
        var events = StepUntilAllRetired(initial[0].GlowActor!, factory, anchors, RetailClock.TicksPerFrame, 60);
        Assert.Equal(new[] { (30, 0x21, 0), (35, 0x20, 1) },
            events.Select(e => (e.Tick, (int)e.Column, e.StepResult)).ToArray());

        // 2. Flags1A & 0x800 + Flags0F & 8 suspension + row 1 routing:
        //    lifetime = 30 (unk20 = 6554), delay = 10 (unk24 = 2185, skipped by 0x800),
        //    interval = 25 (unk2A = 342), repeat = 2 (unk28 = 2).
        var flag800Rec = new SpawnTableRecord(Kind59GlowActor.SpawnKind, 0x30, 0x31, 1,
            MakeKind59Payload(0x30, childColumn: 0x31, flags32: 0x0800, unk20: 6554, unk24: 2185, unk2A: 342, unk28: 2));
        var child31 = new SpawnTableRecord(Kind59GlowActor.SpawnKind, 0x31, 0x00, 1,
            MakeKind59Payload(0x31, unk20: 10923, unk24: 2185, unk2A: 0, unk28: 1));
        var factoryRow1 = new SpawnTableFactory(new[] { flag800Rec, child31 });
        var initialRow1 = new List<SpawnedTableObject>();
        Assert.Equal(SpawnAtOwnerOutcome.Created,
            factoryRow1.SpawnTypeAtOwner(0x30, 1, (0, 0, 0), anchors, initialRow1));
        var actor30 = initialRow1[0].GlowActor!;
        Assert.Equal(2, actor30.Flags10 & 2);

        // At t=30: clone spawns (with Flags1A & 0x800 cleared!) and Unk0C reaches 0, suspending actor30
        // (Flags0F & 8) rather than retiring because Unk07 is still 1 >= 0 (gUpdateSpawnNodeLifecycle.c:76-84).
        // At t=50: repeat 2 decrements Unk07 to 0 -> -1, triggers child 0x31 (stepResult=0), and retires actor30.
        var row1Events = StepUntilAllRetired(actor30, factoryRow1, anchors, RetailClock.TicksPerFrame, 60);
        Assert.Equal(new[] { (30, 0x30, 1), (50, 0x31, 0) },
            row1Events.Select(e => (e.Tick, (int)e.Column, e.StepResult)).ToArray());
        Assert.Equal(1, row1Events[0].Root.Row);
        Assert.Equal(1, row1Events[1].Root.Row);
        Assert.Equal(0, row1Events[0].Root.GlowActor!.Flags1A & 0x800);
        // Child 0x31 was NOT clamped because stepResult == 0 (gUpdateSpawnNodeLifecycle.c:68).
        Assert.Equal((short)10, row1Events[1].SpawnUnk04);
        Assert.Equal((sbyte)1, row1Events[1].SpawnUnk07);
        Assert.Equal(0, row1Events[1].SpawnFlags0F & 2);

        // 3. Distance gate rejects child respawn when view anchor moves beyond 0x1FFFF.
        var gatedFactory = new SpawnTableFactory(new[] { collisionRec, child21 });
        var gatedInitial = new List<SpawnedTableObject>();
        Assert.Equal(SpawnAtOwnerOutcome.Created,
            gatedFactory.SpawnTypeAtOwner(0x20, 0, (0, 0, 0), anchors, gatedInitial));
        var gatedEvents = StepUntilAllRetired(gatedInitial[0].GlowActor!, gatedFactory,
            new[] { (0x40000, 0) }, RetailClock.TicksPerFrame, 40);
        Assert.Empty(gatedEvents);
    }

    private static SpawnTableFactory FactoryOf(LevelScene scene) =>
        (SpawnTableFactory)typeof(LevelScene).GetProperty("SpawnFactory",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scene)!;

    private static List<T> SceneList<T>(LevelScene scene, string field) =>
        (List<T>)typeof(LevelScene).GetField(field,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scene)!;

    private static void Step(LevelScene scene, uint input = 0)
    {
        if (scene.PlayerUnit is { } p) p.Health = p.MaxHealth;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, input, AnalogPad.Digital);
    }

    /// <summary>
    /// Fires the special weapon the mission loadout can really hold (slot 2,
    /// <c>gFinalizeMissionLoadout.c:82-88</c>: the primary slot never takes a special row) with Circle at
    /// the burst-spawned Csac 21 and returns after the frame that ran the impact spawn. The turret is
    /// moved onto the shot; the contact, message 4 and the spawn run through the production frame.
    /// <paramref name="beforeImpact"/> sees the scene before the shot reaches it.
    /// </summary>
    private static (LevelScene Scene, WeaponEffectSpawn Impact, Model ShotModel) FireSpecialAtTurret(
        byte weapon, int split, byte column, Action<LevelScene>? beforeImpact = null)
    {
        var scene = new LevelScene(Mission()) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        var session = new PrecinctAssaultSession { PlayerOption = 0, PlayerOption2 = 0, Split = split };
        session.Loadout[0] = 0x00;
        session.Loadout[1] = 0x10;
        session.Loadout[2] = weapon;
        scene.EnableFiring(session);
        var weapons = scene.Weapons!;
        var walker = scene.Walker!;
        Assert.Equal(weapon, weapons.Slots.SlotIds[2]);
        var pickup = scene.Pickups!.Items.Single(i => i.SectionId == 294);
        for (int i = 0; i < 40 && weapons.Slots.Reserve[2] <= 0; i++)
        {
            walker.X = pickup.X; walker.Y = pickup.Y; walker.Z = pickup.Z;
            scene.AttachWalker(walker);
            Step(scene);
        }
        Assert.True(weapons.Slots.Reserve[2] > 0);
        Assert.True(scene.CsacSpawner!.ApplyCommandById(21, CsacUnitSpawner.CommandQueueBurst, 1));
        Step(scene);
        var turret = Assert.Single(scene.CsacSpawner.SpawnedUnits, u => u.RecordId == 21);
        var gun = turret.PairCoord!.Value;
        (walker.X, walker.Y, walker.Z) = (gun.X - 0x3000, gun.Y, gun.Z - 0x10000);
        walker.Angle = 0;
        walker.AxisX = 0;
        walker.AxisZ = 0x10000;
        for (int i = 0; i < 3; i++) Step(scene);
        Assert.NotNull(scene.HudLockedTarget);
        weapons.Slots.Timers[2] = 0;
        // gWeaponSlotInput.c:55-80: slot 2 fires on a phase of the held button, not on its first frame.
        for (int i = 0; i < 4 && weapons.Shots.All(s => s.Definition.ObjWord0E != column); i++)
            Step(scene, WeaponInput.WeaponMask);
        var shot = Assert.Single(weapons.Shots, s => s.Definition.ObjWord0E == column);
        (turret.X, turret.Y, turret.Z) = (shot.X, shot.Y, shot.Z);
        beforeImpact?.Invoke(scene);
        for (int i = 0; i < 120 && weapons.EffectSpawns.All(e => e.Column != column); i++) Step(scene);
        Assert.DoesNotContain(shot, weapons.Shots);
        return (scene, Assert.Single(weapons.EffectSpawns, e => e.Column == column), shot.Model!);
    }

    // gResolveModelEffectPoint.c:83-95 for id -1: the frame's bounding centre, not rotated.
    private static (int X, int Y, int Z) CentreAt(WeaponEffectSpawn at, Model model)
    {
        var bounds = model.FrameBounds[0];
        return (at.X + (bounds[0] << 4), at.Y + (bounds[1] << 4), at.Z + (bounds[2] << 4));
    }

    /// <summary>
    /// The timed half of the special weapon <c>0x21</c>: impact column 0x9E clones itself once and then
    /// spawns the dome 0x9F through its link. The dome stands at the anchor node, not at the glow:
    /// record 0x9E carries flag 0x40, so gSyncAttachedNodes.c:129-168 froze the node at the projectile's
    /// position plus its unrotated bounding centre when the projectile left the list.
    /// </summary>
    [ConftFact]
    public void Weapon21ImpactCreatesTimedGlowCloneInSceneAndTicksItNextFrame()
    {
        var (scene, impact, model) = FireSpecialAtTurret(0x21, split: 0, column: 0x9E);
        var root = Assert.Single(scene.GlowActors, a => a.Column == 0x9E);
        Assert.Same(impact.GlowActor, root);
        for (int i = 0; i < 10; i++) Step(scene);
        Assert.Equal(2, scene.GlowActors.Count(a => a.Column == 0x9E));
        var clone = Assert.Single(scene.GlowActors, a => a.Column == 0x9E && !ReferenceEquals(a, root));
        Assert.Equal((short)-1, clone.Unk04);
        Assert.Equal((sbyte)-1, clone.Unk07);
        Assert.Equal((short)0, clone.IntervalTicks);
        // Admitted at the end of the frame, so still in its record's colour; the first tick is the next one.
        Assert.Equal(0x9696C800u, clone.Color0Word);
        Assert.Equal((uint)0, clone.Color1Word);
        Assert.Equal(new short[] { -400, -300, -300, 0, 0, 0 }, clone.ColourSlopes);
        Assert.Equal(0, clone.Flags1A & 0x800);
        Assert.NotEqual(0, clone.Flags0F & 2);
        Step(scene);
        Assert.Contains(clone, scene.GlowActors);
        Assert.Equal(0x9191C200u, clone.Color0Word);
        Step(scene);
        Assert.Equal(0x8C8CBC00u, clone.Color0Word);
        for (int i = 0; i < 6; i++) Step(scene);
        var nodes = SceneList<DomeMuzzleEffect>(scene, "_domeMuzzleEffects");
        var dome = Assert.Single(nodes, n => n.Column == 0x9F);
        Assert.Equal(CentreAt(impact, model), (dome.X, dome.Y, dome.Z));
        Assert.NotEqual((impact.X, impact.Y, impact.Z), (dome.X, dome.Y, dome.Z));
        Assert.NotEqual(root.ResolveWorldPosition(), (dome.X, dome.Y, dome.Z));
        Assert.Equal(1, dome.Row);
        Assert.Equal(38, dome.Size);
        Assert.Equal(0u, dome.InnerColour);
        Assert.Equal(0x0020007Fu, dome.OuterColour);
        Step(scene);
        Assert.Contains(dome, nodes);
        Assert.Equal(198, dome.Size);
        Assert.Equal(0u, dome.InnerColour);
        Assert.Equal(0x001A0079u, dome.OuterColour);
    }

    /// <summary>
    /// The immediate half, special weapon <c>0x24</c>: impact column 0xBB has no delay, so its dome 0xBC
    /// is created inside the parent's own request (<c>gSpawnObjectFromTable.c:486-500</c>), joins the list
    /// in the impact frame, and <c>:501-502</c> consumes it - gStepSpawnNodeTimers.c:72-89 must not ask
    /// for it again in the next frame.
    /// </summary>
    [ConftFact]
    public void Weapon24ImmediateDomeIsRequestedOnceInTheImpactFrame()
    {
        var domes = new List<SpawnedTableObject>();
        var (scene, impact, model) = FireSpecialAtTurret(0x24, split: 1, column: 0xBB, s =>
        {
            var factory = FactoryOf(s);
            var register = factory.OnChildDomeSpawned!;
            factory.OnChildDomeSpawned = item =>
            {
                if (item.Type == 0xBC) domes.Add(item);
                register(item);
            };
        });

        Assert.Single(domes);
        var node = Assert.Single(SceneList<DomeMuzzleEffect>(scene, "_domeMuzzleEffects"), n => n.Column == 0xBC);
        Assert.Equal(CentreAt(impact, model), (node.X, node.Y, node.Z));
        var root = Assert.Single(scene.GlowActors, a => a.Column == 0xBB);
        Assert.Equal(0, root.Unk06);
        Assert.NotEqual(0, root.Flags0F & 2);

        for (int i = 0; i < 40; i++)
        {
            Step(scene);
            Assert.Single(domes);
            Assert.True(SceneList<DomeMuzzleEffect>(scene, "_domeMuzzleEffects").Count(n => n.Column == 0xBC) <= 1);
        }
    }

    /// <summary>
    /// <c>gSpawnObjectFromTable.c:296-313</c> gates an object at its resolved placement: the child's record
    /// offset (scale 0x7FFF along +z) puts it 0x7FFF0 units away from a parent that stands on the view
    /// anchor, so the child alone is rejected. <c>:501-502</c> still consumes it: the next frame's timer
    /// pass asks for nothing, although the view anchor has moved to where the child would stand.
    /// </summary>
    [Fact]
    public void RejectedImmediateChildIsGatedAtItsOwnPlacementAndStillConsumed()
    {
        var childPayload = MakeKind59Payload(0x11);
        BinaryPrimitives.WriteInt16LittleEndian(childPayload.AsSpan(0x1C), 0x7FFF);
        var factory = new SpawnTableFactory(new[]
        {
            new SpawnTableRecord(Kind59GlowActor.SpawnKind, 0x10, 0x11, 0, MakeKind59Payload(0x10, childColumn: 0x11)),
            new SpawnTableRecord(Kind59GlowActor.SpawnKind, 0x11, 0x00, 0, childPayload),
        });
        var created = new List<SpawnedTableObject>();
        Assert.Equal(SpawnAtOwnerOutcome.Created,
            factory.SpawnTypeAtOwner(0x10, 0, (0, 0, 0), new[] { (0, 0) }, created));
        var root = Assert.Single(created).GlowActor!;
        Assert.Equal(0, root.Unk06);
        Assert.NotEqual(0, root.Flags0F & 2);
        Assert.Empty(StepUntilAllRetired(root, factory, new[] { (0, 0x7FFF0) }, RetailClock.TicksPerFrame, 60));

        // The same child does pass with an anchor near its own placement and is placed there.
        created.Clear();
        Assert.Equal(SpawnAtOwnerOutcome.Created,
            factory.SpawnTypeAtOwner(0x11, 0, (0, 0, 0), new[] { (0, 0x7FFF0) }, created));
        Assert.Equal((0, 0, 0x7FFF0), Assert.Single(created).GlowActor!.ResolveWorldPosition());
    }

    /// <summary>
    /// The link argument of <c>gUpdateSpawnNodeLifecycle.c:65</c>: a timed child with record flag 8 copies
    /// the live block of the object that spawned it (<c>gBuildNodePlacement.c:176-191</c>), which has
    /// moved off the anchor by then, and with it the link's width.
    /// </summary>
    [Fact]
    public void TimedChildWithFlag8CopiesTheLiveBlockOfItsLink()
    {
        var factory = new SpawnTableFactory(new[]
        {
            new SpawnTableRecord(Kind59GlowActor.SpawnKind, 0x10, 0x11, 0,
                MakeKind59Payload(0x10, childColumn: 0x11, unk24: 4369)),
            new SpawnTableRecord(Kind59GlowActor.SpawnKind, 0x11, 0x00, 0, MakeKind59Payload(0x11, flags32: 8)),
        });
        var anchors = new[] { (0x1000, 0x3000) };
        var created = new List<SpawnedTableObject>();
        Assert.Equal(SpawnAtOwnerOutcome.Created,
            factory.SpawnTypeAtOwner(0x10, 0, (0x1000, 0x200, 0x3000), anchors, created));
        var root = Assert.Single(created).GlowActor!;
        root.Matrix[0] = 0x8000;
        root.Matrix[9] += 0x340;
        root.Matrix[10] += 0x120;
        root.Unk12 = 0x55;
        int[] live = root.Matrix.ToArray();
        SpawnedTableObject? child = null;
        root.SpawnFactory = factory;
        root.ViewGroundAnchors = anchors;
        root.OnLifecycleSpawned = (spawned, _) => child = spawned[0];
        for (int i = 0; i < 4; i++) root.UpdateLifecycle(RetailClock.TicksPerFrame, factory.ParticlePoolState);
        Assert.Equal(live, child!.Value.GlowActor!.Matrix);
        Assert.Equal(0x55, child.Value.NodeWidth);
    }

    /// <summary>
    /// The kind-<c>0x5A</c> child of the player's retirement: gRetirePlayerUnit.c:99 spawns bank-1 column 9
    /// on the companion part, its delay of 150 ticks requests column 8
    /// (<c>gUpdateSpawnNodeLifecycle.c:63-75</c>), and message 0 breaks the companion's model into
    /// polygons (<c>gHandleDebrisObjectMessage.c:103-128</c>, <c>gSpawnMeshFractureDebris.c:243-512</c>) at the
    /// pose it died in. The count is the C's own: the record's cap, or every polygon if there are fewer
    /// (<c>:255-259</c>), while the shared budget of 200 holds.
    /// </summary>
    [ConftFact]
    public void PlayerRetirementFracturesTheCompanionAfter150Ticks()
    {
        var scene = new LevelScene(Mission());
        scene.EnableMechMovement();
        scene.EnableFiring();
        for (int i = 0; i < 4; i++) Step(scene);
        var walker = scene.Walker!;
        var companion = scene.Parts[1];
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 1, 0x08)!;
        Assert.Equal(MeshFractureEntity.SpawnKind, record.Kind);
        int expected = Math.Min(record.Payload[0x49], companion.Model.Polygons.Count);
        Assert.InRange(expected, 1, 50);

        Assert.Equal(1, scene.PlayerUnit!.HandleMessage(4, scene.Entities!, null));
        int deathY = walker.Y + companion.Matrix.Ty;
        void Advance() => scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Advance();
        var glow = Assert.Single(scene.GlowActors, a => a.Column == LevelScene.RetireDebrisColumnChild);
        Assert.Equal((short)150, glow.Unk04);
        for (int i = 0; i < 29; i++) Advance();
        Assert.Equal((short)5, glow.Unk04);
        Assert.Empty(scene.MeshFractures);
        Assert.Equal(0, FactoryOf(scene).DebrisFragments.LiveCount);

        // The thirtieth step requests the child; the pending list admits it at the end of the frame,
        // so its fragments still stand where the constructor put them.
        Advance();
        var fracture = Assert.Single(scene.MeshFractures);
        Assert.Equal(expected, fracture.Fragments.Count);
        Assert.Equal(expected, FactoryOf(scene).DebrisFragments.LiveCount);
        Assert.Same(companion.Model, fracture.Model);
        Assert.True(fracture.Anchor.Detached);
        var holder = fracture.Anchor.Holder!;
        Assert.Equal(new[] { holder.X, holder.Y, holder.Z }, fracture.Matrix[9..12]);
        Assert.Equal(deathY, holder.Y);
        int reach = companion.Model.FrameBounds[0][6] << 5;
        Assert.All(fracture.Fragments, f =>
        {
            Assert.InRange(f.Position[0] - holder.X, -reach, reach);
            Assert.InRange(f.Position[1] - holder.Y, -reach, reach);
            Assert.InRange(f.Position[2] - holder.Z, -reach, reach);
            Assert.InRange(f.Life, (short)1200, (short)(1200 + 0xFF));
        });
        var first = fracture.Fragments.First!.Value;
        int[] start = first.Position.ToArray();

        // Drawn: the frame differs from the same frame without the node.
        var list = SceneList<MeshFractureEntity>(scene, "_meshFractures");
        int faces = 0, changed = 0;
        for (int yaw = 0; yaw < 360; yaw += 45)
        {
            var camera = new LevelCamera(yaw, 25.0, 0x900);
            scene.Render(camera);
            faces = Math.Max(faces, scene.DebrisFragmentFaces);
            byte[] with = (byte[])scene.Rgb.Clone();
            list.Clear();
            scene.Render(camera);
            Assert.Equal(0, scene.DebrisFragmentFaces);
            changed = Math.Max(changed, with.Where((b, i) => b != scene.Rgb[i]).Count());
            list.Add(fracture);
        }
        Assert.InRange(faces, 1, expected);
        Assert.True(changed > 0, "the fragments change no pixel");

        // gStepFracturedMeshDebris moves them and lands them; the emptied object leaves the bucket and
        // every fragment is back in the pool.
        Advance();
        Assert.NotEqual(start, first.Position);
        for (int i = 0; i < 320 && scene.MeshFractures.Count > 0; i++) Advance();
        Assert.Empty(scene.MeshFractures);
        Assert.Equal(0, FactoryOf(scene).DebrisFragments.LiveCount);
    }

    /// <summary>Mission boot builds the C free chain; player retirement allocates and reaps from it.</summary>
    [ConftFact]
    public void PlayerRetirementAllocatesAndReapsMissionFragmentFreeList()
    {
        var scene = new LevelScene(Mission());
        scene.EnableMechMovement();
        scene.EnableFiring();
        for (int i = 0; i < 4; i++) Step(scene);
        var pool = FactoryOf(scene).DebrisFragments;
        Assert.Equal(0, pool.AllocationHeadIndex);
        Assert.Equal(0, pool.FreeHeadIndex);
        for (int i = 0; i < 199; i++) Assert.Equal(i + 1, pool.NextFreeIndex(i));
        Assert.Equal(-1, pool.NextFreeIndex(199));

        Assert.Equal(1, scene.PlayerUnit!.HandleMessage(4, scene.Entities!, null));
        void Advance() => scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        for (int i = 0; i < 31; i++) Advance();
        var fracture = Assert.Single(scene.MeshFractures);
        int count = fracture.Fragments.Count;
        Assert.InRange(count, 1, 50);
        Assert.Equal(Enumerable.Range(0, count).Reverse(), fracture.Fragments.Select(f => f.PoolIndex));
        Assert.Equal(count, pool.FreeHeadIndex);

        int expectedHead = count;
        for (int frame = 0; frame < 320 && scene.MeshFractures.Count > 0; frame++)
        {
            var before = fracture.Fragments.ToArray();
            Advance();
            foreach (var f in before.Where(f => !fracture.Fragments.Contains(f))) expectedHead = f.PoolIndex;
            Assert.Equal(expectedHead, pool.FreeHeadIndex);
        }
        Assert.Empty(scene.MeshFractures);
        Assert.Equal(0, pool.LiveCount);
    }

    /// <summary>
    /// <c>gSpawnMeshFractureDebris.c:263-278,509-512</c>: the fragments left in the shared budget bound the
    /// request, and an exhausted budget - or a missing holder model, <c>:247-253</c> - fails the spawn.
    /// </summary>
    [ConftFact]
    public void MeshFractureTakesWhatTheSharedBudgetLeavesAndFailsWithoutAnyOrWithoutAModel()
    {
        var mis = new MisFile(Mission());
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 1, 0x08)!;
        var model = mis.Models.First(m => m.FrameBounds.Count > 0 && m.Polygons.Count >= 60
            && m.Polygons.All(p => p.PrimitiveType is 3 or 4));
        int[] basis = { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 };
        SpawnAnchorNode Node(Model? m) => new(new SpawnModelInstance(m, basis, 0x1000, 0x2000, 0x3000, 0));
        MeshFractureEntity? Make(DebrisFragmentPool pool, Model? m)
        {
            uint seed = 7;
            return MeshFractureEntity.Create(record, Node(m), new int[12], () => seed = seed * 69069 + 1 >> 1,
                pool, new PeriodicParticlePoolState(), lowDetail: false);
        }

        var pool = new DebrisFragmentPool();
        var owners = new List<MeshFractureEntity>();
        MeshFractureEntity? owner;
        while ((owner = Make(pool, model)) is not null)
        {
            owners.Add(owner);
            Assert.InRange(owners.Count, 1, 199);
        }
        Assert.True(owners.Count > 1);
        Assert.Equal(DebrisFragmentPool.Capacity, pool.LiveCount);
        Assert.Equal(DebrisFragmentPool.Capacity, owners.Sum(o => o.Fragments.Count));
        Assert.Null(Make(pool, model));
        var released = owners.SelectMany(o => o.Fragments).Select(f => f.PoolIndex).Reverse().ToArray();
        foreach (var item in owners) item.Release();
        Assert.Equal(0, pool.LiveCount);
        Assert.Equal(released[0], pool.FreeHeadIndex);
        for (int i = 0; i < released.Length - 1; i++) Assert.Equal(released[i + 1], pool.NextFreeIndex(released[i]));
        Assert.Equal(DebrisFragmentPool.Capacity, pool.NextFreeIndex(released[^1]));
        Assert.Null(Make(new DebrisFragmentPool(), null));
    }

    // Everything a request of `roots` constructs, at once or by a timer.
    private static HashSet<byte> Closure(SpawnTableFactory factory, int row, IEnumerable<byte> roots)
    {
        var seen = new HashSet<byte>();
        var open = new Stack<byte>(roots.Where(c => c != 0));
        while (open.Count > 0)
        {
            byte column = open.Pop();
            if (factory.Resolve(row, column) is { } record && seen.Add(column) && record.ChildColumn != 0)
                open.Push(record.ChildColumn);
        }
        return seen;
    }

    private static bool HasTimedChild(SpawnTableRecord r) => r.ChildColumn != 0
        && (BinaryPrimitives.ReadInt32LittleEndian(r.Payload.AsSpan(0x24)) != 0
            || (BinaryPrimitives.ReadUInt16LittleEndian(r.Payload.AsSpan(0x32)) & 0x800) != 0);

    /// <summary>
    /// Census of every shipped mission over the children a kind-0x59 timer can request
    /// (<c>gStepSpawnNodeTimers.c:72-112</c>). Bank 1, the player's, holds three: 0x9A and 0x9F (domes) and
    /// 0x08 (the fracture). Bank 0 also ships 0x59 -&gt; 0x57 and further 0x59 -&gt; 0x5A cells, but its
    /// requests in the port are the two columns of the attack definitions
    /// (<c>gFireEntityWeapon.c:431-448</c>) and none of them reaches such a parent.
    /// </summary>
    [ConftFact]
    public void ShippedTimedChildrenOfLiveGlowsAreAllOfAPortedKind()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var missions = new[] { "PA", "CW" }.Select(d => Path.Combine(disc, d)).Where(Directory.Exists)
            .SelectMany(d => Directory.GetFiles(d, "*.MIS")).ToArray();
        Assert.True(missions.Length >= 14, $"only {missions.Length} missions found");
        var bank1 = new HashSet<(byte Parent, byte Child, byte Kind)>();
        int unported = 0, roots0 = 0, withBank1 = 0;
        foreach (string path in missions)
        {
            byte[] bytes = File.ReadAllBytes(path);
            var factory = SpawnTableFactory.FromMission(bytes);
            var requested = AttackDefinitionLoader.LoadFromMission(bytes).Entries
                .SelectMany(e => new[] { e.W1A, e.W1B }).Select(c => (byte)c).ToArray();
            var live = Closure(factory, 0, requested);
            roots0 += live.Count;
            for (int c = 1; c < 256; c++)
            {
                if (factory.Resolve(1, (byte)c) is { Kind: Kind59GlowActor.SpawnKind } r1 && HasTimedChild(r1)
                    && factory.Resolve(1, r1.ChildColumn) is { } child1)
                    bank1.Add((r1.Column, child1.Column, child1.Kind));
                if (factory.Resolve(0, (byte)c) is { Kind: Kind59GlowActor.SpawnKind } r0 && HasTimedChild(r0)
                    && factory.Resolve(0, r0.ChildColumn) is { Kind: not (0x59 or 0x5C or 0x5E) } child0)
                {
                    unported++;
                    Assert.True(child0.Kind is 0x57 or 0x5A, $"{path} 0:{c:X2} -> kind {child0.Kind:X2}");
                    Assert.False(live.Contains((byte)c), $"{path}: an attack definition reaches 0:{c:X2}");
                }
            }

            // The instance-carrying requests - impact columns and the companion's column 9 - never
            // construct a record of the random-vertex arm (gResolveModelEffectPoint.c:67-76).
            if (factory.Resolve(1, 9) is not { } retire) continue;
            withBank1++;
            Assert.Equal((byte)8, retire.ChildColumn);
            var impacts = WeaponCatalog.LoadRegistry(new MisFile(path)).Values
                .SelectMany(w => new[] { w.HalfA.ObjWord0E, w.HalfB?.ObjWord0E ?? 0 }).Select(c => (byte)c);
            foreach (byte c in Closure(factory, 1, impacts.Append((byte)9)))
                Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(
                    factory.Resolve(1, c)!.Payload.AsSpan(0x32)) & 0x80);
            // The fracture of column 8 is the ported variant once its anchor is detached.
            Assert.Equal(0, factory.Resolve(1, 8)!.Payload[0x34] | factory.Resolve(1, 8)!.Payload[0x35]
                | (factory.Resolve(1, 8)!.Payload[0x4A] & 8));
        }
        Assert.Equal(new (byte, byte, byte)[] { (0x09, 0x08, 0x5A), (0x99, 0x9A, 0x5C), (0x9E, 0x9F, 0x5C) },
            bank1.OrderBy(t => t.Parent).ToArray());
        Assert.True(withBank1 >= 14 && roots0 > 0 && unported > 0,
            $"census reached nothing: bank1={withBank1}, roots={roots0}, unported={unported}");
    }
    /// <summary>
    /// Exercises shipped CONFT bank 0 col <c>0x3D</c> (child <c>0x3E</c>, delay 300, interval 29,
    /// repeat 20 -&gt; grandchild <c>0x3F</c> kind <c>0x5C</c>) and bank 1 col <c>0x9E</c> (child
    /// <c>0x9F</c> kind <c>0x5C</c>, delay 89, interval 44, repeat 2) through
    /// <see cref="SpawnTableFactory.FromMission"/> and <see cref="Kind59GlowActor.UpdateLifecycle"/>.
    /// </summary>
    [ConftFact]
    public void ShippedConftDelayedPeriodicCellsRespawnThroughProductionLifecycle()
    {
        byte[] mission = File.ReadAllBytes(Mission());
        var factory = SpawnTableFactory.FromMission(mission);
        var anchors = new[] { (0x1000, 0x3000) };

        // Bank 0 col 0x3D: delay 300, interval 29, repeat 20, child 0x3E (delay 150, interval 59, repeat 8, child 0x3F kind 0x5C).
        var initial3D = new List<SpawnedTableObject>();
        Assert.Equal(SpawnAtOwnerOutcome.Created,
            factory.SpawnTypeAtOwner(0x3D, 0, (0x1000, 0x200, 0x3000), anchors, initial3D));
        Assert.Single(initial3D);
        var actor3D = Assert.IsType<Kind59GlowActor>(initial3D[0].GlowActor);
        Assert.Equal((short)300, actor3D.Unk04);
        Assert.Equal((short)29, actor3D.IntervalTicks);
        Assert.Equal((sbyte)20, actor3D.Unk07);

        var events3D = StepUntilAllRetired(actor3D, factory, anchors, RetailClock.TicksPerFrame, maxFrames: 250);
        // 19 periodic clones of 0x3D + 1 delayed 0x3E at t=300 + 7 periodic clones of 0x3E + 1 delayed 0x3F at t=450.
        var clones3D = events3D.Where(e => e.Column == 0x3D && e.StepResult == 1).ToArray();
        var child3E = Assert.Single(events3D, e => e.Column == 0x3E && e.StepResult == 0);
        var clones3E = events3D.Where(e => e.Column == 0x3E && e.StepResult == 1).ToArray();
        var child3F = Assert.Single(events3D, e => e.Column == 0x3F && e.StepResult == 0);
        Assert.Equal(19, clones3D.Length);
        Assert.Equal(300, child3E.Tick);
        Assert.Equal(7, clones3E.Length);
        Assert.Equal(450, child3F.Tick);
        Assert.Equal(SpawnTableEntry.KindDomeMeshEffect, child3F.Kind);

        // Bank 1 col 0x9E: delay 89, interval 44, repeat 2, child 0x9F (kind 0x5C).
        var initial9E = new List<SpawnedTableObject>();
        Assert.Equal(SpawnAtOwnerOutcome.Created,
            factory.SpawnTypeAtOwner(0x9E, 1, (0x1000, 0x200, 0x3000), anchors, initial9E,
                owner: (0x1000, 0x200, 0x3000)));
        Assert.Single(initial9E);
        var actor9E = Assert.IsType<Kind59GlowActor>(initial9E[0].GlowActor);
        Assert.Equal((short)89, actor9E.Unk04);
        Assert.Equal((short)44, actor9E.IntervalTicks);
        Assert.Equal((sbyte)2, actor9E.Unk07);

        var events9E = StepUntilAllRetired(actor9E, factory, anchors, RetailClock.TicksPerFrame, maxFrames: 100);
        Assert.Equal(new[] { (50, 0x9E, 1), (90, 0x9F, 0) },
            events9E.Select(e => (e.Tick, (int)e.Column, e.StepResult)).ToArray());
        Assert.Equal(1, events9E[1].Root.Row);
        Assert.Equal(SpawnTableEntry.KindDomeMeshEffect, events9E[1].Kind);
    }
}
