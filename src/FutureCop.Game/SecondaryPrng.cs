namespace FutureCop.Game;

/// <summary>
/// Secondary retail PRNG: <c>func_800197A8</c> <c>gSeedPrng</c> (<c>gSeedPrng.c:36-49</c>, LCG
/// <c>func_80019720</c> fills <c>D_800A0480</c> then <c>D_800A04D0</c> <c>gStateEntryTable</c> with
/// cursor <c>D_8009F5AC</c> <c>gFreeRangeCursor</c> reset to <c>0x14</c>) and the additive
/// lagged-Fibonacci draw <c>func_800196C4</c> (<c>gAdvanceSecondaryPrng.c:34-48</c>).
/// </summary>
public sealed class SecondaryPrng
{
    /// <summary>Retail boot seed passed by <c>gInitReciprocalTable</c> (<c>func_80019828</c>, <c>gInitReciprocalTable.c:60</c>).</summary>
    public const int DefaultSeed = 0x457;

    private const int RingLength = 0x14;

    private int _seed;
    private int _cursor;
    private readonly int[] _state = new int[RingLength];

    public SecondaryPrng(int seed = DefaultSeed) => Seed(seed);

    /// <summary>Ring cursor <c>D_8009F5AC</c> (<c>gFreeRangeCursor</c>).</summary>
    internal int Cursor
    {
        get => _cursor;
        set => _cursor = value;
    }

    /// <summary>20-word ring table <c>D_800A04D0</c> (<c>gStateEntryTable</c>).</summary>
    internal int[] State => _state;

    /// <summary>
    /// Seeds the secondary ring table from <c>gSeedPrng</c> (<c>func_800197A8</c>, <c>gSeedPrng.c:36-49</c>):
    /// advances <c>func_80019720</c> 20 times past <c>D_800A0480</c>, then fills <c>D_800A04D0[0..19]</c>
    /// with the next 20 outputs and resets <c>D_8009F5AC</c> to <c>0x14</c>.
    /// </summary>
    public void Seed(int seed)
    {
        _seed = seed;
        _cursor = RingLength;
        for (int i = 0; i < RingLength; i++) NextLcg(); // D_800A0480 (gStateTable), owned by RetailRandom
        for (int i = 0; i < RingLength; i++) _state[i] = NextLcg(); // D_800A04D0 (gStateEntryTable)
    }

    /// <summary>func_80019720 (<c>gNextLcgRand.c:27-39</c>).</summary>
    private int NextLcg()
    {
        unchecked
        {
            uint high = ((uint)_seed >> 16) * 16807;
            uint low = (uint)(_seed & 0xFFFF) * 16807;
            _seed = (int)(low + ((high & 0x7FFF) << 16) + (high >> 15));
            if (_seed < 0) _seed -= 0x7FFFFFFF;
            return _seed;
        }
    }

    /// <summary>func_800196C4 (<c>gAdvanceSecondaryPrng.c:34-48</c>).</summary>
    public int Next()
    {
        unchecked
        {
            int i = _cursor - 1;
            int j = _cursor + 2;
            if (i < 0)
            {
                i = 0x13;
            }
            else if (j >= 0x14)
            {
                j = _cursor - 0x12;
            }
            _cursor = i;
            return _state[i] += _state[j];
        }
    }
}
