using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;
using Xunit.Abstractions;

namespace FutureCop.Assets.Tests;

public class PeriodicParticleEmitterTests
{
    private readonly ITestOutputHelper _output;
    private const uint KeyEnter = 36, KeyDown = 116;

    public PeriodicParticleEmitterTests(ITestOutputHelper output) => _output = output;

    [ConftFact]
    public void DiagnoseConftFrame120()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var flow = new MenuFlow(Path.Combine(disc, "CW", "FE.MIS"), SceneKind.Level, TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        flow.HandleKey(KeyDown);
        flow.HandleKey(KeyDown);
        flow.HandleKey(KeyEnter);
        flow.HandleKey(KeyEnter);
        flow.HandleKey(KeyEnter);
        flow.HandleKey(KeyEnter);
        flow.HandleKey(KeyEnter);
        var level = Assert.IsType<LevelScene>(flow.Level);
        for (int f = 0; f < 120; f++)
        {
            PadButtons b = PadButtons.Up;
            int cycle = f % 120;
            if (cycle is >= 30 and < 60) b |= PadButtons.Right;
            else if (cycle is >= 90 and < 120) b |= PadButtons.Left;
            if ((f % 40) < 12) b |= PadButtons.Square;
            flow.Advance(1.0 / 60.0, b, AnalogPad.Digital);
        }
        level.Render(flow.Camera);
        string h = Convert.ToHexString(SHA256.HashData(level.Rgb));
        _output.WriteLine($"Frame120 hash={h} tiles={level.PeriodicParticleTiles} emitters={level.PeriodicEmitters.Count} fx={level.Weapons.EffectSpawns.Count}");
        if (level.PeriodicEmitters.Count > 0)
        {
            var e0 = level.PeriodicEmitters[0];
            _output.WriteLine($"e0: col={e0.Column:X2} u20={e0.Definition!.Unk20} u28={e0.Definition.Unk28} u2a={e0.Definition.Unk2A} u34={e0.Definition.Unk34} u36={e0.Definition.Unk36} f1a={e0.Flags1A:X4} f8d={e0.Flags8D:X2} active={e0.ActiveCount}");
            foreach (var p in e0.ActiveParticles)
                _output.WriteLine($"  p pos=({p.X4},{p.Y6},{p.Z8}) rem={p.RemainingTicks} sz={p.SizeTier} rgb=({p.R},{p.G},{p.B})");
        }
        foreach (var fx in level.Weapons.EffectSpawns.Take(10))
            _output.WriteLine($"fx col={fx.Column:X2} kind={fx.Kind:X2} pe={(fx.PeriodicEmitter != null)} age={fx.Age}/{fx.LifetimeTicks}");
    }
}
