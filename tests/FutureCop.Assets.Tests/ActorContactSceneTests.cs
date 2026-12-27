using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The actor contact of todo 248 on the production path: a shipped level started in the order of
/// MenuFlow.StartScene, stepped only through the session frames. func_80062FB4 fills D_800A8DC0 in the
/// region pass (gRunSoloSessionFrame.c:192, gRunSessionFrame.c:235) and func_8005220C reads it in the
/// next frame's locomotion. The arithmetic itself is pinned against the C by
/// <see cref="PlayerCollisionCandidateTests"/>.
/// </summary>
public class ActorContactSceneTests
{
    private static LevelScene Start(string mission, bool split = false)
    {
        var scene = new LevelScene(Path.Combine(LevelTerrainTests.FindDisc()!, mission)) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        if (split)
        {
            var frontEnd = new PrecinctAssaultFrontEnd();
            frontEnd.SelectCrimeWar2P(3);
            scene.EnableFiring(frontEnd.Session);
            scene.EnableSecondPlayer();
        }
        else scene.EnableFiring();
        return scene;
    }

    private static void Solo(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

    private static void Split(LevelScene scene) =>
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

    private static void Place(MechBody body, PlayerUnit unit, CollisionCoord at)
    {
        (body.X, body.Y, body.Z) = (at.X + 0x800, at.Y, at.Z);
        (unit.WorldX, unit.WorldY, unit.WorldZ) = (body.X, body.Y, body.Z);
    }

    private static List<(MechBody Body, int Amount, int Source)> RecordHits(MechWorld world)
    {
        var hits = new List<(MechBody, int, int)>();
        var damage = world.PlayerHit;
        world.PlayerHit = (body, amount, source) =>
        {
            hits.Add((body, amount, source));
            damage?.Invoke(body, amount, source);
        };
        return hits;
    }

    /// <summary>A shipped type-8 prop of M1A1 with record word +0x1A = 1 and flag 0x40.</summary>
    private static LiveEntity Prop(LevelScene scene) => scene.Entities!.Units.First(e =>
        e is CactLinkedPropEntity { DispatchType: 8 } && (e.Flags & 0x40) != 0 && e.Word1A == 1);

    /// <summary>
    /// The solo chain: the frame that brings the player to the prop only fills the bucket; the next
    /// frame resolves it, takes the prop's own +0x1A as damage, pushes and raises owner +0xB8 bit 0x10.
    /// </summary>
    [RetailFact]
    public void SoloPlayerIsHurtAndPushedByAShippedProp()
    {
        var scene = Start("CW/M1A1.MIS");
        var world = scene.WalkerWorld!;
        var body = scene.Walker!;
        var prop = Prop(scene);
        Assert.Equal(1, world.Players);
        Place(body, scene.PlayerUnit!, prop.PairCoord!.Value);
        var hits = RecordHits(world);
        int health = scene.PlayerUnit!.Health;

        Solo(scene);

        Assert.Empty(hits);
        var bucket = world.Candidates[0];
        Assert.Contains(bucket.Entries.Take(bucket.Count), e => ReferenceEquals(e.Target, prop) && e.Id == prop.RuntimeId);
        Assert.Equal(0, body.Wall & MechContact.ContactMark);
        Assert.Null(body.ContactCoord);

        Solo(scene);

        Assert.Contains(hits, h => h.Source == prop.RuntimeId && h.Amount == 1);
        Assert.Equal(health - hits.Sum(h => h.Amount), scene.PlayerUnit.Health);
        Assert.NotEqual(0, body.Wall & MechContact.ContactMark);
        Assert.NotEqual((0, 0), (body.ImpulseX, body.ImpulseZ));

        int x = body.X, z = body.Z;
        for (int i = 0; i < 20; i++) Solo(scene);
        Assert.True(Math.Abs(body.X - x) + Math.Abs(body.Z - z) > 0x800, "the push must move the player out of the prop");
        Assert.Equal(0, body.Wall & MechContact.ContactMark);
    }

    [RetailFact]
    public void LethalShippedPropContactRetiresPlayerOnNextDeferredPass()
    {
        var scene = Start("CW/M1A1.MIS");
        var player = scene.PlayerUnit!;
        var prop = Prop(scene);
        Place(scene.Walker!, player, prop.PairCoord!.Value);
        Solo(scene); // The pair sweep populates the candidate for the next locomotion pass.
        var companion = Assert.IsType<PlayerCompanionEntity>(player.ChildDC);
        Assert.True(companion.Health >= 0);
        Assert.True(companion.RuntimeId > 0, "a healthy companion must not retire in the deferred pass");
        Assert.Contains(scene.WalkerWorld!.Candidates[0].Entries.Take(scene.WalkerWorld.Candidates[0].Count),
            e => ReferenceEquals(e.Target, prop) && e.Id == prop.RuntimeId);
        player.Health = 0;
        player.ChildDC!.Health = 0;
        var hits = RecordHits(scene.WalkerWorld);
        Solo(scene);
        Assert.Contains(hits, h => h.Source == prop.RuntimeId && h.Amount == 1);
        Assert.True(player.Health < 0);
        Assert.False(player.Dead);
        Solo(scene); // gProcessDeferredEntityUpdates.c:54-60 walks negative-health players.
        Assert.True(player.Dead || player.RetiredHandlerActive,
            $"health={player.Health} id={player.RuntimeId} flags={player.Flags:X} deaths={player.DeathCount}");
        Assert.Equal(1, player.DeathCount);
    }

    /// <summary>gCheckPlayerContactHits.c:130: a candidate whose entity retired since the sweep is skipped.</summary>
    [RetailFact]
    public void RetiredCandidateFailsTheIdMatch()
    {
        var scene = Start("CW/M1A1.MIS");
        var prop = Prop(scene);
        Place(scene.Walker!, scene.PlayerUnit!, prop.PairCoord!.Value);
        Solo(scene);
        int id = prop.RuntimeId;
        var hits = RecordHits(scene.WalkerWorld!);
        prop.RuntimeId = 0;
        Solo(scene);
        Assert.DoesNotContain(hits, h => h.Source == id);
    }

    /// <summary>gCullActiveEntitiesSolo.c rebuilds D_800A8F90: far from every actor the bucket is empty.</summary>
    [RetailFact]
    public void BucketEmptiesWhenThePlayerLeaves()
    {
        var scene = Start("CW/M1A1.MIS");
        var body = scene.Walker!;
        var home = new CollisionCoord(body.X, body.Y, body.Z, 0, 0, 0);
        Place(body, scene.PlayerUnit!, Prop(scene).PairCoord!.Value);
        Solo(scene);
        Assert.NotEqual(0, scene.WalkerWorld!.Candidates[0].Count);
        Place(body, scene.PlayerUnit!, home);
        for (int i = 0; i < 2; i++) Solo(scene);
        Assert.DoesNotContain(scene.WalkerWorld.Candidates[0].Entries.Take(scene.WalkerWorld.Candidates[0].Count),
            e => ReferenceEquals(e.Target, Prop(scene)));
    }

    /// <summary>
    /// A type-25 mover lives in the map-object registry, not in EntityWorld: its list entry is a proxy
    /// that carries the live id, flags and pose.
    /// </summary>
    [RetailFact]
    public void MapObjectMoverIsACandidate()
    {
        var scene = Start("CW/LAX1.MIS");
        var mover = scene.ObjectRegistry.LiveObjects.Entries.OfType<MoverObject>()
            .First(m => (m.ObjectFlags & 0x40) != 0 && m.InstanceCoord().Height == 640);
        Place(scene.Walker!, scene.PlayerUnit!, mover.InstanceCoord());
        var hits = RecordHits(scene.WalkerWorld!);
        Solo(scene);
        var bucket = scene.WalkerWorld!.Candidates[0];
        Assert.Contains(bucket.Entries.Take(bucket.Count), e => e.Target is CollisionListProxy proxy && ReferenceEquals(proxy.Source, mover));
        Solo(scene);
        Assert.Contains(hits, h => h.Source == mover.Id && h.Amount == unchecked((short)mover.Record.U16(0x1A)));
    }

    /// <summary>
    /// The hover form runs the same chain from func_80053A74:493, against a type-11 actor of LAX1 whose
    /// record word +0x1A is 25.
    /// </summary>
    [RetailFact]
    public void HoverPlayerIsHurtAndPushedByAShippedActor()
    {
        var scene = Start("CW/LAX1.MIS");
        var body = scene.Walker!;
        scene.HeldPadWord = MechPlayer.FormChord;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, MechPlayer.FormChord, AnalogPad.Digital);
        scene.HeldPadWord = 0;
        for (int i = 0; i < 400 && body.Lock != 0; i++) Solo(scene);
        Assert.Equal(1, body.Form);

        var actor = scene.Entities!.Units.First(e => e is CactType11Entity && (e.Flags & 0x40) != 0 && e.Word1A == 25);
        Place(body, scene.PlayerUnit!, actor.PairCoord!.Value);
        var hits = RecordHits(scene.WalkerWorld!);
        Solo(scene);
        Assert.Empty(hits);
        Solo(scene);
        Assert.Contains(hits, h => h.Source == actor.RuntimeId && h.Amount == 25);
        Assert.NotEqual(0, body.Wall & MechContact.ContactMark);
    }

    /// <summary>
    /// The split frame builds one grid over both windows (func_80062874) and files each actor under the
    /// player it is near: gPlayerCollisionCandidates[owner->info->index].
    /// </summary>
    [RetailFact]
    public void SplitSessionFillsTheSecondPlayersBucket()
    {
        var scene = Start("CW/M2C.MIS", split: true);
        var world = scene.WalkerWorld!;
        Assert.Equal(2, world.Players);
        var actor = scene.Entities!.Units.First(e => e.DispatchType == 6 && (e.Flags & 0x40) != 0
            && e.Word1A == 1 && e.PairCoord is { Radius: 16816 });
        Place(scene.SecondPlayer!, scene.SecondPlayerUnit!, actor.PairCoord!.Value);
        var hits = RecordHits(world);
        for (int i = 0; i < 2; i++) Split(scene);
        Assert.Contains(world.Candidates[1].Entries, e => ReferenceEquals(e.Target, actor));
        Assert.DoesNotContain(world.Candidates[0].Entries, e => ReferenceEquals(e.Target, actor));
        for (int i = 0; i < 4; i++) Split(scene);
        Assert.Contains(hits, h => ReferenceEquals(h.Body, scene.SecondPlayer) && h.Source == actor.RuntimeId);
        Assert.DoesNotContain(hits, h => ReferenceEquals(h.Body, scene.Walker) && h.Source == actor.RuntimeId);
    }

    /// <summary>
    /// D_800A8F90 order: gAppendEntityToList appends, so the Cact actors, the registry objects and the
    /// players stand in archive order, whichever port container holds them.
    /// </summary>
    [RetailFact]
    public void ActiveListFollowsTheArchiveOrder()
    {
        var scene = Start("CW/M1A1.MIS");
        Place(scene.Walker!, scene.PlayerUnit!, Prop(scene).PairCoord!.Value);
        Solo(scene);
        var offsets = MissionEntities.Load(new MisFile(Path.Combine(LevelTerrainTests.FindDisc()!, "CW/M1A1.MIS")))
            .Where(r => r.Container == EntityContainer.Cact).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().HeaderOffset);
        var list = scene.BuildCollisionList(scene.Entities!);
        var loaded = list.Where(e => e.Entity is PlayerUnit or CactLinkedPropEntity or CactClassFiveEntity or CollisionListProxy)
            .Select(e => offsets[e.Entity.RecordId]).ToList();
        Assert.True(loaded.Count > 5);
        Assert.Contains(list, e => e.Entity is CollisionListProxy);
        Assert.Contains(list, e => e.Entity is PlayerUnit);
        Assert.Equal(loaded.OrderBy(o => o), loaded);
    }
}
