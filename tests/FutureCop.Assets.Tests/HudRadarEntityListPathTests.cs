using FcMainMenu;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 343 (attempt 2): the production HUD radar path, driven end to end from the live entity
/// world through <see cref="MenuFlow.BuildHud"/> -> <see cref="LevelScene.BuildRadarFrame"/> ->
/// <see cref="HudDraw.Draw"/> -> <see cref="RadarMarkers.DrawBlips"/> -> EmitBlip, mirrors the
/// retail <c>func_8004EDC8</c> walk and not the map-screen <c>func_8004ED18</c> walk.
/// </summary>
/// <remarks>
/// <para>
/// Retail has two radar entity walks over the same entity block layout. The map-screen walk
/// <c>func_8004ED18</c> (<c>gDrawMapRadarBlips</c>, <c>gDrawMapRadarBlips.c:39-49</>; asm
/// <c>main.s:73823-73871</c>) follows the unit list <c>D_8009FA40</c> and gates each entity on
/// <c>+8 &gt; 0</c> (<c>main.s:73836</c>), <c>+0x23 != 0</c> (<c>main.s:73840</c>),
/// <c>+0x24 &amp; 0x30 == 0</c> (<c>main.s:73844</c>) and <c>+0x28 != 0</c> (<c>main.s:73849</c>),
/// then calls <c>func_80065834</c> (<c>main.s:73855</c>). The production HUD walk
/// <c>func_8004EDC8</c> (<c>gDrawTargetMarkers</c>, <c>gDrawTargetMarkers.c:71-77</>; asm
/// <c>main.s:73875-74017</c>), called from <c>func_80047F30</c> after <c>func_8005AB8C</c>, instead
/// loads the count from <c>D_800A8F90</c> (<c>main.s:73920</c>) and walks the <c>D_800A8F98</c>
/// active-cull pointer table in index order with the gates <c>+8 &gt; 0</c> (<c>main.s:73929</c>),
/// <c>+0x23 != 0</c> (<c>main.s:73933</c>), <c>+0x24 &amp; 0x30 == 0</c> (<c>main.s:73937</c>) and
/// <c>(+0x23 &amp; 31) &lt; 23 || D_8009FAA4 &amp; 0x80</c> (<c>main.s:73942</c>), then calls
/// <c>func_8005B088</c> with the position at <c>+0x50</c> (<c>main.s:73948</c>),
/// <c>D_800A6F60[+0x23 &amp; 31]</c>, the <c>0xC</c>/<c>0x5C</c> size and <c>+0x23 &gt;&gt; 5</c>
/// (<c>main.s:73953</c>). Its loop loads no <c>+0x28</c> word: the HUD path draws active-cull
/// members whatever their geometry pointer holds.
/// </para>
/// <para>
/// The fixture below transfers the round-8 QEMU case <c>test_8004ED18</c>
/// (<c>tests/host/leaf_queue_r8_harness.c:1114-1143</c>) to this managed production path. The
/// harness filters six of its eight unit-list entities (id 0, id -1, +0x23 = 0, flags 0x10,
/// flags 0x20, +0x28 = 0) and draws the other two through <c>func_80065834</c>. Run through the
/// HUD path instead, the same mutations must filter by the <c>func_8004EDC8</c> gates: the id 0,
/// id -1, +0x23 = 0, flags 0x10 and flags 0x20 entities stay out, the null-geometry entity
/// (<c>+0x28 = 0</c> in the harness, <see cref="LiveEntity.Coord"/> null here) is DRAWN because
/// <c>func_8004EDC8</c> has no <c>+0x28</c> gate, and a unit-list member the cull dropped is not
/// drawn at all because the HUD walk never sees <c>D_8009FA40</c>. A type byte whose colour index
/// is 23 or more adds the gate <c>func_8004ED18</c> does not have: it draws only on the
/// <c>D_8009FAA4 &amp; 0x80</c> blink phase.
/// </para>
/// <para>
/// Expected blip command words come from the C, not from the port: the packet form is the
/// <c>func_8005B088</c> type switch (<c>gDrawRadarMarker.c</c>: type <c>&gt;&gt; 5</c> 0 emits the
/// <c>0x66</c> sprite, 1 the <c>0x20</c> primitive, higher the <c>0x28</c> primitive) and the
/// colour is <c>D_800A6F60[type &amp; 31]</c> (<c>8004CAE4.c:57-105</c>, pinned entry by entry in
/// <see cref="RadarMarkers.MarkerColorTable"/>). The screen-position words stay pinned by the
/// golden <c>hud-draw.vectors</c> suite and are not re-derived here.
/// </para>
/// </remarks>
public sealed class HudRadarEntityListPathTests
{
    /// <summary>The <c>D_8009FAA4 &amp; 0x80</c> blink phase word (<c>HudGlobals.Blink</c>).</summary>
    private const int BlinkPhase = 0x80;

    /// <summary>
    /// A list entity with a settable ground position (<c>+0x50</c>/<c>+0x58</c>), mark byte
    /// (<c>+0x23</c>) and optional geometry (<see cref="LiveEntity.Coord"/>, the port's
    /// <c>+0x28</c> model pointer). No message behaviour of its own.
    /// </summary>
    private sealed class BlipProbe : LiveEntity
    {
        private readonly int _x, _z;

        public BlipProbe(int recordId, int x, int z, byte type, bool geometry)
        {
            RecordIdValue = recordId;
            _x = x;
            _z = z;
            Word23 = type;
            if (geometry)
                Coord = new CollisionCoord(x, 0, z, 0x800, 0x400, 0x400);
        }

        public int RecordIdValue { get; }
        public override int RecordId => RecordIdValue;
        public override int DispatchType => 14;
        public override (int X, int Z) GroundPosition => (_x, _z);

        public override int HandleMessage(int message, EntityWorld world, object? data) =>
            BaseHandler(message, this, world, data);
    }

    /// <summary>The live fixture: mission, world, the ten probes in spawn order and the HUD blocks.</summary>
    private sealed record Fixture(MenuFlow Flow, LevelScene Level, EntityWorld World,
        List<BlipProbe> Probes, HudGameBlock Hud, HudSession Session, HudGlobals Globals);

    // Spawn-order type bytes (+0x23). Indices avoid 3 (the CONFT mission blips) and 17..19 (the
    // func_8004CC68 pulse entries) so every expected command word is unique in the packet stream.
    private static readonly byte[] ProbeTypes = { 9, 12, 13, 14, 15, 16, 0x2A, 0x4B, 20, 23 };

    /// <summary>Packet command word of a blip: form from type &gt;&gt; 5, colour D_800A6F60[type &amp; 31].</summary>
    private static uint BlipCommand(byte type)
    {
        uint form = (type >> 5) switch { 0 => 0x66000000u, 1 => 0x20000000u, _ => 0x28000000u };
        return form | (uint)RadarMarkers.MarkerColorTable[type & 31];
    }

    private static uint CommandOf(string packet) =>
        uint.Parse(packet.Split(' ')[1], System.Globalization.NumberStyles.HexNumber);

    /// <summary>
    /// Starts the CONFT mission through the production menu flow, spawns the ten probes into the
    /// live entity world and culls the active table around a point 100000 units left of the mech.
    /// The shifted cull point keeps every probe but the ninth inside <c>D_800A8F90</c> while the
    /// ninth stays inside the <c>func_8005B088</c> marker distance of the radar origin (the mech),
    /// so only active-cull membership can keep it out of the HUD stream.
    /// </summary>
    private static Fixture StartFixture()
    {
        string mission = Assert.IsType<string>(LevelSceneRetirementTests.FindMission());
        string disc = Path.GetDirectoryName(Path.GetDirectoryName(mission))!;
        var flow = new MenuFlow(Path.Combine(disc, "CW", "FE.MIS"), SceneKind.Level,
            TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        foreach (uint key in new uint[] { 116, 116, 36, 36, 36, 36, 36 })
            flow.HandleKey(key);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        var level = Assert.IsType<LevelScene>(flow.Level);
        var world = level.Entities!;
        int mx = level.MechWorld.X, mz = level.MechWorld.Z;

        var probes = new List<BlipProbe>();
        for (int i = 0; i < ProbeTypes.Length; i++)
        {
            // Probe 8 (unit-list only) sits 140000 units right of the mech: inside the 0x25555
            // marker distance (gDrawRadarMarker.c:57-60) but 240000 from the cull point, past
            // EntityWorld.ActiveRange, so the cull drops it. Probe 6 carries no geometry.
            int x = i == 8 ? mx + 140000 : mx + 0x2000 * (i + 1);
            int z = i == 8 ? mz : mz - 0x1000 * (i + 1);
            var probe = new BlipProbe(0x5000 + i, x, z, ProbeTypes[i], geometry: i != 6);
            world.Spawn(probe);
            probes.Add(probe);
        }
        world.CullActive(mx - 100000, mz);

        // Post-cull word writes, as the harness mutates its fixture after building it
        // (leaf_queue_r8_harness.c:1127-1132): retire probe 1 (id -> 0), force probe 2's id
        // negative, zero probe 3's mark byte and set the 0x10/0x20 flag bits on probes 4/5.
        LiveEntity.Retire(probes[1], world);
        probes[2].RuntimeId = -1;
        probes[3].Word23 = 0;
        probes[4].Flags |= 0x10;
        probes[5].Flags |= 0x20;

        return new Fixture(flow, level, world, probes, flow.BuildHud(),
            level.ScoreSession(flow.Session), level.HudGlobals(flow.Globals));
    }

    private static List<string> Draw(Fixture fixture, HudGlobals globals)
    {
        var device = new HudRadarDrawVectorTests.Recorder();
        HudDraw.Draw(device, fixture.Hud, fixture.Session, globals);
        return device.Packets;
    }

    [ConftFact]
    public void LiveWalkerHeadingProjectsIdentifiableContactToOriginalSpritePositions()
    {
        string mission = Assert.IsType<string>(LevelSceneRetirementTests.FindMission());
        string disc = Path.GetDirectoryName(Path.GetDirectoryName(mission))!;
        var flow = new MenuFlow(Path.Combine(disc, "CW", "FE.MIS"), SceneKind.Level,
            TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        foreach (uint key in new uint[] { 116, 116, 36, 36, 36, 36, 36 }) flow.HandleKey(key);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        var level = Assert.IsType<LevelScene>(flow.Level);
        var world = Assert.IsType<EntityWorld>(level.Entities);
        var walker = Assert.IsType<FutureCop.Game.Mech.MechBody>(level.Walker);
        int mx = level.MechWorld.X, mz = level.MechWorld.Z;
        var contact = new BlipProbe(0x5000, mx + 0x10000, mz, 9, geometry: true);
        Assert.Equal(0u, contact.Flags); // No fixture flags before the real cull sets the active bit.
        world.Spawn(contact);
        world.CullActive(mx, mz);
        int id = contact.RuntimeId;
        Assert.True(id > 0);
        Assert.Equal(0x20000000u, contact.Flags);
        Assert.Contains(contact, world.Active);

        // Derived independently from func_80018580, gSinCos and func_8005B088 using
        // D_8009A234; the host original draw checks these before emitting the vectors.
        var cases = new (ushort Heading, uint Position)[]
        {
            (0x100, 0x00270031), (0x500, 0x001f0022), (0x900, 0x002e001b),
            (0xd00, 0x0036002a), (0x000, 0x002b0032),
        };
        foreach (var (heading, position) in cases)
        {
            walker.Angle = heading;
            var hud = flow.BuildHud();
            Assert.Equal((short)heading, hud.Radar!.Value.Heading);
            Assert.Equal((mx, mz), (hud.Radar.Value.X, hud.Radar.Value.Z));
            Assert.Equal(0, hud.Player.ValueC1);
            Assert.False(hud.RadarFrame!.ShowMap);
            Assert.Equal(id, contact.RuntimeId);
            Assert.Contains(contact, world.Active);
            var frameContact = Assert.Single(hud.RadarFrame.Entities.Where(e => e.Type == 9));
            Assert.Equal(new RadarEntityBlip(mx + 0x10000, mz, 9, contact.Flags), frameContact);

            var device = new HudRadarDrawVectorTests.Recorder();
            HudDraw.Draw(device, hud, level.ScoreSession(flow.Session), level.HudGlobals(flow.Globals));
            string packet = Assert.Single(device.Packets.Where(p => CommandOf(p) == 0x66000078u));
            var words = packet.Split(' ');
            Assert.Equal("04000000", words[0]);
            Assert.Equal(position.ToString("x8"), words[2]);
            Assert.Equal("00030003", words[4]);
        }
    }

    [ConftFact]
    public void ProductionHudBlipWalkMatchesFunc8004EDC8NotTheMapScreenList()
    {
        var fixture = StartFixture();
        var probes = fixture.Probes;
        var world = fixture.World;

        // Fixture preconditions: the cull kept every probe but probe 8 in D_800A8F90, and probe 6
        // holds no geometry (the harness's +0x28 = 0 case, leaf_queue_r8_harness.c:1132).
        for (int i = 0; i < probes.Count; i++)
            Assert.Equal(i != 8, world.Active.Contains(probes[i]));
        Assert.Contains(probes[8], world.Units);
        Assert.Null(probes[6].Coord);
        Assert.Equal(0, probes[1].RuntimeId);
        Assert.Equal(-1, probes[2].RuntimeId);

        // Producer: BuildRadarFrame walks the active-cull list only. The id <= 0 and +0x23 == 0
        // entities never reach the DTO; the flags 0x10/0x20 and type-index 23 entities do (the
        // port applies those two gates at draw time, inside DrawBlips, as func_8004EDC8 does in
        // one loop); probe 8 is absent although it passes every per-entity gate.
        var frame = fixture.Hud.RadarFrame!;
        var mine = frame.Entities.Where(e => probes.Any(p => p.GroundPosition == (e.X, e.Z))).ToArray();
        Assert.Equal(new[] { 0, 4, 5, 6, 7, 9 },
            mine.Select(e => probes.IndexOf(probes.First(p => p.GroundPosition == (e.X, e.Z)))).ToArray());
        Assert.Equal(new byte[] { 9, 15, 16, 0x2A, 0x4B, 23 }, mine.Select(e => e.Type).ToArray());
        Assert.Equal(0x10u, mine[1].Flags & 0x30u);   // probe 4: +0x24 forwarded live
        Assert.Equal(0x20u, mine[2].Flags & 0x30u);   // probe 5
        Assert.Equal(0u, mine[0].Flags & 0x30u);      // probe 0
        foreach (int absent in new[] { 1, 2, 3, 8 })
            Assert.DoesNotContain(frame.Entities, e => e.X == probes[absent].GroundPosition.X &&
                e.Z == probes[absent].GroundPosition.Z);

        // Consumer: HudDraw.Draw -> DrawBlips -> EmitBlip. Blink is off (D_8009FAA4 bit 0x80
        // clear), so the drawn set is exactly the active-cull members passing all four
        // func_8004EDC8 gates: probes 0, 6 (null geometry - no +0x28 gate on this path) and 7.
        Assert.False(fixture.Globals.Blink);
        var packets = Draw(fixture, fixture.Globals);
        var commands = packets.Select(CommandOf).ToArray();
        foreach (int drawn in new[] { 0, 6, 7 })
            Assert.Contains(BlipCommand(probes[drawn].Word23), commands);
        foreach (int skipped in new[] { 1, 2, 3, 4, 5, 8, 9 })
            Assert.DoesNotContain(BlipCommand(probes[skipped].Word23), commands);

        // List order: the blips come out in active-table order, probes after the mission's own
        // (earlier-spawned) entities, in spawn order among themselves.
        int i0 = Array.IndexOf(commands, BlipCommand(probes[0].Word23));
        int i6 = Array.IndexOf(commands, BlipCommand(probes[6].Word23));
        int i7 = Array.IndexOf(commands, BlipCommand(probes[7].Word23));
        Assert.True(i0 >= 0 && i0 < i6 && i6 < i7);
    }

    [ConftFact]
    public void ProductionHudBlipWalkOpensTheTypeIndexGateOnTheBlinkPhase()
    {
        var fixture = StartFixture();
        var off = Draw(fixture, fixture.Globals);
        var on = Draw(fixture, fixture.Globals with { FrameTime = BlinkPhase });

        // func_8004EDC8 main.s:73942-73947: (type & 31) < 23 draws regardless; index 23 and above
        // draw only while D_8009FAA4 & 0x80. Probe 9 (type byte 23) is the only fixture entity
        // that gate holds back, and no drawn entity uses the pulsed colour entries 17..19, so the
        // blink phase adds exactly its blip and moves nothing else.
        uint gated = BlipCommand(fixture.Probes[9].Word23);
        Assert.DoesNotContain(gated, off.Select(CommandOf));
        Assert.Contains(gated, on.Select(CommandOf));
        Assert.Equal(off.Count + 1, on.Count);
        Assert.Equal(off, on.Take(off.Count).ToArray());
    }
}
