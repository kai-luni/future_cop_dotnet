using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Reachability of the func_80058378 mirror of todo 248 from a session the player starts at the front
/// end. "2 PLAYER COOPERATIVE" of the main menu runs func_8007A450 gSelectCrimeWar2P, which stores
/// players 2 and split 0 (gSelectCrimeWar2P.c:53-54); that pair is the
/// <c>gPlayerCount &gt;= 2 &amp;&amp; gGameSession-&gt;unk5C == 0</c> gate of gApplyPlayerHitDamage.c:99-109.
/// MenuFlow carries the session into the level in the order of MenuFlow.StartScene
/// (<c>EnableFiring(session)</c>, then <c>EnableSecondPlayer</c>) and starts the Crime War mission of
/// the "CW" directory (func_800833A8, gResolveModulePrefix.c:49-63), so a locally played level has the
/// gate open - not only a scene a test builds by hand.
/// </summary>
public class RivalContactCrimeWarReachabilityTests
{
    private const uint Down = 116, Enter = 36, P2Ready = 43;

    private static string? FrontEndPath()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc == null ? null : Path.Combine(disc, "CW", "FE.MIS");
        if (path == null || !File.Exists(path))
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return null;
        }
        return path;
    }

    /// <summary>
    /// One frame of the running level as the host plays it: <see cref="MenuFlow.Advance"/> turns the
    /// wall-clock delta into retail ticks (func_8002703C caps one frame at 0x3C) and hands the split
    /// frame of gRunSessionFrame.c:184-187 to the scene.
    /// </summary>
    private static double Frame => RetailClock.TicksPerFrame / (double)RetailClock.TicksPerSecond;

    /// <summary>
    /// Main menu -> "2 PLAYER COOPERATIVE" -> both players ready -> the non-split hub D_800A3868 -> the
    /// selected Crime War row -> loadout D_800A3658 -> MenuScreen.Scene, driven through the production
    /// key handler only. The level it starts is the one the C loads for this session.
    /// </summary>
    private static MenuFlow CrimeWarLevel(string frontEndPath)
    {
        var flow = new MenuFlow(frontEndPath, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        flow.HandleKey(Down);
        Assert.Equal(1, flow.Menu.SelectedIndex);          // entry 1 = gSelectCrimeWar2P (8007A450)
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);                             // P1 ready
        flow.HandleKey(P2Ready);                           // P2 ready -> hub D_800A3868
        Assert.Equal(PrecinctAssaultMenus.SetupNoSplit, flow.FrontEnd.ActiveMenu);
        flow.HandleKey(Enter);                             // row 0 opens the mission list
        flow.HandleKey(Enter);                             // confirm -> loadout D_800A3658
        flow.HandleKey(Enter);                             // P1 ready
        flow.HandleKey(P2Ready);                           // P2 ready -> gScreenState 5 -> StartScene
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.NotNull(flow.Level);
        return flow;
    }

    /// <summary>
    /// The mirror of func_80058378 is live in the session the menu starts: player 1 and player 2 both
    /// run the contact record of func_8005220C every substep, and a hit through the damage entry the
    /// contact calls reaches the other slot (gApplyPlayerHitDamage.c:99-109). The scene is built by
    /// MenuFlow.StartScene, so the split word is the session's own (gSelectCrimeWar2P.c:54) and the
    /// test sets no gate word.
    /// </summary>
    [RetailFact]
    public void CrimeWarTwoPlayerLevelFromTheMenuOpensTheHitMirror()
    {
        var flow = CrimeWarLevel(FrontEndPath()!);
        var pa = flow.FrontEnd;
        Assert.Equal("m2c", pa.ModuleName);
        Assert.Equal(2, pa.Session.Players);               // gSelectCrimeWar2P.c:53
        Assert.Equal(0, pa.Session.Split);                 // gSelectCrimeWar2P.c:54

        var scene = flow.Level!;
        var world = scene.WalkerWorld!;
        var first = scene.Walker!;
        var second = scene.SecondPlayer!;
        Assert.Equal(2, world.Players);                    // D_8009FA0C
        Assert.NotNull(scene.SecondPlayerUnit);            // D_8009FA58[1]

        // The production frame: 30 frames of 5 ticks are 18 locomotion substeps of func_800549F0.
        int frameTime = flow.Globals.FrameTime;
        for (int i = 0; i < 30; i++) flow.Advance(Frame);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.True(flow.Globals.FrameTime > frameTime, "the frames must tick the level clock");

        // func_8005220C:120-140 ran on both entities: each player's info coord (info + 0x25C) carries
        // its own transform and the proxy model func_800516A0 binds, and the rival of each is the
        // other slot.
        Assert.True(first.ContactCoord.HasValue, "the rival test must write player 1's info coord");
        Assert.True(second.ContactCoord.HasValue, "the rival test must write player 2's info coord");
        Assert.Same(second, world.Rival!(first));
        Assert.Same(first, world.Rival!(second));
        // obj + 0x24 of both entities: bit 2 is the func_8005220C:138 skip, so the pair is tested.
        Assert.Equal(0, world.EntityWords!(first).Flags & 4);
        Assert.Equal(0, world.EntityWords!(second).Flags & 4);

        // func_80058378:99-109 through the entry func_80052098:79 calls: the amount reaches the other
        // D_8009FA58 slot, which is the state gSelectCrimeWar2P.c:54 opens. The amount is the argument
        // the C entry takes; the zero part record means this pair resolves no contact
        // (<see cref="MechContact"/>), so the mirror is what this measures.
        int healthOne = scene.PlayerUnit!.Health;
        int healthTwo = scene.SecondPlayerUnit!.Health;
        world.PlayerHit!(first, 5, world.EntityWords!(second).Id);
        Assert.Equal(healthOne - 5, scene.PlayerUnit.Health);
        Assert.Equal(healthTwo - 5, scene.SecondPlayerUnit.Health);

        // The index rule of :103 skips the damaged slot, so the same hit from player 2 reaches player 1.
        int oneAfterFirst = scene.PlayerUnit.Health;
        int twoAfterFirst = scene.SecondPlayerUnit.Health;
        world.PlayerHit!(second, 7, world.EntityWords!(first).Id);
        Assert.Equal(twoAfterFirst - 7, scene.SecondPlayerUnit.Health);
        Assert.Equal(oneAfterFirst - 7, scene.PlayerUnit.Health);
    }

    /// <summary>
    /// The other half of the same production path: the menu-started player 1 standing in player 2.
    /// The movement contact func_80052098 resolves no pair, because the zero part record of the proxy
    /// model (state + 0x2EC, func_80051AF8 never writes it) keeps func_80061CAC at zero: no push and no
    /// damage from there. The pair sweep func_80062FB4 of the same frame does cost health. D_800A8F90
    /// holds each player and its type-0x12 companion (gInitPlayerUnit.c:205-208), so four rival pairs
    /// overlap: P1-P2, P2-C1, C2-P1 and C2-C1. Message 10 refuses the two own pairs
    /// (gHandlePlayerEntityMsg.c:88-93, gHandleCompanionMessage.c:81-82).
    /// </summary>
    /// <remarks>
    /// Every pair sends message 11 both ways (gTestEntityPairCollision.c:99-100) and a companion hands
    /// it to its player (gHandleCompanionMessage.c:89-91), so one frame deals eight hits of the player
    /// records' contact damage 1. Each hit also costs the other player its amount
    /// (gApplyPlayerHitDamage.c:99-109), so both lose 8 a frame.
    /// </remarks>
    [RetailFact]
    public void RivalOverlapOfTheMenuStartedLevelCostsBothPlayersThePlayerAndCompanionContacts()
    {
        var flow = CrimeWarLevel(FrontEndPath()!);
        var scene = flow.Level!;
        var first = scene.Walker!;
        var second = scene.SecondPlayer!;
        for (int i = 0; i < 30; i++) flow.Advance(Frame);
        var one = scene.PlayerUnit!;
        var two = scene.SecondPlayerUnit!;
        Assert.Equal((5000, 5000), (one.Health, two.Health));
        Assert.Equal((1, 1), (one.Word1A, two.Word1A));

        second.X = first.X + 0x100;
        second.Y = first.Y;
        second.Z = first.Z;
        (two.WorldX, two.WorldY, two.WorldZ) = (second.X, second.Y, second.Z);

        // A companion carries its player's record id (gSpawnCompanionEntity.c:95) and type 0x12.
        string Name(LiveEntity e) => (e.DispatchType switch { 1 => "P", 0x12 => "C", _ => "?" })
            + (e.RecordId == one.RecordId ? "1" : e.RecordId == two.RecordId ? "2" : "?");
        var hits = new List<(string Receiver, string Partner, uint Mask)>();
        scene.WalkerWorld!.Candidates.HitTrace = (receiver, partner, mask) =>
            hits.Add((Name(receiver), Name(partner), mask));

        var frames = new List<(string Order, int PlayerPair, int All, int One, int Two)>();
        for (int i = 0; i < 4; i++)
        {
            hits.Clear();
            flow.Advance(Frame);
            Assert.All(hits, h => Assert.Equal(0x80008000u, h.Mask)); // part 0 of both models, not mode 0
            frames.Add((string.Join(' ', hits.Select(h => h.Receiver + "<" + h.Partner)),
                hits.Count(h => h.Receiver[0] == 'P' && h.Partner[0] == 'P'), hits.Count, one.Health, two.Health));
        }

        Assert.Equal(new[] { 2, 2, 2, 2 }, frames.Select(f => f.PlayerPair));
        Assert.Equal(new[] { 8, 8, 8, 8 }, frames.Select(f => f.All));
        Assert.Equal(new[] { (4992, 4992), (4984, 4984), (4976, 4976), (4968, 4968) },
            frames.Select(f => (f.One, f.Two)));
        // The cell list runs newest first, P2 C2 P1 C1 (gBuildDualViewObjectListsAndGrid.c:276-290).
        Assert.All(frames, f => Assert.Equal(
            "P2<P1 P1<P2 P2<C1 C1<P2 C2<P1 P1<C2 C2<C1 C1<C2", f.Order));

        Assert.Equal(0, MechContact.CheckPlayerContactHits(first, scene.WalkerWorld!));
        Assert.Equal((4968, 4968), (one.Health, two.Health));
        Assert.Equal((0, 0), (first.ImpulseX, first.ImpulseZ));
        Assert.Equal((0, 0), (second.ImpulseX, second.ImpulseZ));
        Assert.Equal(0, first.ContactPart[0]);
        Assert.True(first.ContactCoord.HasValue);
        Assert.True(second.ContactCoord.HasValue);
    }
}
