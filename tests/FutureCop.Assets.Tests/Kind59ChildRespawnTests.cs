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

    [ConftFact]
    public void Weapon21ImpactCreatesTimedGlowCloneInSceneAndTicksItNextFrame()
    {
        var scene = new LevelScene(Mission()) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        var session = new PrecinctAssaultSession { PlayerOption = 0, PlayerOption2 = 0, Split = 1 };
        session.Loadout[0] = 0x21;
        session.Loadout[1] = 0x10;
        session.Loadout[2] = 0x20;
        scene.EnableFiring(session);
        var weapons = scene.Weapons!;
        var walker = scene.Walker!;
        var pickup = scene.Pickups!.Items.Single(i => i.SectionId == 285);
        for (int i = 0; i < 40 && weapons.Slots.Reserve[0] <= 0; i++)
        {
            walker.X = pickup.X; walker.Y = pickup.Y; walker.Z = pickup.Z;
            scene.AttachWalker(walker);
            if (scene.PlayerUnit is { } p) p.Health = p.MaxHealth;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        }
        Assert.True(weapons.Slots.Reserve[0] > 0);
        Assert.Equal(0x9E, weapons.RecordOf(0)!.HalfB!.ObjWord0E);
        Assert.True(scene.CsacSpawner!.ApplyCommandById(21, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        var turret = Assert.Single(scene.CsacSpawner.SpawnedUnits, u => u.RecordId == 21);
        var gun = turret.PairCoord!.Value;
        (walker.X, walker.Y, walker.Z) = (gun.X - 0x3000, gun.Y, gun.Z - 0x10000);
        walker.Angle = 0;
        walker.AxisX = 0;
        walker.AxisZ = 0x10000;
        for (int i = 0; i < 3; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.NotNull(scene.HudLockedTarget);
        weapons.Slots.Timers[0] = 0;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        var shot = Assert.Single(weapons.Shots, s => s.Definition.ObjWord0E == 0x9E);
        (turret.X, turret.Y, turret.Z) = (shot.X, shot.Y, shot.Z);
        for (int i = 0; i < 120 && weapons.Shots.Contains(shot); i++)
        {
            if (scene.PlayerUnit is { } p) p.Health = p.MaxHealth;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        }
        Assert.True(!weapons.Shots.Contains(shot), $"match={scene.MatchResult}, pos=({shot.X},{shot.Y},{shot.Z}), turret={turret.Health}, player={scene.PlayerUnit?.Health}, other={weapons.Shots.Count}");
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        var root = Assert.Single(scene.GlowActors, a => a.Column == 0x9E);
        for (int i = 0; i < 10; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.True(scene.GlowActors.Count(a => a.Column == 0x9E) == 2);
        var clone = Assert.Single(scene.GlowActors, a => a.Column == 0x9E && !ReferenceEquals(a, root));
        Assert.Equal((short)-1, clone.Unk04);
        Assert.Equal((sbyte)-1, clone.Unk07);
        Assert.Equal((short)0, clone.IntervalTicks);
        Assert.Equal((uint)0x9191C200, clone.Color0Word);
        Assert.Equal((uint)0, clone.Color1Word);
        Assert.Equal(new short[] { -400, -300, -300, 0, 0, 0 }, clone.ColourSlopes);
        Assert.Equal(0, clone.Flags1A & 0x800);
        Assert.NotEqual(0, clone.Flags0F & 2);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Contains(clone, scene.GlowActors);
        Assert.Equal(0x8C8CBC00u, clone.Color0Word);
        for (int i = 0; i < 6; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        var nodes = (List<DomeMuzzleEffect>)typeof(LevelScene).GetField("_domeMuzzleEffects",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scene)!;
        var dome = Assert.Single(nodes, n => n.Column == 0x9F);
        Assert.Equal(root.ResolveWorldPosition(), (dome.X, dome.Y, dome.Z));
        Assert.Equal(1, dome.Row);
        Assert.Equal(38, dome.Size);
        Assert.Equal(0u, dome.InnerColour);
        Assert.Equal(0x0020007Fu, dome.OuterColour);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Contains(dome, nodes);
        Assert.Equal(198, dome.Size);
        Assert.Equal(0u, dome.InnerColour);
        Assert.Equal(0x001A0079u, dome.OuterColour);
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
