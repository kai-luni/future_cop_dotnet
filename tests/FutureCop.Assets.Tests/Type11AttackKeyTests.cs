using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 102: what retail does with attack key <c>0</c> on a type-11 record, decided from the C and
/// the shipped data.
/// </summary>
/// <remarks>
/// <para>
/// The lookup itself is unambiguous: <c>func_8005FF70</c> returns -1 for a key no definition
/// carries (8005FF70.c:41), and <c>func_80060668</c> turns that into
/// <c>&amp;D_800A2300[-1] = 0x800A22D0</c> (asm main.s:93834-93840, entry stride 0x30), a cleared
/// BSS window - the phantom entry of <see cref="AttackDefinition.Phantom"/>. Its descriptor type
/// byte (+0x01) and its +0x02 word - the source of the +0x20 gate - are both 0, and
/// <c>func_80060238</c> returns without firing on either (80060238.c:169-176).
/// </para>
/// <para>
/// A type-11 entity never reaches that code: its handler <c>gHandleType11EntityMessages</c>
/// (8002DEA8.c:60-100) runs <c>gInitType11Entity</c> on message 2, and neither that initializer
/// (8002DEA8's init) nor the base spawn <c>gEntityBaseHandler(2,...)</c> / <c>func_8002A5F4</c>
/// calls <c>func_80060668</c>. The install sites are the per-type arms only - type 5
/// (800378BC.c:103), the linked type 8 (asm 0x8002CA44-0x8002CA4C), type 9 (80032180.c:205),
/// type 27 (gSetupType27Entity.c:125), type 28 (800397AC.c:31-38) and type 37 (gInitStrategicDrone
/// two slots). So the +0x24 attack descriptor of a type-11 record is dead data: key 0 there is a
/// slot that is never installed, and the port's "no slot, never fires" is the retail outcome.
/// </para>
/// </remarks>
public sealed class Type11AttackKeyTests
{
    private static string Mission => LevelSceneRetirementTests.FindMission()!;

    /// <summary>CONFT request id the audit cites; type 11, attack key 0.</summary>
    private const int ConftType11Record = 146;

    [ConftFact]
    public void Type11RecordsCarryAttackKeyZeroAndNoDefinitionUsesKeyZero()
    {
        byte[] data = File.ReadAllBytes(Mission);
        var type11 = MissionEntities.Parse(data).Where(r => r.Type == 11).ToList();

        // The twelve spawner-placed type-11 props of CONFT (ids 43, 48, 49, 50, 52, 54, 56, 60, 74,
        // 146, 186, 208) all carry attack key 0 at descriptor +0x24. The 24 map-placed type-11 props
        // carry the same descriptor: 21 of them key 0 and three (Cact 256-258) key 1.
        var csac = type11.Where(r => r.Container == EntityContainer.Csac).ToList();
        Assert.Equal(12, csac.Count);
        Assert.All(csac, r => Assert.Equal(0, BinaryPrimitives.ReadInt16LittleEndian(r.Source.AsSpan(0x24))));

        var cact = type11.Where(r => r.Container == EntityContainer.Cact).ToList();
        Assert.Equal(24, cact.Count);
        Assert.Equal(21, cact.Count(r => BinaryPrimitives.ReadInt16LittleEndian(r.Source.AsSpan(0x24)) == 0));
        Assert.Equal(3, cact.Count(r => BinaryPrimitives.ReadInt16LittleEndian(r.Source.AsSpan(0x24)) == 1));

        var table = AttackDefinitionLoader.LoadFromMission(data);
        Assert.Equal(9, table.Count);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, table.Entries.Select(d => d.Key));
        Assert.DoesNotContain(table.Entries, d => d.Key == 0);
    }

    [ConftFact]
    public void Type11RecordInstallsNoAttackSlotAndCannotFire()
    {
        byte[] data = File.ReadAllBytes(Mission);
        EntityRecord record = MissionEntities.Parse(data).First(r =>
            r.Container == EntityContainer.Csac && r.Id == ConftType11Record);
        Assert.Equal(11, record.Type);
        var table = AttackDefinitionLoader.LoadFromMission(data);

        // The dispatch of func_8002AE54 maps 11 to gHandleType11EntityMessages (8002AE54.c:53-105),
        // which owns no attack arm: ArmyTypeHandler.Create handles types 5/9/28 only and returns
        // null, i.e. no +0xA0 slot is installed from the record's +0x24 descriptor.
        Assert.Equal(EntityHandlerKind.Type11, EntityTypeDispatch.ResolveHandler(record.Type));
        Assert.Null(ArmyTypeHandler.Create(record, table));

        // And through the production spawn path the unit carries neither an army slot nor the
        // linked type-8 turret object.
        var scene = new LevelScene(Mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var spawner = scene.CsacSpawner!;
        spawner.GatePredicate = (slot, _) => slot.Record.Id == ConftType11Record;
        Assert.True(spawner.ApplyCommandById(ConftType11Record, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

        SpawnedCsacUnit unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == ConftType11Record));
        Assert.Null(unit.ArmyHandler);
        Assert.Null(unit.LinkedTurret);

        // Park the walker on the outpost and run frames: nothing in the unit can acquire or fire.
        scene.Walker!.X = unit.X;
        scene.Walker.Y = unit.Y;
        scene.Walker.Z = unit.Z;
        scene.AttachWalker(scene.Walker);
        for (int i = 0; i < 60; i++)
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        Assert.Null(unit.ArmyHandler);
        Assert.Null(unit.LinkedTurret);
    }
}
