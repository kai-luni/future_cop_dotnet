using System.Buffers.Binary;

namespace FutureCop.Game;

/// <summary>
/// Per-player 20-byte HUD/entity gauge record (<c>struct Unk5A190Gauge</c> at <c>state + 0x54</c>,
/// <c>gInitEntityGauge.c</c>, <c>gInitHudGauge.c</c>, <c>gSetEntityGaugeValue.c</c>,
/// <c>gPlayGaugeEdgeSound.c</c>).
/// </summary>
public sealed class GaugeEdgeState
{
    /// <summary>Retail ROM address of <c>D_8009AFA0</c> (<c>gInitEntityGauge.c:4</c>, <c>gCopyDefaultGaugeRecord.c:4</c>).</summary>
    public const uint DefaultTemplateAddress = 0x8009AFA0u;

    /// <summary>File offset of <c>D_8009AFA0</c> in <c>SLUS_007.39</c> (<c>0x8009AFA0 - 0x80010000 + 0x800</c>).</summary>
    public const int DefaultTemplateFileOffset = 0x8B7A0;

    /// <summary>Size in bytes of one gauge record (<c>0x14</c>, <c>gInitEntityGauge.c:35</c>).</summary>
    public const int RecordSize = 0x14;

    /// <summary>Byte offset of the edge cue id inside the gauge record (<c>gPlayGaugeEdgeSound.c:10-11</c>).</summary>
    public const int SoundOffset = 0x13;

    /// <summary>Byte at <c>D_8009AFA0 + 0x13</c> (word <c>0x0E140002</c>, <c>gCopyDefaultGaugeRecord.c:13</c>).</summary>
    public const byte DefaultSound = 0x0E;

    /// <summary>
    /// Byte-exact 20-byte copy of <c>D_8009AFA0</c> from <c>SLUS_007.39</c> at file offset <c>0x8B7A0</c>:
    /// words <c>0x12C, 0x12C, 0x51EB, 0x64, 0x0E140002</c> (<c>gCopyDefaultGaugeRecord.c:13</c>).
    /// </summary>
    public static readonly byte[] DefaultTemplateBytes =
        Convert.FromHexString("2C0100002C010000EB510000640000000200140E");

    /// <summary>Gauge +0x00 (<c>unk00</c> / divisor).</summary>
    public int Max { get; set; }

    /// <summary>Gauge +0x04 (<c>value</c>).</summary>
    public int Value { get; set; }

    /// <summary>Gauge +0x08 (<c>unk08</c>, scale <c>0x600000 / divisor</c>).</summary>
    public int Unk08 { get; set; }

    /// <summary>Gauge +0x0C (<c>limit</c>, <c>divisor / 3</c>).</summary>
    public int Limit { get; set; }

    /// <summary>Gauge +0x10 (<c>state</c>: 2 = full, 1 = below limit, 0 = empty).</summary>
    public byte State { get; set; }

    /// <summary>Gauge +0x11 (<c>unk11[0]</c>).</summary>
    public byte Pad11 { get; set; }

    /// <summary>Gauge +0x12 (<c>unk11[1]</c>).</summary>
    public byte Pad12 { get; set; }

    /// <summary>Gauge +0x13 (<c>sound</c>, unsigned effect id passed to <c>gPlayNonpositionalSoundEffect</c>).</summary>
    public byte Sound { get; set; }

    /// <summary>Creates a gauge initialized from the retail default 20-byte template <c>D_8009AFA0</c>.</summary>
    public static GaugeEdgeState FromDefaultTemplate() => FromTemplate(DefaultTemplateBytes);

    /// <summary>Creates a gauge initialized from a 20-byte template record.</summary>
    public static GaugeEdgeState FromTemplate(ReadOnlySpan<byte> template)
    {
        var gauge = new GaugeEdgeState();
        gauge.CopyFrom(template);
        return gauge;
    }

    /// <summary>
    /// <c>gInitEntityGauge</c> (<c>func_8005A070</c>, <c>gInitEntityGauge.c:33-36</c>) /
    /// <c>gCopyDefaultGaugeRecord</c> (<c>func_8005A09C</c>, <c>gCopyDefaultGaugeRecord.c:32-35</c>):
    /// copies a 20-byte gauge template into this record.
    /// </summary>
    public void CopyFrom(ReadOnlySpan<byte> template)
    {
        if (template.Length < RecordSize)
            throw new ArgumentException($"Gauge template requires at least {RecordSize} bytes.", nameof(template));
        Max = BinaryPrimitives.ReadInt32LittleEndian(template.Slice(0x00, 4));
        Value = BinaryPrimitives.ReadInt32LittleEndian(template.Slice(0x04, 4));
        Unk08 = BinaryPrimitives.ReadInt32LittleEndian(template.Slice(0x08, 4));
        Limit = BinaryPrimitives.ReadInt32LittleEndian(template.Slice(0x0C, 4));
        State = template[0x10];
        Pad11 = template[0x11];
        Pad12 = template[0x12];
        Sound = template[SoundOffset];
    }

    /// <summary>
    /// <c>gInitHudGauge</c> (<c>func_8005A0C4</c>, <c>gInitHudGauge.c:39-58</c>):
    /// clamps negative <paramref name="value"/> to 0, records divisor/value/limit/scale, and sets
    /// initial state 2 (&gt; limit), 1 (&gt; 0), or 0. Preserves bytes <c>+0x11..+0x13</c> (<see cref="Sound"/>).
    /// </summary>
    public void InitHudGauge(int value, int divisor)
    {
        if (value < 0) value = 0;                                        // :43-45
        Max = divisor;                                                   // :46
        Value = value;                                                   // :47
        int limit = divisor / 3;                                         // :48
        Limit = limit;                                                   // :49
        Unk08 = divisor != 0 ? 0x600000 / divisor : 0;                   // :50
        State = value > limit ? (byte)2 : value > 0 ? (byte)1 : (byte)0; // :51-57
    }

    /// <summary>
    /// <c>gSetEntityGaugeValue</c> (<c>func_8005A190</c>, <c>gSetEntityGaugeValue.c:46-66</c>):
    /// clamps negative <paramref name="value"/> to 0, stores <see cref="Value"/>, and drives the
    /// three-state fill machine while preserving <see cref="Unk08"/> and <see cref="Sound"/>.
    /// </summary>
    /// <returns><c>true</c> when a falling edge fires <c>gPlayGaugeEdgeSound</c>.</returns>
    public bool SetValue(int value)
    {
        if (value < 0) value = 0;                   // :50-52
        Value = value;                              // :54
        if (value >= Limit)                         // :55-58
        {
            State = 2;
            return false;
        }
        if (State == 2)                             // :59-61
        {
            State = 1;
            return true;
        }
        if (State == 1 && value <= 0)               // :62-65
        {
            State = 0;
            return true;
        }
        return false;
    }

    /// <summary>
    /// <c>gSetEntityGaugeValue</c> (<c>func_8005A190</c>, <c>gSetEntityGaugeValue.c:46-66</c>) wired
    /// directly to <c>gPlayGaugeEdgeSound</c> (<c>func_8005A154</c>, <c>gPlayGaugeEdgeSound.c:44-47</c>).
    /// </summary>
    public static void SetValue<TOwner>(sbyte side, GaugeEdgeState gauge, int value,
        ReadOnlySpan<TOwner> playerEntities, Action<byte, TOwner> playNonPositional)
    {
        ArgumentNullException.ThrowIfNull(gauge);
        if (gauge.SetValue(value))
            PlayEdgeSound(side, gauge, playerEntities, playNonPositional);
    }

    /// <summary>
    /// <c>gPlayGaugeEdgeSound</c> (<c>func_8005A154</c>, <c>gPlayGaugeEdgeSound.c:44-47</c>):
    /// forwards the unsigned byte at gauge <c>+0x13</c> (<see cref="Sound"/>) and
    /// <c>gPlayerEntities[object-&gt;side]</c> to <c>gPlayNonpositionalSoundEffect</c>.
    /// </summary>
    public static void PlayEdgeSound<TOwner>(sbyte side, GaugeEdgeState gauge,
        ReadOnlySpan<TOwner> playerEntities, Action<byte, TOwner> playNonPositional)
    {
        ArgumentNullException.ThrowIfNull(gauge);
        ArgumentNullException.ThrowIfNull(playNonPositional);
        playNonPositional(gauge.Sound, playerEntities[side]); // :46
    }
}
