using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 116: <see cref="DomePatchMesh"/> against the vectors emitted by the unchanged C units
/// gBuildDomePatchMesh.c (func_8006C84C), gGenDomePatchVertices.c (func_8006C4C4),
/// gBuildDomeFaceIndices.c (func_8006C768) and gSinCos.c (func_8001846C), compiled by
/// tests/host/dome-mesh/run.sh into tests/golden/dome-patch-mesh.vectors. The "retail"
/// scenario is the PA/CONFT.MIS row-0 column-0x50 kind-0x5C record (the only one with mesh
/// bit 0x40 in flags98), built with the step 0x100 and flags of gHandleDomeMeshEffect.c:74-80;
/// "expand" and "coarse" are the flag variants of gAllocDomeEffectBlock.c:113/:130.
/// </summary>
public sealed class DomePatchMeshVectorTests
{
    private static string Mission() => LevelSceneRetirementTests.FindMission()
        ?? throw new InvalidOperationException("Retail disc not found.");

    private static List<string[]> VectorLines(string scenario) =>
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "golden", "dome-patch-mesh.vectors"))
            .Where(line => line.StartsWith(scenario + " ", StringComparison.Ordinal))
            .Select(line => line.Split(' '))
            .ToList();

    private static void AssertMeshMatches(DomePatchMesh mesh, string scenario)
    {
        var lines = VectorLines(scenario);
        var header = Assert.Single(lines.Where(l => l[1] == "header"));
        // header: step count rows stride cols width height vertex_count face_count flags mesh_width
        Assert.Equal(int.Parse(header[2]), mesh.Step);
        Assert.Equal(int.Parse(header[3]), mesh.Count);
        Assert.Equal(int.Parse(header[4]), mesh.Rows);
        Assert.Equal(int.Parse(header[5]), mesh.Stride);
        Assert.Equal(int.Parse(header[6]), mesh.Cols);
        Assert.Equal(int.Parse(header[7]), mesh.Width);
        Assert.Equal(int.Parse(header[8]), mesh.Height);
        Assert.Equal(int.Parse(header[9]), mesh.VertexCount);
        Assert.Equal(int.Parse(header[10]), mesh.FaceCount);
        Assert.Equal(int.Parse(header[11]), mesh.Flags);
        Assert.Equal(int.Parse(header[12]), mesh.MeshWidth);

        var vertices = lines.Where(l => l[1] == "vertex").ToList();
        Assert.Equal(mesh.VertexCount, vertices.Count);
        for (int i = 0; i < vertices.Count; i++)
        {
            Assert.Equal(i, int.Parse(vertices[i][2]));
            Assert.Equal((short.Parse(vertices[i][3]), short.Parse(vertices[i][4]), short.Parse(vertices[i][5])),
                mesh.Vertices[i]);
        }

        var faces = lines.Where(l => l[1] == "face").ToList();
        Assert.Equal(mesh.FaceCount, faces.Count);
        for (int i = 0; i < faces.Count; i++)
        {
            Assert.Equal(i, int.Parse(faces[i][2]));
            Assert.Equal((byte.Parse(faces[i][3]), byte.Parse(faces[i][4]), byte.Parse(faces[i][5]),
                byte.Parse(faces[i][6]), byte.Parse(faces[i][7])), mesh.Faces[i]);
        }
    }

    [ConftFact]
    public void RetailMeshRecordBuildsTheOriginalDomePatchMesh()
    {
        var record = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(Mission()), 0, 0x50)!;
        Assert.Equal(0x5C, record.Kind);
        // flags98 = 0x004E: mesh bit 0x40 set, 0x100/0x80 clear, flags1a = 2 -> build flags 2.
        var mesh = Assert.IsType<DomePatchMesh>(DomePatchMesh.FromEffectRecord(record));
        Assert.Equal(2, mesh.Flags);
        AssertMeshMatches(mesh, "retail");
    }

    [ConftFact]
    public void ExpandingRadiusAndCoarseStepVariantsMatchTheOriginalBuilder()
    {
        AssertMeshMatches(DomePatchMesh.Build(0x100, 0x12), "expand");
        AssertMeshMatches(DomePatchMesh.Build(0x200, 0xD), "coarse");
    }
}
