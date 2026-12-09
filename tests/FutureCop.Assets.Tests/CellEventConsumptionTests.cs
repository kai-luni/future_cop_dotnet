using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 97, family 0x0F: the cell-event word, i.e. the definition halfword at +0x2E that
/// gWriteCellEventValue (func_8005C048) stores for a kind-0x5C cell. The previous audit concluded the
/// word reaches nothing; the original reads it from four places, and the first one is inside the
/// spawn the weapon triggers - gSpawnObjectFromTable.c:411-417, which turns it into a
/// gApplyRadialContactDamage (func_800410BC) blast with the record's +0x30 as the radius, or into
/// message 9 when that radius is not positive.
/// </summary>
public sealed class CellEventConsumptionTests
{
    private static string Disc() => Path.GetDirectoryName(Path.GetDirectoryName(
        LevelSceneRetirementTests.FindMission()!))!;

    private static SpawnTableFactory Factory(out byte[] bytes)
    {
        bytes = File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!);
        return SpawnTableFactory.FromMission(bytes);
    }

    private static List<SpawnedTableObject> Spawn(SpawnTableFactory factory, byte column, int row,
        (int X, int Y, int Z) position)
    {
        var created = new List<SpawnedTableObject>();
        // gWriteCellEventValue spawns with the firing object as the owner (:58), which the cell's
        // deferral flag routes through the owner path.
        factory.SpawnTypeAtOwner(column, row, position, new[] { (position.X, position.Z) }, created, position);
        return created;
    }

    /// <summary>
    /// The shipped record that carries both words drives func_800410BC at the spawn point: row 0
    /// column 0x47 (kind 0x57) holds +0x2E = 1000 and +0x30 = 119. A candidate inside that radius
    /// takes the message-9 hit of the falloff, one outside does not. A record with a strength but a
    /// zero radius (row 1 column 0xAA, kind 0x5C, 300 / 0) takes the message-9 branch of :415 and
    /// blasts nothing.
    /// </summary>
    [RetailFact]
    public void ShippedCellEventRecordsBlastAtTheSpawnPoint()
    {
        var factory = Factory(out _);
        var record = factory.GetCell(0, 0x47)!;
        Assert.Equal(SpawnTableEntry.KindEmitter, record.Type);
        Assert.Equal(1000, record.Unk2E);
        Assert.Equal(119, record.Unk30);

        var world = new EntityWorld();
        var inside = new BlastProbe(0x51, x: 0x2000 + 100, z: 0);
        var outside = new BlastProbe(0x52, x: 0x2000 + 500, z: 0);
        world.Spawn(inside);
        world.Spawn(outside);
        world.CullActive(0, 0);

        var calls = new List<((int X, int Y, int Z) Position, int Strength, int Radius)>();
        factory.OnRadialContact = (position, strength, radius) =>
        {
            calls.Add((position, strength, radius));
            RadialContactDamage.Apply(world, new[] { position.X, position.Y, position.Z },
                strength, radius, 0, null);
        };

        Assert.Single(Spawn(factory, 0x47, 0, (0x2000, 0, 0)));
        var call = Assert.Single(calls);
        Assert.Equal((0x2000, 0, 0), call.Position);
        Assert.Equal((1000, 119), (call.Strength, call.Radius));

        // func_800410BC :194-205: the falloff of the shipped strength reaches the near probe only.
        var hit = Assert.Single(inside.AreaHits);
        Assert.True(hit.Amount > 0);
        Assert.Empty(outside.AreaHits);

        // The shipped weapon's own column carries the strength with a zero radius.
        calls.Clear();
        var cell = factory.GetCell(1, 0xAA)!;
        Assert.Equal((0x12C, 0), (cell.Unk2E, cell.Unk30));
        Assert.Single(Spawn(factory, 0xAA, 1, (0, 0, 0)));
        Assert.Empty(calls);
    }

    /// <summary>
    /// The shipped weapon id 0x23 (action 0x0F, CONFT) spawns column 0xAA, whose record is kind 0x5C
    /// with +0x2E = 0x12C and a zero radius. gWriteCellEventValue.c:59-61 therefore lands on the
    /// installed record, and gSpawnObjectFromTable.c:412-415 takes the message-9 branch instead of the
    /// blast: no candidate of the cell ever receives the contact damage.
    /// </summary>
    [ConftFact]
    public void ShippedCellEventWritesTheInstalledRecordAndBlastsNothing()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        var walker = scene.Walker!;
        weapons.Equip(new byte[] { 0x23, 1, 0 });
        var factory = weapons.SpawnFactory!;
        var cell = factory.GetCell(1, 0xAA)!;
        Assert.Equal(SpawnTableEntry.KindDomeMeshEffect, cell.Type);
        Assert.Equal(0x12C, cell.Unk2E);
        Assert.Equal(0, cell.Unk30);

        // gWriteCellEventValue.c:59-61 writes the firing half's def + 0x00 (ObjWord00) into the word.
        Assert.Equal(0x12C, weapons.RecordOf(0)!.Half(false).ObjWord00);
        cell.Unk2E = 0;
        var candidate = new BlastProbe(0x53, walker.X, walker.Z);
        scene.Entities!.Spawn(candidate);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        Assert.Equal(0x12C, cell.Unk2E);

        // The zero radius keeps the blast branch closed for the whole life of the object.
        for (int i = 0; i < 12; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Empty(candidate.AreaHits);
    }

    /// <summary>
    /// The store is guarded by the kind byte (gWriteCellEventValue.c:59): only a 0x5C record takes it,
    /// so the attachment column 0x64 (kind 0x59) keeps its word.
    /// </summary>
    [RetailFact]
    public void CellEventStoreIgnoresNonDomeMeshRecords()
    {
        var factory = Factory(out _);
        Assert.Equal(0x59, factory.GetCell(1, 0x64)!.Type);
        Assert.False(factory.SetCellEventValue(0x64, 1, 7));
        Assert.Equal(0, factory.GetCell(1, 0x64)!.Unk2E);
        Assert.True(factory.SetCellEventValue(0xAA, 1, 0x321));
        Assert.Equal(0x321, factory.GetCell(1, 0xAA)!.Unk2E);
    }

    /// <summary>
    /// Todo 97, family 0x11: gAttachPartEffect installs D_8005CA04 on its node at gAttachPartEffect.c:243-244
    /// and writes the payload words +0x1C/+0x1E/+0x2B (:253-256). Every reader of those words sits
    /// behind the <c>unk20->type == 0x57</c> gate of gHandleBeamSweepEffect.c:99/:105 (the segment
    /// sweep func_8005C344 and the contact spawn func_8005C184), which reads the spawned object's
    /// definition kind at +0x04. This enumerates the kind of every installed column a shipped
    /// action-0x11 half spawns from, across the five retail Precinct Assault missions.
    /// </summary>
    [RetailFact]
    public void NoShippedAttachmentColumnSpawnsTheEmitterKind()
    {
        var missions = Directory.GetFiles(Path.Combine(Disc(), "PA"), "*.MIS");
        Assert.NotEmpty(missions);
        int halves = 0;
        foreach (string path in missions)
        {
            var file = new MisFile(path);
            var factory = SpawnTableFactory.FromMission(file.Bytes);
            foreach (var record in WeaponCatalog.LoadRegistry(file).Values)
            foreach (var half in new[] { record.HalfA, record.HalfB })
            {
                if (half is null || half.Action != 0x11) continue;
                var cell = factory.GetCell(1, (byte)half.SecondaryColumn);
                Assert.NotNull(cell);
                Assert.NotEqual(SpawnTableEntry.KindEmitter, cell!.Type);
                halves++;
            }
        }
        Assert.True(halves > 0, "no shipped action 0x11 half was found");

        // Column 0x64 is installed twice in CONFT row 1 - a kind-0x57 record first, a kind-0x59 one
        // last (8003C2A4.c:68,80-83 replaces the slot) - and the installed kind is the 0x59 one.
        var conft = SpawnTableFactory.FromMission(
            File.ReadAllBytes(Path.Combine(Disc(), "PA", "CONFT.MIS")));
        var bank = EnemySpawnTable.ScanBankRecords(
            File.ReadAllBytes(Path.Combine(Disc(), "PA", "CONFT.MIS")), 1)
            .Where(r => r.Column == 0x64).Select(r => r.Kind).ToArray();
        Assert.Equal(new byte[] { SpawnTableEntry.KindEmitter, 0x59 }, bank);
        Assert.Equal(0x59, conft.GetCell(1, 0x64)!.Type);
    }
}
