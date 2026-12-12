using System.Buffers.Binary;
using System.Text;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

public class SoundBankRoutingTests
{
    // func_80047344: low-byte key deduplication precedes the four-ID routing loop.
    [Fact]
    public void ParserRoutesIdsAndDoesNotRegisterDuplicateKeyAliases()
    {
        string path = Path.Combine(Directory.GetCurrentDirectory(), $"sound-routing-{Guid.NewGuid():N}.mis");
        try
        {
            File.WriteAllBytes(path, Fixture());
            var bank = SoundBank.FromMisFile(path);
            Assert.Equal(0x2a, bank.LookupWeaponState(5)!.BankIndex);
            Assert.Equal(0x3b, bank.LookupEffect(5)!.BankIndex);
            Assert.NotEqual(bank.LookupWeaponState(5)!.Samples[0].Pcm, bank.LookupEffect(5)!.Samples[0].Pcm);
            Assert.Equal(0x3b, bank.EffectTable[0x45].BankIndex);
            Assert.False(bank.HighTable.ContainsKey(0x45));
            Assert.Equal(0x2a, bank.LookupWeaponState(0x46)!.BankIndex);
            Assert.Same(bank.LookupWeaponState(0x46), bank.LookupEffect(0x46));
            Assert.Equal(0x3b, bank.LookupHigh(0x81)!.BankIndex);
            Assert.DoesNotContain((byte)0, bank.WeaponStateTable.Keys);
            Assert.DoesNotContain((byte)0, bank.EffectTable.Keys);
            Assert.DoesNotContain((byte)0x82, bank.HighTable.Keys);
            Assert.Null(bank.LookupWeaponState(6));
            Assert.Null(bank.LookupEffect(6));
        }
        finally { File.Delete(path); }
    }

    // func_80047344: a new slot publishes byte 4 clamped to [1,10] and byte 5 capped at 4
    // (80047344.c:73-84); a repeated low-byte key returns before those clamps (80047344.c:64-67).
    [Fact]
    public void ParserNormalizesFirstRegistrationFlags()
    {
        var bank = SoundBank.FromMisBytes(Fixture());

        Assert.Equal(1, bank.LookupWeaponState(5)!.Flags4);
        Assert.Equal(4, bank.LookupWeaponState(5)!.Flags5);
        Assert.Equal(10, bank.LookupEffect(5)!.Flags4);
        Assert.Equal(2, bank.LookupEffect(5)!.Flags5);
        Assert.Equal(0, bank.LookupEffect(7)!.Flags5);
    }

    private static byte[] Fixture()
    {
        var cshd = new byte[58];
        U16(cshd, 2, 1); U16(cshd, 4, 1); U16(cshd, 6, 4); U16(cshd, 8, 10);
        U16(cshd, 10, 0x2a); cshd[15] = 9; cshd[17] = 1;
        cshd[18] = 5; cshd[19] = 0x46; cshd[20] = 0; cshd[21] = 0x82;
        U16(cshd, 22, 0x3b); cshd[24] = 1; cshd[26] = 20; cshd[27] = 2;
        cshd[30] = 5; cshd[31] = 0x45; cshd[32] = 0x81;
        U16(cshd, 34, 0x12a); cshd[36] = 1; cshd[38] = 20; cshd[39] = 2; cshd[41] = 1; cshd[42] = 6;
        U16(cshd, 46, 0x51); cshd[48] = 1; cshd[50] = 3; cshd[54] = 7;
        var vh = new byte[72]; vh[4] = 2;
        I32(vh, 0x10, 24); I32(vh, 0x14, 48);
        U16(vh, 42, 0x1000); I32(vh, 44, 0);
        U16(vh, 66, 0x1000); I32(vh, 68, 16);
        var vb = new byte[32]; vb[1] = 1; vb[2] = 0x11; vb[17] = 1; vb[18] = 0x22;
        using var stream = new MemoryStream();
        Chunk(stream, "Cvkh", vh); Chunk(stream, "Cvkb", vb); Chunk(stream, "Cshd", cshd);
        return stream.ToArray();
    }
    private static void U16(byte[] b, int p, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(p), v);
    private static void I32(byte[] b, int p, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(p), v);
    private static void Chunk(Stream stream, string name, byte[] payload)
    {
        int size = (payload.Length + 3) & ~3;
        var header = new byte[36]; Tag(header, 0, "SHOC"); I32(header, 4, 36);
        Tag(header, 16, "SHDR"); Tag(header, 24, name); I32(header, 28, 1); I32(header, 32, payload.Length);
        var packet = new byte[20 + size]; Tag(packet, 0, "SHOC"); I32(packet, 4, packet.Length); Tag(packet, 16, "SDAT");
        payload.CopyTo(packet, 20); stream.Write(header); stream.Write(packet);
    }
    private static void Tag(byte[] b, int p, string tag)
    {
        var bytes = Encoding.ASCII.GetBytes(tag); Array.Reverse(bytes); bytes.CopyTo(b, p);
    }
}
