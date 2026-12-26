using System.Buffers.Binary;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;
using Xunit.Abstractions;

namespace FutureCop.Assets.Tests;

/// <summary>Round-zero CONFT through the solo menu, player weapon, and scene frame path.</summary>
public sealed class SkyCaptainPaHealthRearmTests
{
    private readonly ITestOutputHelper _output;

    public SkyCaptainPaHealthRearmTests(ITestOutputHelper output) => _output = output;

    [ConftFact]
    public void SoloConftPrimaryHitAndCorpseCountdown()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 2);
        var scene = flow.Level!;
        Assert.Equal(1, flow.FrontEnd.Session.Players);
        Assert.Null(scene.SecondPlayer);
        Assert.Equal("CONFT.MIS", Path.GetFileName(scene.MissionPath));
        Assert.Equal(0, scene.SessionRoundWord);
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        var captain = Assert.IsType<SkyCaptainTarget>(sky.Target);
        var body = drone.Body;
        Assert.Equal(0, sky.Difficulty);
        Assert.Equal(287, sky.Record!.Id);
        Assert.Equal(0x18AA98, sky.Record.HeaderOffset);
        Assert.Equal(0x18AB28, sky.Record.ChunkOffset);
        byte[] file = File.ReadAllBytes(scene.MissionPath);
        Assert.Equal(1000, BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(0x18AB48)));
        Assert.Equal(1000, sky.Record.Health);
        // gInitEntityBase.c:130,134; gInitStrategicDrone.c:184-187:
        // 1000 - ((7 - 0) >> 1) * (1000 >> 2) = 250.
        Assert.Equal(250, body.F1E);
        Assert.Equal(250, body.F1C);
        Assert.Equal(250, captain.MaxHealth);
        Assert.Equal(250, captain.Health);

        var weapons = scene.Weapons!;
        var def = weapons.RecordOf(WeaponSlots.PrimarySlot)!.HalfA;
        Assert.Equal(0x0A, def.Action);
        Assert.Equal(0, def.Half);
        Assert.Equal(63, def.SectionId);
        Assert.Equal(0x17B9E0, def.RecordOffset);
        Assert.Equal(1, def.ObjWord00);
        Assert.Equal(0, def.DamageWord); // no radial-contact branch (gBeamPartUpdate.c:352-370)
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(0x17B9F0)));
        _output.WriteLine($"CONFT record 287: header=0x{sky.Record.HeaderOffset:X}, chunk=0x{sky.Record.ChunkOffset:X}, raw={sky.Record.Health}, difficulty={sky.Difficulty}, spawn={body.F1E}/{body.F1C}; primary: section={def.SectionId}, record=0x{def.RecordOffset:X}, damage={def.ObjWord00}");

        void Frame() => scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        for (int i = 0; i < 166; i++) Frame();
        Assert.True(Octagonal(body.Pos, drone.Ai.Pos) > 0x4000);
        var (gx, gz) = captain.GroundPosition;
        var walker = scene.Walker!;
        int x = gx - 0x6000;
        int lane = MechGround.Probe(scene.Map, new Vec3(x, captain.PairCoord!.Value.Y, gz)).Height;
        walker.X = x; walker.Y = lane; walker.Z = gz;
        walker.Angle = 0x400; walker.AxisX = 0x10000;
        walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        Frame();
        Assert.NotNull(scene.HudLockedTarget);
        int firstHealth = captain.Health;
        Assert.Equal(250, firstHealth);
        scene.HeldPadWord = WeaponInput.PrimaryMask;
        Frame();
        var hitBeam = Assert.Single(weapons.Beams.Where(b => ReferenceEquals(b.LockedTarget, captain) && !b.ClippedToGround));
        Assert.Equal(1, hitBeam.Definition.ObjWord00);
        scene.HeldPadWord = 0;
        Frame();
        // gBeamPartUpdate.c:380-385 and gApplyEntityBaseDamage.c:87-103.
        Assert.Equal(249, captain.Health);
        Assert.Equal(249, body.F1C);

        scene.HeldPadWord = WeaponInput.PrimaryMask;
        int shots = 0;
        for (int i = 0; i < 5000 && captain.Health >= 0; i++)
        {
            // Keep the real walker aimed at the patrol, never inject a hit or lock.
            (gx, gz) = captain.GroundPosition;
            x = gx - 0x6000;
            lane = MechGround.Probe(scene.Map, new Vec3(x, captain.PairCoord!.Value.Y, gz)).Height;
            walker.X = x; walker.Y = lane; walker.Z = gz;
            walker.Angle = 0x400; walker.AxisX = 0x10000;
            walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
            Frame();
            shots++;
        }
        scene.HeldPadWord = 0;
        Assert.True(captain.Health < 0, $"not killed after {shots} frames; health {captain.Health}");
        int tumble = 0;
        while (tumble < 600 && body.FA != 5) { Frame(); tumble++; }
        _output.WriteLine($"after held fire: frames={shots}, impact after={tumble}, corpse state={body.FA}, timer={(short)body.F100}, health={captain.Health}");
        Assert.Equal(5, body.FA);
        Assert.Equal(-1, captain.Health);
        Assert.False(sky.Visible);
        // gUpdateHoverEnemy.c:252-255 and gHandleStrategicDroneMessage.c:148-161.
        Assert.Equal(2095, (short)body.F100);
        for (int i = 0; i < 418; i++)
        {
            Frame();
            Assert.Equal(5, body.FA);
        }
        Assert.Equal(5, (short)body.F100);
        Frame();
        Assert.Equal(1, body.FA);
        Assert.Equal(250, captain.Health);
        Assert.Equal(250, body.F1C);
        Assert.True(sky.Visible);
        _output.WriteLine($"rearmed after 419 solo frames: state={body.FA}, health={captain.Health}, visible={sky.Visible}, sessionE0={sky.SessionE0}");
        Assert.Equal(9, sky.SessionE0);
        Assert.Equal((body.D0X, body.D4Y, body.D8Z), (body.Pos[0], body.Pos[1], body.Pos[2]));
        var home = (body.Pos[0], body.Pos[1], body.Pos[2]);
        int flyFrames = 0;
        while (flyFrames < 600 && home == (body.Pos[0], body.Pos[1], body.Pos[2])) { Frame(); flyFrames++; }
        Assert.NotEqual(home, (body.Pos[0], body.Pos[1], body.Pos[2]));
        Assert.True(sky.Visible);
        Assert.True(captain.Health > 0);
    }

    private static int Octagonal(int[] a, int[] b)
    {
        int x = Math.Abs(a[0] - b[0]), z = Math.Abs(a[2] - b[2]);
        return x + z - Math.Min(x, z) / 2;
    }
}
