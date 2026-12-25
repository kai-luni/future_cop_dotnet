using System.Buffers.Binary;

namespace FutureCop.Assets;

/// <summary>
/// Unpacks a movie audio chunk into the two SPU ADPCM byte streams. This is the
/// input transformation of gMovieAudioChunkPush (func_80086FE4) and
/// gMovieAudioChunkPushSplit (func_80087430), not the ring, DMA, or mixer.
/// </summary>
public static class MovieAudioChunk
{
    public readonly record struct Channels(byte[] Left, byte[] Right);

    public static Channels Unpack(byte[] chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        return Unpack(chunk.AsSpan());
    }

    public static Channels Unpack(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8 || BinaryPrimitives.ReadUInt32BigEndian(data.Slice(4, 4)) != data.Length)
            throw new InvalidDataException("Invalid movie audio chunk length.");

        uint tag = BinaryPrimitives.ReadUInt32BigEndian(data);
        if (tag is 0x61753030 or 0x61753031) // au00, au01
        {
            if (data.Length < 16) throw new InvalidDataException("Short split movie audio header.");
            // gMovieAudioChunkPushSplit.c:45-51: round each half down to 15-byte groups.
            int channelLength = ((data.Length - 16) / 2) / 15 * 15;
            return new Channels(Expand(data.Slice(16, channelLength)),
                Expand(data.Slice(16 + channelLength, channelLength)));
        }

        if (tag is not (0x41643130 or 0x41643131 or 0x61643130 or 0x61643131 or 0x61643230 or 0x61643231))
            throw new InvalidDataException("Unknown movie audio chunk tag.");
        int header = (tag >> 16) == 0x6164 ? 16 : 12;
        if (data.Length < header) throw new InvalidDataException("Short movie audio header.");
        ReadOnlySpan<byte> payload = data[header..];
        if ((tag & 0xffffff00u) == 0x61643200u)
        {
            int channelLength = payload.Length / 2;
            return new Channels(payload[..channelLength].ToArray(), payload.Slice(channelLength, channelLength).ToArray());
        }
        return new Channels(payload.ToArray(), payload.ToArray());
    }

    private static byte[] Expand(ReadOnlySpan<byte> source)
    {
        // gExpand15To16Padded.c:29-45 inserts a zero flags byte after the ADPCM header.
        var result = new byte[source.Length / 15 * 16];
        for (int src = 0, dst = 0; src < source.Length; src += 15, dst += 16)
        {
            result[dst] = source[src];
            source.Slice(src + 1, 14).CopyTo(result.AsSpan(dst + 2, 14));
        }
        return result;
    }
}
