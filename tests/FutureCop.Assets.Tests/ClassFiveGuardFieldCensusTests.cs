using FutureCop.Assets;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Census of the tACT source bytes the C decomp maps onto the class-5
/// gStepIdleActorTurn guard fields (todo 253, second attempt):
/// source+0x34 u16 -> obj+0x118 low half (gInitRailSegment, asm/us/main.s:80050EC0-80050EE0,
/// mover+0x3C with the mover block inline at obj+0xDC), source+0x38 u16 -> obj+0x102
/// (asm/us/main.s:800510D8/800510EC, mover+0x26), source+0x18 u16 -> obj+0x1C initial
/// (gInitEntityBase.c:130, the health word the guard reads signed), source+0x46 u8 ->
/// obj+0x118 bits 24..31 (asm/us/main.s:80050ECC-80050ED8; the idle-turn state is
/// obj+0x118 >> 30, i.e. source+0x46 >> 6). Record flags source+0x14 -> obj+0x24
/// (gInitEntityBase.c:131); obj+0x24 &amp; 0x80 makes gApplyEntityBaseDamage.c:48 ignore hits.
/// </summary>
public sealed class ClassFiveGuardFieldCensusTests
{
    [RetailFact]
    public void CensusInitialGuardFieldCombination()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        int total = 0;
        int railFlag2000 = 0;
        int flagAndPositiveOffset = 0;
        int flagAndNegativeHealth = 0;
        int flagAndNonZeroIdleState = 0;
        int flagAndDamageImmune = 0;
        var groundFlagged = new List<string>();
        foreach (string dir in new[] { "CW", "PA" })
        foreach (string path in Directory.GetFiles(Path.Combine(disc, dir), "*.MIS").OrderBy(p => p))
        foreach (var record in MissionEntities.Load(new MisFile(path)))
        {
            if (record.Container is not (EntityContainer.Cact or EntityContainer.Csac) ||
                record.Type is not (5 or 20 or 26 or 28)) continue;
            total++;
            int railLow = record.U16(0x34);
            if ((railLow & 0x4000) != 0)
                groundFlagged.Add($"{dir}/{Path.GetFileName(path)} {record.Container} {record.Type} {record.Id}");
            if ((railLow & 0x2000) == 0) continue;
            railFlag2000++;
            if (unchecked((short)record.U16(0x38)) > 0) flagAndPositiveOffset++;
            if (unchecked((short)record.U16(0x18)) < 0) flagAndNegativeHealth++;
            if ((record.U8(0x46) >> 6) != 0) flagAndNonZeroIdleState++;
            if ((record.Flags & 0x80) != 0) flagAndDamageImmune++;
        }
        Assert.Equal(682, total);
        Assert.Equal(52, railFlag2000);
        Assert.Equal(50, flagAndPositiveOffset);
        // No shipped record starts with a negative obj+0x1C, so the guard cannot fire at spawn.
        Assert.Equal(0, flagAndNegativeHealth);
        // Every flagged record starts in idle-turn state 0 (obj+0x118 >> 30 == 0).
        Assert.Equal(0, flagAndNonZeroIdleState);
        // None of the flagged records carries the obj+0x24 & 0x80 damage-immunity bit.
        Assert.Equal(0, flagAndDamageImmune);
        string[] expectedGround =
        {
            "CW/M1A1.MIS Cact 20 144", "CW/M1A1.MIS Cact 20 145", "CW/M1A1.MIS Cact 20 147",
            "CW/OV.MIS Csac 28 455",
            "CW/UN.MIS Cact 5 200", "CW/UN.MIS Cact 5 201", "CW/UN.MIS Cact 5 203",
            "CW/UN.MIS Cact 5 204", "CW/UN.MIS Cact 5 270", "CW/UN.MIS Cact 5 271",
        };
        Assert.Equal(expectedGround.OrderBy(x => x), groundFlagged.OrderBy(x => x));
    }
}
