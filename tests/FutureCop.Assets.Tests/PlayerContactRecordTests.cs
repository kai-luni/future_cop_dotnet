using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public class PlayerContactRecordTests
{
    [RetailFact]
    public void BothSpawnedPlayersExposeTheirRetailContactFlags()
    {
        // gInitEntityBase.c:133-137 then gInitPlayerUnit.c:204-207; M2C preserves
        // source bit 0x80000, while the player's forced mask removes source bit 0x40.
        foreach (var (mission, expected) in new[]
        {
            ("CW/M2C.MIS", 0x40880308u),
            ("CW/LAX1.MIS", 0x40800308u),
        })
        {
            var scene = new LevelScene(Path.Combine(LevelTerrainTests.FindDisc()!, mission));
            scene.EnableMechMovement();
            scene.EnableSecondPlayer();
            Assert.Equal(expected, scene.PlayerUnit!.Flags);
            Assert.Equal(expected, scene.SecondPlayerUnit!.Flags);
        }
    }

    [RetailFact]
    public void BothSpawnedPlayersExposeTheirRecordContactDamage()
    {
        // gInitEntityBase.c:131 copies src+0x1A; these two shipped missions carry 1 and 5.
        var disc = LevelTerrainTests.FindDisc()!;
        foreach (var (mission, expected) in new[] { ("M2C.MIS", 1), ("LAX1.MIS", 5) })
        {
            string path = Path.Combine(disc, "CW", mission);
            var records = MissionEntities.Load(new MisFile(path));
            var scene = new LevelScene(path);
            scene.EnableMechMovement();
            scene.EnableSecondPlayer();

            foreach (var (actor, unit, body) in new[]
            {
                (scene.Actor, scene.PlayerUnit!, scene.Walker!),
                (scene.SecondActor!, scene.SecondPlayerUnit!, scene.SecondPlayer!),
            })
            {
                var record = Assert.Single(records, r => r.Type == 1 && r.Id == actor.Id);
                Assert.Equal(expected, record.U16(0x1A));
                Assert.Equal(expected, unit.Word1A);
                Assert.Equal(expected, scene.WalkerWorld!.EntityWords!(body).Word1A);
            }
        }
    }
}
