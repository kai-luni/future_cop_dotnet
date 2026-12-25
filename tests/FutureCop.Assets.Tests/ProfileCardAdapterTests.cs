using System.Text;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// func_80020C90 / gFindCardFileSlot.c:45-67 through the actual directory parser. The round-8
/// harness test_80020C90 stubs that parser (leaf_queue_r8_harness.c:869-893), so its synthetic
/// slot 0 and state-2 name cannot survive the real parser. Here frames produce the equivalent
/// observable 9, 15, miss, unusable sequence; slot-zero cases use the real disc label instead.
/// </summary>
public sealed class ProfileCardAdapterTests
{
    private static byte[] Bytes(string s) => Encoding.ASCII.GetBytes(s);

    private sealed class Card : IProfileCardDevice
    {
        public readonly byte[] Frames = new byte[15 * 0x80];
        public int Usable = 1;
        public readonly List<int> Checks = new();
        public int DirectoryReads;
        public int IsCardResultUsable(int argument) { Checks.Add(argument); return Usable; }
        public Memory<byte> DirectoryFrames { get { DirectoryReads++; return Frames; } }
        public ReadOnlyMemory<byte> EmptySlotLabel => Bytes("EMPTY\0");

        public void Frame(int slot, byte type, string name, bool valid = true)
        {
            Span<byte> f = Frames.AsSpan((slot - 1) * 0x80, 0x80);
            f.Clear();
            Bytes(name).CopyTo(f.Slice(10, 20));
            f[0] = type;
            for (int i = 0; i < 0x7f; i++) f[0x7f] ^= f[i];
            if (!valid) f[0x7f] ^= 1;
        }
        public Card()
        {
            for (int i = 1; i < 16; i++) Frame(i, 0x51, "BASLUS-00738");
        }
    }

    [Fact]
    public void RoundEightSequenceUsesFirstStateOneMatchAndChecksStatusBeforeParsing()
    {
        var card = new Card();
        card.Frame(4, 0xa0, "BASLUS-00739");
        card.Frame(9, 0x51, "BASLUS-00739");
        card.Frame(15, 0x51, "BASLUS-00739");
        var adapter = new ProfileCardAdapter(card);

        Assert.Equal(9, adapter.FindCardFileSlot(Bytes("BASLUS-00739\0")));
        Assert.Equal(new[] { 1 }, card.Checks);
        Assert.Equal(1, card.DirectoryReads);
        card.Frame(9, 0x51, "BASLUS-00738");
        Assert.Equal(15, adapter.FindCardFileSlot(Bytes("BASLUS-00739\0")));
        card.Frame(15, 0xa0, "BASLUS-00739");
        Assert.Equal(0, adapter.FindCardFileSlot(Bytes("BASLUS-00739\0")));
        card.Frame(15, 0x51, "BASLUS-00739");
        card.Usable = 0;
        Assert.Equal(0, adapter.FindCardFileSlot(Bytes("BASLUS-00739\0")));
        Assert.Equal(new[] { 1, 1, 1, 1 }, card.Checks);
        Assert.Equal(3, card.DirectoryReads);
    }

    [Fact]
    public void ActualSlotZeroMatchStopsBeforeLaterMatchButMissAlsoReturnsZero()
    {
        // D_80010AE8 is "UNKNOWNA\0" on disc; parser installs it at slot 0 (C:69-74).
        var card = new Card();
        card.Frame(3, 0x51, "UNKNOWNA");
        var adapter = new ProfileCardAdapter(card);
        Assert.Equal(0, adapter.FindCardFileSlot(Bytes("UNKNOWNA\0ignored")));
        Assert.Equal(0, adapter.FindCardFileSlot(Bytes("unknowna\0")));
        Assert.Equal(1, adapter.FindCardFileSlot(Bytes("BASLUS-00738\0")));
    }

    [Fact]
    public void ParserChecksAllFramesBeforeScanAndRejectsBadChecksums()
    {
        // gParseCardDirectory.c:80-109: corrupt types become 0x53 and fallback UNKNOWNC.
        var card = new Card();
        card.Frame(2, 0x51, "MATCH", valid: false);
        card.Frame(7, 0x51, "MATCH");
        card.Frame(15, 0x51, "LATE", valid: false);
        var adapter = new ProfileCardAdapter(card);
        Assert.Equal(7, adapter.FindCardFileSlot(Bytes("MATCH\0")));
        Assert.Equal(0x53, card.Frames[(2 - 1) * 0x80]);
        Assert.Equal(0x53, card.Frames[(15 - 1) * 0x80]);
        Assert.Equal(2, adapter.FindCardFileSlot(Bytes("UNKNOWNC\0")));
    }

    [Fact]
    public void ScanUsesStateOneAndCaseSensitiveNulTerminatedBytes()
    {
        var card = new Card();
        card.Frame(2, 0xa1, "ignored");
        card.Frame(4, 0xa3, "ignored");
        card.Frame(6, 0x51, "BASLUS-00739");
        var adapter = new ProfileCardAdapter(card);
        Assert.Equal(0, adapter.FindCardFileSlot(Bytes("EMPTY\0")));
        Assert.Equal(0, adapter.FindCardFileSlot(Bytes("baslus-00739\0")));
        Assert.Equal(6, adapter.FindCardFileSlot(Bytes("BASLUS-00739\0anything")));
        Assert.Equal(0, adapter.FindCardFileSlot(Bytes("BASLUS-0073\0")));
    }

    [Fact]
    public void ProfileTitleUsesExistingEncoderAtTheSameBoundary()
    {
        var adapter = new ProfileCardAdapter(new Card());
        var image = new byte[0x50];
        adapter.EncodeProfileTitle(image, Bytes("Az\0"));
        Assert.Equal(new byte[] { 0x82, 0x60, 0x82, 0x9a, 0, 0 }, image[4..10]);
    }
}
