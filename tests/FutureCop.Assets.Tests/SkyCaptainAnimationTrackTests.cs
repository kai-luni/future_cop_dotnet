using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 182: the Sky Captain's <c>+0x120</c> animation track. gInitHoverEnemy installs it from the
/// model instance's clip table (<c>obj-&gt;unk28-&gt;unk10 != 0</c>, gInitHoverEnemy.c:279-281) with
/// gSetAnimClipTable (func_80044988), and the flyer tick advances it with
/// <c>gAdvanceAnimTrack(o, o + 0x120, dt, 0)</c> followed by <c>gSetModelFrame(o-&gt;unk28, o-&gt;unk12C)</c>
/// (gUpdateHoverEnemy.c:162-165). Of the five PA missions only JOKE.MIS record 164 (model 63) carries
/// that table: one AnmD clip, 0..6, duration 5, with seven 3DBB records of six distinct bound triples.
/// The other four Captains (CONFT 287 model 56, HK 64 model 57, OVMP 98 model 54, SLIM 164 model 64)
/// have no clip table and one frame per part, so their frame can only stay 0.
/// </summary>
public sealed class SkyCaptainAnimationTrackTests
{
    private const string JokeMission = "PA/JOKE.MIS";

    private static (int Radius, int Height, int Width) Triple(Model model, int frame) =>
        (model.FrameBounds[frame][6] << 4, (short)(ushort)model.FrameBounds[frame][4],
            (short)(ushort)model.FrameBounds[frame][7]);

    /// <summary>The five Precinct Assault missions that ship a Sky Captain record.</summary>
    private static readonly string[] PaMissions = { "CONFT.MIS", "HK.MIS", "JOKE.MIS", "OVMP.MIS", "SLIM.MIS" };

    /// <summary>
    /// The install gate of gInitHoverEnemy.c:279-281 over every shipped Captain: the <c>+0x120</c>
    /// track exists only where the record's model carries a clip table. JOKE.MIS record 164 is the one
    /// such Captain on the disc; the other four PA maps install nothing, so their frame word
    /// (obj+0x12C, the track frame at +0x120 + 0x0C) keeps the gSetAnimClipTable default of frame 0.
    /// </summary>
    [RetailFact]
    public void CaptainInstallsTheClipTrackOnlyWhereTheModelCarriesOne()
    {
        string disc = LevelTerrainTests.FindDisc() ?? throw new InvalidOperationException("Retail disc tree is absent");
        var installed = new List<string>();
        int captains = 0;
        foreach (string name in PaMissions)
        {
            string path = Path.Combine(disc, "PA", name);
            var file = new MisFile(path);
            var scene = new LevelScene(path);
            scene.EnableObjectives();
            var sky = scene.SkyCaptain!;
            var drone = sky.Drone!;
            var model = file.Models.Single(m => m.Id == sky.ModelId);
            captains++;
            if (model.AnimationClips.Count == 0)
            {
                Assert.Null(drone.Body.Animation);
                Assert.Equal(0, drone.Body.AnimCounter);
                Assert.Equal(0, drone.Body.F12C);
                continue;
            }
            Assert.NotNull(drone.Body.Animation);
            Assert.NotEqual(0, drone.Body.AnimCounter);
            Assert.Equal(model.AnimationClips.Count, drone.Body.Animation!.Track.Clips!.Count);
            // func_80044988 selects clip 0 forwards, so the track (and +0x12C) start on its start frame.
            Assert.Equal(model.AnimationClips[0].Start, drone.Body.Animation.Frame);
            Assert.Equal(drone.Body.Animation.Frame, drone.Body.F12C);
            installed.Add($"{name}:{sky.Record!.Id} model {model.Id} frames={model.FrameBounds.Count}");
        }
        Assert.Equal(5, captains);
        Assert.Equal(new[] { "JOKE.MIS:164 model 63 frames=7" }, installed.ToArray());
    }

    /// <summary>
    /// JOKE.MIS record 164 through the production frame loop: the drone's frame word follows the
    /// advancing track, and both the pair coordinate (obj+0x5C, the transformed 3DBB frame centre of
    /// gUpdateHoverEnemy.c:381-384) and the stored obj+0x28 coordinate carry the bound words of the
    /// committed frame (gSetModelFrame.c:70-76). Model 63's seven records hold six distinct triples,
    /// so a stale first record is visible on every frame the clip leaves 0.
    /// </summary>
    [RetailFact]
    public void JokeCaptainFrameAndBoundsFollowTheAdvancingTrack()
    {
        var scene = new LevelScene(RetailMissions.Find(JokeMission)!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var sky = scene.SkyCaptain!;
        var drone = sky.Drone!;
        var target = sky.Target!;
        var model = scene.ModelById(sky.ModelId)!;
        var animation = drone.Body.Animation;
        Assert.NotNull(animation);
        // Model 63: one part of seven 3DBB records, one AnmD clip (start 0, end 6, duration 5).
        Assert.Equal(7, model.FrameBounds.Count);
        var clip = Assert.Single(model.AnimationClips);
        Assert.Equal((0, 6, 5), ((int)clip.Start, (int)clip.End, clip.Duration));
        Assert.Equal((14448, 418, 800), Triple(model, 0));
        Assert.Equal((13872, 291, 817), Triple(model, 1));

        var basis = new int[9];
        var seen = new SortedSet<int>();
        for (int i = 0; i < 40; i++)
        {
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            int frame = drone.Body.F12C;
            // obj+0x12C is the track frame word the tick hands to gSetModelFrame unchanged.
            Assert.Equal(animation!.Frame, frame);
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                    basis[r * 3 + c] = drone.Body.BasisRows[r][c];
            var expected = Triple(model, frame);
            var pair = target.PairCoord!.Value;
            var coord = target.Coord!.Value;
            Assert.Equal(expected, (pair.Radius, pair.Height, pair.Width));
            Assert.Equal(expected, (coord.Radius, coord.Height, coord.Width));
            // The pair centre is the 3DBB frame centre of the committed record, placed with the live
            // body basis (gUpdateHoverEnemy.c:381-384).
            var centre = model.FrameBounds[frame];
            var matrix = new Gte.Mat(basis, drone.Body.Pos[0], drone.Body.Pos[1], drone.Body.Pos[2]);
            Assert.Equal(Gte.TransformWorld(Gte.Load(matrix), centre[0], centre[1], centre[2]),
                (pair.X, pair.Y, pair.Z));
            seen.Add(frame);
        }
        // The clip walked the whole 0..6 range through the production tick.
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6 }, seen.ToArray());
    }

    /// <summary>
    /// The other four PA Captains are the negative control of the gate: CONFT's model 56 has no AnmD
    /// clip table, so gInitHoverEnemy.c:279-281 installs no track, gAdvanceAnimTrack.c:110-112 returns
    /// before the frame moves and gSetModelFrame.c:70-72 returns on the unchanged frame. Its frame word
    /// and both bound triples stay on the first record through the production frame loop.
    /// </summary>
    [ConftFact]
    public void ConftCaptainInstallsNoTrackAndKeepsTheFirstRecord()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var sky = scene.SkyCaptain!;
        var drone = sky.Drone!;
        var model = scene.ModelById(sky.ModelId)!;
        Assert.Empty(model.AnimationClips);
        Assert.Null(drone.Body.Animation);
        Assert.Equal(0, drone.Body.AnimCounter);
        Assert.Equal((10736, 181, 646), Triple(model, 0));
        for (int i = 0; i < 40; i++)
        {
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            Assert.Equal(0, drone.Body.F12C);
            var pair = sky.Target!.PairCoord!.Value;
            Assert.Equal((10736, 181, 646), (pair.Radius, pair.Height, pair.Width));
            Assert.Equal((10736, 181, 646), (sky.Target!.Coord!.Value.Radius,
                sky.Target!.Coord!.Value.Height, sky.Target!.Coord!.Value.Width));
        }
    }
}
