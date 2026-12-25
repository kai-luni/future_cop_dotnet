using FutureCop.Assets;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 194: the enqueue side of the upload ring <c>D_800A0660</c> (gQueueVramUpload,
/// <c>func_8001BBEC</c>, gQueueVramUpload.c:46-62), with the vectors of
/// <c>tests/host/leaf_more_harness.c:981-994</c> (@leaf 8001BBEC).
/// </summary>
/// <remarks>
/// The C stores the raw source pointer <c>chunk + stride * index + 0x28</c>, so its vectors use
/// integer addresses; the port stores the bank and the frame index that pointer addresses, and the
/// fixture supplies real <see cref="CanmPortraitBank"/> instances and in-range frame indices instead.
/// The C also writes one padding-free twenty-byte record per slot, so "untouched neighbours" here are
/// the other slots of the ring.
/// </remarks>
public sealed class VramUploadRingTests
{
    private const string M2C = "CW/M2C.MIS";

    [MissionFact(M2C)]
    public void Enqueue_WritesTheWholeDescriptorAndWrapsThreeToZeroToOne()
    {
        var banks = CanmPortraitBank.FindAll(File.ReadAllBytes(RetailMissions.Find(M2C)!));
        Assert.True(banks.Count >= 4, "M2C carries fewer than four CANM chunks");
        // The table of gQueueVramUpload.c:14-19 holds four records.
        Assert.Equal(4, VramUploadRing.Slots);

        var ring = new VramUploadRing();

        // Slots 0-2 hold three distinct entries, so the next enqueue is the C vector's index 3.
        ring.Queue(1, banks[0], 0, CanmPortraitBank.VramX, CanmPortraitBank.VramY, 0);
        ring.Queue(2, banks[0], 1, 0x3D0, 0x1D0, 1);
        ring.Queue(3, banks[1], 0, 0x3E0, 0x1E0, 2);
        Assert.Equal(3, ring.WriteIndex);
        var older = new[] { ring.Slot(0), ring.Slot(1), ring.Slot(2) };

        // func_8001BBEC(10, source, 30, 40, 241): the release word, the source, the destination
        // column and row and the mode byte of gQueueVramUpload.c:53-57, then the index advance of
        // :59-61 which resets it to zero at four.
        ring.Queue(10, banks[2], 5, 30, 40, 241);
        Assert.Equal(0, ring.WriteIndex);

        var last = ring.Slot(3);
        Assert.Equal(10, last.Release);
        Assert.Same(banks[2], last.Source);
        Assert.Equal(5, last.Frame);
        Assert.Equal((byte)241, last.Mode);
        Assert.Equal(30, last.X);
        Assert.Equal(40, last.Y);

        // Only slot 3 of the table was written; the older records and the submit index keep their
        // values (the C harness checks the same untouched neighbours around its one record).
        Assert.Equal(older[0], ring.Slot(0));
        Assert.Equal(older[1], ring.Slot(1));
        Assert.Equal(older[2], ring.Slot(2));
        Assert.Equal(0, ring.SubmitIndex);

        // A different descriptor: the next enqueue reuses slot zero without disturbing slot 3, and
        // the index lands on one.
        ring.Queue(11, banks[3], 6, 0x3F0, 0x1F8, 0);
        Assert.Equal(1, ring.WriteIndex);

        var first = ring.Slot(0);
        Assert.Equal(11, first.Release);
        Assert.Same(banks[3], first.Source);
        Assert.Equal(6, first.Frame);
        Assert.Equal((byte)0, first.Mode);
        Assert.Equal(0x3F0, first.X);
        Assert.Equal(0x1F8, first.Y);

        Assert.Equal(last, ring.Slot(3));
        Assert.Equal(older[1], ring.Slot(1));
        Assert.Equal(older[2], ring.Slot(2));
        Assert.Equal(0, ring.SubmitIndex);
    }
}
