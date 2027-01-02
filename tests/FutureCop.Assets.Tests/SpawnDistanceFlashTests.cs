using System.Reflection;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>Spawn flag 0x20 to the per-view fade compositor (80025D6C, 80026F68, 80026E9C).</summary>
public sealed class SpawnDistanceFlashTests
{
    private sealed class Sink : IPrimitiveSink
    {
        public readonly List<(int X0, int Y0, int X1, int Y1, int X2, int Y2, byte R, byte G, byte B, int Abr)> Semi = new();
        public void TexturedTriangle(int x0, int y0, int u0, int v0, byte r0, byte g0, byte b0,
            int x1, int y1, int u1, int v1, byte r1, byte g1, byte b1,
            int x2, int y2, int u2, int v2, byte r2, byte g2, byte b2, ushort tpage, ushort clut, bool semi) { }
        public void FlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2, byte r, byte g, byte b) { }
        public void SemiTransparentFlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte r, byte g, byte b, int abr) => Semi.Add((x0, y0, x1, y1, x2, y2, r, g, b, abr));
    }

    private sealed class Rig
    {
        public readonly LevelScene Scene;
        public readonly SpawnTableFactory Factory;
        public readonly (int X, int Y, int Z) Anchor;
        public readonly int[] Basis = { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 };
        public (int X, int Y, int Z) SpawnPosition;

        public Rig(bool split)
        {
            Scene = new LevelScene(Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "M3B.MIS"));
            Scene.EnableMechMovement();
            Scene.EnableFiring();
            if (split) Scene.EnableSecondPlayer();
            Factory = (SpawnTableFactory)typeof(LevelScene).GetProperty("SpawnFactory", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Scene)!;
            var p = Scene.PlayerUnit!;
            Anchor = (p.WorldX, p.WorldY, p.WorldZ);
            var obj = Spawn();
            SpawnPosition = obj.Position;
        }

        public SpawnedTableObject Spawn()
        {
            var node = new SpawnAnchorNode(new SpawnModelInstance(Scene.Parts[1].Model, Basis,
                Anchor.X, Anchor.Y, Anchor.Z, 0));
            var objects = new List<SpawnedTableObject>();
            var outcome = Factory.SpawnTypeAtOwner(0x41, 0, Anchor, new[] { (Anchor.X, Anchor.Z) }, objects,
                owner: Anchor, anchorNode: node);
            Assert.True(SpawnTableFactory.IsCreated(outcome));
            Assert.NotEmpty(Assert.IsType<MeshFractureEntity>(objects[0].MeshFracture).Fragments);
            return objects[0];
        }

        public void Put(PlayerUnit player, int x, int y, int z)
        {
            player.WorldX = SpawnPosition.X + x;
            player.WorldY = SpawnPosition.Y + y;
            player.WorldZ = SpawnPosition.Z + z;
        }
    }

    [RetailFact]
    public void DistanceCurveUsesEachLivePlayerPosition()
    {
        foreach (bool split in new[] { false, true })
        {
            foreach (var (distance, expected) in new[] { (0x5FFF, 360), (0x6000, 360), (0x6580, 355), (0x20000, 0) })
            {
                var rig = new Rig(split);
                var p1 = rig.Scene.PlayerUnit!;
                var p2 = rig.Scene.SecondPlayerUnit;
                rig.Put(p1, 0, distance, 0); // vertical separation, not view-ground distance
                if (p2 != null) rig.Put(p2, 0x6000, 0x1000, 0x600); // 0x6580 from three axes
                rig.Spawn();
                Assert.Equal(expected, rig.Scene.PlayerFadeTimers[0]);
                if (p2 != null) Assert.Equal(355, rig.Scene.PlayerFadeTimers[1]);
            }
        }
    }

    [RetailFact]
    public void FrameFadesEachSplitViewWithoutSpill()
    {
        foreach (var (initial, delta, remainder, colour) in new[] { (300, 10, 285, 255), (100, 4, 94, 94), (10, 8, 0, 0) })
        {
            var rig = new Rig(true);
            rig.Put(rig.Scene.PlayerUnit!, 0, 0x6000 + ((360 - initial) << 8), 0);
            rig.Put(rig.Scene.SecondPlayerUnit!, 0, 0x20000, 0);
            rig.Spawn();
            Assert.Equal(initial, rig.Scene.PlayerFadeTimers[0]);
            Assert.Equal(0, rig.Scene.PlayerFadeTimers[1]);
            rig.Scene.AdvanceSplitFrame(delta, 3, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
            Assert.Equal(remainder, rig.Scene.PlayerFadeTimers[0]);
            Assert.Equal(0, rig.Scene.PlayerFadeTimers[1]);
            var sink = new Sink();
            rig.Scene.Sink = sink;
            rig.Scene.RenderSplit(new LevelCamera(), new LevelCamera());
            byte c = (byte)colour;
            if (colour == 0) Assert.DoesNotContain(sink.Semi, p => p.Abr == 1 && p.Y1 == 0 && p.Y2 == 240 && p.X0 == 0 && p.X1 == 160);
            else
            {
                Assert.Contains((0, 0, 160, 0, 0, 240, c, c, c, 1), sink.Semi);
                Assert.Contains((160, 0, 160, 240, 0, 240, c, c, c, 1), sink.Semi);
                Assert.DoesNotContain((160, 0, 320, 0, 160, 240, c, c, c, 1), sink.Semi);
            }
            // Redrawing a retained frame must not advance its countdown again.
            rig.Scene.RenderSplit(new LevelCamera(), new LevelCamera());
            Assert.Equal(remainder, rig.Scene.PlayerFadeTimers[0]);
            rig.Put(rig.Scene.SecondPlayerUnit!, 0, 0x6000 + ((360 - initial) << 8), 0);
            rig.Put(rig.Scene.PlayerUnit!, 0, 0x20000, 0);
            rig.Spawn();
            Assert.Equal(new short[] { 0, (short)initial }, rig.Scene.PlayerFadeTimers);
            rig.Scene.AdvanceSplitFrame(delta, 3, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
            Assert.Equal(new short[] { 0, (short)remainder }, rig.Scene.PlayerFadeTimers);
            sink.Semi.Clear();
            rig.Scene.RenderSplit(new LevelCamera(), new LevelCamera());
            if (colour == 0) Assert.DoesNotContain(sink.Semi, p => p.Abr == 1 && p.Y1 == 0 && p.Y2 == 240 && p.X0 == 160 && p.X1 == 320);
            else
            {
                Assert.Contains((160, 0, 320, 0, 160, 240, c, c, c, 1), sink.Semi);
                Assert.Contains((320, 0, 320, 240, 160, 240, c, c, c, 1), sink.Semi);
                Assert.DoesNotContain((0, 0, 160, 0, 0, 240, c, c, c, 1), sink.Semi);
            }
        }
    }

    [RetailFact]
    public void BothSplitTimersAdvanceIndependentlyOnce()
    {
        var rig = new Rig(true);
        rig.Put(rig.Scene.PlayerUnit!, 0, 0x9C00, 0); // 300
        rig.Put(rig.Scene.SecondPlayerUnit!, 0, 0x6580, 0); // 355
        rig.Spawn();
        Assert.Equal(new short[] { 300, 355 }, rig.Scene.PlayerFadeTimers);
        rig.Scene.AdvanceSplitFrame(10, 3, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Equal(new short[] { 285, 340 }, rig.Scene.PlayerFadeTimers);
        var sink = new Sink();
        rig.Scene.Sink = sink;
        rig.Scene.RenderSplit(new LevelCamera(), new LevelCamera());
        Assert.Contains((0, 0, 160, 0, 0, 240, (byte)255, (byte)255, (byte)255, 1), sink.Semi);
        Assert.Contains((160, 0, 320, 0, 160, 240, (byte)255, (byte)255, (byte)255, 1), sink.Semi);
    }

    [RetailFact]
    public void SecondSplitViewHasItsOwnFadeAndClippedTile()
    {
        var rig = new Rig(true);
        rig.Put(rig.Scene.PlayerUnit!, 0, 0x20000, 0);
        rig.Put(rig.Scene.SecondPlayerUnit!, 0, 0x6000 + (260 << 8), 0);
        rig.Spawn();
        Assert.Equal(new short[] { 0, 100 }, rig.Scene.PlayerFadeTimers);
        rig.Scene.AdvanceSplitFrame(4, 3, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Equal(new short[] { 0, 94 }, rig.Scene.PlayerFadeTimers);
        var sink = new Sink();
        rig.Scene.Sink = sink;
        rig.Scene.RenderSplit(new LevelCamera(), new LevelCamera());
        Assert.Contains((160, 0, 320, 0, 160, 240, (byte)94, (byte)94, (byte)94, 1), sink.Semi);
        Assert.Contains((320, 0, 320, 240, 160, 240, (byte)94, (byte)94, (byte)94, 1), sink.Semi);
        Assert.DoesNotContain((0, 0, 160, 0, 0, 240, (byte)94, (byte)94, (byte)94, 1), sink.Semi);
    }

    [RetailFact]
    public void SoloFrameDrawsAdditiveRgbForTransferredCountdowns()
    {
        foreach (var (initial, delta, remainder, colour) in new[] { (300, 10, 285, 255), (100, 4, 94, 94), (10, 8, 0, 0) })
        {
            var rig = new Rig(false);
            rig.Put(rig.Scene.PlayerUnit!, 0, 0x6000 + ((360 - initial) << 8), 0);
            rig.Spawn();
            Assert.Equal(initial, rig.Scene.PlayerFadeTimers[0]);
            rig.Scene.AdvanceSoloFrame(delta, 3, 0, AnalogPad.Digital);
            Assert.Equal(remainder, rig.Scene.PlayerFadeTimers[0]);
            var sink = new Sink();
            rig.Scene.Sink = sink;
            rig.Scene.Render(new LevelCamera());
            byte c = (byte)colour;
            if (colour == 0) Assert.DoesNotContain(sink.Semi, p => p.Abr == 1 && p.Y1 == 0 && p.Y2 == 240 && p.X0 == 0 && p.X1 == 320);
            else
            {
                Assert.Contains((0, 0, 320, 0, 0, 240, c, c, c, 1), sink.Semi);
                Assert.Contains((320, 0, 320, 240, 0, 240, c, c, c, 1), sink.Semi);
            }
        }
    }

    [RetailFact]
    public void SoftwareSplitFlashAddsRgbOnlyWithinItsView()
    {
        var rig = new Rig(true);
        rig.Put(rig.Scene.PlayerUnit!, 0, 0x6000 + (260 << 8), 0); // timer 100
        rig.Put(rig.Scene.SecondPlayerUnit!, 0, 0x20000, 0);
        rig.Spawn();
        rig.Scene.AdvanceSplitFrame(4, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Equal(new short[] { 94, 0 }, rig.Scene.PlayerFadeTimers);
        rig.Scene.RenderSplit(new LevelCamera(), new LevelCamera());
        var flashed = (byte[])rig.Scene.Rgb.Clone();
        // Compare against the same retained frame with only the fade emission suppressed.
        var display = (byte[])typeof(LevelScene).GetField("_displayPlayerFade", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(rig.Scene)!;
        Assert.Equal((byte)94, display[0]);
        display[0] = 0;
        rig.Scene.RenderSplit(new LevelCamera(), new LevelCamera());
        var plain = rig.Scene.Rgb;
        display[0] = 94; // restore the frame snapshot after the control render
        for (int y = 0; y < 240; y++)
            for (int x = 0; x < 320; x++)
                for (int channel = 0; channel < 3; channel++)
                {
                    int i = (y * 320 + x) * 3 + channel;
                    Assert.Equal(x < 160 ? Math.Min(255, plain[i] + 94) : plain[i], flashed[i]);
                }
    }

    [RetailFact]
    public void FailedConstructionAndClearedFlagDoNotReplaceTheTimer()
    {
        var rig = new Rig(false);
        rig.Put(rig.Scene.PlayerUnit!, 0, 0x6580, 0);
        var record = rig.Factory.Resolve(0, 0x41)!;
        byte flags = record.Payload[0x32];
        try
        {
            record.Payload[0x32] = (byte)(flags & ~0x20);
            rig.Spawn();
            Assert.Equal(360, rig.Scene.PlayerFadeTimers[0]);
            record.Payload[0x32] = flags;
            var node = new SpawnAnchorNode(new SpawnModelInstance(null, rig.Basis, rig.Anchor.X, rig.Anchor.Y, rig.Anchor.Z, 0));
            var objects = new List<SpawnedTableObject>();
            var result = rig.Factory.SpawnTypeAtOwner(0x41, 0, rig.Anchor, new[] { (rig.Anchor.X, rig.Anchor.Z) }, objects,
                owner: rig.Anchor, anchorNode: node);
            Assert.Equal(SpawnAtOwnerOutcome.Rejected, result);
            Assert.Empty(objects);
            Assert.Equal(360, rig.Scene.PlayerFadeTimers[0]);
            rig.Spawn();
            Assert.Equal(355, rig.Scene.PlayerFadeTimers[0]);
        }
        finally { record.Payload[0x32] = flags; }
    }

    [RetailFact]
    public void SuccessfulSpawnWithNoPlayersLeavesFadeStateUntouched()
    {
        var scene = new LevelScene(Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "M3B.MIS"));
        var factory = (SpawnTableFactory)typeof(LevelScene).GetProperty("SpawnFactory", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene)!;
        var position = scene.MechWorld;
        int[] basis = { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 };
        var node = new SpawnAnchorNode(new SpawnModelInstance(scene.Parts[1].Model, basis, position.X, position.Y, position.Z, 0));
        var objects = new List<SpawnedTableObject>();
        var result = factory.SpawnTypeAtOwner(0x41, 0, position, new[] { (position.X, position.Z) }, objects,
            owner: position, anchorNode: node);
        Assert.True(SpawnTableFactory.IsCreated(result));
        Assert.NotEmpty(Assert.IsType<MeshFractureEntity>(objects[0].MeshFracture).Fragments);
        Assert.Equal(new short[] { 0, 0 }, scene.PlayerFadeTimers);
    }

    [RetailFact]
    public void RetirementSuppressesFadeWithoutAnExtraRoundTick()
    {
        var rig = new Rig(false);
        Assert.Equal(360, rig.Scene.PlayerFadeTimers[0]);
        Assert.Equal(1, rig.Scene.PlayerUnit!.HandleMessage(4, rig.Scene.Entities!, null));
        Assert.Equal(360, rig.Scene.PlayerFadeTimers[0]);
        rig.Scene.AdvanceSoloFrame(10, 0, 0, AnalogPad.Digital);
        Assert.Equal(360, rig.Scene.PlayerFadeTimers[0]);
        var sink = new Sink();
        rig.Scene.Sink = sink;
        rig.Scene.Render(new LevelCamera());
        Assert.DoesNotContain((0, 0, 320, 0, 0, 240, (byte)255, (byte)255, (byte)255, 1), sink.Semi);
        rig.Put(rig.Scene.PlayerUnit!, 0, 0x20000, 0);
        rig.Spawn();
        Assert.Equal(0, rig.Scene.PlayerFadeTimers[0]); // producer remains active under the guard
        rig.Scene.AdvanceSoloFrame(10, 0, 0, AnalogPad.Digital);
        rig.Put(rig.Scene.PlayerUnit!, 0, 0x6580, 0);
        rig.Spawn();
        Assert.Equal(355, rig.Scene.PlayerFadeTimers[0]);
        rig.Scene.AdvanceSoloFrame(10, 0, 0, AnalogPad.Digital);
        Assert.Equal(355, rig.Scene.PlayerFadeTimers[0]);
    }

    [RetailFact]
    public void ShippedFlaggedFractureFlashesTheSoloView()
    {
        string mission = Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "M3B.MIS");
        var scene = new LevelScene(mission);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var factory = (SpawnTableFactory)typeof(LevelScene).GetProperty("SpawnFactory", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene)!;
        var record = factory.Resolve(0, 0x41)!;
        Assert.Equal(0x5A, record.Kind);
        Assert.Equal(0x70, record.Payload[0x32]);
        Assert.Equal(0, record.Payload[0x34]);
        Assert.Equal(0, record.Payload[0x35]);
        Assert.Equal(2, record.Payload[0x4A]);
        var player = scene.PlayerUnit!;
        var at = (player.WorldX, player.WorldY, player.WorldZ);
        int[] basis = { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 };
        var anchor = new SpawnAnchorNode(new SpawnModelInstance(scene.Parts[1].Model, basis, at.WorldX, at.WorldY, at.WorldZ, 0));
        var objects = new List<SpawnedTableObject>();
        var outcome = factory.SpawnTypeAtOwner(0x41, 0, at, new[] { (at.WorldX, at.WorldZ) }, objects,
            owner: at, anchorNode: anchor);
        Assert.True(SpawnTableFactory.IsCreated(outcome));
        var fracture = Assert.IsType<MeshFractureEntity>(objects[0].MeshFracture);
        Assert.NotEmpty(fracture.Fragments);
        Assert.Equal(360, scene.PlayerFadeTimers[0]);
        scene.AdvanceSoloFrame(10, 2, 0, AnalogPad.Digital);
        Assert.Equal(345, scene.PlayerFadeTimers[0]);
        var sink = new Sink();
        scene.Sink = sink;
        scene.Render(new LevelCamera());
        Assert.Contains((0, 0, 320, 0, 0, 240, (byte)255, (byte)255, (byte)255, 1), sink.Semi);
        Assert.Contains((320, 0, 320, 240, 0, 240, (byte)255, (byte)255, (byte)255, 1), sink.Semi);
    }
}
