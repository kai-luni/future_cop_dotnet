using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class PlayerProjectileContactTests
{
    // gSpawnDirectShot.c:101 and gProjectileInit.c:209 copy def+0x0C to the shot's +0x1A;
    // gHandlePlayerHitMessage.c:83-94 applies that amount to the contacted player.
    [ConftTheory]
    [InlineData(false, 0x03, false)]
    [InlineData(false, 0x12, true)]
    [InlineData(true, 0x03, false)]
    [InlineData(true, 0x12, true)]
    public void DefaultRocketContactsOpposingPlayerThroughSplitFrame(bool secondFires, int action, bool reserveHalf)
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        var scene = flow.Level!;
        Assert.Equal(2, flow.FrontEnd.Session.Players);
        var first = scene.Walker!;
        var second = scene.SecondPlayer!;
        int distance = 0x14000;
        int x = first.X + (int)(((long)first.AxisX * distance) >> 16);
        int z = first.Z + (int)(((long)first.AxisZ * distance) >> 16);
        (second.X, second.Y, second.Z) = (x, MechGround.Probe(scene.Map, new Vec3(x, first.Y, z)).Height, z);
        second.Angle = (ushort)((first.Angle + 0x800) & 0xFFF);
        (second.AxisX, second.AxisY, second.AxisZ) = (-first.AxisX, first.AxisY, -first.AxisZ);
        void Frame(uint firstPad = 0, uint secondPad = 0) => scene.AdvanceSplitFrame(
            RetailClock.TicksPerFrame, 1, firstPad, AnalogPad.Digital, secondPad, AnalogPad.Digital);
        Frame();
        var target = secondFires ? scene.PlayerUnit! : scene.SecondPlayerUnit!;
        var weapons = secondFires ? scene.SecondWeapons! : scene.Weapons!;
        Assert.Same(target, weapons.LockedEntity!.Invoke());
        Assert.Equal(0x10, weapons.Slots.SlotIds[1]);
        short targetHealth = target.Health;
        if (reserveHalf) weapons.Slots.Reserve[1] = 7;
        Frame(secondFires ? 0 : WeaponInput.SecondaryMask, secondFires ? WeaponInput.SecondaryMask : 0);
        var shot = Assert.Single(weapons.Shots);
        Assert.Equal(action, shot.Definition.Action);
        Assert.Equal(25, shot.Definition.ObjWord00);
        Assert.Same(target, shot.PursuitEntity);
        for (int frame = 0; frame < 100 && weapons.Shots.Contains(shot); frame++) Frame();
        Assert.DoesNotContain(shot, weapons.Shots);
        Assert.Equal(targetHealth - 25, target.Health);
    }

    [ConftFact]
    public void ActionTwoLeadsTheMovingSpawnedRival()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3, beforeStart: frontEnd =>
        {
            // gInitSelectionIndices.c:77-79 and gFinalizeMissionLoadout.c:82-88: CONFT's
            // heavy-weapon row 3 is selectable and supplies id 0x13 to P1's loadout.
            Assert.InRange(3, frontEnd.LoadoutTable[1].Min, frontEnd.LoadoutTable[1].Max);
            frontEnd.LoadoutSelection[1, 0] = 3;
        });
        var scene = flow.Level!;
        Assert.Equal(2, flow.FrontEnd.Session.Players);
        Assert.Equal(0x13, flow.FrontEnd.Session.Loadout[1]);
        Assert.Equal(0x13, scene.Weapons!.Slots.SlotIds[1]);
        var first = scene.Walker!;
        var second = scene.SecondPlayer!;
        int distance = 0x14000;
        int x = first.X + (int)(((long)first.AxisX * distance) >> 16);
        int z = first.Z + (int)(((long)first.AxisZ * distance) >> 16);
        (second.X, second.Y, second.Z) = (x, MechGround.Probe(scene.Map, new Vec3(x, first.Y, z)).Height, z);
        second.Angle = (ushort)((first.Angle + 0x400) & 0xFFF);
        (second.AxisX, second.AxisY, second.AxisZ) = (first.AxisZ, 0, -first.AxisX);
        void Frame(uint firstPad, uint secondPad) => scene.AdvanceSplitFrame(
            RetailClock.TicksPerFrame, 1, firstPad, AnalogPad.Digital, secondPad, AnalogPad.Digital);
        for (int i = 0; i < 8; i++) Frame(0, 0x40000000);
        Assert.Same(scene.SecondPlayerUnit, scene.Weapons.LockedEntity!.Invoke());
        Frame(WeaponInput.SecondaryMask, 0x40000000);
        var shot = Assert.Single(scene.Weapons.Shots);
        Assert.Equal(2, shot.Definition.Action);
        // gTickOnFootPhysics.c:910-914 normalizes the real motion and stores length >> 11.
        // NLEN 250531 0 -3142 was emitted by the retail-identical C harness: length 0x3d0e0,
        // vector (0x10074, 0, -824). This is the spawned rival after the nine split frames above.
        Assert.Equal((250531, 0, -3142), (second.MotionX, second.MotionY, second.MotionZ));
        int[] cDirection = { 0x10074, 0, -824 };
        int cScale = 0x3d0e0 >> 11;
        var rivalBody = Assert.IsType<MechBody>(scene.SecondPlayerUnit!.MotionBody);
        Assert.Same(second, rivalBody);
        Assert.Equal((cDirection[0], cDirection[1], cDirection[2], cScale),
            (rivalBody.VelocityX, rivalBody.VelocityY, rivalBody.VelocityZ, rivalBody.Speed));
        var lockPoint = scene.HudLockedTarget!.Value;
        var expected = new int[3];
        LeadDirectionSolver.Solve(new[] { shot.Muzzle.X, shot.Muzzle.Y, shot.Muzzle.Z }, expected,
            shot.Definition.SpeedWord, shot.Definition.ArcWord << 4,
            new[] { lockPoint.X, lockPoint.Y, lockPoint.Z }, cDirection, cScale);
        Assert.Equal(expected, shot.Direction);
    }
}
