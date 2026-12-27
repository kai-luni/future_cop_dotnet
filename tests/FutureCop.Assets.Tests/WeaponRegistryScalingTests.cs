using System.Buffers.Binary;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 254: the five signed 16-bit words retail rescales when it caches a weapon definition.
/// gRegistryLoad (func_8006A918) copies the 0x44-byte tACT record into D_800A3340 and runs
/// gScaleRegistryObjectFields (func_8006A898) on both fire halves (gRegistryLoad.c:85-86, asm
/// 0x8006AA44-0x8006AA5C); that function calls gScaleDefinitionSubrecordFields (func_800607B8) on the
/// descriptor subrecord at half + 0x0C and then rescales the cadence pair of the half itself
/// (gScaleRegistryObjectFields.c:42-44).
/// </summary>
/// <remarks>
/// The rules are pinned twice: on synthetic 0x63 records through <see cref="WeaponCatalog.BuildRegistry"/>
/// (truncation, the zero guard of def + 0x14 and the negative cadence word) and on the shipped CONFT
/// records. Every consumer below is pinned through the production frame
/// (pad -> <see cref="LevelScene.AdvanceSoloFrame"/> -> <see cref="LevelWeapons"/>), so a raw word that
/// reaches a consumer again shows up here.
/// </remarks>
public sealed class WeaponRegistryScalingTests
{
    private const uint PrimaryPad = WeaponInput.PrimaryMask;

    /// <summary>Builds one tACT chunk of payload type 0x63 with a first half and an aRSL list.</summary>
    private static byte[] SyntheticRecord(byte id, int section, int modelId, int action, int speed = 0,
        int alt = 0, int arc = 0xC00, int reload = 0, int gap = 0, int lifetime = 0, int burst = 1)
    {
        uint tact = ChunkReader.TagValue("tACT"), arsl = ChunkReader.TagValue("aRSL");
        var data = new byte[0xF0];
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0), tact);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), 0x60);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), section);
        data[12] = WeaponCatalog.RegistryPayloadType;
        int record = 12 + 0x10;
        data[record] = id;
        int halfA = record + 0x04;
        data[halfA + 0x00] = (byte)action;
        data[halfA + 0x06] = (byte)burst;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(halfA + 0x0C), 0x0011);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(halfA + 0x0E), 0x0020);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(halfA + 0x08), (short)reload);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(halfA + 0x0A), (short)gap);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(halfA + 0x12), (short)speed);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(halfA + 0x14), (short)alt);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(halfA + 0x16), (short)arc);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(halfA + 0x18), (short)lifetime);

        int list = 0x60;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(list), arsl);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(list + 4), 0x2C);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(list + 8), section);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(list + 12), ChunkReader.TagValue("Cobj"));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(list + 16), modelId);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(list + 20), ChunkReader.TagValue("NULL"));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(list + 24), 0);
        return data;
    }

    /// <summary>The first half of a synthetic record as the registry caches it.</summary>
    private static ShotDefinition Half(int speed = 0, int alt = 0, int reload = 0, int gap = 0,
        int lifetime = 0)
    {
        var data = SyntheticRecord(0x10, 0x44, 44, 3, speed, alt, reload: reload, gap: gap,
            lifetime: lifetime);
        return WeaponCatalog.BuildRegistry(data, new[] { 44 })[0x10].HalfA;
    }

    [Theory]
    // gScaleDefinitionSubrecordFields.c:33 (asm 0x800607BC-0x800607E8): def + 0x12 = (s16)word / 300,
    // a C division that truncates toward zero. 4096 is the word every shipped 0x20/0x22/0x24 record
    // carries, 8192 the word of the 0x05/0x10 records and 10240 the word of 0x13.
    [InlineData(4096, 13)]
    [InlineData(8192, 27)]
    [InlineData(10240, 34)]
    [InlineData(-4096, -13)]
    [InlineData(299, 0)]
    [InlineData(300, 1)]
    [InlineData(32767, 109)]
    [InlineData(-32768, -109)]
    public void Def12IsTheSpeedWordDividedBy300(int fileWord, int registryWord)
    {
        Assert.Equal(registryWord, Half(speed: fileWord).SpeedWord);
        Assert.Equal(registryWord, WeaponCatalog.ScaleSpeedWord(fileWord));
    }

    [Theory]
    // gScaleDefinitionSubrecordFields.c:34-36 (asm 0x800607EC-0x80060804, the beqz skip at
    // 0x800607E4): def + 0x14 = word != 0 ? (word << 8) / 300 : 0. 122 is the 0x10 half a word, 204
    // its second half, 4096 the jitter lob's and 40 the lead shot's.
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(122, 104)]
    [InlineData(204, 174)]
    [InlineData(40, 34)]
    [InlineData(4096, 3495)]
    [InlineData(-4096, -3495)]
    [InlineData(32767, 27961)]
    [InlineData(-32768, -27962)]
    public void Def14IsTheZeroGuardedAltWord(int fileWord, int registryWord)
    {
        Assert.Equal(registryWord, Half(speed: 4096, alt: fileWord).AltSpeed);
        Assert.Equal(registryWord, WeaponCatalog.ScaleAltSpeedWord(fileWord));
    }

    [Theory]
    // gScaleRegistryObjectFields.c:43-44 (asm 0x8006A8E8/0x8006A900, the stores after the subrecord
    // call at 0x8006A8AC): def + 0x08 and def + 0x0A = (word << 12) / 218, sign-extended and
    // truncated toward zero.
    [InlineData(1, 18)]
    [InlineData(8, 150)]
    [InlineData(12, 225)]
    [InlineData(16, 300)]
    [InlineData(24, 450)]
    [InlineData(32, 601)]
    [InlineData(-2, -37)]
    [InlineData(-1, -18)]
    [InlineData(32767, 25834)]   // 615658 truncated by the s16 store of the C field
    public void Def08AndDef0AAreTheCadencePairScaledBy218(int fileWord, int registryWord)
    {
        var half = Half(reload: fileWord, gap: fileWord);
        Assert.Equal(registryWord, half.ReloadTicks);
        Assert.Equal(registryWord, half.GapTicks);
        Assert.Equal(registryWord, WeaponCatalog.ScaleTimerWord(fileWord));
    }

    [Theory]
    // gScaleDefinitionSubrecordFields.c:37 (asm 0x80060808-0x80060834): def + 0x18 = (word << 12) / 218.
    // 80 is the word the static lob 0x22 carries, 48 the one of 0x24/0x20.
    [InlineData(48, 901)]
    [InlineData(80, 1503)]
    [InlineData(16, 300)]
    [InlineData(-48, -901)]
    [InlineData(0, 0)]
    public void Def18IsTheLifetimeWordScaledBy218(int fileWord, int registryWord)
    {
        Assert.Equal(registryWord, Half(lifetime: fileWord).Lifetime);
        Assert.Equal(registryWord, WeaponCatalog.ScaleTimerWord(fileWord));
    }

    /// <summary>
    /// Every word of a synthetic record, read back through the registry cache of
    /// func_8006A918: the two limits the C stores are the scaled ones, and the words the load rule
    /// does not touch (burst byte, ammunition, damage, arc) stay the file words.
    /// </summary>
    [Fact]
    public void TheRegistryCopyDiffersFromTheFileOnlyInTheFiveScaledWords()
    {
        var data = SyntheticRecord(0x10, 0x44, 44, 3, speed: 8192, alt: 122, arc: 8192, reload: 8,
            gap: -2, lifetime: 48);
        var half = WeaponCatalog.BuildRegistry(data, new[] { 44 })[0x10].HalfA;
        Assert.Equal((27, 104, 150, -37, 901),
            (half.SpeedWord, half.AltSpeed, half.ReloadTicks, half.GapTicks, half.Lifetime));
        Assert.Equal((1, 8192, 0x11, 0x20), (half.Burst, half.ArcWord, half.ObjWord00, half.DamageWord));
        // 27 << 1: the alternate selector of gSpawnDirectShot.c:94-99 sees the scaled def + 0x14.
        Assert.Equal(54, half.StepWord);
    }

    /// <summary>
    /// The shipped CONFT words, paired file -> registry on the records the per-field regressions
    /// below fire: 0x20 (rec 0x17C2C8), 0x24 (0x17C658), 0x22 (0x17C490), 0x10 (0x17BE54), 0x13
    /// (0x17C01C) and 0x05 (0x17BD70).
    /// </summary>
    [ConftFact]
    public void ShippedRecordsCarryTheLoadScaledWords()
    {
        var file = new MisFile(LevelSceneRetirementTests.FindMission()!);
        var registry = WeaponCatalog.LoadRegistry(file);

        var mortar = registry[0x20].HalfA;          // action 4, file 32/32/4096/0
        Assert.Equal(4, mortar.Action);
        Assert.Equal((601, 601, 13, 0),
            (mortar.ReloadTicks, mortar.GapTicks, mortar.SpeedWord, mortar.AltSpeed));
        Assert.Equal((300, 300), (registry[0x20].HalfB!.ReloadTicks, registry[0x20].HalfB!.GapTicks));

        var jitter = registry[0x24].HalfA;          // action 9, file 16/0/4096/4096/48
        Assert.Equal(9, jitter.Action);
        Assert.Equal((13, 3495, 300, 901),
            (jitter.SpeedWord, jitter.AltSpeed, jitter.ReloadTicks, jitter.Lifetime));

        var lob = registry[0x22].HalfA;             // action 5, file 80 lifetime
        Assert.Equal(5, lob.Action);
        Assert.Equal((1503, 13, 300), (lob.Lifetime, lob.SpeedWord, lob.ReloadTicks));

        var rocket = registry[0x10].HalfA;          // action 3, file 8192/122/8
        Assert.Equal(3, rocket.Action);
        Assert.Equal((27, 104, 150), (rocket.SpeedWord, rocket.AltSpeed, rocket.ReloadTicks));
        var rocketB = registry[0x10].HalfB!;        // action 0x12, file 8192/204/12
        Assert.Equal((27, 174, 225), (rocketB.SpeedWord, rocketB.AltSpeed, rocketB.ReloadTicks));

        var lead = registry[0x13].HalfA;            // action 2, file 10240/40/24/-2
        Assert.Equal(2, lead.Action);
        Assert.Equal((34, 34, 450, -37),
            (lead.SpeedWord, lead.AltSpeed, lead.ReloadTicks, lead.GapTicks));
        // The negative burst credit survives the scaling: (-1 << 12) / 218 = -18.
        Assert.Equal(-18, registry[0x13].HalfB!.GapTicks);

        var dome = registry[0x05].HalfA;            // action 0x0D, file 1/1
        Assert.Equal(0x0D, dome.Action);
        Assert.Equal((18, 18), (dome.ReloadTicks, dome.GapTicks));
    }

    /// <summary>
    /// def + 0x08 through the production trigger: the mortar of slot 3 fires, the reload timer of the
    /// slot is the scaled word (func_8006BA50:205-210 adds it to +0x78) and the next shot waits for
    /// exactly that many ticks. The file word is 32, i.e. 6.4 frames.
    /// </summary>
    [ConftFact]
    public void MortarReloadTimerIsTheScaledDef08Word()
    {
        var scene = NewScene(out var weapons);
        weapons.Equip(new byte[] { 0x20, 1, 0 });
        // Isolate the reload clock from incidental enemy contact deaths. Retail's info+0x326
        // invulnerability countdown blocks health loss but does not change weapon ammo spending.
        scene.PlayerUnit!.Invulnerability326 = short.MaxValue;
        int ammo = weapons.Slots.CounterOf(0, out _);

        Frame(scene, PrimaryPad);
        Assert.Equal(ammo - 1, weapons.Slots.CounterOf(0, out _));
        Assert.Single(weapons.Shots);
        Assert.Equal(601, weapons.Slots.Timers[0]);

        // 601 ticks at five per frame: 120 frames leave a timer of one, the 121st fires. The button
        // stays held, so the trigger of func_8006BA50 fires as soon as the timer allows it.
        int frames = 0;
        while (weapons.Slots.CounterOf(0, out _) == ammo - 1 && frames < 400)
        {
            Frame(scene, PrimaryPad);
            Assert.False(scene.PlayerUnit!.Dead, $"unexpected death during cadence fixture: frame={frames} timer={weapons.Slots.Timers[0]}");
            frames++;
        }
        Assert.Equal(121, frames);
        Assert.Equal(ammo - 2, weapons.Slots.CounterOf(0, out _));
    }

    /// <summary>
    /// def + 0x0A through the production dome: arming the kind-13 record copies the scaled gap word
    /// into the block interval (gWeaponEffectUpdate.c:76, <c>e-&gt;value = extra-&gt;value</c>), which is
    /// the period of the upkeep spend (gUpdateDomeFieldEffect.c:289). The file word is 1, i.e. one
    /// spend per frame.
    /// </summary>
    [ConftFact]
    public void DomeSpendIntervalIsTheScaledDef0AWord()
    {
        var scene = NewScene(out var weapons);
        weapons.Equip(new byte[] { 0x00, 0x05, 0x10 });
        Assert.False(weapons.DomeActive);

        Frame(scene, WeaponInput.SecondaryMask);
        Assert.True(weapons.DomeActive);
        var block = Assert.Single(weapons.DomePool.Blocks, b => b is not null)!;
        Assert.Equal(18, block.Interval);
        // DomeEffectLoadoutTests drives the spends of this interval over 200 frames.
    }

    /// <summary>
    /// The direct-shot pair through the mover of the production frame: gSpawnDirectShot.c:92-99
    /// stores <c>unk48 = obj-&gt;unk06</c> (def + 0x12) and <c>unk2C = obj-&gt;unk06 &lt;&lt; 1</c> with
    /// <c>unk4A = obj-&gt;unk08</c> (def + 0x14) as the acceleration word (gProjectileInit.c:198-200),
    /// and func_80035B7C:441-446 grows unk84 by <c>(accel * delta) / 16</c> per tick up to
    /// <c>unkD4 &lt;&lt; 4</c>. File words 8192/122 would start at 16384 and accelerate by 122/16.
    /// </summary>
    [ConftFact]
    public void RocketMoverStartsWithTheScaledSpeedPair()
    {
        var scene = NewScene(out var weapons);
        weapons.Equip(new byte[] { 0x10, 1, 0 });
        Frame(scene, PrimaryPad);

        var shot = Assert.Single(weapons.Shots);
        Assert.Equal(3, shot.Definition.Action);
        Assert.Equal(54, shot.SpeedScale);      // 27 << 1, the alternate selector
        Assert.Equal(27, shot.SpeedWord);       // unkD4 = the scaled def + 0x12

        // The mover accelerates by (104 * 1) / 16 = 6 per retail tick (func_80035B7C:441-446) and the
        // level runs the retail clock (ShotSlowMotionDefault = 1), i.e. five ticks per 60 Hz frame:
        // four frames carry 20 ticks, so the scale is 54 + 20 * 6 = 174.
        for (int i = 0; i < 4; i++) Frame(scene, 0);
        Assert.Equal(174, shot.SpeedScale);
        // The clamp is unkD4 << 4 = 27 << 4 = 432, reached after (432 - 54) / 6 = 63 ticks; twelve
        // frames carry 60 ticks and leave 414, the thirteenth clamps.
        for (int i = 0; i < 9; i++) Frame(scene, 0);
        Assert.Equal(27 << 4, shot.SpeedScale);
        Assert.Contains(shot, weapons.Shots);
        for (int i = 0; i < 80; i++) Frame(scene, 0);
        Assert.DoesNotContain(shot, weapons.Shots);
    }

    /// <summary>
    /// def + 0x18 through the kind-0xF countdown (gSpawnStaticProjectile.c:139 writes
    /// <c>args.unk40 = obj-&gt;unk0C</c>, gInitKind15Projectile.c:130 stores it at +0xC4 and
    /// gStepProjectileMotion.c:267-268 counts it down). The static lob's file word is 80, i.e. 16
    /// frames; the registry copy is 1503.
    /// </summary>
    [ConftFact]
    public void StaticLobLifetimeIsTheScaledDef18Word()
    {
        var scene = NewScene(out var weapons);
        weapons.Equip(new byte[] { 0x22, 1, 0 });
        Frame(scene, PrimaryPad);

        var shot = Assert.Single(weapons.Shots);
        Assert.Equal(5, shot.Definition.Action);
        Assert.Equal(1503, shot.Definition.Lifetime);
        Assert.Equal(1503, weapons.Kind15Remaining(shot));
    }

    /// <summary>
    /// The jitter lob (id 0x24, action 9) scales its solver speed and its lifetime in the same port:
    /// gWeaponFireDispatch.c:242 solves with <c>(s16)def[0x12] &lt;&lt; 4</c> and
    /// gSpawnJitterProjectile.c:174-175 randomises the already scaled def + 0x18 with
    /// <c>v + v * (rand &amp; 0x1F) / 64</c>. File words 4096 and 48 give a 13 &lt;&lt; 4 launch and a
    /// 901 + 901 * 31 / 64 = 1337 tick lifetime at the largest draw.
    /// </summary>
    [ConftFact]
    public void JitterLobScalesItsSpeedAndLifetimeTogether()
    {
        var scene = NewScene(out var weapons);
        weapons.Random = () => 0x1F;            // (rand & 0x1F) = 31, the top of the jitter range
        weapons.Equip(new byte[] { 0x24, 1, 0 });
        Frame(scene, PrimaryPad);

        var shot = Assert.Single(weapons.Shots);
        Assert.Equal(9, shot.Definition.Action);
        Assert.Equal(13, shot.Definition.SpeedWord);
        Assert.Equal(901, shot.Definition.Lifetime);
        Assert.Equal(1337, weapons.Kind15Remaining(shot));

        // The launch vector is the solver's answer for the scaled word, aimed at the muzzle plus the
        // walker axis (gWeaponFireDispatch.c:146-150 without a lock).
        var walker = scene.Walker!;
        var (x, y, z) = shot.Muzzle;
        var velocity = LobMotion.Solve(13 << 4, new[] { x, y, z },
            new[] { x + walker.AxisX, y + walker.AxisY, z + walker.AxisZ }, shot.Definition.ArcWord << 4);
        var expected = velocity.ToArray();
        MechMath.Normalize(expected);
        Assert.Equal(expected, shot.Direction);
    }

    /// <summary>
    /// The production scene of the todo-114/97 shots: the lane east of outpost 113, walker facing +x,
    /// no lock, firing enabled.
    /// </summary>
    private static LevelScene NewScene(out LevelWeapons weapons)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        weapons = scene.Weapons!;
        var walker = scene.Walker!;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        walker.X = outpost.X;
        walker.Z = outpost.Z - 0xE000;
        walker.Y = outpost.Y;
        walker.Angle = 0x400;
        walker.AxisX = 0x10000;
        walker.AxisY = 0;
        walker.AxisZ = 0;
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        weapons.LockedTarget = () => null;
        return scene;
    }

    private static void Frame(LevelScene scene, uint pad) =>
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, pad, AnalogPad.Digital);
}
