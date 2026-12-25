using FutureCop.Assets;
using FutureCop.Game;
using Xunit;
using Xunit.Abstractions;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Disc census for the todo-248 residuals: the D_800A8DC0 actor collision candidate list, the
/// func_80051EB8 2D branch (mask bit 0), the owner + 0xB8 |= 0x10 mark and the obj + 0x1A contact
/// damage word. PlayerCollisionCandidates is the port's producer; this census pins what the shipped
/// records feed it with.
/// </summary>
/// <remarks>
/// <para>
/// The retail producer chain runs every session frame: gRunHudPassOnScratchpad (func_80026D5C, called
/// from gRunSoloSessionFrame func_800271A4 and gRunSessionFrame func_80027510) calls
/// gUpdateViewCollisionGrid (func_80062FB4), which clears the count byte of both 0x44-byte buckets of
/// D_800A8DC0 (gUpdateViewCollisionGrid.c:90), rebuilds the view grid through func_80062C3C /
/// func_80062874 and calls the sweep func_80062614 last (:91). The grid passes walk the entity table
/// D_800A8F90 and bucket every entity whose flags lack bit 4, plus any entity carrying bit 0x100 even
/// without a coverage hit (gBuildSingleViewObjectGrid.c, gBuildDualViewObjectListsAndGrid.c, "Confirmed"
/// item 5/6). The sweep (gSweepCollisionGridPairs.c) pairs the cells through func_800623FC /
/// func_80062504, which gate on combined flags &amp; 0x2200 and let a flag-0x800000 entity veto the pair
/// through its message 10 (gProcessCellCollisionPairs.c, gProcessAdjacentCellCollisionPairs.c).
/// </para>
/// <para>
/// func_800620D8 (gTestEntityPairCollision.c:76-89) then appends {id, target} to
/// gPlayerCollisionCandidates[owner->info->index] when the combined flags carry 0x200, carry both bits
/// of 0x40000040 and the 3D distance minus both radii is below 0x1800, with owner the type-1 side
/// (:77). The consumer is the candidate loop of func_8005220C (gCheckPlayerContactHits.c:125-133: up to
/// 8 entries, skipped when entry->id != target->id), which calls func_80052098 with the player info
/// coord against the candidate's entity coord (:131) - the rival branch at :135-138 uses the rival's
/// info coord instead. func_80052098 (gResolvePlayerContactHit.c:93-99) runs func_80061CAC, then hands
/// other->unk1A (obj + 0x1A) to func_80058378 as the damage amount (:98) and the mask to func_80051EB8
/// (:99). func_80061CAC mode 1 returns (1 &lt;&lt; (31-n)) | 1 - mask bit 0 set, the 2D branch of
/// func_80051EB8 (gApplyPlayerModelCollisionPush.c:113-131) - and mode 3 keeps bit 0 clear; both paths
/// end with owner + 0xB8 |= 0x10 (:169), the same byte the on-foot tick tests nonzero to run
/// func_80052E28 and clear (gTickOnFootPhysics.c:445-455) and the hover tick reads for the 19/17 shift,
/// the 0x6000 scale, the steer and the clear (gTickHoverPhysics.c:282-294).
/// </para>
/// <para>
/// The player entity itself is a dispatch-type-1 record (class-1 handler func_8005908C,
/// gHandlePlayerEntityMsg.c). gInitEntityBase copies the record words (flags src + 0x14 -> obj + 0x24
/// less bit 0x400000, bit 0x80 raising 0x01000000, gInitEntityBase.c:133-137; contact word src + 0x1A
/// -> obj + 0x1A, :131), and gInitPlayerUnit then forces the player flags to
/// (flags &amp; 0xFEFFFFAE) | 0x40800300 with |= 8 (gInitPlayerUnit.c:204-207), which clears bit 0x40
/// and sets 0x40000000, 0x800000, 0x200, 0x100 and 0x08. Player-versus-player pairs therefore never
/// satisfy the 0x40000040 append gate (the rival branch covers them), while a player near any
/// flag-0x40 record can append - and this census counts those records on the shipped disc.
/// </para>
/// </remarks>
public sealed class PlayerContactCandidateCensusTests
{
    private readonly ITestOutputHelper _output;
    public PlayerContactCandidateCensusTests(ITestOutputHelper output) => _output = output;

    /// <summary>obj + 0x24 after gInitEntityBase.c:133-137 (the MapObjectRegistry.cs:806 form).</summary>
    private static uint BaseFlags(uint source)
    {
        uint flags = source & 0xFFBFFFFFu;
        if ((flags & 0x80u) != 0) flags |= 0x01000000u;
        return flags;
    }

    /// <summary>obj + 0x24 of a player after gInitPlayerUnit.c:204-207.</summary>
    private static uint PlayerFlags(uint source)
    {
        uint flags = (BaseFlags(source) & 0xFEFFFFAEu) | 0x40800300u;
        return flags | 8u;
    }

    private static IEnumerable<(string Mission, MisFile File)> ShippedMissions()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        foreach (string dir in new[] { "CW", "PA" })
        foreach (string path in Directory.GetFiles(Path.Combine(disc, dir), "*.MIS").OrderBy(p => p))
            yield return (dir + "/" + Path.GetFileName(path), new MisFile(path));
    }

    [RetailFact]
    public void ShippedMissionsCarryContactCandidateFlagRecords()
    {
        var totals = new SortedDictionary<string, int>();
        var carriers = new SortedDictionary<string, int>();
        var byType = new SortedDictionary<int, int>();
        foreach (var (mission, file) in ShippedMissions())
        {
            foreach (var r in MissionEntities.Load(file))
            {
                totals[mission] = totals.GetValueOrDefault(mission) + 1;
                if ((BaseFlags(r.Flags) & 0x40u) == 0) continue;
                carriers[mission] = carriers.GetValueOrDefault(mission) + 1;
                byType[r.Type] = byType.GetValueOrDefault(r.Type) + 1;
            }
        }
        foreach (var (mission, count) in totals)
            _output.WriteLine($"{mission} records={count} flag40={carriers.GetValueOrDefault(mission)}");
        foreach (var (type, count) in byType) _output.WriteLine($"type {type} flag40={count}");

        // Record totals per mission (CW/FE.MIS carries no entity records at all).
        Assert.Equal(0, totals.GetValueOrDefault("CW/FE.MIS"));
        Assert.Equal(412, totals["CW/LAX1.MIS"]);
        Assert.Equal(379, totals["CW/LAX2.MIS"]);
        Assert.Equal(481, totals["CW/M1A1.MIS"]);
        Assert.Equal(820, totals["CW/M2C.MIS"]);
        Assert.Equal(374, totals["CW/M3A.MIS"]);
        Assert.Equal(474, totals["CW/M3B.MIS"]);
        Assert.Equal(668, totals["CW/M4A1.MIS"]);
        Assert.Equal(911, totals["CW/OV.MIS"]);
        Assert.Equal(546, totals["CW/UN.MIS"]);
        Assert.Equal(374, totals["PA/CONFT.MIS"]);
        Assert.Equal(592, totals["PA/HK.MIS"]);
        Assert.Equal(378, totals["PA/JOKE.MIS"]);
        Assert.Equal(265, totals["PA/OVMP.MIS"]);
        Assert.Equal(385, totals["PA/SLIM.MIS"]);
        Assert.Equal(7059, totals.Values.Sum());

        // Records whose obj + 0x24 carries the func_800620D8.c:76 append bit 0x40.
        Assert.Equal(0, carriers.GetValueOrDefault("CW/FE.MIS"));
        Assert.Equal(302, carriers["CW/LAX1.MIS"]);
        Assert.Equal(297, carriers["CW/LAX2.MIS"]);
        Assert.Equal(333, carriers["CW/M1A1.MIS"]);
        Assert.Equal(293, carriers["CW/M2C.MIS"]);
        Assert.Equal(251, carriers["CW/M3A.MIS"]);
        Assert.Equal(210, carriers["CW/M3B.MIS"]);
        Assert.Equal(435, carriers["CW/M4A1.MIS"]);
        Assert.Equal(239, carriers["CW/OV.MIS"]);
        Assert.Equal(278, carriers["CW/UN.MIS"]);
        Assert.Equal(167, carriers["PA/CONFT.MIS"]);
        Assert.Equal(250, carriers["PA/HK.MIS"]);
        Assert.Equal(141, carriers["PA/JOKE.MIS"]);
        Assert.Equal(150, carriers["PA/OVMP.MIS"]);
        Assert.Equal(143, carriers["PA/SLIM.MIS"]);
        Assert.Equal(3489, carriers.Values.Sum());

        // The same carriers by dispatch type, disc-wide.
        Assert.Equal(28, byType[1]);
        Assert.Equal(127, byType[5]);
        Assert.Equal(221, byType[6]);
        Assert.Equal(348, byType[8]);
        Assert.Equal(76, byType[9]);
        Assert.Equal(10, byType[10]);
        Assert.Equal(928, byType[11]);
        Assert.Equal(5, byType[12]);
        Assert.Equal(121, byType[20]);
        Assert.Equal(128, byType[25]);
        Assert.Equal(30, byType[26]);
        Assert.Equal(49, byType[27]);
        Assert.Equal(31, byType[28]);
        Assert.Equal(99, byType[30]);
        Assert.Equal(1, byType[31]);
        Assert.Equal(127, byType[32]);
        Assert.Equal(8, byType[33]);
        Assert.Equal(164, byType[36]);
        Assert.Equal(18, byType[37]);
        Assert.Equal(32, byType[87]);
        Assert.Equal(15, byType[88]);
        Assert.Equal(213, byType[89]);
        Assert.Equal(51, byType[90]);
        Assert.Equal(96, byType[91]);
        Assert.Equal(70, byType[92]);
        Assert.Equal(177, byType[93]);
        Assert.Equal(11, byType[94]);
        Assert.Equal(177, byType[95]);
        Assert.Equal(125, byType[96]);
        Assert.Equal(3, byType[98]);
        Assert.Equal(30, byType.Count);
    }

    [RetailFact]
    public void PlayerRecordsDeriveRuntimeFlagsWithoutTheCandidateBit()
    {
        var players = new List<(string Mission, EntityRecord Record)>();
        foreach (var (mission, file) in ShippedMissions())
        foreach (var r in MissionEntities.Load(file))
            if (r.Type == 1) players.Add((mission, r));

        // Two class-1 records per playable mission; the front end has none.
        Assert.Equal(28, players.Count);
        foreach (var group in players.GroupBy(p => p.Mission))
            Assert.Equal(2, group.Count());

        // Every player record carries the candidate bit 0x40 in its source flags, and gInitPlayerUnit
        // clears it: the runtime word keeps 0x40000000 (the append gate half), 0x800000 (the
        // message-10 veto flag), 0x200 (the pair gate) and 0x100 (the grid inclusion bit) but never
        // 0x40, so player-versus-player pairs cannot append and only the rival branch tests them.
        Assert.Equal(28, players.Count(p => (p.Record.Flags & 0x40u) != 0));
        Assert.Equal(5, players.Select(p => p.Record.Flags).Distinct().Count());
        foreach (var (mission, r) in players)
        {
            uint runtime = PlayerFlags(r.Flags);
            Assert.Equal(0u, runtime & 0x40u);
            Assert.NotEqual(0u, runtime & 0x40000000u);
            Assert.NotEqual(0u, runtime & 0x800000u);
            Assert.NotEqual(0u, runtime & 0x200u);
            Assert.NotEqual(0u, runtime & 0x100u);
            Assert.NotEqual(0u, runtime & 8u);
            _output.WriteLine($"{mission} id {r.Id} srcFlags 0x{r.Flags:X8} runtime 0x{runtime:X8} w1A {r.U16(0x1A)}");
        }

        // The contact word src + 0x1A the base init copies to obj + 0x1A (gInitEntityBase.c:131):
        // 5 on the three launch missions, 1 everywhere else.
        Assert.Equal(6, players.Count(p => p.Record.U16(0x1A) == 5));
        Assert.Equal(22, players.Count(p => p.Record.U16(0x1A) == 1));
        Assert.Equal(3, players.Where(p => p.Record.U16(0x1A) == 5).Select(p => p.Mission).Distinct().Count());
    }

    /// <summary>
    /// func_80061CAC reaches mode 1 - mask bit 0, the 2D branch of func_80051EB8 - only for a candidate
    /// whose model lacks bit 27 of +0x0C (a null model binds radius 0 and never overlaps the player's
    /// zero box). Every shipped model carries the bit, so on this disc a contact always takes mode 3.
    /// </summary>
    [RetailFact]
    public void EveryShippedModelCarriesTheCollisionPartBit()
    {
        int models = 0;
        foreach (var (mission, file) in ShippedMissions())
        foreach (var model in file.Models)
        {
            models++;
            Assert.True(model.UsesCollisionParts, $"{mission} model {model.Id} would select func_80061CAC mode 1");
        }
        _output.WriteLine($"models={models}");
        Assert.True(models > 1000);
    }

    [RetailFact]
    public void ContactDamageWordsAreShippedNonZero()
    {
        var nonzero = new SortedDictionary<string, int>();
        foreach (var (mission, file) in ShippedMissions())
        foreach (var r in MissionEntities.Load(file))
            if (r.U16(0x1A) != 0) nonzero[mission] = nonzero.GetValueOrDefault(mission) + 1;

        foreach (var (mission, count) in nonzero) _output.WriteLine($"{mission} nonzeroW1A={count}");

        // Records whose obj + 0x1A contact damage word (the func_80052098.c:98 amount) is non-zero.
        Assert.Equal(0, nonzero.GetValueOrDefault("CW/FE.MIS"));
        Assert.Equal(247, nonzero["CW/LAX1.MIS"]);
        Assert.Equal(241, nonzero["CW/LAX2.MIS"]);
        Assert.Equal(198, nonzero["CW/M1A1.MIS"]);
        Assert.Equal(538, nonzero["CW/M2C.MIS"]);
        Assert.Equal(153, nonzero["CW/M3A.MIS"]);
        Assert.Equal(154, nonzero["CW/M3B.MIS"]);
        Assert.Equal(319, nonzero["CW/M4A1.MIS"]);
        Assert.Equal(626, nonzero["CW/OV.MIS"]);
        Assert.Equal(273, nonzero["CW/UN.MIS"]);
        Assert.Equal(92, nonzero["PA/CONFT.MIS"]);
        Assert.Equal(295, nonzero["PA/HK.MIS"]);
        Assert.Equal(140, nonzero["PA/JOKE.MIS"]);
        Assert.Equal(60, nonzero["PA/OVMP.MIS"]);
        Assert.Equal(145, nonzero["PA/SLIM.MIS"]);
        Assert.Equal(3481, nonzero.Values.Sum());
        Assert.Equal(14, nonzero.Count);
    }
}
