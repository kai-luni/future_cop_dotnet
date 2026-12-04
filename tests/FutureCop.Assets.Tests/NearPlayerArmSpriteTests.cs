using System.Collections;
using System.Reflection;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 105: the 0x0E beam action calls gAttachNearPlayerEffect (func_8005BDE4) with the arm
/// ModelInstance and column 0x28 at row 1. Retail's row-1 column-0x28 record is a kind-0x57
/// emitter (flags32 = 0x4000, TextureMode = 0, Frames[0] = (0xFF, 0x80, 0x00)) attached to the
/// arm instance, drawn as a textured POLY_GT4 ribbon sprite rather than a constant-colour marker.
/// </summary>
public sealed class NearPlayerArmSpriteTests
{
    private const BindingFlags SceneMembers = BindingFlags.Instance | BindingFlags.NonPublic;

    private static string FindMission()
    {
        foreach (var candidate in new[]
                 {
                     "build/disc/files/PA/CONFT.MIS", "../../../../build/disc/files/PA/CONFT.MIS",
                     "../../../../../build/disc/files/PA/CONFT.MIS",
                 })
            if (File.Exists(candidate)) return candidate;
        throw new FileNotFoundException("build/disc/files/PA/CONFT.MIS");
    }

    private static IList DrawQueue(LevelScene scene) =>
        (IList)typeof(LevelScene).GetField("_drawQueue", SceneMembers)!.GetValue(scene)!;

    private static T InvokeScene<T>(LevelScene scene, string name, params object[] args) =>
        (T)typeof(LevelScene).GetMethod(name, SceneMembers)!.Invoke(scene, args)!;

    private static IEnumerable<uint[]> QueuedPackets(IList queue)
    {
        foreach (object item in queue)
        {
            var packet = (uint[]?)item.GetType().GetField("Packet")!.GetValue(item);
            if (packet is not null) yield return packet;
        }
    }

    [ConftFact]
    public void Type0x0EDrawsEmitterSpriteFromColumn0x28RecordAndFollowsRotatedArm()
    {
        string mis = FindMission();
        var record = Assert.IsType<SpawnTableRecord>(
            EnemySpawnTable.ResolveRecord(File.ReadAllBytes(mis), 1, 0x28));
        Assert.Equal(SpawnTableEntry.KindEmitter, record.Kind);
        var expectedParams = Assert.IsType<EmitterEffectParams>(EmitterEffectParams.FromRecord(record));
        var expectedTex = EmitterRibbonTexture.Resolve(expectedParams.TextureMode, 0);
        var (er, eg, eb) = expectedParams.Frames[0];
        uint expectedColour = (uint)(er | (eg << 8) | (eb << 16));
        uint expectedUv0 = (uint)(expectedTex.U | (expectedTex.V << 8));

        var scene = new LevelScene(mis);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        weapons.Equip(new byte[] { 0x02, 0x02, 0x02 });
        Assert.Equal(0x0E, weapons.RecordOf(0)!.HalfA.Action);
        Assert.Equal(0x28, weapons.RecordOf(0)!.HalfA.SecondaryColumn);
        weapons.Slots.Timers[0] = 0;

        var words = new uint[2];
        MechInput.RefreshPadWords(words, PadButtons.Square, PadMapping.Default);
        uint firePrimary = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
        // Frame 1 starts one 0x0E beam; frame 2 spawns the 0x28 emitter and advances it one step.
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, firePrimary, AnalogPad.Digital);
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

        var near = Assert.Single(weapons.EffectSpawns);
        Assert.True(near.NearPlayer);
        Assert.Equal(0x28, near.Column);
        Assert.Equal(1, near.Row);
        Assert.NotNull(near.RibbonEmitter);

        var camera = new LevelCamera(0, 35.0, 0x900);
        scene.Render(camera);
        var view = scene.LastView!;
        var queue = DrawQueue(scene);
        queue.Clear();
        int markerLines = InvokeScene<int>(scene, "DrawWeaponEffectMarkers", view);
        Assert.Equal(0, markerLines);

        int emitterQuads = InvokeScene<int>(scene, "QueueWeaponRibbonEmitters", view, 0);
        Assert.True(emitterQuads >= 1);
        var packet1 = Assert.Single(QueuedPackets(queue), p => (p[1] & 0xFF000000u) == 0x3E000000u);
        Assert.Equal(0x3E000000u | expectedColour, packet1[1]);
        Assert.Equal(expectedUv0 | ((uint)expectedTex.Clut << 16), packet1[3]);
        Assert.Equal(expectedTex.Tpage, unchecked((ushort)(packet1[6] >> 16)));
        uint xy0Before = packet1[2];
        var posBefore = (near.X, near.Y, near.Z);

        // Rotate the mech/arm by 90 degrees without re-firing; the attached sprite must follow.
        scene.Walker!.Angle = unchecked((ushort)((scene.Walker.Angle + 0x400) & 0xFFF));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

        var nearAfter = Assert.Single(weapons.EffectSpawns);
        Assert.NotEqual(posBefore, (nearAfter.X, nearAfter.Y, nearAfter.Z));
        Assert.Equal((nearAfter.X, nearAfter.Y, nearAfter.Z), nearAfter.RibbonEmitter!.Anchor);

        scene.Render(camera);
        queue.Clear();
        InvokeScene<int>(scene, "QueueWeaponRibbonEmitters", scene.LastView!, 0);
        var packetsAfter = QueuedPackets(queue).Where(p => (p[1] & 0xFF000000u) == 0x3E000000u).ToList();
        Assert.NotEmpty(packetsAfter);
        Assert.Equal(0x3E000000u | expectedColour, packetsAfter[0][1]);
        Assert.NotEqual(xy0Before, packetsAfter[0][2]);
    }

    /// <summary>
    /// Todo 135: gBeamPartUpdate.c:418 hands gAttachNearPlayerEffect the fixed first arm record
    /// (b + 0x178) whatever the s7 parity of the firing arm, and gFindActiveEffectByOwner
    /// (gAttachNearPlayerEffect.c:206-215) keys the existing node on the owner alone, refreshing
    /// its 0x32 lifetime instead of taking a second node. Firing 0x0E from both arms in turn must
    /// therefore leave exactly one live near-player emitter, on arm record 0.
    /// </summary>
    [ConftFact]
    public void AlternatingArmFireKeepsOneNearPlayerEmitterOnArmRecordZero()
    {
        string mis = FindMission();
        var scene = new LevelScene(mis);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        var parts = PlayerAssembly.Build(scene.Actor, new MisFile(mis).Models, mainFrame: 0);
        weapons.Equip(new byte[] { 0x02, 0x02, 0x02 });

        var sides = new List<int>();
        for (int frame = 0; frame < 6; frame++)
        {
            weapons.Slots.Timers[0] = 0;
            Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 0));
            sides.Add(weapons.MuzzleSide);
            weapons.AdvanceBeams();

            var near = Assert.Single(weapons.EffectSpawns);
            Assert.True(near.NearPlayer);
            Assert.Equal(0x28, near.Column);
            Assert.Equal(0, near.ArmSide);
        }

        // Both arms fired, in turn, and the beams of both sides were alive together.
        Assert.Equal(new[] { 0, 1, 0, 1, 0, 1 }, sides);
        Assert.Equal(0, Assert.Single(weapons.EffectSpawns).ArmSide);
    }
}
