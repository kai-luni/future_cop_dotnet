using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Heavy-unit purchase census: the heavy tank and the large aircraft are bought at <c>Cact</c> type-14 trigger
/// attachments, not at the type-95 map zones of the small units. This pins the four heavy records of
/// every shipped Precinct Assault mission - the pads the player stands on, the slot-0 purchase script
/// each one runs, the <c>Csac</c> unit template that script spends credits on, and the one-shot
/// <c>Cfun</c> timer that opens the pad once the owning player's score word is above 49.
/// </summary>
/// <remarks>
/// <para>
/// The pads load through the production loader <see cref="PurchasePadSystem.LoadFromMission"/>, which
/// <c>LevelScene</c> also calls (<c>LevelScene.cs:898</c>); the entity records come from
/// <see cref="MissionEntities"/>. The type-14 init copies tACT <c>+0x24</c> shifted four bits into the
/// radii and <c>+0x28/+0x29/+0x2A</c> into the behaviour flags, selector and matched entity id
/// (<c>gInitTriggerAttachmentEntity.c:111-115</c>), so 409 becomes a 6544-unit box and 0x16 means
/// "closed (bit 0x10) unless the player is a walker (bit 0x04), no slot-2 script (bit 0x20)".
/// </para>
/// <para>
/// The purchase script itself is what spends the credits: it checks the owning player's bank and the
/// unit latch, requests the unit burst, subtracts 50 and sets the latch
/// (<c>gInterpretEntityScript.c:219-241,279-281,334-342,379-397</c>,
/// <c>gApplyRegisteredSpawnerCommand.c:57-86</c>). This file is data coverage - the executed enable
/// and purchase paths are in <c>HeavyUnitOtherMapsTests</c>, <c>HeavyUnitPurchaseEnableTests</c> and
/// <c>PadEnableFrameDelayTests</c>.
/// </para>
/// </remarks>
public sealed class HeavyUnitRecordCensusTests
{
    /// <summary>
    /// One mission's heavy pads in P1 tank / P1 aircraft / P2 tank / P2 aircraft order: the pad ids,
    /// their slot-0 script offsets, the <c>Csac</c> unit ids those scripts buy, the P1 unit models,
    /// and the trigger/action offsets of the P1 and P2 <c>Cfun</c> timers (T30/T31).
    /// </summary>
    private sealed record Row(
        string Mission, int[] Pads, int[] Scripts, int[] Units,
        int TankModel, int AircraftModel,
        int TankTrigger, int TankAction, int AircraftTrigger, int AircraftAction);

    private static readonly Row[] Shipped =
    {
        new("CONFT.MIS", new[] { 47, 51, 53, 55 }, new[] { 0x63F, 0x65F, 0x67F, 0x69F },
            new[] { 7, 8, 57, 6 }, 37, 42, 0x33D, 0x342, 0x353, 0x358),
        new("OVMP.MIS", new[] { 47, 51, 53, 55 }, new[] { 0x63B, 0x65B, 0x67B, 0x69B },
            new[] { 7, 8, 57, 6 }, 36, 41, 0x34E, 0x353, 0x364, 0x369),
        new("HK.MIS", new[] { 47, 51, 53, 55 }, new[] { 0x657, 0x677, 0x697, 0x6B7 },
            new[] { 7, 8, 57, 6 }, 36, 41, 0x342, 0x347, 0x358, 0x35D),
        new("SLIM.MIS", new[] { 8, 10, 14, 6 }, new[] { 0x695, 0x6B5, 0x649, 0x675 },
            new[] { 17, 24, 23, 5 }, 36, 42, 0x330, 0x335, 0x346, 0x34B),
        new("JOKE.MIS", new[] { 8, 10, 14, 6 }, new[] { 0x695, 0x6B5, 0x649, 0x675 },
            new[] { 17, 24, 23, 5 }, 35, 41, 0x330, 0x335, 0x346, 0x34B),
    };

    /// <summary>tACT <c>+0x24</c>: the trigger radius, shifted four bits by the init (6544 world units).</summary>
    private const int Radius = 409 << 4;

    /// <summary>tACT <c>+0x28</c>: closed, walker-only, and without a slot-2 script.</summary>
    private const int Flags = 0x16;

    [RetailFact]
    public void EveryShippedMissionCarriesTheSameFourHeavyPurchaseRecords()
    {
        foreach (var row in Shipped)
        {
            string mission = row.Mission;
            byte[] bytes = File.ReadAllBytes(Path.Combine(LevelTerrainTests.FindDisc()!, "PA", mission));
            var records = MissionEntities.Parse(bytes);
            var pads = PurchasePadSystem.LoadFromMission(bytes)!;
            Assert.NotNull(pads);

            for (int i = 0; i < row.Pads.Length; i++)
            {
                int id = row.Pads[i];
                var pad = pads.FindPad(id)!;
                Assert.NotNull(pad);
                // The heavy units are type-14 trigger attachments; the small ones of the same maps are
                // type-95 map zones (CONFT 106/107, gLoadMapZone.c vs gInitTriggerAttachmentEntity.c).
                Assert.Equal(PurchasePadKind.TriggerAttachment, pad.Kind);
                Assert.Equal(id, pad.RecordId);
                Assert.Equal(Flags, pad.Flags);
                Assert.False(pad.IsEnabled, $"{mission} pad {id} starts closed (bit 0x10)");
                Assert.True(pad.RequiresWalkerMode, $"{mission} pad {id} rejects hover mode (bit 0x04)");
                // gTestEntityFieldMatch.c:76-81 selects on player id 12/16 with field selector 2.
                Assert.Equal(2, pad.MatchSelector);
                Assert.Equal(i < 2 ? 12 : 16, pad.TargetId);
                // gInitTriggerAttachmentEntity.c:111-115: radius << 4 into +0x68/+0x6C/+0x6E.
                Assert.Equal((Radius, Radius, Radius), (pad.ExtentX, pad.ExtentY, pad.ExtentZ));
                // No pad carries bit 0x20, so gProcessTriggerEntityCommands.c:70-79 never runs the
                // slot-2 script an enable would otherwise execute; the enable only clears bit 0x10.
                Assert.Equal(row.Scripts[i], pad.Script0Offset);
                Assert.Equal(0, pad.Flags & 0x20);

                var record = Assert.Single(records, r => r.Container == EntityContainer.Cact && r.Id == id);
                Assert.Equal(14, record.Type);
                // Header word +0x24 is the slot-0 script the loader copies into the pad
                // (gInitTriggerAttachmentEntity.c:100-158, gLoadMapZone.c:115).
                Assert.Equal(row.Scripts[i], Assert.Single(record.Scripts.Take(1)));
            }

            // The unit templates those scripts buy: type 28 is the heavy ground unit, type 9 the flyer
            // (gGetEntityHandlerForType.c; both install the attack handler in func_8002AE54:253).
            for (int i = 0; i < row.Units.Length; i++)
            {
                int unitId = row.Units[i];
                var unit = Assert.Single(records, r => r.Container == EntityContainer.Csac && r.Id == unitId);
                Assert.Equal(i % 2 == 0 ? 28 : 9, unit.Type);
            }
            // The P1 pair carries the mission's own models: CONFT's type-9 model 42 is not one of the
            // map's helicopters (type 9 model 22), so "large aircraft" is this record.
            Assert.Equal(row.TankModel,
                Assert.Single(records, r => r.Container == EntityContainer.Csac && r.Id == row.Units[0]).Model());
            Assert.Equal(row.AircraftModel,
                Assert.Single(records, r => r.Container == EntityContainer.Csac && r.Id == row.Units[1]).Model());

            // The enable action: both timers hold count 1 and send op-56 command 0x7A arg 1 to the pair
            // of the respective player (gInterpretEntityScript.c:379-384, gSendCommandByTag.c:58-62).
            var t30 = pads.Timers[30];
            var t31 = pads.Timers[31];
            Assert.Equal((row.TankTrigger, row.TankAction), (t30.TriggerOffset, t30.ActionOffset));
            Assert.Equal((row.AircraftTrigger, row.AircraftAction), (t31.TriggerOffset, t31.ActionOffset));
            Assert.Equal((1, 1), (t30.Count, t31.Count));
            // gLoadScriptTimers.c:83-94: the raw periods 300/305 and 150/153 are multiplied by five.
            Assert.Equal(row.Pads[0] is 47 ? 1500 : 750, t30.Period);
            Assert.Equal(row.Pads[0] is 47 ? 1525 : 765, t31.Period);
        }
    }
}
