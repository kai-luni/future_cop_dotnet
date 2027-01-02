using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

public class EnemyLobNullTargetTests
{
    [Theory]
    [InlineData(4)]
    [InlineData(20)]
    public void FiringLobWithoutTargetDoesNotInventTarget(byte type)
    {
        var world = new EnemyWorld(0, 10)
        {
            OnSpawnLobShotArgs = _ => 1,
            TransformPartVertex = (_, _) => (0, 0, 0),
            OnPlaySound = (_, _, _, _) => { },
        };
        var shooter = world.NewOwner();
        var slot = new AttackSlot { Definition = new AttackDefinition { Type = type } };
        // gFireEntityWeapon.c:264-266 passes s1 + 0x5c to gSpawnLobShot,
        // whose solver dereferences the point. It does not create a forward target.
        Assert.Throws<NullReferenceException>(() => EnemyWeaponFire.Fire(slot, shooter, null, 1, world));
        Assert.Empty(world.LobShotRequests);
    }
}
