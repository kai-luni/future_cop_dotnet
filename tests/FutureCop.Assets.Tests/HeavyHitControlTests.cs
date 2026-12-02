using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class HeavyHitControlTests
{
    [ConftTheory]
    [InlineData(0x10, true)]
    [InlineData(0x01, false)]
    public void DirectHitMasksFireUntilTimerExpires(byte kind, bool blocked)
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        string disc = Path.GetDirectoryName(Path.GetDirectoryName(mission))!;
        var flow = new MenuFlow(Path.Combine(disc, "CW", "FE.MIS"), SceneKind.Level,
            TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        foreach (uint key in new uint[] { 116, 116, 36, 36, 36, 36, 36 }) flow.HandleKey(key);
        var scene = flow.Level!;
        var player = scene.PlayerUnit!;
        var weapons = scene.Weapons!;
        weapons.Equip(new byte[] { 0x05, 1, 0 });
        int before = weapons.Slots.CounterOf(0, out _);
        player.HandleMessage(14, scene.Entities!, new DirectHit(0, 1, kind, null));
        scene.AdvanceSoloFrame(599, 1, WeaponInput.PrimaryMask | 0x1000, AnalogPad.Digital);
        Assert.Equal(blocked ? 1 : 0, player.HitFlash31A);
        Assert.Equal(before - (blocked ? 0 : 1), weapons.Slots.CounterOf(0, out _));
        if (blocked)
        {
            scene.AdvanceSoloFrame(1, 1, WeaponInput.PrimaryMask | 0x1000, AnalogPad.Digital);
            Assert.Equal(0, player.HitFlash31A);
            Assert.Equal(before - 1, weapons.Slots.CounterOf(0, out _));
        }
    }
}
