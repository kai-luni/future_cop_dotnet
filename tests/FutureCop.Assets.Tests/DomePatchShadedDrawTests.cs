using System.Buffers.Binary;
using System.Collections;
using System.Reflection;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 116: the shaded draw path of the dome patch. <c>LevelScene.QueueDomePatch</c> is checked
/// against the GPU packets that the unchanged gDrawAttachedModelList (func_8006E988),
/// gDrawShadedModel (func_8006CB58) and gScaleVertexStream (func_8006CAAC) emit for the retail
/// row-0 column-0x50 record (tests/host/dome-mesh/shaded.c, shaded-* lines of
/// tests/golden/dome-patch-mesh.vectors): one gouraud packet per on-screen face of every
/// mirrored corner copy, the colour ladder from the base to the target RGB and the minimum-depth
/// ordering key. The port side runs the production path: record -> DomePatchMesh ->
/// DomeMuzzleEffect -> QueueDomePatch -> draw queue.
/// </summary>
public sealed class DomePatchShadedDrawTests
{
    private static string Mission() => LevelSceneRetirementTests.FindMission()
        ?? throw new InvalidOperationException("Retail disc not found.");

    private static IEnumerable<string> Vectors(string scenario) =>
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "golden", "dome-patch-mesh.vectors"))
            .Where(line => line.StartsWith(scenario + " ", StringComparison.Ordinal));

    private const BindingFlags SceneMembers = BindingFlags.Instance | BindingFlags.NonPublic;

    [ConftFact]
    public void ShadedDomePacketsMatchTheOriginalRenderer()
    {
        string mission = Mission();
        var scene = new LevelScene(mission);
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(mission), 0, 0x50)!;
        var queue = (IList)typeof(LevelScene).GetField("_drawQueue", SceneMembers)!.GetValue(scene)!;
        var (mx, my, mz) = scene.MechWorld;
        var view = Gte.Mat.Identity(0, 0, 0);
        var actual = new List<string>();
        var expected = new List<string>();

        // Camera-relative placements in world units; the harness places the node at the same
        // spots relative to the camera.
        const int near = 0x13FF0;
        Draw("shaded-retail", record, null, null, near);
        // Radius variants of the same record: 0x300 fits the screen, 0x800 loses its near faces.
        Draw("shaded-small", record, 0x300, null, near);
        Draw("shaded-clipped", record, 0x800, null, near);
        // flags98 bit 0x80 halves the stored width and arms the colour countdown (mesh flag 1).
        Draw("shaded-halved", With(record, 0x52, 0x80, or: true), 0x300, null, near);
        // flags1a bit 0x104: mesh flag 8 takes the node's basis; the harness pitches it by 90 degrees.
        Draw("shaded-rotated", With(record, 0x32, 0x104, or: true), 0x300, ScriptRender.Rotation(0, 0x400, 0), near);
        // gAllocDomeEffectBlock.c:130 variant: step 0x200 with width 1, flag 1 and the flag-8 basis.
        Draw("shaded-coarse", record, 0x300, ScriptRender.Rotation(0, 0x400, 0), near, step: 0x200);

        Assert.Equal(214, expected.Count);
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
            Assert.Equal(expected[i], actual[i]);

        static SpawnTableRecord With(SpawnTableRecord source, int offset, ushort bits, bool or)
        {
            byte[] payload = (byte[])source.Payload.Clone();
            ushort value = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(offset));
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(offset), or ? (ushort)(value | bits) : bits);
            return source with { Payload = payload };
        }

        void Draw(string scenario, SpawnTableRecord source, int? radius, Gte.Mat? basis, int z, int step = 0x100)
        {
            if (radius is { } r) source = With(source, 0x4C, unchecked((ushort)r), or: false);
            DomePatchMesh? mesh = step == 0x100
                ? DomePatchMesh.FromEffectRecord(source)
                : DomePatchMesh.Build(step, 0xD);
            Assert.NotNull(mesh);
            var effect = new DomeMuzzleEffect(source, mesh, mx, my, mz + z);
            if (basis is not null)
                typeof(DomeMuzzleEffect).GetProperty("Rotation", SceneMembers)!.SetValue(effect, basis);
            // The matrix exactly as QueueEnemyMuzzleEffects composes it.
            int x = (effect.X - mx) >> 4, y = (effect.Y - my) >> 4, zz = (effect.Z - mz) >> 4;
            int[] w = effect.Rotation is { } rotation && (mesh!.Flags & 8) != 0 ? rotation.W : Identity();
            var matrix = Gte.Load(ScriptRender.Compose(new Gte.Mat(w, x << 4, y << 4, zz << 4), view));

            queue.Clear();
            typeof(LevelScene).GetMethod("QueueDomePatch", SceneMembers)!.Invoke(scene, new object[] { effect, mesh, matrix, 0 });
            foreach (var (depth, packet) in QueuedPackets(queue))
                actual.Add($"{scenario} {depth & 0xFFFFFF:x6} " +
                    string.Join(" ", packet.Skip(1).Select(word => $"{word:x8}")));
            expected.AddRange(Vectors(scenario));

            static int[] Identity() => new[] { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 };
        }
    }

    private static IEnumerable<(int Depth, uint[] Packet)> QueuedPackets(IList queue)
    {
        foreach (object item in queue)
        {
            var type = item.GetType();
            yield return ((int)type.GetField("Key")!.GetValue(item)!,
                (uint[])type.GetField("Packet")!.GetValue(item)!);
        }
    }
}
