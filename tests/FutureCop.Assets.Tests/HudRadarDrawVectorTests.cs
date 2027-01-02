using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class HudRadarDrawVectorTests
{
    [Theory]
    [InlineData("ring")]
    [InlineData("map")]
    [InlineData("lock")]
    public void ExpandedHudPacketsMatchOriginalC(string scenario)
    {
        var device = new Recorder();
        var globals = new HudGlobals { EnvMapTexpageWord = 0x1234069E, TargetLockTexpageWord = 0x5678099E };
        bool showMap = scenario == "map";
        var game = new HudGameBlock { Health = 100, MaxHealth = 100 };
        if (scenario == "lock")
        {
            game = game with { RadarFrame = new(0, 65536) { TargetLock = new(10, 20, 32, 100, 60, 100, 60) } };
        }
        else
        {
            game = game with
            {
                Radar = new RadarReference(0, 0, 0),
                Player = new HudPlayerBlock
                {
                    ValueC1 = showMap ? 1 : 0,
                    RadarMarkers = new RadarMarkerNode(showMap ? 2u : 6u, new[] { new RadarMarkerSlot(2, 32, -16) }),
                },
                RadarFrame = new RadarHudFrame(0, 65536)
                {
                    ShowMap = showMap,
                    PlayerFlags = 0x10,
                    MapBounds = new[] { -32768, 0, -65536, 0, 0x400000, 0x400000 },
                    Players = new[] { new RadarEntityBlip(8192, 0, 0) },
                    Entities = new RadarEntityBlip[]
                    {
                        new(8192, -8192, 1), new(0, 0, 34), new(-8192, 8192, 67),
                        new(0, 0x30000, 1), new(0, 0, 2, 0x10), new(0, 0, 23),
                    },
                },
            };
        }

        HudDraw.Draw(device, game, new HudSession(), globals);
        Assert.Equal(ReadPackets(scenario), device.Packets);
    }

    [Theory]
    [InlineData("heading000", 0x000)]
    [InlineData("heading100", 0x100)]
    [InlineData("heading500", 0x500)]
    [InlineData("heading900", 0x900)]
    [InlineData("headingd00", 0xd00)]
    public void HeadingPacketsMatchOriginalDraw(string scenario, int heading)
    {
        var (sin, cos) = MechMath.SinCos(heading);
        var game = new HudGameBlock
        {
            Health = 100, MaxHealth = 100,
            Radar = new RadarReference(0, 0, (short)heading),
            RadarFrame = new RadarHudFrame(sin, cos)
            {
                Entities = new[] { new RadarEntityBlip(0x10000, 0, 9) },
            },
        };
        var device = new Recorder();
        HudDraw.Draw(device, game, new HudSession(), new HudGlobals { EnvMapTexpageWord = 0x7f58069e });
        var expected = ReadPackets(scenario).ToArray();
        Assert.Equal(5, expected.Length);
        Assert.Equal(expected, device.Packets);
    }

    internal static IEnumerable<string> ReadPackets(string scenario)
    {
        string prefix = $"# RADAR {scenario} ";
        return File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "golden", "hud-draw.vectors"))
            .Where(line => line.StartsWith(prefix, StringComparison.Ordinal))
            .Select(line => line[prefix.Length..]);
    }

    internal sealed class Recorder : IHudDevice
    {
        public List<string> Packets { get; } = new();
        public void RadarPacket(RadarHudPacket p)
        {
            uint[] words = { p.Tag, p.Command, p.Word2, p.Word3, p.Word4, p.Word5 };
            Packets.Add(string.Join(" ", words.Take((int)(p.Tag >> 24) + 1).Select(w => $"{w:x8}")));
        }

        public void Marker() { }
        public void SlotsBar(HudPlayerBlock player, HudGlobals globals) { }
        public void Bar(int x, int y, int intensity, int p3, int p4, int p5, int flag) { }
        public void TargetPass() { }
        public void Markers() { }
        public void Rect(uint colour, int x, int y, int w, int h, int blend) { }
        public void Text(string text, int x, int y, int colour) { }
        /// <summary>
        /// This recorder keeps <see cref="Text"/> a no-op, so the label position is not part of what the
        /// radar packets pin; without a bank the measurement is the retail zero.
        /// </summary>
        public int TextWidth(string text) => InGameHud.MeasureTextWidth(null, text);
    }
}
