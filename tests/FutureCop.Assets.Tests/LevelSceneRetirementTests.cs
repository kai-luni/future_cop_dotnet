using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The scene drives the whole retirement chain of a CONFT outpost: player shots collide with it
/// (message 11, 800620D8.c:99-100), the lethal hit writes +0x8C (8002AA1C.c:114-121), the next frame
/// sends message 4 (8004CE04.c:59-60), the retire clears the id (8002AD58.c:89, 8004D958.c:59) and the
/// sweep's message 5 (8004D598.c:54) scores it (8002D664.c:179-225). No step below calls message 4,
/// message 5 or the scoring directly.
/// </summary>
public class LevelSceneRetirementTests
{
    private const uint FirePad = 0x00400000;

    internal static string? FindMission()
    {
        string? fromEnv = Environment.GetEnvironmentVariable("FC_RETAIL_MIS");
        if (File.Exists(fromEnv))
        {
            string mission = Path.GetFullPath(fromEnv!);
            if (Path.GetFileName(mission).Equals("CONFT.MIS", StringComparison.OrdinalIgnoreCase))
                return mission;

            // FC_RETAIL_MIS normally points to CW/M1A1.MIS on the same extracted disc.
            var disc = Directory.GetParent(Path.GetDirectoryName(mission)!)?.FullName;
            if (ConftOnDisc(disc) is { } sibling)
                return sibling;
        }

        return ConftOnDisc(LevelTerrainTests.FindDisc());

        static string? ConftOnDisc(string? disc)
        {
            if (disc is null) return null;
            string candidate = Path.Combine(disc, "PA", "CONFT.MIS");
            return File.Exists(candidate) ? candidate : null;
        }
    }

    [RetailFact]
    public void ShootingADroneHeldOutpostRetiresItAndScoresMessage5()
    {
        var scene = new LevelScene(FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var field = scene.Objectives!;
        var world = scene.Entities!;
        var score = field.Score;
        var outpost = field.Objectives.Single(o => o.Id == 113);
        var child = outpost.ChildPart!;
        Assert.Equal(500, outpost.Health);
        Assert.Contains(outpost, world.Units);
        Assert.Contains(child, world.Units);

        // Message 10 from the Sky Captain (type 0x25, team 2) claims it with mode 2 (8002D1A0.c:197),
        // so its message 5 credits team F6 = 1, the player's team (8002D664.c:184).
        var drone = scene.SkyCaptain!;
        Assert.Equal(1, field.Touch(new CaptureCandidate(drone.Record!.Id, 0x25, drone.Team,
            outpost.X, outpost.Y, outpost.Z, 0)));
        Assert.Equal(2, outpost.CaptureMode);
        Assert.Equal(new[] { 0, 1 }, score.Score);                          // 8002D1A0.c:204-210

        // Walker placed 0xE000 south of the outpost, facing +z, holding the slot-1 trigger.
        var walker = scene.Walker!;
        walker.X = outpost.X;
        walker.Z = outpost.Z - 0xE000;
        walker.Angle = 0;
        int lethalFrame = -1, frame = 0;
        for (; frame < 600 && !outpost.Freed; frame++)
        {
            scene.HeldPadWord = FirePad;
            scene.AdvanceWalker(1, 0, AnalogPad.Digital);
            if (lethalFrame < 0 && outpost.Health < 0)
            {
                lethalFrame = frame;
                // The lethal hit is booked, the retire waits for the next frame's 8004CE04 pass.
                Assert.NotEqual(0, outpost.RuntimeId);
                Assert.NotEqual(0u, outpost.SourceUnitWord);
                Assert.Equal(new[] { 0, 1 }, score.Score);
            }
        }

        Assert.True(outpost.Freed, $"outpost still alive after {frame} frames, health {outpost.Health}");
        Assert.Equal(lethalFrame + 1, frame - 1);
        Assert.True(child.Freed);                                           // same 8004CE04 pass, child first
        Assert.DoesNotContain(outpost, field.Objectives);
        Assert.DoesNotContain(outpost, world.Units);
        Assert.Equal(31, field.Objectives.Count);
        // 8002D664.c:208-218: the player loop credits slot 0; the 1P state block bumps +0x38.
        Assert.Equal(new[] { 1, 1 }, score.Score);
        Assert.Equal(new[] { 1, 1 }, score.Total);
        Assert.Equal(1, score.OutpostStateCount);
        var hud = scene.ScoreSession(new HudSession());
        Assert.Equal((1, 1), (hud.Score0, hud.Score1));
    }

    [RetailFact]
    public void ShootingAnOpenOutpostRetiresItWithoutScoreAndItRespawns()
    {
        var scene = new LevelScene(FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var field = scene.Objectives!;
        var outpost = field.Objectives.Single(o => o.Id == 113);
        var slot = scene.CsacSpawner!.Slots.Single(s => s.Record.Id == outpost.Id);
        Assert.Equal(1, slot.TotalSpawned);
        var walker = scene.Walker!;
        walker.X = outpost.X;
        walker.Z = outpost.Z - 0xE000;
        walker.Angle = 0;
        // Ten 44a hits of 25 (doubled to 50 by the type-11 child, RocketSlotHitTests) retire the 500
        // health, and each cycle costs the cached reload of 150 ticks plus the ~200-tick flight of the
        // load-scaled speed pair (def + 0x08 = (8 << 12) / 218 = 150, gScaleRegistryObjectFields.c:44;
        // def + 0x12 = 27, gScaleDefinitionSubrecordFields.c:33). At one tick per frame of
        // this legacy driver the budget has to cover about 3500 frames.
        for (int frame = 0; frame < 6000 && !outpost.Freed; frame++)
        {
            scene.HeldPadWord = FirePad;
            scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        }
        Assert.True(outpost.Freed);
        Assert.Equal(0, outpost.CaptureMode);
        Assert.Equal(new[] { 0, 0 }, field.Score.Score);                    // 8002D664.c:183 unkFE == 0
        Assert.Equal(0, slot.TotalSpawned);

        scene.AdvanceSkyCaptain(slot.Timer);
        Assert.DoesNotContain(field.Objectives, o => o.Id == outpost.Id);
        scene.AdvanceSkyCaptain(1);
        var replacement = Assert.Single(field.Objectives, o => o.Id == outpost.Id);
        Assert.NotSame(outpost, replacement);
        Assert.Equal(0, replacement.CaptureMode);
        Assert.Equal(outpost.MaxHealth, replacement.Health);
        Assert.Contains(replacement, scene.Entities!.Units);
        Assert.Contains(replacement.ChildPart!, scene.Entities.Units);
        Assert.Equal(1, slot.TotalSpawned);
    }

    [RetailFact]
    public void SceneDispatchesQuartileRefreshAndRetirementFootprintToRegistry()
    {
        var scene = new LevelScene(FindMission()!);
        scene.EnableObjectives();
        var registry = scene.ObjectRegistry;
        var world = scene.Entities!;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        var columns = new List<byte>();

        outpost.SlotIndex = 4;
        outpost.Flags19 = 0x10; // (Flags19 >> 3) & 0x1E selects slot 1
        // Health 250 of 500 is quartile 2 (8003B65C.c:35 uses strict < range >> 1), so
        // gGetSlotSpawnByte (8003B5AC.c:54,64) reads Unk1 on refresh; retire mode 2 reads Unk0.
        registry.SetSlotDescriptor(4, new SlotSpawnDescriptor(0, 0, 1, 0,
            new[] { default, new SlotSpawnItem(0x21, 0x72, 0, 0) }));
        registry.SetSpawnCell(0, 0x21, 1);
        registry.SetSpawnCell(0, 0x72, 1);
        registry.SpawnFactory = (_, column, _, _, _, _) => { columns.Add(column); return 1; };

        world.CullActive(outpost.X, outpost.Z);
        outpost.Health = 250;
        LiveEntity.FlagQuartileChange(outpost, world, outpost.MaxHealth);
        world.ProcessDeferredUpdates();
        Assert.Equal(new byte[] { 0x72 }, columns);

        outpost.Health = -1;
        world.ProcessDeferredUpdates();
        Assert.Equal(new byte[] { 0x72, 0x21 }, columns);
    }

    /// <summary>
    /// Todo 249: a production retire killed by a type-2 owner forwards the retail record
    /// (func_8002A810, gRetireEntityBase.c:112-133) through the View hook into the production spawn
    /// gate func_800402DC (gSpawnTypeAtOwner.c:93 -> gCreateModelNode parent / gSpawnObjectFromTable
    /// arg3). This observes the record at <see cref="MapObjectRegistry.SpawnFactory"/> - the spawn
    /// consumer - not merely at the EntityWorld.OnRetireFootprint hand-over. The kill runs the
    /// production message-14 damage handler (gApplyEntityBaseDamage, 8002AA1C.c:106-120) and the
    /// production retire/footprint chain (ProcessDeferredUpdates -> message 4 -> func_8003B898).
    /// </summary>
    [ConftFact]
    public void RetireFootprintDeliversTheType2OwnerRecordToTheSpawnGate()
    {
        var scene = new LevelScene(FindMission()!);
        scene.EnableObjectives();
        var registry = scene.ObjectRegistry;
        var world = scene.Entities!;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);

        // Spawn table for the footprint gate (as the mission load populates it): slot 4, mode 2
        // reads Unk0 = 0x21 at item 1; the kind-2 hit sets Flags19 bit 4 so (Flags19 >> 3) & 0x1E = 2
        // selects item 1.
        outpost.SlotIndex = 4;
        registry.SetSlotDescriptor(4, new SlotSpawnDescriptor(0, 0, 1, 0,
            new[] { default, new SlotSpawnItem(0x21, 0x72, 0, 0) }));
        registry.SetSpawnCell(0, 0x21, 1);
        registry.SetSpawnCell(0, 0x72, 1);

        // Capture the record at the production spawn gate (func_800402DC:93). Only the retire
        // footprint carries a record; refresh/primary spawns pass null (8002A810.c:113).
        RetireOwnerRecord? delivered = null;
        int recordCalls = 0;
        registry.SpawnFactory = (_, _, _, arg2, _, _) =>
        {
            if (arg2 is not null) { recordCalls++; delivered = arg2; }
            return 1;
        };

        world.CullActive(outpost.X, outpost.Z);
        // A real type-2 projectile carrying a flight axis (gInitKind15Projectile.c:147-152).
        var shot = new ProjectileContact(12, 600, 0, outpost.X, outpost.Z, outpost.Y,
            flightAxis: new[] { 0x10000, 0x8000, -0x4000 });
        world.Spawn(shot);
        // Production message-14 damage: a kind-2 DirectHit from the projectile books
        // SourceUnitWord = attacker.RuntimeId | 0x40000000 (8002AA1C.c:117) and sets the Flags19
        // kind bits (:107-108), lethal to the 500-health outpost.
        outpost.HandleMessage(14, world, new DirectHit((uint)shot.RecordId, 600, Kind: 2, Attacker: shot));
        world.ProcessDeferredUpdates();
        world.SweepRetired();

        Assert.True(outpost.Freed, $"outpost not retired, health {outpost.Health}");
        Assert.True(recordCalls > 0, "the retire footprint reached no record-bearing spawn gate call");
        // gRetireEntityBase.c:117-125: +0x49 = 2, +0x04/+0x08/+0x0C = owner +0x78/+0x7C/+0x80,
        // +0x40 = owner +0x1A.
        var record = Assert.IsType<RetireOwnerRecord>(delivered);
        Assert.Equal(2, record.Word49);
        Assert.Equal(shot.Word78, record.Word04);
        Assert.Equal(shot.Word7C, record.Word08);
        Assert.Equal(shot.Word80, record.Word0C);
        Assert.Equal(shot.Word1A, record.Word40);
    }

    /// <summary>
    /// Retail solo-frame order (800271A4.c:178-180): <c>gCullActiveEntitiesSolo</c> runs before
    /// weapon updates. An unlocked half-1 beam's radial pass must see entities newly spawned or
    /// entering active range in the same <see cref="LevelScene.AdvanceWalker"/> call.
    /// </summary>
    [ConftFact]
    public void ActiveBeamHitsNewlySpawnedAndNewlyInRangeEntitiesInSameAdvanceWalkerFrame()
    {
        var scene = new LevelScene(FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();

        var world = scene.Entities!;
        var weapons = scene.Weapons!;
        var walker = scene.Walker!;
        weapons.BeamHitWorld = world;
        weapons.BeamSourceWord = (uint)scene.Actor.Id | 0x8000u;
        var beamDef = weapons.RecordOf(WeaponSlots.PrimarySlot)!.HalfB!;
        Assert.Equal(0x0A, beamDef.Action);
        Assert.True(beamDef.DamageWord > 0);

        // Start one entity outside ActiveRange so frame 0 excludes it from world.Active.
        var movedIn = new BeamTargetEntity(9001, walker.X + EntityWorld.ActiveRange + 0x10000, walker.Y, walker.Z);
        world.Spawn(movedIn);
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        Assert.DoesNotContain(movedIn, world.Active);

        // Between two AdvanceWalker calls: move the out-of-range entity into range and spawn a new
        // entity (EntityWorld.Spawn only appends to Units, not Active), both on the beam segment.
        movedIn.MoveTo(walker.X + 0x1000, walker.Y, walker.Z);
        var spawned = new BeamTargetEntity(9002, walker.X + 0x1800, walker.Y, walker.Z);
        world.Spawn(spawned);
        Assert.DoesNotContain(movedIn, world.Active);
        Assert.DoesNotContain(spawned, world.Active);

        // Put both targets within the positive-damage portion of the unlocked beam's spread.
        weapons.Beams.Add(new Beam(beamDef, walker.X, walker.Y + 0x1000, walker.Z,
            new[] { 0x10000, 0, 0 }, 0x180));

        scene.AdvanceWalker(1, 0, AnalogPad.Digital);

        var spawnedHit = Assert.Single(spawned.Hits);
        var movedInHit = Assert.Single(movedIn.Hits);
        Assert.Equal((ushort)beamDef.ObjWord00, spawnedHit.Amount);
        Assert.Equal((ushort)1, movedInHit.Amount);
    }

    private sealed class BeamTargetEntity : LiveEntity
    {
        private readonly int _recordId;
        private int _x, _y, _z;

        public List<AreaHit> Hits { get; } = new();

        public BeamTargetEntity(int recordId, int x, int y, int z)
        {
            _recordId = recordId;
            Health = 1000;
            MaxHealth = 1000;
            MoveTo(x, y, z);
        }

        public void MoveTo(int x, int y, int z)
        {
            _x = x;
            _y = y;
            _z = z;
            Coord = new CollisionCoord(x, y, z, 0x800, 0x400, 0x400);
        }

        public override int RecordId => _recordId;
        public override int DispatchType => 5;
        public override (int X, int Z) GroundPosition => (_x, _z);

        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            if (message == 9 && data is AreaHit hit) Hits.Add(hit);
            return BaseHandler(message, this, world, data);
        }
    }
}

/// <summary>Skips tests that need CONFT.MIS when that mission is absent.</summary>
public sealed class ConftFactAttribute : FactAttribute
{
    public ConftFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL") != "1" &&
            LevelSceneRetirementTests.FindMission() is null)
            Skip = "Retail mission PA/CONFT.MIS is absent.";
    }
}
