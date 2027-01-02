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
        // The anchor shot is the 44a half of slot 1, whose load-scaled speed pair gives it a 332-tick
        // flight (def + 0x12 = 27 and def + 0x14 = 104, gScaleDefinitionSubrecordFields.c:33-36;
        // ShotFlightTests pins the same number), i.e. 67 frames of the retail clock. The budget keeps
        // the loop bounded well above that and the count pins it.
        int frames = 1;
        while (weapons.Shots.Count > 0)
        {
            Assert.NotEmpty(weapons.ParticleLights);
            scene.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
            frames++;
            Assert.True(frames < 120, "MG shot did not expire within 120 frames.");
        }
        Assert.Equal(67, frames);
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

        // The 44a anchor shot lives 67 frames now (see the test above), so the drain needs the
        // longer window before both the shot and the emitter are gone.
        for (int frame = 0; frame < 120 && weapons.ParticleLights.Count > 0; frame++)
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

    [Fact]
    public void UnlitParticleRemainsUnlitAtExactThresholdAndSpawnsLightAboveIt()
    {
        // PS1 gUpdateParticleLight.c:67-81 (leaf 800753D0): size = particle.Size << 5;
        // when particle.Light is null, a light node is lazily allocated only for size > 0x500
        // (particle.Size > 0x28), never at equality (0x28 << 5 == 0x500).
        // Synthetic kind 0x57 payload:
        // - Size = 0x1E (< 0x20, so SpawnParticleLight skips initial allocation because 0x1E << 1 < 0x40)
        // - Stage durations = { 4096, 4096, 4096 } (total = 12288) and SizeDelta = 48
        //   => SizeRate = (48 << 12) / 12288 = 16
        // - Frames = { (200, 120, 80), (40, 40, 20), (10, 10, 5) }
        //   => Slopes[0] = (-160, -80, -60), keeping the particle in Stage 0 (no age-out)
        // - Limit = 0x7FFF, Gravity = 16, Flags = 2 (bit 1 enabled; EmitterEffectParams adds 0x8000 for gravity)
        byte[] payload = new byte[0x58];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x34), 0x001E);
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x36), 48);
        payload[0x38] = 200; payload[0x39] = 120; payload[0x3A] = 80;
        payload[0x3B] = 40;  payload[0x3C] = 40;  payload[0x3D] = 20;
        payload[0x3E] = 10;  payload[0x3F] = 10;  payload[0x40] = 5;
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x42), 4096);
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x44), 4096);
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x46), 4096);
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x48), 0x7FFF);
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x52), 16);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x56), 0x0002);

        var record = new SpawnTableRecord(SpawnTableEntry.KindEmitter, 0, 0, 0, payload);
        var emitterParams = Assert.IsType<EmitterEffectParams>(EmitterEffectParams.FromRecord(record));
        var anchor = (X: 0x1234, Y: 0x2345, Z: 0x3456);
        var lights = new List<ParticleLight>();
        var emitter = new WeaponRibbonEmitter(emitterParams, anchor, Gte.Mat.Identity(0, 0, 0), () => 0x123u, lights);

        var initialParticle = Assert.Single(emitter.Particles);
        Assert.Equal((ushort)0x1E, initialParticle.Size);
        Assert.Null(initialParticle.Light);
        Assert.Empty(lights);

        // Step 1: step = 160 => shift = 2560 => scale = (16 * 2560) >> 12 = 10 => Size = 0x28 (size = 0x500).
        // Strict comparator (size > 0x500) must NOT allocate a light at exact equality.
        bool alive = emitter.Advance(160, anchor, ownerRetired: false, ground: null);
        Assert.True(alive);
        var atThreshold = Assert.Single(emitter.Particles);
        Assert.Equal((ushort)0x28, atThreshold.Size);
        Assert.Equal(0x500, atThreshold.Size << 5);
        Assert.Null(atThreshold.Light);
        Assert.Empty(lights);

        // Step 2: step = 16 => shift = 256 => scale = (16 * 256) >> 12 = 1 => Size = 0x29 (size = 0x520).
        // Crossing above 0x500 lazily allocates a single light node at the particle's current coordinates and RGB.
        alive = emitter.Advance(16, anchor, ownerRetired: false, ground: null);
        Assert.True(alive);
        var aboveThreshold = Assert.Single(emitter.Particles);
        Assert.Equal((ushort)0x29, aboveThreshold.Size);
        Assert.Equal(0x520, aboveThreshold.Size << 5);
        var light = Assert.Single(lights);
        Assert.Same(light, aboveThreshold.Light);
        Assert.Equal(0x520, light.Radius);
        Assert.Equal(aboveThreshold.X, light.X);
        Assert.Equal(aboveThreshold.Y, light.Y);
        Assert.Equal(aboveThreshold.Z, light.Z);
        Assert.Equal(aboveThreshold.R, light.Red);
        Assert.Equal(aboveThreshold.G, light.Green);
        Assert.Equal(aboveThreshold.B, light.Blue);
        Assert.Equal(0x123, light.Angle);
        Assert.Equal(ParticleLight.BillboardKind, light.Kind);
        Assert.Equal(-1, light.Lifetime);
        int createdY = light.Y;

        // Step 3: step = 16 => Size = 0x2A (size = 0x540).
        // Existing light keeps the exact same node identity and updates radius, RGB, and coordinates.
        alive = emitter.Advance(16, anchor, ownerRetired: false, ground: null);
        Assert.True(alive);
        var updated = Assert.Single(emitter.Particles);
        Assert.Equal((ushort)0x2A, updated.Size);
        Assert.Same(light, Assert.Single(lights));
        Assert.Same(light, updated.Light);
        Assert.Equal(0x540, light.Radius);
        Assert.Equal(updated.R, light.Red);
        Assert.Equal(updated.G, light.Green);
        Assert.Equal(updated.B, light.Blue);
        Assert.Equal((byte)80, light.Red);
        Assert.Equal((byte)60, light.Green);
        Assert.Equal((byte)34, light.Blue);
        Assert.Equal(updated.X, light.X);
        Assert.Equal(updated.Y, light.Y);
        Assert.Equal(updated.Z, light.Z);
        Assert.NotEqual(createdY, light.Y);
    }
}
