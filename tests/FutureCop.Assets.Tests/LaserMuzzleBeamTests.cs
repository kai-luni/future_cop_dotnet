using System.Buffers.Binary;
using System.Collections;
using System.Reflection;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 313: the laser (slot 0, id 0x00, action 0x0A) muzzle light object and beam segment,
/// driven from the shipped CONFT records through the production fire path.
/// </summary>
public sealed class LaserMuzzleBeamTests
{
    private static string Mission() => LevelSceneRetirementTests.FindMission()
        ?? throw new InvalidOperationException("Retail disc not found.");

    private static (LevelScene Scene, LevelWeapons Weapons) FiringScene()
    {
        var scene = new LevelScene(Mission());
        scene.EnableMechMovement();
        scene.EnableFiring();
        return (scene, scene.Weapons!);
    }

    /// <summary>
    /// The Square (slot 0) muzzle spawn resolves row-1 column 0x14 to a kind-0x5D light object
    /// with the func_80040E60 constructor ported, and its func_80040734 request materializes as a
    /// D_8009F784 light node. DEVIATION (docs/todo/313): the DrawWeaponEffectMarkers cross is not
    /// retired for it yet - retiring it moves the pinned LevelSceneRasterGoldenTests frame-120
    /// digests (the replay holds Square and the crosses are in those frames), and the map-light
    /// renderer that would replace the cross is unported; the re-pin is lead-owned.
    /// </summary>
    [ConftFact]
    public void LaserMuzzleSpawnResolvesColumn14ToAPortedLightObject()
    {
        var (scene, weapons) = FiringScene();
        var laser = weapons.RecordOf(0)!;
        Assert.Equal(0x00, laser.Id);
        Assert.Equal(0x0A, laser.HalfA.Action);
        Assert.Equal(0x14, laser.HalfA.SecondaryColumn);
        byte[] mission = File.ReadAllBytes(Mission());
        var record = EnemySpawnTable.ResolveRecord(mission, 1, 0x14)!;
        Assert.Equal(0x5D, record.Kind);
        Assert.Equal(0x00, record.ChildColumn);

        weapons.Slots.Timers[0] = 0;
        scene.AdvanceSoloFrame(5, 1, 0x04000000, AnalogPad.Digital); // Square fires slot 0
        // The muzzle effect spawns from the live beam's per-frame gBeamPartUpdate tail
        // (gBeamPartUpdate.c:431-437), so advance until it exists.
        WeaponEffectSpawn? spawn = null;
        for (int frame = 0; frame < 8 && spawn is null; frame++)
        {
            scene.AdvanceSoloFrame(5, 1, 0x04000000, AnalogPad.Digital);
            spawn = weapons.EffectSpawns.FirstOrDefault(e => e.Column == 0x14);
        }
        Assert.NotNull(spawn);
        Assert.Equal(0x5D, spawn!.Kind);
        Assert.Equal(1, spawn.Row);

        // func_80040E60 (gCreateLightObject.c:49-77) field copies from the shipped record.
        Assert.NotNull(spawn.LightObject);
        var light = spawn.LightObject!;
        Assert.Equal(6, light.PoolId);                       // src +0x34
        Assert.Equal(0, light.Size);                         // src +0x36
        Assert.Equal(0x1A, light.KindWord);                  // src +0x56
        Assert.Equal(-1, light.Scale);                       // src +0x4C == 0
        Assert.Equal(0xF001, light.Angle);                   // src +0x4E
        Assert.Equal(0, light.Unk1E);                        // src +0x50
        Assert.Equal((0x7F, 0x20, 0x20), (light.Red, light.Green, light.Blue)); // src +0x41..43
        Assert.Equal(0xCC, light.Unk76);                     // src +0x4A
        Assert.Equal(0x14D, light.Unk7E);                    // src +0x52
        Assert.Equal(0, light.Unk80);                        // src +0x54
        Assert.Equal(0, light.Unk82);                        // src +0x3E
        Assert.Equal(0x4CC, light.Unk94);                    // src +0x48

        // func_80040734 (gSpawnLightForEffect): size 0 < 0x28 gives width/depth 0x50, kind =
        // 0x1A | 0x40, height = y >> 4, surface -1, scale -1.
        var request = light.BuildLightRequest((spawn.X, spawn.Y, spawn.Z));
        Assert.Equal(6, request.PoolId);
        Assert.Equal(0x50, request.Width);
        Assert.Equal(0x50, request.Depth);
        Assert.Equal(0x5A, request.Kind);
        Assert.Equal(spawn.Y >> 4, request.Height);
        Assert.Equal(0xF001, request.Angle);
        Assert.Equal(-1, request.Surface);
        Assert.Equal(-1, request.Scale);
        Assert.Equal((spawn.X, spawn.Y, spawn.Z), request.Position);

        // The request materializes as a D_8009F784 node (data coverage: the port has no
        // map-lighting renderer, so no pixels come from it).
        Assert.Contains(weapons.LightObjectNodes, n =>
            n.X == spawn.X && n.Y == spawn.Y && n.Z == spawn.Z
            && n.Red == 0x7F && n.Green == 0x20 && n.Blue == 0x20
            && n.Kind == 0x5A && n.Radius == 0x50 << 4 && n.Lifetime == -1);
    }

    /// <summary>
    /// While Square is held the type-0x0A branch stores the firing side at the control +0x2FC word
    /// (gBeamPartUpdate.c:407-408) and the player draw path emits the gDrawBeamQuad segment
    /// (func_800596C4 via gDrawGlowDiscEffect.c:316); a non-firing frame clears the word
    /// (gUpdatePlayerEntity.c:209) and emits nothing.
    /// </summary>
    [ConftFact]
    public void LaserBeamSegmentEmitsOnFiringFramesOnly()
    {
        var (scene, weapons) = FiringScene();
        weapons.Random = () => 2u; // deterministic func_80019668 stand-in: color table index 2
        weapons.Slots.Timers[0] = 0;

        scene.AdvanceSoloFrame(5, 1, 0x04000000, AnalogPad.Digital); // firing frame
        var segment = weapons.EmitBeamSegment();
        Assert.NotNull(segment);
        Assert.Equal(weapons.MuzzleSide, segment!.Value.Side);
        Assert.Equal(weapons.LastMuzzle, segment.Value.From);
        Assert.Equal(BeamGeometry.BeamSparkColorTable[2], segment.Value.ColorWord);

        // to = from + ((w << 4) >> 8) per axis over the arm instance's +0x1C/+0x20/+0x24 words,
        // which are the third column of its rotation matrix (func_80010750 loads the coord block
        // column-major). Independent re-derivation from the drawn pose:
        int side = segment.Value.Side;
        var part = scene.Parts[2 + side];
        var (sin, cos) = MechMath.SinCos(scene.Walker!.Angle);
        var heading = new Gte.Mat(new[] { cos, 0, -sin, 0, 0x10000, 0, sin, 0, cos }, 0, 0, 0);
        var arm = ScriptRender.Compose(part.Matrix, heading);
        var expectedTo = (
            unchecked(segment.Value.From.X + ((arm.W[6] << 4) >> 8)),
            unchecked(segment.Value.From.Y + ((arm.W[7] << 4) >> 8)),
            unchecked(segment.Value.From.Z + ((arm.W[8] << 4) >> 8)));
        Assert.Equal(expectedTo, segment.Value.To);

        // A non-firing frame clears the word: no segment.
        scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        Assert.Null(weapons.EmitBeamSegment());

        // The draw path queues the gDrawBeamQuad packet (descriptor D_8009AF78, flags 3) on a
        // firing frame and nothing after release.
        scene.AdvanceSoloFrame(5, 1, 0x04000000, AnalogPad.Digital); // firing frame again
        uint[]? packet = null;
        int quads = 0;
        for (int yaw = 0; yaw < 360 && packet is null; yaw += 30)
        {
            scene.Render(new LevelCamera(yaw, 20.0, 0x600));
            quads = scene.PlayerBeamSegmentQuads;
            if (quads == 0) continue;
            packet = DrawQueue(scene).Cast<object>()
                .Select(item => (uint[]?)item.GetType().GetField("Packet")!.GetValue(item))
                .FirstOrDefault(p => p is { Length: 13 } && p[1] == 0x3E7F7F7Fu);
        }
        Assert.NotNull(packet);
        Assert.Equal(1, quads);
        // Descriptor D_8009AF78 (SLUS_007.39 file offset 0x8B778): c0 = c4 = 0x7F7F7F00 under the
        // 0x3E code byte, widths 0x40, tex 0x09 (CLUT 0x7F58, Tpage 0x00BE), flags 3.
        Assert.Equal(0x0Cu, packet![0] >> 24);                        // B3(p) = 0xC
        Assert.Equal(0x3E7F7F7Fu, packet[1]);                         // c4 under code 0x3E
        Assert.Equal(0x3E7F7F7Fu, packet[4]);                         // c0
        Assert.Equal(0x7F58u, packet[3] >> 16);                       // CLUT word of tex 0x09
        Assert.Equal(0x00BEu, packet[6] >> 16);                       // Tpage word of tex 0x09
        // The D_8009AF94 color word (index 2 = 0x34FE16F2) lands at descriptor +0x10 and its four
        // bytes are the packet's UV bytes b10..b13.
        Assert.Equal(0x16F2u, packet[3] & 0xFFFF);                    // b10 | b11 << 8
        Assert.Equal(0x34F2u, packet[6] & 0xFFFF);                    // b10 | b13 << 8
        Assert.Equal(0x16FEu, packet[9] & 0xFFFF);                    // b12 | b11 << 8
        Assert.Equal(0x34FEu, packet[12] & 0xFFFF);                   // b12 | b13 << 8

        scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital); // released: word cleared
        scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        scene.Render(new LevelCamera(0, 20.0, 0x600));
        Assert.Equal(0, scene.PlayerBeamSegmentQuads);
        Assert.Null(weapons.EmitBeamSegment());
    }

    /// <summary>
    /// The MG path keeps its kind-0x57 ribbon and additionally materializes the child column 0x4E
    /// light object of the gSpawnObjectFromTable.c:500 chain; the kind-0x59 constructor
    /// (func_8007043C) is ported on the shipped impact record column 0x53 (data coverage: no
    /// player fire path spawns that column yet, and its draw handler is unported).
    /// </summary>
    [ConftFact]
    public void MachineGunChainSpawnsTheChildLightObjectAndKind59ConstructorReadsColumn53()
    {
        var (scene, weapons) = FiringScene();
        var mg = weapons.RecordOf(1)!;
        Assert.Equal(0x10, mg.Id);
        Assert.Equal(0x03, mg.HalfA.Action);
        Assert.Equal(0x4F, mg.HalfA.SecondaryColumn);
        byte[] mission = File.ReadAllBytes(Mission());

        weapons.Slots.Timers[1] = 0;
        scene.AdvanceSoloFrame(5, 1, 0x00400000, AnalogPad.Digital); // Cross fires slot 1
        var spawn = weapons.EffectSpawns.FirstOrDefault(e => e.Column == 0x4F);
        Assert.NotNull(spawn);
        Assert.Equal(0x57, spawn!.Kind);
        Assert.NotNull(spawn.RibbonEmitter); // the MG ribbon is unchanged

        // The child chain reaches column 0x4E (kind 0x5D): pool 5, size 80, rgb 0x60/0x60/0x60,
        // kind word 0x2E, so the request kind is 0x6E and the extent 80 << 1 << 4.
        var child = EnemySpawnTable.ResolveRecord(mission, 1, 0x4E)!;
        Assert.Equal(0x5D, child.Kind);
        Assert.Contains(weapons.LightObjectNodes, n =>
            n.X == spawn.X && n.Y == spawn.Y && n.Z == spawn.Z
            && n.Red == 0x60 && n.Green == 0x60 && n.Blue == 0x60
            && n.Kind == 0x6E && n.Radius == 160 << 4);
        // The emitter's own particle lights are a separate list and are untouched.
        Assert.NotEmpty(weapons.ParticleLights);

        // func_8007043C on the shipped MG impact record (row 1 column 0x53, kind 0x59).
        var impact = EnemySpawnTable.ResolveRecord(mission, 1, 0x53)!;
        Assert.Equal(0x59, impact.Kind);
        Assert.Equal(0x54, impact.ChildColumn);
        var actor = new Kind59GlowActor(impact);
        Assert.Equal(0, actor.Unk12);                                     // src +0x34
        Assert.Equal((614, 1638, 407), actor.Durations);                  // src +0x38/3A/3C
        Assert.Equal(new byte[] { 255, 111, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, actor.ColourRanges);
        Assert.Equal(0, actor.Unk8C);                                     // src +0x56
        Assert.Equal(8, actor.Unk8E);                                     // src +0x36
        Assert.Equal(4, actor.Unk8F);                                     // src +0x52
        Assert.Equal(0, actor.Unk90);                                     // src +0x54
        Assert.Equal(0, actor.Unk9A);                                     // src +0x50
    }

    private const BindingFlags SceneMembers = BindingFlags.Instance | BindingFlags.NonPublic;

    private static IList DrawQueue(LevelScene scene) =>
        (IList)typeof(LevelScene).GetField("_drawQueue", SceneMembers)!.GetValue(scene)!;
}
