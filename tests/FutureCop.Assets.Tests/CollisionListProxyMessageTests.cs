using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The pair sweep's messages to the shipped objects the port keeps outside <see cref="EntityWorld"/>:
/// lifts, placed props, movers and the drone, all in the scene's own frame. The player is moved onto
/// each object, which shows the path is reachable and says nothing about how often play gets there.
/// </summary>
public sealed class CollisionListProxyMessageTests
{
    private sealed record Hit(LiveEntity Receiver, LiveEntity Partner);

    private static LevelScene Start(string mission)
    {
        var scene = new LevelScene(Path.Combine(LevelTerrainTests.FindDisc()!, mission)) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        return scene;
    }

    private static List<Hit> Trace(LevelScene scene, Func<object, bool> wanted, Action? atCallback = null)
    {
        var hits = new List<Hit>();
        scene.WalkerWorld!.Candidates.HitTrace = (receiver, partner, _) =>
        {
            if (!wanted(receiver) && !wanted(partner)) return;
            atCallback?.Invoke();
            hits.Add(new Hit(receiver, partner));
        };
        return hits;
    }

    private static void Put(LevelScene scene, int x, int y, int z)
    {
        var body = scene.Walker!;
        (body.X, body.Y, body.Z) = (x, y, z);
        (scene.PlayerUnit!.WorldX, scene.PlayerUnit.WorldY, scene.PlayerUnit.WorldZ) = (x, y, z);
    }

    private static void Frame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

    private static bool IsProxyOf(object entity, object source) =>
        entity is CollisionListProxy proxy && ReferenceEquals(proxy.Source, source);

    /// <summary>
    /// gHandleElevatorEntityMessages.c:51-56 counts the contact and gStepElevator.c takes one off per
    /// frame instead of moving, so a lift that comes down on the player stops above him for as long as he
    /// stays: the lift goes up again only after the contact ends.
    /// </summary>
    [RetailFact]
    public void DescendingLiftHoldsWhileItTouchesThePlayer()
    {
        var scene = Start("PA/CONFT.MIS");
        var lift = scene.ObjectRegistry.Elevators.First(l => l.StopCount == 2 && (l.ObjectFlags & 0x80) != 0);
        int x = lift.X, y = lift.Y, z = lift.Z;
        Put(scene, x, y, z);
        scene.ObjectRegistry.CullActiveElevators(x, z);
        lift.TryQueueCommand(0x52, 12);                              // snap to the upper stop
        var hits = Trace(scene, e => IsProxyOf(e, lift));

        int frame = 0;
        while (hits.Count == 0 && frame++ < 400) Frame(scene);
        Assert.Equal(2, hits.Count);                                 // one callback per side in the frame
        Assert.True(lift.Y > y, "the lift reached the ground before the contact");
        Assert.Equal(1, lift.HoldTicks);
        int held = lift.Y;
        short health = scene.PlayerUnit!.Health;
        for (int i = 0; i < 30; i++) Frame(scene);
        Assert.Equal(held, lift.Y);
        Assert.Equal(1, lift.HoldTicks);
        Assert.Equal(2 + 2 * 30, hits.Count);
        Assert.Equal(health, scene.PlayerUnit.Health);               // the lift's +0x1A is 0

        Put(scene, x + 0x6000, y, z);
        for (int i = 0; i < 5; i++) Frame(scene);
        Assert.True(lift.Y < held, "the lift stayed held without a contact");
    }

    /// <summary>
    /// A LAX1 type-25 mover without the ignore-hits bit: gHandleMoverEntityMsg.c:47-52 sends
    /// message 11 to the base damage, message 4 of the next frame's deferred pass retires the mover and
    /// the sweep removes it (gProcessDeferredEntityUpdates, gSweepRetiredEntities).
    /// </summary>
    [RetailFact]
    public void UnprotectedMoverLosesHealthAndIsRemoved()
    {
        var scene = Start("CW/LAX1.MIS");
        var mover = scene.ObjectRegistry.Movers.Single(m => m.Id == 70);
        Assert.Equal(0x40u, mover.Record.Flags & 0x2C0);    // no 0x80; the player brings the 0x200
        Assert.Equal(50, mover.Health);
        int damage = scene.PlayerUnit!.Word1A;
        Assert.Equal(5, damage);
        var hits = Trace(scene, e => IsProxyOf(e, mover));

        void Overlap()
        {
            var centre = mover.InstanceCoord();
            Put(scene, centre.X, centre.Y, centre.Z);
            scene.PlayerUnit.Health = scene.PlayerUnit.MaxHealth;
        }

        Overlap();
        Frame(scene);
        // The player and his companion (gInitPlayerUnit.c:205) each touch the mover, once per side.
        foreach (var part in new LiveEntity[] { scene.PlayerUnit, scene.PlayerUnit.ChildDC! })
        {
            Assert.Single(hits.Where(h => IsProxyOf(h.Receiver, mover) && h.Partner == part));
            Assert.Single(hits.Where(h => h.Receiver == part && IsProxyOf(h.Partner, mover)));
        }
        Assert.Equal(4, hits.Count);
        Assert.Equal(50 - 2 * damage, mover.Health);

        for (int i = 0; i < 40 && mover.Health >= 0; i++) { Overlap(); Frame(scene); }
        Assert.Equal(-2 * damage, mover.Health);                     // 50 = 5 frames, the 6th goes below 0
        Assert.Contains(mover, scene.ObjectRegistry.Movers);
        Frame(scene);                                                // :182 message 4, :212 the sweep
        Assert.DoesNotContain(mover, scene.ObjectRegistry.Movers);
        int after = hits.Count;
        Frame(scene);
        Assert.Equal(after, hits.Count);                             // gone from D_800A8F90
    }

    /// <summary>
    /// gHandlePlacedPropMsg.c:96-105 reaches gApplyEntityBaseDamage, which the ignore-hits bit of every
    /// shipped type-12 record leaves at :87-89. The contact itself is delivered to both sides. The props are
    /// ground, which lifts the player out of them within the frame, so this runs the sweep of the frame
    /// over the scene's own list right after the move.
    /// </summary>
    [RetailFact]
    public void PlacedPropReceivesTheContactAndIgnoresIt()
    {
        var scene = Start("CW/M1A1.MIS");
        var prop = scene.ObjectRegistry.PlacedProps.First();
        Assert.NotEqual(0u, prop.ObjectFlags & 0x80);
        short health = prop.Health;
        var centre = prop.InstanceCoord();
        Put(scene, centre.X, centre.Y, centre.Z);
        var hits = Trace(scene, e => IsProxyOf(e, prop));
        scene.ObjectRegistry.CullActiveElevators(centre.X, centre.Z);
        prop.ObjectFlags |= 0x20000000;                              // the cull of a player standing there
        var masks = Enumerable.Repeat(0xFFFF, 25).ToArray();
        var view = new CollisionView(new CameraGroundAnchorPair(centre.X, centre.Z), masks);

        scene.WalkerWorld!.Candidates.Update(scene.Entities!, scene.BuildCollisionList(scene.Entities!),
            new CollisionGridSession(0, 1, 60, 60, 2), view, default);

        Assert.Single(hits.Where(h => IsProxyOf(h.Receiver, prop) && h.Partner == scene.PlayerUnit));
        Assert.Single(hits.Where(h => h.Receiver == scene.PlayerUnit));
        Assert.Equal(health, prop.Health);
    }

    /// <summary>
    /// The Sky Captain's own handler takes the message through its list entry: the drone and the player
    /// each lose the other's +0x1A, once.
    /// </summary>
    [RetailFact]
    public void DroneLosesThePlayersContactDamage()
    {
        var scene = Start("PA/CONFT.MIS");
        var drone = scene.SkyCaptain!.Target!;
        var player = scene.PlayerUnit!;
        short playerBefore = 0, droneBefore = 0;
        var hits = new List<Hit>();
        scene.WalkerWorld!.Candidates.HitTrace = (receiver, partner, _) =>
        {
            if (!IsProxyOf(receiver, drone) && !IsProxyOf(partner, drone)) return;
            if (hits.Count == 0) (playerBefore, droneBefore) = (player.Health, drone.Health);
            hits.Add(new Hit(receiver, partner));
        };

        // The drone flies in from outside the ground the player can stand on.
        for (int i = 0; i < 400 && hits.Count == 0; i++)
        {
            var body = drone.PairCoord!.Value;
            Put(scene, body.X, body.Y - 0x400, body.Z);
            Frame(scene);
        }

        Assert.Equal(2, hits.Count);
        Assert.Contains(hits, h => IsProxyOf(h.Receiver, drone) && h.Partner == player);
        Assert.Equal(droneBefore - player.Word1A, drone.Health);
        var contact = hits.Single(h => h.Receiver == player).Partner;
        Assert.Equal(playerBefore - contact.Word1A, player.Health);
    }

    /// <summary>
    /// The non-hit half in the scene: a CONFT tank behind another one gets it as its closest partner
    /// (gTestEntityPairCollision.c:101-105, flag 0x2000), message 13 at the end of the frame slows it
    /// (func_80037B28), and gDispatchEntityMsg0D clears obj+0x88/+0x90.
    /// </summary>
    [RetailFact]
    public void TankBehindAnotherSlowsDownThroughMessage13()
    {
        var scene = Start("PA/CONFT.MIS");
        var record = MissionEntities.Parse(File.ReadAllBytes(Path.Combine(LevelTerrainTests.FindDisc()!, "PA/CONFT.MIS")))
            .First(r => r.Type == 5 && r.Container == EntityContainer.Csac);
        var spawner = scene.CsacSpawner!;
        var slot = spawner.Register(record, new CsacSpawnerParameters(-60, 2, 0, 0))!;
        var front = (SpawnedCsacUnit)spawner.TrySpawn(slot, 1)!;
        var back = (SpawnedCsacUnit)spawner.TrySpawn(slot, 1)!;
        Assert.NotEqual(0u, front.Flags & CollisionGridPairs.ClosestFlag);
        var (ahead, chasing) = (front.RailMover!, back.RailMover!);
        Put(scene, back.X - 0x9000, back.Y, back.Z);
        // Radii 0x400..0x900: one and a half cells apart along the segment is near, and not a hit.
        int gap = front.Coord!.Value.Radius + back.Coord!.Value.Radius + 0x800;
        ahead.Progress += gap;
        ahead.X += FutureCop.Game.Mech.MechMath.Fmul(ahead.Dir[0], gap);
        ahead.Y += FutureCop.Game.Mech.MechMath.Fmul(ahead.Dir[1], gap);
        ahead.Z += FutureCop.Game.Mech.MechMath.Fmul(ahead.Dir[2], gap);
        (front.X, front.Y, front.Z) = (ahead.X, ahead.Y, ahead.Z);
        front.Coord = front.Coord.Value with { X = front.X, Y = front.Y, Z = front.Z };
        (ahead.CurrentSpeed, chasing.CurrentSpeed) = (6, 6);
        var hits = Trace(scene, e => e == front || e == back);

        Frame(scene);

        Assert.DoesNotContain(hits, h => h.Receiver == back && h.Partner == front);
        Assert.Equal(300, chasing.HoldTimer);
        Assert.Equal(Math.Min(ahead.CurrentSpeed >> 1, chasing.BaseSpeed), chasing.TargetSpeed);
        Assert.Equal(0, ahead.HoldTimer);
        Assert.Null(back.Closest88);
        Assert.Null(front.Closest88);
        Assert.Equal((LiveEntity.NoClosestDistance, LiveEntity.NoClosestDistance), (back.Distance90, front.Distance90));
    }

    /// <summary>
    /// Two players of one split-screen session in contact. Each brings a companion
    /// (gInitPlayerUnit.c:205), so four pairs hit, and each hit calls both sides
    /// (gTestEntityPairCollision.c:98-100). A companion refuses its own player
    /// (gHandleCompanionMessage.c:81-82) and hands its hits to him (:89-91), so each player takes the
    /// other's +0x1A four times. One that falls below 0 is retired by the deferred pass of the next frame
    /// (gProcessDeferredEntityUpdates, 8004CE04.c:59-60), not by the contact.
    /// </summary>
    [RetailFact]
    public void PlayerKilledByAContactRetiresInTheNextFrame()
    {
        var scene = GaugeEdgeCueTests.CreateSplitScene(out _);
        var (first, second) = (scene.PlayerUnit!, scene.SecondPlayerUnit!);
        var (body, other) = (scene.Walker!, scene.SecondPlayer!);
        void SplitFrame() => scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        var hits = Trace(scene, e => e is PlayerUnit or PlayerCompanionEntity);
        Assert.Equal((1, 1), ((int)first.Word1A, (int)second.Word1A));
        (second.Health, second.Invulnerability326) = (0, 0);
        short before = first.Health;
        (other.X, other.Y, other.Z) = (body.X + 0x400, body.Y, body.Z);

        SplitFrame();

        // Four pairs, two callbacks each, and neither player meets his own companion.
        foreach (var one in new LiveEntity[] { first, first.ChildDC! })
        foreach (var two in new LiveEntity[] { second, second.ChildDC! })
        {
            Assert.Single(hits.Where(h => h == new Hit(one, two)));
            Assert.Single(hits.Where(h => h == new Hit(two, one)));
        }
        Assert.Equal(8, hits.Count);
        foreach (var player in new[] { first, second })
            Assert.DoesNotContain(hits, h => h == new Hit(player, player.ChildDC!) || h == new Hit(player.ChildDC!, player));
        Assert.Equal(before - 4, first.Health);
        Assert.Equal(-4, second.Health);
        Assert.False(second.Dead);
        SplitFrame();
        Assert.True(second.Dead);
        Assert.False(first.Dead);
    }
}
