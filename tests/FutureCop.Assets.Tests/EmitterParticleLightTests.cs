using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>Retail CONFT machine-gun emitter particle light lifecycle for todo 115.</summary>
public sealed class EmitterParticleLightTests
{
    private static string Mission() => LevelSceneRetirementTests.FindMission()
        ?? throw new InvalidOperationException("Retail disc not found.");

    [ConftFact]
    public void PlayerMachineGunEmitterSpawnsAndExpiresParticleLightOnRetailTick()
    {
        string mission = Mission();
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(mission), 1, 0x4F)!;
        var emitterParams = Assert.IsType<EmitterEffectParams>(EmitterEffectParams.FromRecord(record));
        Assert.Equal(38, emitterParams.Size);
        Assert.Equal((128, 32, 0), emitterParams.Frames[0]);

        var scene = new LevelScene(mission);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        var mg = weapons.RecordOf(1)!;
        Assert.Equal(0x4F, mg.HalfA.SecondaryColumn);
        weapons.Slots.Timers[1] = 0;

        // Fire one machine-gun round: SpawnEffect creates the 0x57 emitter and its initial particle light.
        scene.AdvanceSoloFrame(5, 1, 0x00400000, AnalogPad.Digital);
        var spawn = Assert.Single(weapons.EffectSpawns, e => e.Column == 0x4F && e.Kind == 0x57);
        var light = Assert.Single(weapons.ParticleLights);
        Assert.Equal(spawn.X, light.X);
        Assert.Equal(spawn.Y, light.Y);
        Assert.Equal(spawn.Z, light.Z);
        Assert.Equal(emitterParams.Frames[0].R, light.Red);
        Assert.Equal(emitterParams.Frames[0].G, light.Green);
        Assert.Equal(emitterParams.Frames[0].B, light.Blue);
        Assert.Equal(emitterParams.Size << 5, light.Radius);
        Assert.Equal(ParticleLight.BillboardKind, light.Kind);
        Assert.Equal(-1, light.Lifetime);

        // Frame 1 (5 ticks = RetailClock.TicksPerFrame): particle light fades by -10 red and grows in radius.
        scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        Assert.Equal(118, light.Red);
        Assert.Equal(32, light.Green);
        Assert.Equal(0, light.Blue);
        Assert.True(light.Radius > (emitterParams.Size << 5));

        // While the anchor shot is live, the emitter stays active; on the exact frame the shot
        // expires, AdvanceRibbonEmitters sees ownerRetired = true with 0x4F's 0x4000 flag,
        // retires the emitter (gInitEmitterParticle.c:383-387), and releases all particle lights.
        int frames = 1;
        while (weapons.Shots.Count > 0)
        {
            Assert.NotEmpty(weapons.ParticleLights);
            scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
            frames++;
            Assert.True(frames < 60, "MG shot did not expire within 60 frames.");
        }
        Assert.Empty(weapons.ParticleLights);
        Assert.DoesNotContain(weapons.EffectSpawns, e => e.Column == 0x4F);
    }

    [ConftFact]
    public void SingleParticleLightFadesAndExpiresAtExactRetailRampTick()
    {
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 1, 0x4F)!;
        // Keep 0x4F's exact colour/size/times/flags, with Limit > Radius*duration>>12 so only the
        // initial particle spawns and runs its full 3-stage retail colour ramp to expiry.
        byte[] singleParticle = (byte[])record.Payload.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(singleParticle.AsSpan(0x48), 1000);
        var emitterParams = Assert.IsType<EmitterEffectParams>(EmitterEffectParams.FromRecord(record with { Payload = singleParticle }));
        var lights = new List<ParticleLight>();
        var emitter = new WeaponRibbonEmitter(emitterParams, (0, 0, 0), Gte.Mat.Identity(0, 0, 0), () => 0u, lights);
        var light = Assert.Single(lights);

        // Retail 0x4F colour ramp at 5 ticks/frame (RetailClock.TicksPerFrame):
        // 10 frames (50 ticks) from R=128 to R=32 (-10/frame), stage 1 at frame 11 (55 ticks),
        // then stage 2 -> stage 3 expires on frame 12 (60 ticks).
        for (int frame = 1; frame <= 11; frame++)
        {
            emitter.Advance(RetailClock.TicksPerFrame, (0, 0, 0), ownerRetired: false, ground: null);
            Assert.Single(lights);
        }
        Assert.Equal(0, light.Red);
        Assert.Equal(0, light.Green);
        Assert.Equal(0, light.Blue);

        emitter.Advance(RetailClock.TicksPerFrame, (0, 0, 0), ownerRetired: false, ground: null);
        Assert.Empty(lights);
    }

    [ConftFact]
    public void ProductionMachineGunFireDrainsAllParticleLightsWhenShotAndEmitterExpire()
    {
        var scene = new LevelScene(Mission());
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        weapons.Slots.Timers[1] = 0;

        scene.AdvanceSoloFrame(5, 1, 0x00400000, AnalogPad.Digital);
        Assert.Single(weapons.ParticleLights);

        for (int frame = 0; frame < 60 && weapons.ParticleLights.Count > 0; frame++)
            scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);

        Assert.Empty(weapons.ParticleLights);
        Assert.DoesNotContain(weapons.EffectSpawns, e => e.Column == 0x4F);
    }

    [ConftFact]
    public void ParticleLightRespectsBit1GateAndPoolCapacity()
    {
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 1, 0x4F)!;
        byte[] unflagged = (byte[])record.Payload.Clone();
        unflagged[0x56] = (byte)(unflagged[0x56] & ~2);
        var noLightParams = Assert.IsType<EmitterEffectParams>(EmitterEffectParams.FromRecord(record with { Payload = unflagged }));
        var lights = new List<ParticleLight>();
        _ = new WeaponRibbonEmitter(noLightParams, (0, 0, 0), Gte.Mat.Identity(0, 0, 0), () => 0u, lights);
        Assert.Empty(lights);

        var flaggedParams = Assert.IsType<EmitterEffectParams>(EmitterEffectParams.FromRecord(record));
        for (int i = 0; i < ParticleLight.MaxLiveLights; i++)
            lights.Add(new ParticleLight());
        _ = new WeaponRibbonEmitter(flaggedParams, (0, 0, 0), Gte.Mat.Identity(0, 0, 0), () => 0u, lights);
        Assert.Equal(ParticleLight.MaxLiveLights, lights.Count);
    }
}
