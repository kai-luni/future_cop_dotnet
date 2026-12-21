using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 128: the fire sound of a free-standing Csac unit (not the linked-turret fixture).
/// </summary>
/// <remarks>
/// <para>
/// Unit record to attack definition to sound: the per-type handler arms its entity +0xA0 slot from
/// the 16-byte descriptor at the record's source +0x24 (gInitRailMoverEntity 800378BC.c:103,
/// gInitHoverEnemy 80032180.c:205, func_80060668), whose first s16 is the D_800A2300 key
/// (func_8005FF70). func_8005F6E8 plays the definition's +0x1C sound id through func_80047284 at
/// the actor's +0x50/+0x58 position (gFireEntityWeapon.c:451-453) on every fire tail.
/// </para>
/// <para>
/// CONFT.MIS mapping (tACT source +0x24 key, verified against the disc data): type-5 tanks use key
/// 1 (team 1, e.g. records 75/87/144/173/205) or key 6 (team 2, e.g. 77/154/172/204/185), both
/// sound id 0x4E; type-28 heavy tanks (records 7/57) use key 3, sound id 0x50; the type-9 flyers
/// with the lob-capable type-3 definition (records 6/8) use key 4, sound id 0x51, the other
/// flyers key 1/6 (0x4E). No mobile record uses key 2, the only definition whose +0x1C word is
/// 0x00 and therefore starts no voice in retail either (func_80047284 resolves id 0 to the 0xFF
/// slot and skips the play).
/// </para>
/// <para>
/// Type-28 carriers are the exception to "the unit plays its own fire sound": gInitType28Entity.c:76-77
/// clears the carrier's +0xA0 word after spawning the mounted children, so the carrier never steps
/// its own scheduler (gHandleType5Entity.c:292-294) and the children play the sound from their part
/// positions instead (gUpdateMountedTurret.c:354-364, gFireEntityWeapon.c:451-453). The type-28 pin
/// lives in <see cref="Type28CarrierIsSilentAndItsMountedChildrenPlayTheFireSoundAtTheirPartPositions"/>.
/// </para>
/// </remarks>
public sealed class ArmyFireSoundTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;

    private static int DescriptorKey(EntityRecord record)
    {
        byte[] s = record.Source;
        return s.Length >= 0x26 ? System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(s.AsSpan(0x24)) : -1;
    }

    [ConftFact]
    public void ConftMobileUnitRecordsResolveAFireSoundIdThatStartsAVoice()
    {
        var file = new MisFile(Conft);
        var table = AttackDefinitionLoader.LoadFromMission(file.Bytes);
        var bank = SoundBank.FromMisFile(Conft);
        var mobile = MissionEntities.Load(file).Where(r => r.Type is 5 or 9 or 0x1C).ToList();
        Assert.True(mobile.Count >= 10, "CONFT.MIS carries no mobile army records");

        foreach (var record in mobile)
        {
            int key = DescriptorKey(record);
            int index = EnemyAttackScheduler.FindEffectKeyIndex(table, key);
            Assert.True(index >= 0, $"record {record.Id} (type {record.Type}) uses key {key}, which CONFT never loads");
            int soundId = table.Entries[index].W1C;
            Assert.NotEqual(0, soundId); // retail: id 0 resolves to the 0xFF slot and stays silent
            Assert.NotNull(bank.LookupEffect(unchecked((byte)soundId)));
        }

        // The per-class mapping the code comment records.
        Assert.All(mobile.Where(r => r.Type == 5), r => Assert.Equal(0x4E, FireSoundId(table, r)));
        Assert.All(mobile.Where(r => r.Type == 0x1C), r => Assert.Equal(0x50, FireSoundId(table, r)));
        Assert.Equal(0x51, FireSoundId(table, mobile.Single(r => r.Id == 6)));
        Assert.Equal(0x51, FireSoundId(table, mobile.Single(r => r.Id == 8)));
        Assert.Equal(0, table.Entries[EnemyAttackScheduler.FindEffectKeyIndex(table, 2)].W1C); // the silent definition
    }

    private static int FireSoundId(AttackDefinitionTable table, EntityRecord record) =>
        table.Entries[EnemyAttackScheduler.FindEffectKeyIndex(table, DescriptorKey(record))].W1C;

    [ConftTheory]
    [InlineData(77)] // type-5 tank, team 2, key 6 -> 0x4E
    public void FreeStandingUnitFirePlaysTheFireSoundPositionallyAtTheShooter(int recordId)
    {
        var scene = SpawnUnitScene(recordId, out var unit);
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        // Listener 0x800 east of the shooter: the pan must reflect the shooter's position.
        scene.SoundListener = () => (unit.X + 0x800, unit.Z, 0);
        int soundId = unit.ArmyHandler!.Slot.Definition!.W1C;
        Assert.NotEqual(0, soundId);

        var play = RunUntilOwnFireSound(scene, unit, soundId, mixer);
        Assert.Equal(SoundMixer.SoundPlayKind.Positional, play.Kind);
        Assert.Equal(soundId, play.Id);                              // attack def +0x1C (8005F6E8.c:452)
        Assert.Equal((unit.X, unit.Z), (play.SourceX, play.SourceZ)); // the shooter's +0x50/+0x58
        Assert.True(play.Started, "the fire sound started no voice");
        Assert.True(mixer.ActiveVoiceCount > 0, "the fire sound is not audible");
        Assert.True(play.Volume < 0x7F, $"volume {play.Volume} should be attenuated");
        Assert.Equal(SpatialSound.ComputePan(-0x800, 0, 0), play.Pan);
    }

    /// <summary>
    /// Todo 253b re-pin of the type-28 case (old pin: record 7 in
    /// <see cref="FreeStandingUnitFirePlaysTheFireSoundPositionallyAtTheShooter"/> asserted the
    /// CARRIER played 0x50 at its own +0x50/+0x58; cause: the port now spawns the mounted children
    /// and clears the carrier's +0xA0 word like retail). C: gInitType28Entity.c:60-75 spawns one
    /// kind-0x15 child per present aRSL entry 3+slot and :76-77 clears the carrier's +0xA0 word, so
    /// the class-5 tail never steps the carrier's own scheduler (gHandleType5Entity.c:292-294 gates
    /// on +0xA0 != 0) - the carrier is silent in retail once the children hold the slots. Each
    /// child copied the slot at spawn (gInitActorFromSpawn.c, unless the per-slot flag byte carries
    /// bit 0x4) and fires from its own part position (gUpdateMountedTurret.c:354-364 ->
    /// gFireEntityWeapon.c:451-453 plays the definition's +0x1C sound at the firing actor's
    /// +0x50/+0x58). CONFT record 7 carries four present slots (aRSL 3..6 = Cobj 38/38/39/39), flag
    /// bytes 0x00 (bit 0x4 clear on every slot) and key-3 descriptors at +0x24 and +0x54/+0x64/+0x74,
    /// so all four children hold a 0x50 slot and the carrier holds none.
    /// </summary>
    [ConftFact]
    public void Type28CarrierIsSilentAndItsMountedChildrenPlayTheFireSoundAtTheirPartPositions()
    {
        var scene = SpawnUnitScene(7, out var unit);
        var children = unit.Children.OfType<MountedCarrierChildEntity>().ToList();
        Assert.Equal(4, children.Count);
        for (int slot = 0; slot < 4; slot++)
        {
            var child = children[slot];
            Assert.Same(child, unit.Children[slot]);
            Assert.Equal(unit.RuntimeId + 1 + slot, child.RuntimeId); // gSpawnQueuedEntity.c:57-59
            Assert.Equal(0x15, child.DispatchType);
            Assert.Equal(0x10u, child.Flags & 0x10u);                 // gInitType28Entity.c:69
            Assert.Equal(slot, child.Part.Part);                      // part index = slot i
            Assert.Equal(0x00, child.Part.TurretFlags);               // tACT +0x4C+i, bit 0x4 clear
            Assert.Equal(0x65, child.SlotIndex);                      // tACT +0x50+i column byte
            var attack = Assert.IsType<ArmyTypeHandler>(child.Attack);
            Assert.Equal(ArmyTypeHandlerKind.MountedPartChild, attack.Kind);
            Assert.True(attack.HasAttack);
            Assert.Equal(0x50, attack.Slot.Definition!.W1C);          // key 3 -> sound 0x50
        }
        Assert.Same(scene.ModelById(38), children[0].Part.Model);     // aRSL entries 3..6
        Assert.Same(scene.ModelById(38), children[1].Part.Model);
        Assert.Same(scene.ModelById(39), children[2].Part.Model);
        Assert.Same(scene.ModelById(39), children[3].Part.Model);

        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        // Listener 0x800 east of the carrier: the pan must reflect the firing child's position.
        scene.SoundListener = () => (unit.X + 0x800, unit.Z, 0);
        int soundId = children[0].Attack!.Slot.Definition!.W1C;
        // The carrier's own slot runtime words: untouched while its +0xA0 word is cleared.
        var carrierSlot = unit.ArmyHandler!.Slot;
        ushort carrierFrameAcc = carrierSlot.FrameAcc24;
        byte carrierPlaying = carrierSlot.Playing22;
        ushort carrierBurst = carrierSlot.Burst26;

        var play = RunUntilChildFireSound(scene, unit, children, soundId, mixer);
        Assert.Equal(SoundMixer.SoundPlayKind.Positional, play.Kind);
        Assert.Equal(soundId, play.Id);                               // attack def +0x1C (8005F6E8.c:452)
        Assert.True(play.Started, "the child fire sound started no voice");
        Assert.True(mixer.ActiveVoiceCount > 0, "the child fire sound is not audible");
        Assert.True(play.Volume < 0x7F, $"volume {play.Volume} should be attenuated");
        // The play sits at a mounted child's part position, not at the carrier's +0x50/+0x58.
        Assert.Contains(children, c => c.Part.Position.X == play.SourceX && c.Part.Position.Z == play.SourceZ);
        Assert.NotEqual((unit.X, unit.Z), (play.SourceX, play.SourceZ));
        Assert.Equal(SpatialSound.ComputePan(play.SourceX - (unit.X + 0x800), play.SourceZ - unit.Z, 0), play.Pan);
        // Carrier silence: its own scheduler never stepped during the whole run.
        Assert.Equal(carrierFrameAcc, carrierSlot.FrameAcc24);
        Assert.Equal(carrierPlaying, carrierSlot.Playing22);
        Assert.Equal(carrierBurst, carrierSlot.Burst26);
    }

    /// <summary>
    /// Pins the Sky Captain drone in the carrier's engagement box (the <see cref="RunUntilOwnFireSound"/>
    /// pattern) and returns the first fire-sound play that sits at one of the mounted children's part
    /// positions, asserting every frame that no fire sound comes from the carrier's own position.
    /// The frame's sounds are isolated through the army world's unbounded SoundsPlayed list; the
    /// mixer outcome is read back from the rolling RecentPlays window.
    /// </summary>
    private static SoundMixer.SoundPlay RunUntilChildFireSound(LevelScene scene, SpawnedCsacUnit unit,
        List<MountedCarrierChildEntity> children, int soundId, SoundMixer mixer)
    {
        var drone = scene.SkyCaptain!.Drone!;
        var basis = new int[9];
        int seen = scene.ArmySounds.Count;
        for (int tick = 0; tick < 900; tick++)
        {
            unit.FillBasis(basis);
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = unit.X + (basis[6] * DroneReach >> 16);
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = unit.Y + 3000;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = unit.Z + (basis[8] * DroneReach >> 16);
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            var fresh = scene.ArmySounds.Skip(seen).ToList();
            seen = scene.ArmySounds.Count;
            foreach (var sound in fresh)
            {
                if (sound.Id != soundId) continue;
                // gInitType28Entity.c:76-77: the carrier itself never plays its fire sound. The
                // post-frame positions are the fire-time ones (the rail step and the child ticks
                // both run inside this frame's message-6 walk).
                Assert.NotEqual((unit.X, unit.Z), (sound.X, sound.Z));
                if (!children.Any(c => c.Part.Position.X == sound.X && c.Part.Position.Z == sound.Z))
                    continue;
                return mixer.RecentPlays.Last(p => p.Kind == SoundMixer.SoundPlayKind.Positional
                    && p.Id == soundId && p.SourceX == sound.X && p.SourceZ == sound.Z);
            }
        }
        Assert.Fail($"the mounted children of unit {unit.RecordId} never played their fire sound 0x{soundId:X2}");
        return default!;
    }

    [ConftTheory]
    [InlineData(6)] // type-9 lob unit, team 2, key 4 -> 0x51
    [InlineData(8)] // type-9 lob unit, team 1, key 4 -> 0x51
    public void FreeStandingType9LobUnitFirePlaysSound0x51PositionallyAtTheShooter(int recordId)
    {
        var scene = SpawnUnitScene(recordId, out var unit);
        Assert.Equal(BuildOrderSpawner.AircraftEntityType, unit.EntityType);
        Assert.NotNull(unit.HoverMover);
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        // Listener 0x800 east of the shooter: the pan must reflect the shooter's position.
        scene.SoundListener = () => (unit.X + 0x800, unit.Z, 0);
        int soundId = unit.ArmyHandler!.Slot.Definition!.W1C;
        Assert.Equal(0x51, soundId);

        var play = RunUntilOwnFireSound(scene, unit, soundId, mixer);
        Assert.Equal(0, unit.HoverMover!.FA); // gUpdateHoverEnemy.c:371: scheduler steps only in state 0
        Assert.NotNull(unit.HoverMover.C8);   // gUpdateHoverEnemy.c:228-230: state 0 survives while fC8 != 0
        var armySound = Assert.Single(scene.ArmySounds, s => s.Id == soundId);
        Assert.Equal((unit.X, unit.Z), (armySound.X, armySound.Z));
        var ownPlay = Assert.Single(mixer.RecentPlays,
            p => p.Kind == SoundMixer.SoundPlayKind.Positional && p.Id == soundId && p.Started);
        Assert.Equal(play, ownPlay);
        Assert.Equal(SoundMixer.SoundPlayKind.Positional, play.Kind);
        Assert.Equal(0x51, play.Id);
        Assert.Equal((unit.X, unit.Z), (play.SourceX, play.SourceZ));
        Assert.True(play.Started, "the type-9 lob fire sound started no voice");
        Assert.True(mixer.ActiveVoiceCount > 0, "the type-9 lob fire sound is not audible");
        Assert.True(play.Volume < 0x7F, $"volume {play.Volume} should be attenuated");
        Assert.Equal(SpatialSound.ComputePan(-0x800, 0, 0), play.Pan);
    }

    [Fact]
    public void HoverEnemyTickClearsTrackedTargetWhenRetargetSearchReturnsNull()
    {
        var enemy = HoverTestValues.NewEnemy();
        enemy.Type = BuildOrderSpawner.AircraftEntityType;
        enemy.FA = 0;
        enemy.F100 = 100;
        enemy.F102 = 0; // expires on dt = 1 -> runs FindTargetEntity (gUpdateHoverEnemy.c:168-174)
        enemy.C8 = new HoverEnemyHit { Id = 42, Pos = new[] { 0, 0, 0 } };
        enemy.CC = 42;
        var world = new MockHoverWorld { Target = null };

        HoverEnemyTick.Tick(enemy, 1, world);

        Assert.Null(enemy.C8);
        Assert.Equal(1, enemy.FA); // gUpdateHoverEnemy.c:235-236: null fC8 flips state back to 1
        Assert.Equal(0, world.SchedulerCalls);
    }

    [ConftFact]
    public void FreeStandingUnitFireReachesTheMixerButIsGatedBeyondTheAudibleDistance()
    {
        var scene = SpawnUnitScene(77, out var unit);
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        // func_800458E8.c:107,133: a source beyond 0x1FFFF from the listener starts no voice.
        scene.SoundListener = () => (unit.X + SpatialSound.MaxAudibleDistance + 1, unit.Z, 0);
        int soundId = unit.ArmyHandler!.Slot.Definition!.W1C;

        var play = RunUntilOwnFireSound(scene, unit, soundId, mixer);
        Assert.False(play.Started);
        Assert.Equal(0, play.Volume);
        // Only the two reserved D_800A1810 handles are active (gInitSoundPools.c:97-101); the
        // out-of-range fire started no voice of its own.
        Assert.Equal(2, mixer.ActiveVoiceCount);
    }

    [ConftFact]
    public void FreeStandingUnitFireStillStartsAVoiceWithThePlayerWeaponLoopsActive()
    {
        // The production host holds at most MaxPlayerWeaponSlots weapon loops and one walker
        // entity loop; the remaining voices are one-shots the pool evicts (func_80046B04 steals
        // the lowest-priority one-shot of D_8009F744 when the free list is empty and that voice's
        // priority is lower than the request).
        var scene = SpawnUnitScene(77, out var unit);
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        scene.SoundListener = () => (unit.X + 0x800, unit.Z, 0);
        var bank = SoundBank.FromMisFile(Conft);
        int loops = 0;
        for (byte state = 1; state < 0x46 && loops < SoundMixer.MaxPlayerWeaponSlots; state++)
        {
            if (bank.LookupWeaponState(state) is not { Samples.Count: > 0 }) continue;
            Assert.True(mixer.RefreshWeaponLoop(state), $"weapon loop state {state} did not start");
            loops++;
        }
        Assert.Equal(SoundMixer.MaxPlayerWeaponSlots, loops);
        Assert.Equal(SoundMixer.MaxPlayerWeaponSlots, mixer.ActiveWeaponLoopCount);
        // func_80046B04 caps every bank at its record's unk14 (1..3 for these CONFT banks, :70), so
        // the fillers rotate through distinct CONFT banks instead of repeating one.
        byte[] fillerBanks =
        {
            0x2F, 0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39,
            0x3A, 0x3B, 0x3C, 0x3D, 0x3E, 0x3F, 0x40, 0x41, 0x42, 0x43,
        };
        foreach (byte filler in fillerBanks)
        {
            if (mixer.ActiveVoiceCount >= SoundMixer.MaxVoices) break;
            Assert.True(mixer.PlayEffect(filler), $"the filler one-shot 0x{filler:X2} did not start");
        }
        Assert.Equal(SoundMixer.MaxVoices, mixer.ActiveVoiceCount);
        // The fillers started on earlier frames: one func_800462D0 update (clamped to 0x12C ticks,
        // gUpdateSoundVoiceAssignments.c:153-173, :216-225) decays their D_8009F744 priorities
        // (0x40 + (7 << 4) + 0x64 = 276). Fresh class-1 fillers outrank the fire request
        // (volume + (7 << 4) <= 176), so retail would drop it on the frame they started
        // (gAllocPrioritySoundVoice.c:72-74). The weapon loops only spend their grace tick here.
        mixer.StepTicks(SoundMixer.MaxVoiceUpdateDeltaTicks);
        Assert.Equal(SoundMixer.MaxPlayerWeaponSlots, mixer.ActiveWeaponLoopCount);

        int soundId = unit.ArmyHandler!.Slot.Definition!.W1C;
        var play = RunUntilOwnFireSound(scene, unit, soundId, mixer);
        Assert.True(play.Started, "the fire sound found no voice with the weapon loops active");
        Assert.Equal(SoundMixer.MaxVoices, mixer.ActiveVoiceCount); // one one-shot was evicted
        Assert.Equal(SoundMixer.MaxPlayerWeaponSlots, mixer.ActiveWeaponLoopCount); // the loops survive
    }

    private static LevelScene SpawnUnitScene(int recordId, out SpawnedCsacUnit unit)
    {
        var scene = new LevelScene(Conft) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(recordId, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == recordId));
        Assert.Null(unit.LinkedTurret); // a free-standing unit, not the linked-turret fixture
        Assert.NotNull(unit.ArmyHandler);
        Assert.NotNull(unit.ArmyHandler.Slot.Definition);
        // The player stands at the unit: the unit's class filter acquires the walker.
        scene.Walker!.X = unit.X;
        scene.Walker.Y = unit.Y;
        scene.Walker.Z = unit.Z;
        scene.AttachWalker(scene.Walker);
        return scene;
    }

    /// <summary>Ground-plane reach of the pinned drone: |(28000, 19000)| = 33838 = 0x842E.</summary>
    private const int DroneReach = 0x842E;

    private static SoundMixer.SoundPlay RunUntilOwnFireSound(LevelScene scene, SpawnedCsacUnit unit,
        int soundId, SoundMixer mixer)
    {
        // Pin the Sky Captain drone (class 2) within the unit's engagement box, as the linked-turret
        // fixture does; a team-1 unit acquires it through its class-4 filter. The drone sits on the
        // unit's forward row (basis row 2, the fixed-yaw basis of gOrientEntityBasis.c:75-90) at the
        // 0x842E reach of the former fixed (28000, 19000) offset: a fixed world offset only enters
        // the forward attack angle when the unit's path happens to point there, and that path
        // follows the spawner stream's draws (todo 257 moved the Cfun timer draws behind the units).
        var drone = scene.SkyCaptain!.Drone!;
        var basis = new int[9];
        for (int tick = 0; tick < 900; tick++)
        {
            unit.FillBasis(basis);
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = unit.X + (basis[6] * DroneReach >> 16);
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = unit.Y + 3000;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = unit.Z + (basis[8] * DroneReach >> 16);
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            SoundMixer.SoundPlay? own = mixer.RecentPlays
                .Where(p => p.Kind == SoundMixer.SoundPlayKind.Positional && p.Id == soundId
                    && p.SourceX == unit.X && p.SourceZ == unit.Z)
                .Select(p => (SoundMixer.SoundPlay?)p).FirstOrDefault();
            if (own is { } found) return found;
        }
        Assert.Fail($"unit {unit.RecordId} never played its fire sound 0x{soundId:X2} at its own position");
        return default!;
    }
}
