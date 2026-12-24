using System.Buffers.Binary;
using System.Text;
using FutureCop.Assets;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 345: the scripted attachment lookup of <c>SpawnModelInstance.EffectPoint</c>
/// (<c>gResolveModelEffectPoint.c:78-79</c> -&gt; <c>gGetAnimatedModelAttachmentPoint</c>,
/// <c>func_8003CE30</c>, <c>gGetAnimatedModelAttachmentPoint.c:52-87</c>). With model flag bit 25
/// the range pointer advances by <c>frame * count * 8</c> only (:61) and every in-range selector
/// reads the frame's first triple; the legacy slot-byte vertex lookup, the range/missing-data
/// guards and the outer bounding-centre fallback stay as they are. The C leaf fixture is
/// <c>tests/host/leaf_final_harness.c:253-321</c> (@leaf 8003CE30) of the decompilation repository;
/// docs/todo/345-scripted-effect-point-frame-base.md.
/// </summary>
public sealed class ScriptedEffectPointFrameBaseTests
{
    private static readonly int[] Identity = { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 };
    private static readonly (int X, int Z)[] Origin = { (0, 0) };

    private static void Word(BinaryWriter w, int value) => w.Write(value);
    private static void Tag(BinaryWriter w, string name) =>
        w.Write(Encoding.ASCII.GetBytes(new string(name.Reverse().ToArray())));
    private static void Chunk(BinaryWriter w, string name, int index, byte[] data)
    {
        Tag(w, name); Word(w, data.Length + 12); Word(w, index); w.Write(data);
    }

    private static byte[] Words(params uint[] words)
    {
        var data = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(i * 4), words[i]);
        return data;
    }

    /// <summary>3DHS/4DVL point records: s16 x, y, z and a zero pad halfword each.</summary>
    private static byte[] Points(params (short X, short Y, short Z)[] points)
    {
        var data = new byte[points.Length * 8];
        for (int i = 0; i < points.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 8), points[i].X);
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 8 + 2), points[i].Y);
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 8 + 4), points[i].Z);
        }
        return data;
    }

    private static byte[] VertexList(params (short X, short Y, short Z)[] points)
    {
        var body = Points(points);
        var data = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(data, points.Length);
        body.CopyTo(data.AsSpan(4));
        return data;
    }

    /// <summary>A single streamed Cobj request carrying one SDAT packet (StreamedModelTests layout).</summary>
    private static Model LoadModel(byte[] payload)
    {
        using var archive = new MemoryStream();
        using (var w = new BinaryWriter(archive, Encoding.UTF8, true))
        {
            Tag(w, "SHOC"); Word(w, 60); Word(w, 0); Word(w, 0); Tag(w, "SHDR");
            Word(w, 2); Tag(w, "Cobj"); Word(w, 11); Word(w, payload.Length);
            for (int i = 0; i < 6; i++) Word(w, 0);
            Tag(w, "SHOC"); Word(w, payload.Length + 20); Word(w, 0); Word(w, 0); Tag(w, "SDAT");
            w.Write(payload);
        }
        string path = Path.Combine(Path.GetTempPath(), $"effectpoint-{Guid.NewGuid():N}.MIS");
        try
        {
            File.WriteAllBytes(path, archive.ToArray());
            return Assert.Single(new MisFile(path).Models);
        }
        finally { File.Delete(path); }
    }

    private static SpawnModelInstance Holder(Model? model, int frame, int x = 0, int y = 0, int z = 0) =>
        new(model, Identity, x, y, z, frame);

    /// <summary>
    /// The counted layout of leaf_final_harness.c:284-299: count 2, frame 1 reads records[8..10]
    /// = (-9, 21, -37) through the frame stride alone, selector 1 reads the same frame base, and a
    /// selector equal to or above the count misses. Frame 0 reads records[0..2] = (10, 11, 12).
    /// </summary>
    [Fact]
    public void ScriptedRange_ReadsTheFrameBaseForEveryInRangeSelector_AndGuardsTheCount()
    {
        using var payload = new MemoryStream();
        using (var w = new BinaryWriter(payload, Encoding.UTF8, true))
        {
            Chunk(w, "4DGI", 1, Words(1u << 25));
            Chunk(w, "3DHS", 2, Points((10, 11, 12), (50, 60, 70), (-9, 21, -37), (-80, -90, -100)));
        }
        var model = LoadModel(payload.ToArray());
        Assert.True(model.IsScripted);
        Assert.Equal(2, model.AttachmentPointCount);
        Assert.Equal(4, model.AttachmentPoints.Count);

        var frame1 = Holder(model, 1);
        Assert.Equal((-144, 336, -592), frame1.EffectPoint(0)); // :61, stride frame * count * 8
        Assert.Equal((-144, 336, -592), frame1.EffectPoint(1)); // in-range selector reads the frame base
        Assert.Equal((0, 0, 0), frame1.EffectPoint(2));         // :60, index == count misses
        Assert.Equal((0, 0, 0), frame1.EffectPoint(3));

        var frame0 = Holder(model, 0);
        Assert.Equal((160, 176, 192), frame0.EffectPoint(0));
        Assert.Equal((160, 176, 192), frame0.EffectPoint(1));

        // Missing model and absent range both zero (:54-57).
        Assert.Equal((0, 0, 0), Holder(null, 1).EffectPoint(0));
        using var noRange = new MemoryStream();
        using (var w = new BinaryWriter(noRange, Encoding.UTF8, true))
            Chunk(w, "4DGI", 1, Words(1u << 25));
        Assert.Equal((0, 0, 0), Holder(LoadModel(noRange.ToArray()), 0).EffectPoint(0));
    }

    /// <summary>
    /// leaf_final_harness.c:306-320: with count 5 an accepted selector 3 reads the frame base
    /// (10, 11, 12), not the distinct fourth point (21, -37, 0). Selectors 4 and -1 leave the
    /// attachment domain: the inner leaf zeroes them, but the outer resolver
    /// (gResolveModelEffectPoint.c:78-91) falls back to the frame's bounding centre, so the port
    /// must not apply the inner zero result there.
    /// </summary>
    [Fact]
    public void ScriptedCountFive_AcceptedSelectorReadsFrameBase_AndOuterIdsTakeTheBoundingCentre()
    {
        var bounds = new byte[4 + 16];
        BinaryPrimitives.WriteInt32LittleEndian(bounds, 1);
        short[] record = { 100, 200, 300, 0, 0, 0, 7, 0 };
        for (int i = 0; i < record.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(bounds.AsSpan(4 + i * 2), record[i]);

        using var payload = new MemoryStream();
        using (var w = new BinaryWriter(payload, Encoding.UTF8, true))
        {
            Chunk(w, "4DGI", 1, Words(1u << 25));
            Chunk(w, "3DHS", 5, Points((10, 11, 12), (1, 2, 3), (4, 5, 6), (21, -37, 0), (7, 8, 9)));
            Chunk(w, "3DBB", 1, bounds);
        }
        var model = LoadModel(payload.ToArray());
        Assert.Equal(5, model.AttachmentPointCount);
        var holder = Holder(model, 0);
        for (sbyte selector = 0; selector < 4; selector++)
            Assert.Equal((160, 176, 192), holder.EffectPoint(selector));
        Assert.Equal((1600, 3200, 4800), holder.EffectPoint(4));   // outer centre, not the inner zero
        Assert.Equal((1600, 3200, 4800), holder.EffectPoint(-1));
        Assert.Equal(7, holder.Scale);

        // Without a bounding record the outer path has no centre and reads zero.
        using var noBounds = new MemoryStream();
        using (var w = new BinaryWriter(noBounds, Encoding.UTF8, true))
        {
            Chunk(w, "4DGI", 1, Words(1u << 25));
            Chunk(w, "3DHS", 5, Points((10, 11, 12), (1, 2, 3), (4, 5, 6), (21, -37, 0), (7, 8, 9)));
        }
        var bare = Holder(LoadModel(noBounds.ToArray()), 0);
        Assert.Equal((160, 176, 192), bare.EffectPoint(3));
        Assert.Equal((0, 0, 0), bare.EffectPoint(4));
        Assert.Equal((0, 0, 0), bare.EffectPoint(-1));
    }

    /// <summary>
    /// The legacy layout of leaf_final_harness.c:259-282: the slot byte at model +0x30 + selector
    /// picks a vertex of frame+1; frame 1 slot 1 reads the packed halfwords (-3, -32768, 32767),
    /// frame 0 slot 1 reads (1, 2, 3), slot 255 and a missing vertex list zero the output.
    /// </summary>
    [Fact]
    public void LegacySlotLookup_ReadsTheFrameVertex_AndZeroesMissingSlots()
    {
        using var payload = new MemoryStream();
        using (var w = new BinaryWriter(payload, Encoding.UTF8, true))
        {
            // word 9 carries the slot bytes: slot0 = 0xFF, slot1 = 1, slot2 = 5 (past the list).
            Chunk(w, "4DGI", 1, Words(0, 0, 0, 0, 0, 0, 0, 0, 0, 0x000501FF));
            Chunk(w, "4DVL", 1, VertexList((0, 0, 0), (1, 2, 3)));
            Chunk(w, "4DVL", 2, VertexList((0, 0, 0), (-3, -32768, 32767)));
        }
        var model = LoadModel(payload.ToArray());
        Assert.False(model.IsScripted);

        Assert.Equal((-48, -524288, 524272), Holder(model, 1).EffectPoint(1));
        Assert.Equal((16, 32, 48), Holder(model, 0).EffectPoint(1));
        Assert.Equal((0, 0, 0), Holder(model, 1).EffectPoint(0)); // slot 255
        Assert.Equal((0, 0, 0), Holder(model, 1).EffectPoint(2)); // vertex index past the list
        Assert.Equal((0, 0, 0), Holder(model, 2).EffectPoint(1)); // no vertex list for frame+1
    }

    /// <summary>A synthetic 0x4C record: kind 0x59 glow actor, +0x1E selector, zero offset/flags.</summary>
    private static SpawnTableRecord GlowRecord(byte column, sbyte selector)
    {
        var payload = new byte[0x4C];
        payload[0x04] = 0x59;
        payload[0x14] = column;
        payload[0x1E] = unchecked((byte)selector);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0x20), 1); // no deferral mark
        return new SpawnTableRecord(0x59, column, 0, 1, payload);
    }

    /// <summary>
    /// Production-path regression: a two-frame 3DHS fixture loaded through MisFile supplies the
    /// holder of an anchor node passed to <see cref="SpawnTableFactory.SpawnTypeAtOwner"/>. The
    /// installed, in-range, non-deferred kind-0x59 record selects point 1 at +0x1E with no link
    /// copy, no random placement, identity basis and zero record offset, so the created object
    /// sits at the holder position plus the frame base - not plus the selector's own point.
    /// Reintroducing the selector offset into the frame index moves the object and fails here.
    /// </summary>
    [Fact]
    public void SpawnTypeAtOwner_PlacesTheCreatedObjectAtTheHolderPlusTheFrameBase()
    {
        using var payload = new MemoryStream();
        using (var w = new BinaryWriter(payload, Encoding.UTF8, true))
        {
            Chunk(w, "4DGI", 1, Words(1u << 25));
            Chunk(w, "3DHS", 2, Points((10, 11, 12), (50, 60, 70), (-9, 21, -37), (-80, -90, -100)));
        }
        var model = LoadModel(payload.ToArray());
        var factory = new SpawnTableFactory(new[] { GlowRecord(0x70, 1) });
        Assert.Equal(0, factory.GetCellFlags(1, 0x70) & 5); // installed, not deferred

        var created = new List<SpawnedTableObject>();
        var node = new SpawnAnchorNode(Holder(model, 1, 0x1000, 0x2000, 0x3000));
        var outcome = factory.SpawnTypeAtOwner(0x70, 1, (0, 0, 0), Origin, created, anchorNode: node);
        Assert.Equal(SpawnAtOwnerOutcome.Created, outcome);
        var spawned = Assert.Single(created);
        Assert.NotNull(spawned.GlowActor);
        // Frame 1 base (-9, 21, -37) << 4 = (-144, 336, -592); the selector's own point
        // (-80, -90, -100) << 4 would land the object at (0x1000-1280, 0x2000-1440, 0x3000-1600).
        Assert.Equal((0x1000 - 144, 0x2000 + 336, 0x3000 - 592), spawned.Position);
        Assert.Equal(Identity, spawned.Placement![..9]);
        Assert.Equal(spawned.Position,
            (spawned.Placement[9], spawned.Placement[10], spawned.Placement[11]));

        // Zero record offset: at the origin the object sits exactly at the frame base.
        created.Clear();
        var atOrigin = new SpawnAnchorNode(Holder(model, 1));
        Assert.Equal(SpawnAtOwnerOutcome.Created,
            factory.SpawnTypeAtOwner(0x70, 1, (0, 0, 0), Origin, created, anchorNode: atOrigin));
        Assert.Equal((-144, 336, -592), Assert.Single(created).Position);

        // Frame 0 selects the first frame's base through the same production path.
        created.Clear();
        var frame0 = new SpawnAnchorNode(Holder(model, 0, 0x1000, 0x2000, 0x3000));
        Assert.Equal(SpawnAtOwnerOutcome.Created,
            factory.SpawnTypeAtOwner(0x70, 1, (0, 0, 0), Origin, created, anchorNode: frame0));
        Assert.Equal((0x1000 + 160, 0x2000 + 176, 0x3000 + 192), Assert.Single(created).Position);
    }
}
