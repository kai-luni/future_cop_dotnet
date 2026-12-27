using FutureCop.Game;
using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Asset-free unit tests of the hit camera shake (todo 89) and the player one-shot producers
/// (todo 92): the func_80057358 clamp of <see cref="ChaseCameraState.AddShake"/>, the
/// gUpdateChaseCamera decay and jitter (800569EC.c:516-540), and the clamped shake word plus the
/// death cue gApplyPlayerHealthDamage / gRetirePlayerUnit hand to the hooks.
/// </summary>
public class ChaseCameraShakeUnitTests
{
    [Fact]
    public void AddShakeClampsTheAmountLikeFunc80057358()
    {
        var cam = new ChaseCameraState();
        cam.AddShake(0x200);                        // gApplyPlayerHealthDamage caps max at 0x200
        Assert.Equal(0x80, cam.Shake);              // amount / 4
        cam.AddShake(0x200);                        // charge still below 0x100: added again
        Assert.Equal(0x100, cam.Shake);
        cam.AddShake(0x200);                        // charge >= 0x100 now: the gate holds
        Assert.Equal(0x100, cam.Shake);

        var capped = new ChaseCameraState();
        capped.AddShake(0x400);                     // amount / 4 = 0x100 -> capped at 0xFF
        Assert.Equal(0xFF, capped.Shake);
    }

    [Fact]
    public void DecayShakeDropsByTheElapsedAndClampsAtZero()
    {
        var cam = new ChaseCameraState();
        cam.AddShake(0x200);
        Assert.Equal(0x80, cam.Shake);
        cam.DecayShake(8);                          // one locomotion substep (RetailClock.LocomotionTicks)
        Assert.Equal(0x78, cam.Shake);
        cam.DecayShake(0x78);
        Assert.Equal(0, cam.Shake);
        cam.DecayShake(100);                        // already zero: stays zero
        Assert.Equal(0, cam.Shake);
    }

    [Fact]
    public void ResetClearsTheShakeCharge()
    {
        var cam = new ChaseCameraState();
        cam.AddShake(0x200);
        Assert.True(cam.Shake > 0);
        cam.Reset();
        Assert.Equal(0, cam.Shake);
    }

    [Fact]
    public void ShakeJitterIsZeroWithoutChargeAndMaskBoundedWithIt()
    {
        var cam = new ChaseCameraState();
        Assert.Equal((0, 0), cam.ShakeJitter());

        cam.AddShake(0x200);                        // charge 0x80 -> mask 0x80
        var (a, b) = cam.ShakeJitter();
        Assert.InRange(a, -0x40, 0x3F);             // (rand & (mask-1)) - mask/2
        Assert.InRange(b, -0x40, 0x3F);
    }

    /// <summary>
    /// The jitter takes both values from the stream it was handed (<c>func_80019668</c>): <c>axis64</c>
    /// first, then <c>axis58</c> (<c>gUpdateChaseCamera.c:525,531</c>), so the shared stream - not a
    /// generator of the camera's own - decides them, and a second camera on it continues the sequence.
    /// </summary>
    [Fact]
    public void ShakeJitterDrawsTheNextTwoValuesOfTheSharedStreamInCOrder()
    {
        var stream = new RetailRandom();
        var reference = new RetailRandom();
        var cam = new ChaseCameraState { Random = stream };
        Assert.Same(stream, cam.Random);

        Assert.Equal((0, 0), cam.ShakeJitter());            // zero charge: no draw at all
        Assert.Equal(reference.Next(), stream.Next());      // the stream did not move

        cam.AddShake(0x200);                                // charge 0x80 -> mask 0x80
        const int mask = 0x80;
        int r1 = reference.Next();
        int r2 = reference.Next();
        Assert.Equal(((r1 & (mask - 1)) - mask / 2, (r2 & (mask - 1)) - mask / 2), cam.ShakeJitter());
        Assert.Equal(reference.Next(), stream.Next());      // exactly two draws

        var twin = new ChaseCameraState { Random = stream };
        twin.AddShake(0x200);
        int r3 = reference.Next();
        int r4 = reference.Next();
        Assert.Equal(((r3 & (mask - 1)) - mask / 2, (r4 & (mask - 1)) - mask / 2), twin.ShakeJitter());
    }

    [Fact]
    public void PlayerUnitShakeHookReceivesTheClampedMaximum()
    {
        int? received = null;
        var unit = new PlayerUnit(12, 0, 0, 0, 1000,
            new PlayerUnitHooks { Shake = (_, amount) => received = amount });
        unit.ApplyHit(1000, 0x8001);                // value = (1000*5)<<10 / 1000 = 0x1400
        Assert.Equal(0x200, received);              // gApplyPlayerHealthDamage:116-124 caps at 0x200
        Assert.Equal(0, unit.Health);
    }

    [Fact]
    public void PlayerUnitShakeHookReceivesTheValueBelowTheCap()
    {
        int? received = null;
        var unit = new PlayerUnit(12, 0, 0, 0, 1000,
            new PlayerUnitHooks { Shake = (_, amount) => received = amount });
        unit.ApplyHit(50, 0x8001);                  // value = (50*5)<<10 / 1000 = 256
        Assert.Equal(256, received);
    }

    [Fact]
    public void RetireEmitsTheDeathCue041OnEachOrdinaryDeath()
    {
        int? sound = null;
        var unit = new PlayerUnit(12, 0, 0, 0, 1000,
            new PlayerUnitHooks { Sound = (_, id) => sound = id });
        Assert.Equal(1, unit.Retire());
        Assert.Equal(PlayerUnit.DeathSound, sound);
        Assert.Equal(0x41, sound);                  // gRetirePlayerUnit.c:100

        sound = null;
        unit.Respawn();
        Assert.Equal(1, unit.Retire());             // gRetirePlayerUnit.c:93-105: byte DE is still clear
        Assert.Equal(PlayerUnit.DeathSound, sound);
    }
}
