using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 253, type-20 child slice (pkg 1228 wave 2, worker F): the mounted child's +0x9C script
/// block and the scheduler's target-loss / target-acquisition VM callback, wired through the
/// production path.
/// <para>
/// The carrier copies its tACT header word 11 (<c>Scripts[2]</c>) onto the child as the +0x9C
/// script block under the same flag-byte bit-0x4 gate that copies the +0xA0 attack slot
/// (<c>gInitActorFromSpawn.c:225-230</c>; the port's <c>MountedCarrierChildEntity.SyncSpawnBlock</c>).
/// The block is gated on its first RPNS byte (<c>*unk9C != 0</c>) and run through the global RPNS VM
/// on the scheduler's target-loss (<c>gStepAttackScheduler.c:250-262</c>) and acquisition
/// (<c>gAcquireAttackTarget.c:94-98</c>) gates via <c>EnemyWorld.InterpretEntityScript</c>, which the
/// scene binds to <c>RunEntityScript</c> (<c>LevelSceneArmy.EnableArmyAttackWorld</c>).
/// </para>
/// <para>
/// Shipped-scene census (CW + PA retail discs): 147 Cact/Csac type-20 records; 8 carry a non-empty
/// +0x9C block. <c>CW/M4A1.MIS</c> Cact record 66 (flags 0x0020, target class 1, script offset 1354,
/// first byte 0x92) is driven below to a live acquisition whose script runs through the production
/// VM. Record 4 carries a block too but its descriptor flag 0x100 disables the scheduler
/// (<c>gStepAttackScheduler.c:172-174</c>), so it never reaches the gate; the census therefore reports
/// block presence, not gate reachability, and the witness pins a record that actually reaches it.
/// </para>
/// </summary>
public sealed class Type20ChildScriptBlockTests
{
    private const string M4A1 = "CW/M4A1.MIS";

    /// <summary>
    /// Shipped-scene census of the type-20 +0x9C script word: every Cact/Csac type-20 record's
    /// Scripts[2] offsets into the level RPNS pool; a block is "present" when that first byte is
    /// nonzero (the <c>*unk9C != 0</c> gate). 147 records, 8 present, all in CW (M2C/M4A1).
    /// </summary>
    [RetailFact]
    public void ShippedType20ChildScriptBlocks_Census()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        int type20 = 0, present = 0;
        var presentIds = new List<string>();
        foreach (string dir in new[] { "CW", "PA" })
        foreach (string path in Directory.GetFiles(Path.Combine(disc, dir), "*.MIS").OrderBy(p => p))
        {
            var mis = new MisFile(path);
            var pool = RpnsPool.Extract(mis.Bytes);
            foreach (var record in MissionEntities.Load(mis))
            {
                if (record.Container is not (EntityContainer.Cact or EntityContainer.Csac)) continue;
                if (record.Type != 20) continue;
                type20++;
                int off = record.Scripts.Count > 2 ? record.Scripts[2] : -1;
                if (pool is not null && off >= 0 && off < pool.Length && pool.Bytes[off] != 0)
                {
                    present++;
                    presentIds.Add($"{Path.GetFileName(path)}:{record.Container}:{record.Id}");
                }
            }
        }

        Assert.Equal(147, type20);
        Assert.Equal(8, present);
        // The eight shipped blocks: M2C Csac 585; M4A1 Cact 4/66/250 and Csac 164/399/434/456.
        Assert.Equal(new[]
        {
            "M2C.MIS:Csac:585",
            "M4A1.MIS:Cact:250", "M4A1.MIS:Cact:4", "M4A1.MIS:Cact:66",
            "M4A1.MIS:Csac:164", "M4A1.MIS:Csac:399", "M4A1.MIS:Csac:434", "M4A1.MIS:Csac:456",
        }, presentIds.OrderBy(s => s, StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    /// Production +0x9C copy: the M4A1 Cact type-20 carriers (records 4/66/250) arm their mounted
    /// child through <c>CactClassFiveEntity.SpawnRecord</c> -&gt; <c>ArmChildAttack</c>, and the child's
    /// attack-owner block inherits the carrier's Scripts[2] offset and the pool's first byte. Without
    /// the copy (<c>SyncSpawnBlock</c>) the block is null and both scheduler script gates stay closed.
    /// </summary>
    [RetailFact]
    public void ShippedType20Children_CopyTheCarrierScriptBlock_Word11()
    {
        string path = RetailMissions.Find(M4A1)!;
        var mis = new MisFile(path);
        var pool = RpnsPool.Extract(mis.Bytes)!;
        var records = MissionEntities.Load(mis);
        var scene = new LevelScene(path);
        scene.EnableObjectives();

        foreach (int id in new[] { 4, 66, 250 })
        {
            var record = records.Single(r => r.Container == EntityContainer.Cact && r.Type == 20 && r.Id == id);
            var parent = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == id);
            var child = Assert.IsType<MountedCarrierChildEntity>(parent.Children[0]);
            int off = record.Scripts[2];
            var block = child.AttackOwner?.SpawnBlock;
            Assert.NotNull(block);
            Assert.Equal(off, block!.Offset);
            Assert.Equal(pool.Bytes[off], block.Active);
            Assert.NotEqual(0, block.Active); // the *unk9C != 0 gate is open for these three
        }
    }

    /// <summary>
    /// Production VM callback on acquisition: park the walker inside M4A1 Cact record 66's engagement
    /// box (target class 1 = the player, range 0x1000&lt;&lt;4, cone disabled by HalfAngle0C
    /// 0xFFFF0000) and step the production scene. The child acquires the walker and the scheduler's
    /// on-acquire gate (<c>gAcquireAttackTarget.c:94-98</c>) runs the +0x9C block through the scene's
    /// RPNS VM; the block's first command queues stream request 18, which the scene services as
    /// script event 18. With the +0x9C copy or the callback removed the gate stays closed and no
    /// script event is produced (mutation M-F).
    /// </summary>
    [RetailFact]
    public void Type20ChildAcquisition_RunsTheScriptBlockThroughTheProductionVm()
    {
        string path = RetailMissions.Find(M4A1)!;
        var scene = new LevelScene(path) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var parent = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == 66);
        var child = Assert.IsType<MountedCarrierChildEntity>(parent.Children[0]);
        var slot = child.Attack!.Slot;
        Assert.NotNull(child.AttackOwner?.SpawnBlock); // the +0x9C copy gates the script call

        var events = new List<int>();
        scene.OnScriptEvent += e => events.Add(e);

        for (int i = 0; i < 60 && slot.Target18 is null; i++)
        {
            // 6000 units ahead on the carrier's facing row: inside the 0x10000 range box and the
            // disabled cone, the same park the type-26 scheduler witness uses.
            scene.Walker!.X = parent.X + (int)((long)parent.DirX * 6000 >> 16);
            scene.Walker.Y = parent.Y;
            scene.Walker.Z = parent.Z + (int)((long)parent.DirZ * 6000 >> 16);
            scene.AttachWalker(scene.Walker);
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        }

        Assert.NotNull(slot.Target18);                 // the child acquired the walker
        Assert.Equal(1, slot.Target18!.Id);            // player candidate id 1
        Assert.Contains(18, events);                   // the +0x9C block ran through the production VM
    }
}