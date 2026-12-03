using System.Buffers.Binary;
using System.Collections;
using System.Reflection;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 116: the shaded draw path of the dome patch. <c>LevelScene.QueueEnemyMuzzleEffects</c>
/// and <c>LevelScene.QueueDomePatch</c> are checked against the GPU packets that the unchanged
/// gDrawAttachedModelList (func_8006E988), gDrawShadedModel (func_8006CB58) and gScaleVertexStream
/// (func_8006CAAC) emit for the retail row-0 column-0x50 record (tests/host/dome-mesh/shaded.c,
/// shaded-* lines of tests/golden/dome-patch-mesh.vectors): one gouraud packet per on-screen face
/// of every mirrored corner copy, the colour ladder from the base to the target RGB and the
/// minimum-depth ordering key. The port side runs DomeMuzzleEffect -> QueueEnemyMuzzleEffects ->
/// QueueDomePatch -> draw queue (with DomePatchMesh.Build / Rotation set on the effect for
/// non-record mesh-flag and pitch variants).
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
        var effects = (IList)typeof(LevelScene).GetField("_domeMuzzleEffects", SceneMembers)!.GetValue(scene)!;
        var queueEffects = typeof(LevelScene).GetMethod("QueueEnemyMuzzleEffects", SceneMembers)!;
        var rotationProp = typeof(DomeMuzzleEffect).GetProperty("Rotation", SceneMembers)!;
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
        Draw("shaded-coarse", record, 0x300, ScriptRender.Rotation(0, 0x400, 0), near, step: 0x200, explicitFlags: 0xD);
        // Flags 2 and 4 both clear (16 corners, corners[12..15]); both set (4 corners, n == 4).
        Draw("shaded-full", record, 0x300, null, near, explicitFlags: 0);
        Draw("shaded-quarter", record, 0x300, null, near, explicitFlags: 6);
        // Mesh flag 8 clear: the node rotation is ignored (gDrawShadedModel.c:286-300) even when
        // the effect carries the pitch of shaded-rotated, so the packets equal shaded-small.
        Draw("shaded-identity", record, 0x300, ScriptRender.Rotation(0, 0x400, 0), near);

        Assert.Equal(438, expected.Count);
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

        void Draw(string scenario, SpawnTableRecord source, int? radius, Gte.Mat? basis, int z,
            int step = 0x100, int? explicitFlags = null)
        {
            if (radius is { } r) source = With(source, 0x4C, unchecked((ushort)r), or: false);
            DomePatchMesh? mesh = explicitFlags is { } flags
                ? DomePatchMesh.Build(step, flags)
                : DomePatchMesh.FromEffectRecord(source);
            Assert.NotNull(mesh);
            var effect = new DomeMuzzleEffect(source, mesh, mx, my, mz + z);
            if (basis is not null)
                rotationProp.SetValue(effect, basis);

            effects.Clear();
            effects.Add(effect);
            queue.Clear();
            queueEffects.Invoke(scene, new object[] { view, 0 });
            foreach (var (depth, packet) in QueuedPackets(queue))
                actual.Add($"{scenario} {depth & 0xFFFFFF:x6} " +
                    string.Join(" ", packet.Skip(1).Select(word => $"{word:x8}")));
            expected.AddRange(Vectors(scenario));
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
