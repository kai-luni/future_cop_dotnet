using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class PlayerLockAndWeaponActionTests
{
    private static MenuFlow StartMission()
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        string disc = Path.GetDirectoryName(Path.GetDirectoryName(mission))!;
        var flow = new MenuFlow(Path.Combine(disc, "CW", "FE.MIS"), SceneKind.Level,
            TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        foreach (uint key in new uint[] { 116, 116, 36, 36, 36, 36, 36 })
            flow.HandleKey(key);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        var walker = flow.Level!.Walker!;
        walker.Angle = 0;
        walker.AxisX = 0;
        walker.AxisZ = 0x10000;
        return flow;
    }

    private static void Frame(LevelScene level, uint pad = 0) =>
        level.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, pad, AnalogPad.Digital);

    [ConftTheory]
    [InlineData(0x05, 0x0D)]
    [InlineData(0x12, 0x11)]
    [InlineData(0x22, 0x05)]
    [InlineData(0x23, 0x0F)]
    [InlineData(0x24, 0x09)]
    public void ShippedActionConsumesAmmoAndDispatches(int id, int action)
    {
        var scene = StartMission().Level!;
        var weapons = scene.Weapons!;
        weapons.Equip(new byte[] { (byte)id, 1, 0 });
        int before = weapons.Slots.CounterOf(0, out bool reserve);
        Assert.Equal(action, weapons.RecordOf(0)!.Half(reserve).Action);
        Frame(scene, WeaponInput.PrimaryMask);
        Assert.Equal(before - 1, weapons.Slots.CounterOf(0, out _));
        Assert.Equal(weapons.RecordOf(0)!.Half(reserve).SoundId,
            Assert.Single(weapons.DrainSoundEvents()).SoundId);
        if (action is 5 or 9)
        {
            var shot = Assert.Single(weapons.Shots);
            Assert.Equal(action, shot.Definition.Action);
            if (action == 5) Assert.Equal(new[] { 0, 0, 0x10000 }, shot.Direction);
            else
            {
                var (x, y, z) = shot.Muzzle;
                var half = shot.Definition;
                var expected = LobMotion.Solve(half.SpeedWord << 4, new[] { x, y, z },
                    new[] { x, y, z + 0x10000 }, half.ArcWord << 4);
                MechMath.Normalize(expected);
                Assert.Equal(expected, shot.Direction);
            }

            var spawn = shot.Position.ToArray();
            scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
            Assert.NotEqual(spawn, shot.Position); // Kind 15 integrates gravity even from zero velocity.

        }
        else
        {
            Assert.Empty(weapons.Shots);
            if (action == 0x0F)
            {
                var cellEvent = Assert.Single(weapons.EffectSpawns);
                Assert.Equal((0xAA, 0x5C, 300), (cellEvent.Column, cellEvent.Kind, cellEvent.ParamWord));
            }
            else if (action == 0x0D)
            {
                Assert.True(weapons.DomeActive);
                scene.AdvanceSoloFrame(61, 0, WeaponInput.PrimaryMask, AnalogPad.Digital);
                Assert.False(weapons.DomeActive);
            }
            else if (action == 0x11)
            {
                var attachment = Assert.Single(weapons.EffectSpawns);
                Assert.Equal((0x64, 0x59, 0x96), (attachment.Column, attachment.Kind, attachment.LifetimeTicks));
            }
        }
    }

    [ConftFact]
    public void LiveLockSlewsBothArmsAndFeedsMenuHud()
    {
        var flow = StartMission();
        var scene = flow.Level!;
        var walker = scene.Walker!;
        var neutral = scene.Parts[1].Matrix.W.ToArray();
        // Keep the test independent of the level's build order: place an opposing live entity
        // inside the acquisition cone but above and near the edge of the arm's aim arc.
        var target = new CaptureObjective(0x7000, walker.X + 13000, walker.Y + 80000,
            walker.Z + 64000, 1, 2, 0, 0, 0, 0, 0, team: 0x7F, flags: 0, health: 500);
        scene.Entities!.Spawn(target);
        Frame(scene);
        Assert.Equal((target.X, target.Y, target.Z), scene.HudLockedTarget);
        Assert.Equal(ScriptRender.Rotation(24, -24, 0).W, scene.Parts[1].Matrix.W);

        for (int i = 0; i < 16; i++) Frame(scene);
        Assert.Equal(ScriptRender.Rotation(128, -400, 0).W, scene.Parts[1].Matrix.W);

        scene.Weapons!.Equip(WeaponSlots.DefaultSlotIds);
        Frame(scene, WeaponInput.PrimaryMask | WeaponInput.SecondaryMask);
        var beam = Assert.Single(scene.Weapons.Beams);
        var shot = Assert.Single(scene.Weapons.Shots);
        Assert.Equal(Muzzle(beam.ArmSide), (beam.X, beam.Y, beam.Z));
        Assert.Equal(Muzzle(scene.Weapons.MuzzleSide), shot.Muzzle);

        scene.Render(flow.Camera);
        Assert.NotNull(flow.BuildHud().RadarFrame!.TargetLock);
        var recorder = new HudRadarDrawVectorTests.Recorder();
        HudDraw.Draw(recorder, flow.BuildHud(), scene.ScoreSession(flow.Session), scene.HudGlobals(flow.Globals));
        Assert.Contains(recorder.Packets, packet => packet.Split(' ')[1].Equals("66808080", StringComparison.Ordinal));

        LiveEntity.RetireBase(target, scene.Entities, true, false);
        Frame(scene);
        Assert.Null(scene.HudLockedTarget);
        Assert.Equal(ScriptRender.Rotation(104, -376, 0).W, scene.Parts[1].Matrix.W);
        for (int i = 0; i < 16; i++) Frame(scene);
        Assert.Equal(neutral, scene.Parts[1].Matrix.W);

        (int X, int Y, int Z) Muzzle(int armSide)
        {
            var arm = scene.Parts[armSide + 2];
            var point = PlayerAssembly.Point(arm.Model, arm.Frame, 0, arm.Matrix);
            return (walker.X + point.X, walker.Y + point.Y, walker.Z + point.Z);
        }
    }

    [ConftFact]
    public void R1CyclesBeforeSlotInputButAfterThisFramesPose()
    {
        var scene = StartMission().Level!;
        var walker = scene.Walker!;
        var first = Target(-8000, 50000, 0x7000);
        var second = Target(13000, 64000, 0x7001);
        Frame(scene);
        Assert.Equal((first.X, first.Y, first.Z), scene.HudLockedTarget);
        Assert.Equal(ScriptRender.Rotation(-24, -24, 0).W, scene.Parts[1].Matrix.W);

        Frame(scene, WeaponInput.FireMask);
        Assert.Equal((second.X, second.Y, second.Z), scene.HudLockedTarget);
        Assert.Equal(ScriptRender.Rotation(-48, -48, 0).W, scene.Parts[1].Matrix.W);
        Frame(scene, WeaponInput.FireMask);
        Assert.Equal((second.X, second.Y, second.Z), scene.HudLockedTarget);
        Assert.Equal(ScriptRender.Rotation(-24, -72, 0).W, scene.Parts[1].Matrix.W);

        CaptureObjective Target(int dx, int dz, int id)
        {
            var target = new CaptureObjective(id, walker.X + dx, walker.Y + 60000,
                walker.Z + dz, 1, 2, 0, 0, 0, 0, 0, team: 0x7F, flags: 0, health: 500);
            scene.Entities!.Spawn(target);
            return target;
        }
    }
}
