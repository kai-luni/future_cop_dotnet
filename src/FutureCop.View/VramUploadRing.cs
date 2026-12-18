using FutureCop.Assets;

namespace FutureCop.View;

/// <summary>
/// gQueueVramUpload (<c>func_8001BBEC</c>) and the MDEC arm of gSubmitRenderFrame
/// (<c>func_8001B4A8</c>): the four-slot ring <c>D_800A0660</c> with its write index
/// <c>D_8009F5E8</c>.
/// </summary>
/// <remarks>
/// <para>
/// Each entry is the twenty bytes of <c>gQueueVramUpload.c:53-57</c>: <c>unk0</c> the source, <c>unk4</c>
/// the release word, <c>unk8</c> the byte mode, <c>unkC</c> and <c>unk10</c> the destination. Retail
/// stores the raw source pointer <c>chunk + stride * index + 0x28</c>; the port's only producer is the
/// synchronized portrait (<c>gStepSynchronizedPortrait.c:84</c>), so an entry keeps the bank and the
/// frame index that pointer addresses (<see cref="CanmPortraitBank.FrameBytes"/> starts at the same
/// byte).
/// </para>
/// <para>
/// The drain is the <c>gMdecUploadReclaimIndex</c>/<c>gMdecUploadSubmitIndex</c> pair
/// (<c>D_8009F5EC</c>/<c>D_8009F5F0</c>) of <c>gSubmitRenderFrame.c:331-357</c>: entries up to the
/// write index are handed to gDecodeMdecFrameToVram (<c>func_800861E4</c>) in queue order, and the
/// entries already submitted release their <c>unk4</c> word through func_80029650 when it is nonzero.
/// </para>
/// </remarks>
public sealed class VramUploadRing
{
    /// <summary>Slots of <c>D_800A0660</c>; the write index wraps at four (<c>gQueueVramUpload.c:59-61</c>).</summary>
    public const int Slots = 4;

    /// <summary>One twenty-byte ring entry of <c>D_800A0660</c>.</summary>
    /// <param name="Release">Entry <c>unk4</c>: handed to func_80029650 once the entry is submitted.</param>
    /// <param name="Source">Entry <c>unk0</c>: the portrait bank the queued pointer belongs to.</param>
    /// <param name="Frame">Frame index inside <paramref name="Source"/> (<c>chunk + stride * index</c>).</param>
    /// <param name="Mode">Entry <c>unk8</c>: gDecodeMdecFrameToVram's mode byte, 0 for the portrait.</param>
    /// <param name="X">Entry <c>unkC</c>: destination VRAM column.</param>
    /// <param name="Y">Entry <c>unk10</c>: destination VRAM row.</param>
    public readonly record struct Entry(int Release, CanmPortraitBank Source, int Frame, byte Mode, int X, int Y);

    private readonly Entry[] _entries = new Entry[Slots];

    /// <summary>Next slot to write, <c>D_8009F5E8</c>.</summary>
    public int WriteIndex { get; private set; }

    /// <summary>Next slot to submit, <c>D_8009F5F0</c>.</summary>
    public int SubmitIndex { get; private set; }

    /// <summary>
    /// Slot <paramref name="slot"/> of <c>D_800A0660</c> as the last enqueue left it. Retail reads the
    /// table only through gSubmitRenderFrame (<c>func_8001B4A8</c>); this seam lets a test observe the
    /// descriptor gQueueVramUpload (<c>func_8001BBEC</c>) stored without decoding it.
    /// </summary>
    internal Entry Slot(int slot) => _entries[slot];

    /// <summary>
    /// func_80029650 (<c>gReleaseStreamAssetReference</c>) for a submitted entry whose release word is
    /// not zero; unbound until a producer that owns an asset queues an entry.
    /// </summary>
    public Action<int>? ReleaseAsset { get; set; }

    /// <summary>
    /// gQueueVramUpload (<c>func_8001BBEC</c>, <c>gQueueVramUpload.c:46-62</c>): writes the five values
    /// into slot <see cref="WriteIndex"/> and wraps the index at four.
    /// </summary>
    public void Queue(int release, CanmPortraitBank source, int frame, int x, int y, byte mode)
    {
        ArgumentNullException.ThrowIfNull(source);
        _entries[WriteIndex] = new Entry(release, source, frame, mode, x, y);
        WriteIndex++;
        if (WriteIndex >= Slots)
            WriteIndex = 0;
    }

    /// <summary>
    /// The MDEC arm of gSubmitRenderFrame (<c>func_8001B4A8</c>, <c>gSubmitRenderFrame.c:331-357</c>):
    /// releases the submitted entries and decodes every queued one into <paramref name="vram"/>.
    /// </summary>
    /// <returns>Number of frames decoded into VRAM.</returns>
    public int Submit(Vram vram, WveVlcTable table)
    {
        ArgumentNullException.ThrowIfNull(vram);
        ArgumentNullException.ThrowIfNull(table);
        int decoded = 0;
        // Reclaim loop of :332-344, then the decode loop of :346-357; both walk the same index pair.
        while (SubmitIndex != WriteIndex)
        {
            var entry = _entries[SubmitIndex];
            if (entry.Release != 0)
                ReleaseAsset?.Invoke(entry.Release);
            // gDecodeMdecFrameToVram(*(u32 *)xbase, *(u8 *)(xbase + 8), *(u32 *)(xbase + 0xC),
            // *(u32 *)(xbase + 0x10)): the source, the mode byte and the destination rectangle.
            entry.Source.UploadFrame(vram, entry.Frame, table, entry.X, entry.Y);
            decoded++;
            SubmitIndex++;
            if (SubmitIndex >= Slots)
                SubmitIndex = 0;
        }
        return decoded;
    }
}
