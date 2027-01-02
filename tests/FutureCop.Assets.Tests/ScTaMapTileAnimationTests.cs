using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>Skips tests that need CW/LAX2.MIS when that mission is absent.</summary>
public sealed class Lax2FactAttribute : FactAttribute
{
    public Lax2FactAttribute()
    {
        if (Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL") != "1" &&
            ScTaMapTileAnimationTests.FindLax2Mission() is null)
            Skip = "Retail mission CW/LAX2.MIS is absent.";
    }
}

public class ScTaMapTileAnimationTests
{
    internal static string? FindLax2Mission()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc is null ? null : Path.Combine(disc, "CW", "LAX2.MIS");
        return path is not null && File.Exists(path) ? path : null;
    }

    private static ushort[,] CreateLeafRenderFrames()
    {
        // leaf_render_harness.c:852-857: ta_frames[f][k] = 0x100 * f + k
        var frames = new ushort[8, 4];
        for (int f = 0; f < 8; f++)
            for (int k = 0; k < 4; k++)
                frames[f, k] = (ushort)(0x100 * f + k);
        return frames;
    }

    private static byte[] PackFrames6Byte(ushort[,] frames)
    {
        // leaf_render_harness.c:869: 6-byte frame k starts at u16 index 3 * k
        var bytes = new byte[frames.GetLength(0) * 6];
        for (int f = 0; f < frames.GetLength(0); f++)
            for (int k = 0; k < 3; k++)
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan((f * 3 + k) * 2), frames[f, k]);
        return bytes;
    }

    private static byte[] PackFrames8Byte(ushort[,] frames)
    {
        var bytes = new byte[frames.GetLength(0) * 8];
        for (int f = 0; f < frames.GetLength(0); f++)
            for (int k = 0; k < 4; k++)
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan((f * 4 + k) * 2), frames[f, k]);
        return bytes;
    }

    private static byte[] FilledDstBuffer(int slots = 4, ushort fill = 0xEEEE)
    {
        var buf = new byte[slots * 8];
        for (int i = 0; i < slots * 4; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(i * 2), fill);
        return buf;
    }

    private static ushort ReadSlotWord(byte[] dst, int slot, int word) =>
        BinaryPrimitives.ReadUInt16LittleEndian(dst.AsSpan(slot * 8 + word * 2));

    private static void WriteU32(byte[] buf, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(offset), value);

    private static void WriteS16(byte[] buf, int offset, short value) =>
        BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(offset), value);

    private static void WriteU16(byte[] buf, int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(offset), value);

    /// <summary>
    /// Reproduces @leaf 800639D4 (tests/host/leaf_scene_harness.c:983-1064) and
    /// src/game/memory-resources/gParseMapSectionChunks.c:84-105: ScLA skip, Sect pointer
    /// relocation, ScTA list prepend onto D_8009FA04, p/q relocation, kind &gt;= 16 rate division
    /// 0x20000 / (value * a), and SLFX deduplication/flagging.
    /// </summary>
    [Fact]
    public void ParseSectionChunks_Leaf800639D4_RelocatesAndPrependsScTaList()
    {
        var buf = new byte[0x800];
        var tileDefs = new TileDefinitionTable();
        var animList = new ScTaMapTileAnimationList();
        var sentinel = new ScTaAnimationChunk(-1, 0, 12, Array.Empty<ScTaAnimationEntry>());
        animList.Prepend(sentinel);

        int p = 0;
        // 1. ScLA (ignored)
        WriteU32(buf, p + 0, 0x53634C41u);
        WriteU32(buf, p + 4, 16u);
        p += 16;

        // 2. Sect (size 0x620, c = (3 << 16) | 5, n = 2)
        int sectOffset = p;
        WriteU32(buf, sectOffset + 0, 0x53656374u);
        WriteU32(buf, sectOffset + 4, 0x620u);
        WriteU32(buf, sectOffset + 8, (3u << 16) | 5u);
        WriteS16(buf, sectOffset + 0x3CA, 2);
        p += 0x620;

        // 3. ScTA (header 12 + 2 * 16 = 44, size 64, count 2)
        int animOffset = p;
        WriteU32(buf, animOffset + 0, 0x53635441u);
        WriteU32(buf, animOffset + 4, 64u);
        WriteU32(buf, animOffset + 8, 2u);
        int e0 = animOffset + 12;
        buf[e0 + 0] = 2;   // a (max)
        buf[e0 + 2] = 4;   // kind
        WriteS16(buf, e0 + 4, 100);
        WriteU32(buf, e0 + 8, 0x10u);  // p
        WriteU32(buf, e0 + 12, 0x20u); // q
        int e1 = e0 + 16;
        buf[e1 + 0] = 4;   // a (max)
        buf[e1 + 2] = 16;  // kind >= 16
        WriteS16(buf, e1 + 4, 8);
        WriteU32(buf, e1 + 8, 0x30u);  // p
        WriteU32(buf, e1 + 12, 0x40u); // q
        p += 64;

        // 4. SLFX #1 (top nibble 1 -> sets flag and clears 0xFC)
        WriteU32(buf, p + 0, 0x534C4658u);
        WriteU32(buf, p + 4, 12u);
        WriteU32(buf, p + 8, 0x100000FFu);
        p += 12;

        // 5. SLFX #2 (top nibble 2 -> unmasked)
        WriteU32(buf, p + 0, 0x534C4658u);
        WriteU32(buf, p + 4, 12u);
        WriteU32(buf, p + 8, 0x200000FFu);
        p += 12;

        // 6. SLFX #3 (duplicate of #1 -> index 0)
        WriteU32(buf, p + 0, 0x534C4658u);
        WriteU32(buf, p + 4, 12u);
        WriteU32(buf, p + 8, 0x100000FFu);
        p += 12;

        // 7. Unknown tag
        WriteU32(buf, p + 0, 0x58585858u);
        WriteU32(buf, p + 4, 12u);
        p += 12;

        var section = LevelMap.ParseSectionChunks(3, buf[..p], tileDefs, animList, out bool hasAnimation);

        Assert.NotNull(section);
        Assert.True(hasAnimation);
        Assert.Equal(sectOffset + 0x5D8, section!.UvOffset);
        Assert.Equal(sectOffset + 0x5DE, section.ColourOffset);
        Assert.Equal(sectOffset + 0x5E8, section.DescriptorOffset);

        Assert.NotNull(animList.Head);
        Assert.NotSame(sentinel, animList.Head);
        Assert.Same(sentinel, animList.Head!.Next);
        Assert.Equal(2, animList.Head.Count);

        var parsed0 = animList.Head.Entries[0];
        var parsed1 = animList.Head.Entries[1];
        Assert.Equal(animOffset + 12 + 32 + 0x10, parsed0.SourceOffset);
        Assert.Equal(section.UvOffset + 0x20, parsed0.DestinationOffset);
        Assert.Equal(100, parsed0.Rate);

        Assert.Equal(animOffset + 12 + 32 + 0x30, parsed1.SourceOffset);
        Assert.Equal(section.UvOffset + 0x40, parsed1.DestinationOffset);
        Assert.Equal(0x1000, parsed1.Rate);

        Assert.Equal(1, tileDefs.SlfxFlag);
        Assert.Equal(2, tileDefs.Count);
        Assert.Equal(0x10000003u, tileDefs.Value(0));
        Assert.Equal(0x200000FFu, tileDefs.Value(1));
        Assert.Equal(0, section.TileSet);
    }

    /// <summary>
    /// Reproduces the @leaf 80063568 entry-list timer/wrap/ping-pong/random/frozen cases from
    /// tests/host/leaf_render_harness.c:866-921 and src/game/gpu-2d-hud/gStepMapTileAnimations.c:65-155.
    /// </summary>
    [Fact]
    public void StepMapTileAnimations_Leaf80063568_TimerModesAndCopyStrides()
    {
        var frames = CreateLeafRenderFrames();
        var src6 = PackFrames6Byte(frames);
        var src8 = PackFrames8Byte(frames);
        var dst = FilledDstBuffer();

        var e0 = new ScTaAnimationEntry(3, 2, 0, 0, 10, 5, src6, 0, dst, 0 * 8);  // expires, wraps 2 -> 0
        var e1 = new ScTaAnimationEntry(4, 0, 1, 1, 10, 3, src8, 0, dst, 1 * 8);  // backward 0 -> 3, 8-byte stride
        var e2 = new ScTaAnimationEntry(5, 1, 0, 0, 10, 20, src6, 0, dst, 0 * 8); // unexpired
        var e3 = new ScTaAnimationEntry(5, 1, 0, 4, 10, 1, src6, 0, dst, 1 * 8);  // frozen (flags & 4)
        var n1 = new ScTaAnimationChunk(1, 0, 0, new[] { e0, e1, e2, e3 });

        var e4 = new ScTaAnimationEntry(4, 3, 2, 0, 7, 2, src6, 0, dst, 2 * 8);   // ping-pong turns at max -> 2
        var e5 = new ScTaAnimationEntry(5, 0, 3, 0, 6, 0, src6, 0, dst, 3 * 8);   // random: 17 % 5 = 2
        var n2 = new ScTaAnimationChunk(2, 0, 0, new[] { e4, e5 });

        // Prepend n2 then n1 so Head is n1 -> n2 (matching leaf_render_harness.c:882 n1.next = &n2).
        var list = new ScTaMapTileAnimationList();
        list.Prepend(n2);
        list.Prepend(n1);

        int rngCalls = 0;
        var counterState = new byte[0x202]; // flag [0x201] = 0 -> counter half idle
        TilePattern.StepMapTileAnimations(list, counterState, 5, () =>
        {
            rngCalls++;
            return 17u;
        });

        Assert.Equal(0, e0.Cur);
        Assert.Equal(10, e0.Timer);
        Assert.Equal(frames[0, 0], ReadSlotWord(dst, 0, 0));
        Assert.Equal(frames[0, 2], ReadSlotWord(dst, 0, 2));
        Assert.Equal((ushort)0xEEEE, ReadSlotWord(dst, 0, 3)); // 6-byte frame copies 3 words only

        Assert.Equal(3, e1.Cur);
        Assert.Equal(8, e1.Timer);
        Assert.Equal(frames[3, 0], ReadSlotWord(dst, 1, 0));
        Assert.Equal(frames[3, 3], ReadSlotWord(dst, 1, 3));   // 8-byte frame copies 4 words

        Assert.Equal(1, e2.Cur);
        Assert.Equal(15, e2.Timer);
        Assert.Equal(1, e3.Timer); // frozen entry untouched

        Assert.Equal(2, e4.Cur);
        Assert.Equal(2, e4.Flags);
        Assert.Equal((ushort)0x0200, ReadSlotWord(dst, 2, 0)); // 6-byte frame 2 starts at word index 6 = ta_frames[2][0]

        Assert.Equal(2, e5.Cur);
        Assert.Equal(1, rngCalls);
        Assert.Equal((ushort)0x0201, ReadSlotWord(dst, 3, 1));

        // Ping-pong backward step 2 -> 1, then turn at 0 -> 1 (leaf_render_harness.c:914-920).
        TilePattern.StepMapTileAnimations(list, counterState, 7, () => 0u);
        Assert.Equal(1, e4.Cur);

        e4.Cur = 0;
        e4.Timer = 0;
        TilePattern.StepMapTileAnimations(list, counterState, 1, () => 0u);
        Assert.Equal(1, e4.Cur);
        Assert.Equal(0, e4.Flags);
    }

    /// <summary>
    /// Reproduces @leaf 80063568 trig cases (leaf_render_harness.c:922-938) and
    /// gStepMapTileAnimations.c:115-137 with real RetailAngles.SinCos (func_8001846C):
    /// type 0x11 uses sin(angle >> 3), other trig types use cos((angle &amp; 0x3FFF) >> 3),
    /// +0x10000 bias, (val * max) >> 17, max - 1 clamp, and skip-copy when cur is unchanged.
    /// </summary>
    [Fact]
    public void StepMapTileAnimations_Leaf80063568_TrigBranchesClampAndUnchangedSkip()
    {
        var frames = CreateLeafRenderFrames();
        var src6 = PackFrames6Byte(frames);
        var dst = FilledDstBuffer();

        // leaf_render_harness.c:925-937
        // e0: type=0x11, max=6, cur=0, rate=8, timer=0x100, dt=4 -> angle=0x104, sin(0x20)=0x0C90 -> val=3
        // e1: type=0x10, max=6, cur=5, rate=32, timer=0x7FF0, dt=4 -> angle=0x0000, cos(0)=0x10000 -> val=6 -> clamp 5 -> unchanged (no copy)
        var e0 = new ScTaAnimationEntry(6, 0, 0x11, 0, 8, 0x100, src6, 0, dst, 0 * 8);
        var e1 = new ScTaAnimationEntry(6, 5, 0x10, 0, 32, 0x7FF0, src6, 0, dst, 1 * 8);
        // Also test type=0x11 clamping at sin(0x400)=0x10000 -> (0x20000 * 6) >> 17 = 6 -> clamped to max - 1 = 5
        var e2 = new ScTaAnimationEntry(6, 0, 0x11, 0, 0, 0x2000, src6, 0, dst, 2 * 8);
        // Also test type=0x11 unchanged cur -> no copy
        var e3 = new ScTaAnimationEntry(6, 3, 0x11, 0, 8, 0x100, src6, 0, dst, 3 * 8);

        var list = new ScTaMapTileAnimationList();
        list.Prepend(new ScTaAnimationChunk(1, 0, 0, new[] { e0, e1, e2, e3 }));
        var counterState = new byte[0x202];

        TilePattern.StepMapTileAnimations(list, counterState, 4, () => 0u);

        Assert.Equal(0x104, e0.Timer);
        Assert.Equal(3, e0.Cur);
        Assert.Equal(frames[3, 0], ReadSlotWord(dst, 0, 0));
        Assert.Equal(frames[3, 1], ReadSlotWord(dst, 0, 1));
        Assert.Equal(frames[3, 2], ReadSlotWord(dst, 0, 2));
        Assert.Equal((ushort)0xEEEE, ReadSlotWord(dst, 0, 3));

        Assert.Equal(0x0000, e1.Timer);
        Assert.Equal(5, e1.Cur);
        Assert.Equal((ushort)0xEEEE, ReadSlotWord(dst, 1, 0));

        Assert.Equal(5, e2.Cur);
        Assert.Equal(frames[5, 0], ReadSlotWord(dst, 2, 0));

        Assert.Equal(3, e3.Cur);
        Assert.Equal((ushort)0xEEEE, ReadSlotWord(dst, 3, 0));
    }

    /// <summary>
    /// Timer countdown in gStepMapTileAnimations.c:75 reads e->timer as u16 before subtracting dt:
    /// a negative s16 timer (e.g. -32768 = 0x8000) is 32768 as u16, so subtracting dt = 5 yields
    /// (s16)32763 &gt; 0 and does not expire.
    /// </summary>
    [Fact]
    public void StepMapTileAnimations_TypeLessThan16_UsesUnsigned16BitTimerSubtraction()
    {
        var frames = CreateLeafRenderFrames();
        var src6 = PackFrames6Byte(frames);
        var dst = FilledDstBuffer();

        var entry = new ScTaAnimationEntry(4, 0, 0, 0, 10, short.MinValue, src6, 0, dst, 0);
        var list = new ScTaMapTileAnimationList();
        list.Prepend(new ScTaAnimationChunk(1, 0, 0, new[] { entry }));
        var counterState = new byte[0x202];

        TilePattern.StepMapTileAnimations(list, counterState, 5, () => 0u);

        Assert.Equal(0, entry.Cur);
        Assert.Equal((short)32763, entry.Timer);
        Assert.Equal((ushort)0xEEEE, ReadSlotWord(dst, 0, 0));
    }

    /// <summary>
    /// Parses shipped CW/LAX2.MIS (12 ScTA chunks, 34 entries), verifies every entry's relocated
    /// source/destination offset lands inside its own Ctil section, and verifies retail reverse-load
    /// list order (D_8009FA04).
    /// </summary>
    [Lax2Fact]
    public void Lax2Mission_ParsesAll12ScTaChunksInRetailOrderWithInBoundsRelocations()
    {
        string? mission = FindLax2Mission();
        Assert.True(mission != null, "retail mission CW/LAX2.MIS is absent (FC_REQUIRE_RETAIL=1)");

        var map = LevelMap.FromMisFile(mission!);

        Assert.Equal(12, map.TileAnimations.ChunkCount);
        Assert.Equal(34, map.TileAnimations.EntryCount);
        Assert.Equal(12, map.SectionsWithAnimations.Count);

        // D_8009FA04 prepends each ScTA chunk in Ctil load order, so walk order reverses SectionsWithAnimations.
        var walkSectionIds = map.TileAnimations.Chunks.Select(c => c.SectionId).ToArray();
        Assert.Equal(map.SectionsWithAnimations.Reverse().ToArray(), walkSectionIds);

        foreach (var chunk in map.TileAnimations.Chunks)
        {
            var section = map.Section(chunk.SectionId);
            Assert.NotNull(section);
            int frameDataStart = chunk.ChunkOffset + 12 + chunk.Count * 16;
            int chunkEnd = chunk.ChunkOffset + chunk.ChunkSize;
            Assert.InRange(chunk.ChunkOffset, 0, section!.Data.Length - 12);
            Assert.InRange(chunkEnd, frameDataStart, section.Data.Length);

            foreach (var entry in chunk.Entries)
            {
                Assert.Same(section.Data, entry.SourceData);
                Assert.Same(section.Data, entry.DestinationData);
                int stride = (entry.Flags & 1) != 0 ? 8 : 6;
                Assert.InRange(entry.SourceOffset, frameDataStart, chunkEnd - entry.Max * stride);
                Assert.InRange(entry.DestinationOffset, section.UvOffset, section.ColourOffset - stride);
            }
        }
    }

    private sealed class RecordingSink : IPrimitiveSink
    {
        public readonly List<(int U0, int V0, int U1, int V1, int U2, int V2, ushort Tpage, ushort Clut)> Textured = new();

        public void TexturedTriangle(
            int x0, int y0, int u0, int v0, byte r0, byte g0, byte b0,
            int x1, int y1, int u1, int v1, byte r1, byte g1, byte b1,
            int x2, int y2, int u2, int v2, byte r2, byte g2, byte b2,
            ushort tpage, ushort clut, bool semi)
        {
            Textured.Add((u0, v0, u1, v1, u2, v2, tpage, clut));
        }

        public void FlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2, byte red, byte green, byte blue)
        {
        }

        public void SemiTransparentFlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue, int abr)
        {
        }
    }

    /// <summary>
    /// Steps shipped CW/LAX2.MIS through production LevelScene.AdvanceSoloFrame for two distinct
    /// animation steps (5 ticks -> first expiry, then +200 ticks -> second expiry) and verifies
    /// the relocated destination words in section.Data and the rendered scene output change.
    /// </summary>
    [Lax2Fact]
    public void ProductionLevelScene_Lax2Mission_AdvancesScTaDestinationAcrossRenderHandoff()
    {
        string? mission = FindLax2Mission();
        Assert.True(mission != null, "retail mission CW/LAX2.MIS is absent (FC_REQUIRE_RETAIL=1)");

        var scene = new LevelScene(mission!);
        var sink = new RecordingSink();
        scene.Sink = sink;
        var camera = new LevelCamera();

        scene.Render(camera);
        int drawnAnimatedId = scene.DrawnSections.First(id => scene.Map.TileAnimations.EntriesForSection(id).Count > 0);
        var section = scene.Map.Section(drawnAnimatedId)!;
        var entry = scene.Map.TileAnimations.EntriesForSection(drawnAnimatedId)[0];

        // Frame 0: destination matches frame 0 words before any AdvanceSoloFrame call.
        ushort[] frame0Dst = Enumerable.Range(0, 4).Select(w => entry.DestinationWord(w)).ToArray();
        ushort[] expectedF0 = Enumerable.Range(0, 4).Select(w => entry.SourceFrameWord(0, w)).ToArray();
        Assert.Equal(expectedF0, frame0Dst);
        var uvsAtFrame0 = sink.Textured.ToArray();

        // First retail delta (5 ticks): timer 0 - 5 <= 0 -> type 1 wraps cur 0 -> max - 1.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);

        int expectedCur1 = entry.Max - 1;
        ushort[] expectedF1 = Enumerable.Range(0, 4).Select(w => entry.SourceFrameWord(expectedCur1, w)).ToArray();
        ushort[] actualAfter1 = Enumerable.Range(0, 4).Select(w => entry.DestinationWord(w)).ToArray();
        Assert.Equal(expectedCur1, entry.Cur);
        Assert.Equal(expectedF1, actualAfter1);
        Assert.NotEqual(frame0Dst, actualAfter1);
        Assert.Equal(expectedF1[0], section.TableU16(entry.DestinationOffset));

        sink.Textured.Clear();
        scene.Render(camera);
        var uvsAfterStep1 = sink.Textured.ToArray();

        // Advance past the reloaded rate (200 ticks = 40 frames of 5 ticks) -> cur steps max - 1 -> max - 2.
        int framesToNext = (entry.Timer + RetailClock.TicksPerFrame - 1) / RetailClock.TicksPerFrame;
        for (int i = 0; i < framesToNext; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);

        int expectedCur2 = entry.Max - 2;
        ushort[] expectedF2 = Enumerable.Range(0, 4).Select(w => entry.SourceFrameWord(expectedCur2, w)).ToArray();
        ushort[] actualAfter2 = Enumerable.Range(0, 4).Select(w => entry.DestinationWord(w)).ToArray();
        Assert.Equal(expectedCur2, entry.Cur);
        Assert.Equal(expectedF2, actualAfter2);
        Assert.NotEqual(actualAfter1, actualAfter2);

        sink.Textured.Clear();
        scene.Render(camera);
        var uvsAfterStep2 = sink.Textured.ToArray();

        Assert.NotEqual(uvsAtFrame0, uvsAfterStep1);
        Assert.NotEqual(uvsAfterStep1, uvsAfterStep2);
    }
}
