using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 203: the map-zone loader installs a record whose script is empty and draws one random per
/// installed zone. The original keeps the record, runs the empty script (which returns at once) and
/// ends with <c>node-&gt;f16 = func_80019668() &amp; 0xFF</c>
/// (<c>src/game/gameplay-ai/gLoadMapZone.c:110-143</c>); the trigger-attachment sibling
/// <c>gInitTriggerAttachmentEntity.c:100-158</c> has no script test either. Because the same
/// generator feeds the zone rescan jitter (80031DE8.c:149), one dropped record shifts every later
/// draw of the mission.
///
/// RED arm: restoring the "first script byte is 0" condition of
/// <see cref="PurchasePadSystem.LoadFromMission"/> installs 65 zones on <c>CW/M3B.MIS</c> instead of
/// 67 and drops <c>Cact</c> 212, which turns both tests below red.
/// </summary>
public sealed class PadLoaderRecordsTests
{
    private static string? FindMission(string relative)
    {
        string? disc = LevelTerrainTests.FindDisc();
        if (disc is null) return null;
        string path = Path.Combine(disc, relative);
        return File.Exists(path) ? path : null;
    }

    /// <summary>Loads a mission the way the running game does: the scene builds the pad system from
    /// the mission bytes and its own entity world, spawner and generator.</summary>
    private static PurchasePadSystem LoadScene(string relative)
    {
        var scene = new LevelScene(FindMission(relative)!) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        return scene.PurchasePads!;
    }

    /// <summary>
    /// <c>CW/M3B.MIS</c> carries two map-zone records (<c>Cact</c> 212 and 247) whose <c>+0x24</c>
    /// word points at a zero byte of the RPNS pool. The loader must install them like every other
    /// zone and draw one <c>func_80019668()</c> value for them.
    /// </summary>
    [RetailFact]
    public void M3BInstallsAllSixtySevenMapZonesIncludingTheEmptyScriptRecords()
    {
        var pads = LoadScene("CW/M3B.MIS");
        var zones = pads.Pads.Where(p => p.Kind == PurchasePadKind.MapZone).ToList();

        Assert.Equal(67, zones.Count);
        // One draw per installed zone, in record order (800319D4.c:142): the counter of the loader's
        // own seam must agree with the number of nodes it installed.
        Assert.Equal(zones.Count, pads.ZoneLoadDraws);
        Assert.Equal(67, pads.ZoneLoadDraws);

        foreach (int id in new[] { 212, 247 })
        {
            var pad = pads.FindPad(id);
            Assert.NotNull(pad);
            Assert.Equal(PurchasePadKind.MapZone, pad.Kind);
            // The script word is in range but its first byte is the empty script: this is the shape
            // the removed condition used to drop.
            Assert.InRange(pad.Script0Offset, 0, pads.Pool.Length - 1);
            Assert.Equal(0, pads.Pool.Bytes[pad.Script0Offset]);
        }
    }

    /// <summary>
    /// <c>CW/M1A1.MIS</c> carries the type-14 trigger attachment <c>Cact</c> 297 with the same shape:
    /// its slot-0 word points at a zero byte, so the record used to be dropped as well.
    /// </summary>
    [RetailFact]
    public void M1A1InstallsTheEmptyScriptTriggerAttachment()
    {
        var pads = LoadScene("CW/M1A1.MIS");
        var zones = pads.Pads.Where(p => p.Kind == PurchasePadKind.MapZone).ToList();

        var pad = pads.FindPad(297);
        Assert.NotNull(pad);
        Assert.Equal(PurchasePadKind.TriggerAttachment, pad.Kind);
        Assert.InRange(pad.Script0Offset, 0, pads.Pool.Length - 1);
        Assert.Equal(0, pads.Pool.Bytes[pad.Script0Offset]);
        // The map-zone side of the same mission is complete as well.
        Assert.Equal(46, zones.Count);
        Assert.Equal(zones.Count, pads.ZoneLoadDraws);
    }
}
