using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;
using Xunit.Abstractions;

namespace FutureCop.Assets.Tests;

public sealed class FrameScriptProducerTests
{
    private readonly ITestOutputHelper _output;
    public FrameScriptProducerTests(ITestOutputHelper output) => _output = output;

    // 7059 Cact/Csac records. Counting flag + nonempty script yields 190, including 164
    // type-0x24 records; the cull's type exclusion leaves 26, not 26 record matches.
    [RetailFact]
    public void ShippedRecordCensus()
    {
        var counts = new Dictionary<string, int>();
        int total = 0, excludedOutposts = 0;
        string disc = LevelTerrainTests.FindDisc()!;
        foreach (string dir in new[] { "CW", "PA" })
        foreach (string path in Directory.GetFiles(Path.Combine(disc, dir), "*.MIS").OrderBy(p => p))
        {
            var file = new MisFile(path);
            var records = MissionEntities.Load(file);
            total += records.Count;
            var pool = RpnsPool.Extract(file.Bytes);
            foreach (var r in records)
            {
                int script = r.Scripts[2];
                if ((r.Flags & 0x100000) == 0 || pool is null || script < 0 || script >= pool.Length || pool.Bytes[script] == 0) continue;
                if (r.Type == 0x24) excludedOutposts++;
                string name = dir + "/" + Path.GetFileName(path);
                counts[name] = counts.GetValueOrDefault(name) + 1;
                _output.WriteLine($"{name}: {r.Container} type={r.Type} id={r.Id} pos={r.X},{r.Z} flags={r.Flags:X} script={script:X}");
            }
        }
        Assert.Equal(7059, total);
        Assert.Equal(190, counts.Values.Sum());
        Assert.Equal(164, excludedOutposts);
        Assert.Equal(5, counts["CW/LAX1.MIS"]);
        Assert.Equal(6, counts["CW/M3B.MIS"]);
        Assert.Equal(11, counts["CW/M4A1.MIS"]);
        Assert.Equal(4, counts["CW/UN.MIS"]);
        Assert.Equal(32, counts["PA/CONFT.MIS"]);
        Assert.Equal(35, counts["PA/HK.MIS"]);
        Assert.Equal(29, counts["PA/JOKE.MIS"]);
        Assert.Equal(39, counts["PA/OVMP.MIS"]);
        Assert.Equal(29, counts["PA/SLIM.MIS"]);
        Assert.Equal(9, counts.Count);
    }

    [RetailFact]
    public void ShippedM3BActorRunsOnSoloFrame()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M3B.MIS")!);
        scene.EnableObjectives();
        var actor = scene.Entities!.Units.Single(e => e.DispatchType == 26 && e.RecordId == 49);
        Assert.Equal(0x6AC, actor.FrameScript);
        var (x, z) = actor.GroundPosition;
        scene.AttachWalker(new MechBody { X = x, Z = z, Form = 0 });
        var calls = new List<(LiveEntity? Entity, int Script)>();
        scene.ScriptEntryTrace = (entity, script, _, _) => calls.Add((entity, script));
        scene.AdvanceSoloFrame(0, 0, 0, AnalogPad.Digital);
        Assert.Contains((actor, 0x6AC), calls);
    }

    [RetailFact]
    public void ShippedM3BActorRunsOnSplitFrameNearSecondPlayer()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M3B.MIS")!);
        scene.EnableObjectives();
        var actor = scene.Entities!.Units.Single(e => e.DispatchType == 26 && e.RecordId == 49);
        Assert.Equal(0x6AC, actor.FrameScript);
        var (x, z) = actor.GroundPosition;
        scene.AttachWalker(new MechBody { X = x + 0x50000, Z = z, Form = 0 });
        scene.EnableSecondPlayer();
        scene.SecondPlayer!.X = x;
        scene.SecondPlayer.Z = z;
        var calls = new List<(LiveEntity? Entity, int Script)>();
        scene.ScriptEntryTrace = (entity, script, _, _) => calls.Add((entity, script));
        scene.AdvanceSplitFrame(0, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Contains((actor, 0x6AC), calls);
    }

    [RetailFact]
    public void SoloFrameSelectsActorAtInclusiveRangeLimit()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M3B.MIS")!);
        scene.EnableObjectives();
        var actor = scene.Entities!.Units.Single(e => e.DispatchType == 26 && e.RecordId == 49);
        var (x, z) = actor.GroundPosition;
        scene.AttachWalker(new MechBody { X = x + 0x21FFF, Z = z, Form = 0 });
        var calls = new List<(LiveEntity? Entity, int Script)>();
        scene.ScriptEntryTrace = (entity, script, _, _) => calls.Add((entity, script));
        scene.AdvanceSoloFrame(0, 0, 0, AnalogPad.Digital);
        Assert.Contains((actor, 0x6AC), calls);
    }

    [RetailFact]
    public void SoloFrameSharesCooldownAcrossZeroDeltaFrames()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M3B.MIS")!);
        scene.EnableObjectives();
        var actor = scene.Entities!.Units.Single(e => e.DispatchType == 26 && e.RecordId == 49);
        var (x, z) = actor.GroundPosition;
        // Leave actor and flags as loaded; exercise the deadline without advancing the game clock.
        var calls = new List<(LiveEntity? Entity, int Script)>();
        scene.ScriptEntryTrace = (entity, script, _, _) => calls.Add((entity, script));
        scene.AttachWalker(new MechBody { X = x, Z = z, Form = 0 });
        scene.AdvanceSoloFrame(0, 0, 0, AnalogPad.Digital);
        Assert.Contains((actor, 0x6AC), calls);
        calls.Clear();
        scene.AdvanceSoloFrame(0, 0, 0, AnalogPad.Digital);
        Assert.DoesNotContain((actor, 0x6AC), calls);
    }
}
