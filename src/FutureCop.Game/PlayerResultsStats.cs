namespace FutureCop.Game;

/// <summary>
/// One results column: the values <c>gGetPlayerResultsStat</c> (func_80059E9C) resolves for
/// stat ids 12, 13 and 14 from the front-end session block.
/// </summary>
/// <param name="Stat12">Id 12: gGameSession[0x21 + player index] (gGameSession[0x22] without a player).</param>
/// <param name="Stat13">Id 13: gGameSession[0x19 + player index] (gGameSession[0x1A] without a player).</param>
/// <param name="Stat14">Id 14: gGameSession[0x1F + player index] (gGameSession[0x20] without a player).</param>
public readonly record struct ResultStatColumn(int Stat12, int Stat13, int Stat14);

/// <summary>
/// The stat block <c>gGetPlayerResultsStat</c> reads: <c>struct Player</c> (gGetPlayerResultsStat.c:2)
/// with its twenty u16 value words at +0x00..+0x27, the two s32 time words at +0x28/+0x2C and the
/// signed player index at +0xC1. The same relative indices also address the module defaults table
/// <c>struct Defaults</c> (:4), whose values start at +0x28 instead of +0x00.
/// </summary>
/// <remarks>
/// The results ids address it three ways: the u16 value words below 12 (:65,:66), the s32 words that
/// alias two value words at +0x20/+0x24 (:74-78 for a player, :81-86 for the defaults table) and the
/// two time words at +0x28/+0x2C (:70,:74-78 and the <c>a + b</c> sum of :89-90).
/// </remarks>
public sealed class PlayerStatWords
{
    /// <summary>values[0x14]: the twenty u16 words of +0x00..+0x27 (defaults: +0x28..+0x4F).</summary>
    public const int ValueCount = 0x14;

    private readonly ushort[] _values = new ushort[ValueCount];

    /// <summary>One u16 value word; <paramref name="index"/> is relative to the block's values.</summary>
    public ushort this[int index]
    {
        get => _values[index];
        set => _values[index] = value;
    }

    /// <summary>
    /// The signed 32-bit word the ids 15 and 16 read (gGetPlayerResultsStat.c:74-78 for a player,
    /// :81-86 for the defaults table): the two u16 words at <paramref name="firstValue"/>, low half
    /// first. Id 15 is the pair at +0x10 (player +0x20, defaults +0x48), id 16 the pair at +0x12.
    /// </summary>
    public int Word32(int firstValue) =>
        unchecked((int)(_values[firstValue] | ((uint)_values[firstValue + 1] << 16)));

    /// <summary>
    /// Writes the signed 32-bit word <see cref="Word32"/> reads, low half first: the store
    /// gUpdatePlayerEntity.c:252 makes into the pair at +0x24 when it stamps the first outpost.
    /// </summary>
    public void SetWord32(int firstValue, int value)
    {
        _values[firstValue] = unchecked((ushort)value);
        _values[firstValue + 1] = unchecked((ushort)((uint)value >> 16));
    }

    /// <summary>+0x28 (id 17): the ticks accumulated while the unit was in the walker form.</summary>
    public int A { get; set; }

    /// <summary>+0x2C (id 18): the ticks accumulated while the unit was in the hover form.</summary>
    public int B { get; set; }
}

/// <summary>
/// The stat vocabulary of <c>gGetPlayerResultsStat</c> (func_80059E9C) as the results streams use it.
/// </summary>
/// <remarks>
/// <para>
/// The session-word branch comes first: stat ids 12, 13 and 14 are the three ids the results screen
/// resolves directly from <c>gGameSession[0]</c> (D_8009FA94) plus the signed player index, instead
/// of from the player block. <see cref="Resolve"/> adds the player-block families on top of it.
/// </para>
/// <para>
/// The retail label table names the rows these ids draw (D_8009F2C0): 12 "Outposts Claimed",
/// 13 "Current Points", 14 "Points Scored", 19 "Total Time" (the <c>a + b</c> sum), 15 "First Death",
/// 16 "First Outpost", 17 "Time as Walker" and 18 "Time as Hovercraft". The values of the ids 15..19
/// are the times gUpdatePlayerEntity writes into the block (+0x24 is stamped from <c>gFrameTime</c>
/// when the player's session outpost word first goes above zero, :251-252, and +0x28/+0x2C accumulate
/// the frame's ticks per form, :250).
/// </para>
/// </remarks>
public static class PlayerResultsStats
{
    /// <summary>Id 12 word for the player at slot 0; +0x84 (gGameSession[33]).</summary>
    public const int Stat12Player0 = 0x21;
    /// <summary>Id 13 word for the player at slot 0; +0x64 (gGameSession[25], the score).</summary>
    public const int Stat13Player0 = 0x19;
    /// <summary>Id 14 word for the player at slot 0; +0x7C (gGameSession[31], the total).</summary>
    public const int Stat14Player0 = 0x1F;

    /// <summary>
    /// Resolves one of the session-word stat ids. With a player the word is
    /// <c>gGameSession[0][base + index]</c> where <c>index</c> is the signed player index
    /// (<c>player->index</c>, the registration index at control +0xC1); without a player the
    /// C code takes the word one past the slot-0 word (0x22, 0x1A, 0x20).
    /// </summary>
    /// <param name="session">The <c>gGameSession[0]</c> integer bank.</param>
    /// <param name="playerIndex">The player's signed index, or null for the default context.</param>
    /// <param name="id">Stat id; only 12, 13 and 14 read session words.</param>
    public static int Read(IReadOnlyList<int> session, int? playerIndex, int id)
    {
        ArgumentNullException.ThrowIfNull(session);
        int slot0 = id switch
        {
            12 => Stat12Player0,
            13 => Stat13Player0,
            14 => Stat14Player0,
            _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Only stat ids 12..14 resolve from the session words."),
        };
        return session[playerIndex is int index ? slot0 + index : slot0 + 1];
    }

    /// <summary>Resolves ids 12, 13 and 14 of one results column.</summary>
    public static ResultStatColumn ReadColumn(IReadOnlyList<int> session, int? playerIndex) =>
        new(Read(session, playerIndex, 12), Read(session, playerIndex, 13), Read(session, playerIndex, 14));

    /// <summary>
    /// gGetPlayerResultsStat (func_80059E9C) over all four id families the results streams use, or
    /// null for an id whose word the caller has no source for.
    /// </summary>
    /// <param name="session">The <c>gGameSession[0]</c> integer bank.</param>
    /// <param name="playerIndex">The column player's signed index (block +0xC1), or null without one.</param>
    /// <param name="player">The column's player block, or null for the default context (:46).</param>
    /// <param name="activePlayer">
    /// <c>gPlayerEntities[0]-&gt;player</c>, the block :89 substitutes when the column has none.
    /// </param>
    /// <param name="defaults">
    /// <c>gSinglePlayerEntity[0]-&gt;defaults</c> (:66,:86), or null when the caller has no such table.
    /// </param>
    /// <param name="id">Stat id.</param>
    public static int? Resolve(IReadOnlyList<int> session, int? playerIndex, PlayerStatWords? player,
        PlayerStatWords? activePlayer, PlayerStatWords? defaults, int id)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (id < 15)
        {
            // :48-61 are the three session words; :65/:66 the u16 value word of the block or of the
            // defaults table (the u16 is zero-extended, harness "id 5 player/default u16").
            if (id >= 12) return Read(session, playerIndex, id);
            if (player is { } words) return words[id];
            return defaults?[id];
        }
        if (id < 19)
        {
            // :70-71: 17 and 18 answer 0 without a player. 15 and 16 read the two s32 words at
            // id*4 - 28 of the player (:78) or id*4 + 12 of the defaults table (:86).
            if (id >= 17)
            {
                if (player is not { } own) return 0;
                return id == 17 ? own.A : own.B;
            }
            int word = 0x10 + ((id - 15) << 1);
            return player is { } block ? block.Word32(word) : defaults?.Word32(word);
        }
        // :88-90: a missing column reads the active player's block instead, then returns a + b.
        var unit = player ?? activePlayer;
        return unit is null ? null : unchecked(unit.A + unit.B);
    }
}
