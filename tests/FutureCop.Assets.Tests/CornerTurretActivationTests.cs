using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Odd, inactive turrets: the "other gun positions" of Precinct Assault are the sixteen paused corner-turret
/// slots of <c>CONFT.MIS</c>, and their inactivity is the original's paid, script-gated
/// activation, not a missing port path.
/// </summary>
/// <remarks>
/// <para>
/// The type-8 family of CONFT carries 32 <c>Csac</c> records with the same gun/base model pair
/// (Cobj 20/21) and the same attack key 3. Sixteen of them are the "base defender" turrets of the
/// two home pads. The other sixteen are the twin slots of the four neutral corner compounds, at
/// cells (10,16)/(11,16), (10,9)/(11,9), (18,9)/(19,9) and (18,16)/(19,16), and every one of them
/// ships with <c>tSAC</c> +0x10 bit 0 set: the spawner starts paused (80060E74.c:124-136,
/// 800616A0.c:62-73), so no gun stands there at level load.
/// </para>
/// <para>
/// Retail clears that bit only through <c>gApplyRegisteredSpawnerCommand</c> command 0x46 with a
/// non-zero argument (800614BC.c:44-52), and the only caller is script VM opcode 60
/// (<c>gApplySpawnerCommandById</c>, 8006158C.c:41-52, 80069D68.c:394-396). In CONFT the only
/// bytecode that issues <c>SPAWNERCMD(157, 0x46, 1)</c> / <c>(158, 0x46, 1)</c> is the slot-0
/// script of the type-14 pad 150 (RPNS offset 215, <c>tACT</c> header word 9 -> obj+0x94), which is
/// the "buy the corner gun for 2 credits" action: it debits <c>S[25]</c> and bumps <c>S[27]</c>
/// (cap 20). That pad itself loads disabled (<c>tACT</c> +0x28 = 0x36, obj+0xA0 bit 0x10 set) and
/// message 10 refuses every pair while that bit is set
/// (<c>gDispatchTriggerAttachmentEntity.c:104-110</c>). The bit is cleared by command 0x7A with a
/// non-zero argument (<c>gProcessTriggerEntityCommands.c:65-78</c>), which CONFT's compound pad
/// 152 (A0 = 0x06, RPNS offset 327) issues once the payer's <c>S[25]</c> exceeds 29.
/// </para>
/// <para>
/// So the reported "odd and never usable" guns are inert by design until the compound is paid for,
/// and the port already reproduces the whole chain, including the 0x7A enable and the 0x46
/// unpause. These two tests pin that reading: the data shape of the sixteen slots, and the
/// activation walking the production pad, VM and spawner paths with no direct call to any of them.
/// </para>
/// </remarks>
public class CornerTurretActivationTests
{
    private static string Mission => LevelSceneRetirementTests.FindMission()!;

    /// <summary>The sixteen type-8 records whose tSAC +0x10 bit 0 is set (the corner compounds).</summary>
    private static readonly int[] CornerSlots =
        { 45, 85, 157, 158, 162, 176, 180, 182, 184, 198, 199, 202, 203, 217, 220, 224 };

    /// <summary>Type-14 pad of the (10..11, 16..17) compound that sells the gun (A0 = 0x36).</summary>
    private const int CornerTurretPad = 150;

    /// <summary>Type-14 pad of the same compound that clears the turret pad's 0x10 bit (A0 = 0x06).</summary>
    private const int CompoundPad = 152;

    /// <summary>One solo frame with the L1 special edge on even frames (the pad contact gate).</summary>
    private static void Advance(LevelScene scene, int frame)
    {
        scene.Objectives!.Score.Score[0] = 500; // the paid gate of pad 152 needs S[25] > 29
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1,
            (frame % 2 == 0) ? 0x02000000u : 0u, AnalogPad.Digital);
    }

    private static void Stand(LevelScene scene, PurchasePad pad)
    {
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (pad.WorldX, pad.WorldY, pad.WorldZ);
    }

    /// <summary>
    /// CONFT ships 32 type-8 turret records; exactly sixteen start paused, they are the corner
    /// twin slots, and their guns are the same linked prop as the standing family.
    /// </summary>
    [ConftFact]
    public void ConftCornerTurretSlotsAreThePausedHalfOfTheType8Family()
    {
        byte[] data = File.ReadAllBytes(Mission);
        var type8 = MissionEntities.Parse(data).Where(r => r.Type == 8).ToList();
        Assert.Equal(32, type8.Count);
        // Every type-8 record is the linked gun/base pair (gInitObjectFromDef.c:280-301).
        Assert.All(type8, r => Assert.Equal(new[] { 20, 21 },
            r.Resources.Where(x => x.Type == "Cobj").Select(x => x.Id).ToArray()));

        var paused = type8
            .Where(r => (MissionEntities.ReadSpawnerParameters(data, r)!.Value.InitialFlags & 1) != 0)
            .Select(r => r.Id).Order().ToArray();
        Assert.Equal(CornerSlots.Order().ToArray(), paused);

        // The paused half stands on the four neutral compounds, two slots per cell, one per team;
        // the standing half sits on the two home pads.
        var cornerCells = type8.Where(r => paused.Contains(r.Id))
            .Select(r => (Cell: (r.X >> 16, r.Z >> 16), r.Team)).ToList();
        Assert.Equal(8, cornerCells.Select(c => c.Cell).Distinct().Count());
        Assert.All(cornerCells.GroupBy(c => c.Cell), g => Assert.Equal(new[] { 1, 2 },
            g.Select(c => c.Team).Order().ToArray()));
        Assert.All(type8.Where(r => !paused.Contains(r.Id)),
            r => Assert.True((r.X >> 16) is 9 or 20 or 21, $"record {r.Id} is not on a home pad"));

        // The two pads of the (10..11, 16..17) compound: the seller is enabled, the gun pad is not.
        var scene = new LevelScene(Mission) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        var pads = scene.PurchasePads!;
        var seller = pads.FindPad(CompoundPad)!;
        var gunPad = pads.FindPad(CornerTurretPad)!;
        Assert.Equal((PurchasePadKind.TriggerAttachment, (byte)0x06, (short)1, 327),
            (seller.Kind, seller.Flags, seller.TargetId, seller.Script0Offset));
        Assert.True(seller.IsEnabled);
        Assert.Equal((PurchasePadKind.TriggerAttachment, (byte)0x36, (short)12, 215),
            (gunPad.Kind, gunPad.Flags, gunPad.TargetId, gunPad.Script0Offset));
        Assert.False(gunPad.IsEnabled); // obj+0xA0 bit 0x10: message 10 refuses every pair
    }

    /// <summary>
    /// The corner gun is bought at the compound, through the type-14 pads, the RPNS VM and the
    /// registered spawner only: paying the compound's own pad clears the gun pad's 0x10 bit
    /// (command 0x7A), contact with that pad runs its obj+0x94 script, and the script's
    /// <c>SPAWNERCMD(157, 0x46, 1)</c> / <c>(158, 0x46, 1)</c> unpause the two guns so the
    /// spawner emits them as linked type-8 props.
    /// </summary>
    [ConftFact]
    public void CornerGunIsBoughtAtTheCompoundPadAndThenStands()
    {
        var scene = new LevelScene(Mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        scene.EnableFiring();
        // Keep the drone out of the P1 bank: the paid gate reads S[25] and the AI spends from it.
        scene.SkyCaptain!.Drone!.Ai.TickTimer = 100000;
        var spawner = scene.CsacSpawner!;
        var pads = scene.PurchasePads!;

        CsacSpawnerSlot Slot(int id) => spawner.Slots.First(s => s.Record.Id == id);

        // Retail start: the whole corner family is paused and no gun of it stands.
        Assert.All(CornerSlots, id => Assert.Equal(1, Slot(id).Flags & 1));
        Assert.All(CornerSlots, id => Assert.Equal(0, Slot(id).TotalSpawned));
        for (int f = 0; f < 120; f++) Advance(scene, f);
        Assert.DoesNotContain(spawner.SpawnedUnits, u => CornerSlots.Contains(u.RecordId));
        Assert.False(pads.FindPad(CornerTurretPad)!.IsEnabled);

        // Pay the compound: the enabled type-14 pad 152 runs its script, which issues
        // gProcessTriggerEntityCommands 0x7A(1) to the gun pads of both teams. The gun pad shares
        // the cell, so once its 0x10 bit is gone the same walk contacts it and its obj+0x94 script
        // issues command 0x46 (800614BC.c:44-52) to the payer's two slots.
        Stand(scene, pads.FindPad(CompoundPad)!);
        for (int f = 0; f < 240; f++) Advance(scene, f);
        Assert.True(pads.FindPad(CornerTurretPad)!.IsEnabled);
        Assert.Equal(0, Slot(157).Flags & 1);
        Assert.Equal(0, Slot(158).Flags & 1);
        Assert.Equal(new[] { 157, 158 },
            spawner.SpawnedUnits.Where(u => CornerSlots.Contains(u.RecordId)).Select(u => u.RecordId).Order().ToArray());
        // The other team's twin slots of the same two cells stay paused and emit nothing.
        Assert.All(new[] { 85, 162 }, id => Assert.Equal(1, Slot(id).Flags & 1));
        Assert.DoesNotContain(spawner.SpawnedUnits, u => u.RecordId is 85 or 162);

        // Each bought gun is the retail linked prop: the same gun model as the standing family,
        // standing on its type-11 base (Cobj 20/21 of the record).
        foreach (int id in new[] { 157, 158 })
        {
            var unit = spawner.SpawnedUnits.First(u => u.RecordId == id);
            var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
            Assert.Same(scene.ModelById(20), linked.GunModel);
            Assert.Same(scene.ModelById(21), linked.BaseModel);
            Assert.Equal(3, linked.Slot.Definition!.Key);
        }
    }
}
