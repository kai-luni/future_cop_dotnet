using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The shipped M1A1 player and a shipped type-8 prop in the scene's region sweep. Retail seeds +0x1A of
/// both from their records (gInitPlayerUnit.c:172, gInitEntityBase.c:130-131) and sends message 11 to
/// both sides after a part hit (gTestEntityPairCollision.c:91-100). The type-8 handler forwards it to the
/// base damage (gHandleLinkedPropEntity.c:150-153), the player to gHandlePlayerHitMessage. The player is
/// moved to the prop: this shows reachability, not how often play gets there.
/// </summary>
public sealed class PairMessageRealPropRegressionTests
{
    [RetailFact]
    public void M1A1PlayerContactDamagesTheRealType8PropOncePerFrame()
    {
        var scene = new LevelScene(Path.Combine(LevelTerrainTests.FindDisc()!, "CW/M1A1.MIS"))
        {
            EnableCsacSpawner = true,
        };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var player = scene.PlayerUnit!;
        var body = scene.Walker!;
        var prop = scene.Entities!.Units.OfType<CactLinkedPropEntity>().First(e =>
            e.DispatchType == 8 && (e.Flags & LiveEntity.IgnoreHitsFlag) == 0 && e.Health > 50
            && (e.Flags & 0x40) != 0 && e.Word1A == 1);
        var position = prop.PairCoord!.Value;
        Assert.Equal(5, player.Word1A);
        short before = prop.Health;

        // The witness runs right before each callback, so the two health words show what earlier
        // callbacks of the same frame did, and nothing delivered outside this sweep can pass for it.
        var log = new List<(LiveEntity Receiver, LiveEntity Partner, uint Mask, short PropHealth)>();
        scene.WalkerWorld!.Candidates.HitTrace = (receiver, partner, mask) =>
        {
            if (receiver == prop || partner == prop) log.Add((receiver, partner, mask, prop.Health));
        };

        for (int frame = 1; frame <= 3; frame++)
        {
            log.Clear();
            (body.X, body.Y, body.Z) = (position.X + 0x800, position.Y, position.Z);
            (player.WorldX, player.WorldY, player.WorldZ) = (body.X, body.Y, body.Z);
            short start = prop.Health;

            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

            // The player and his companion each hit the prop once, the player first: the cell list runs
            // newest first and the companion was appended before him (gInitPlayerUnit.c:205).
            Assert.Equal(4, log.Count);
            var parts = new LiveEntity[] { player, player.ChildDC! };
            for (int i = 0; i < parts.Length; i++)
            {
                var toProp = Assert.Single(log.Where(h => h.Receiver == prop && h.Partner == parts[i]));
                var toPart = Assert.Single(log.Where(h => h.Receiver == parts[i] && h.Partner == prop));
                Assert.NotEqual(0u, toProp.Mask);
                Assert.Equal((toProp.Mask << 16) | (toProp.Mask >> 16), toPart.Mask);
                Assert.Equal(start - 5 * i, toProp.PropHealth);
            }
            Assert.Equal(start - 10, prop.Health);
            Assert.Equal(before - 10 * frame, prop.Health);
        }
    }
}
