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
/// The session-word branch of <c>gGetPlayerResultsStat</c> (func_80059E9C,
/// gGetPlayerResultsStat.c:41-62): stat ids 12, 13 and 14 are the three ids the results
/// screen resolves directly from <c>gGameSession[0]</c> (D_8009FA94) plus the signed player
/// index, instead of from the player block. The other id families are not ported here.
/// </summary>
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
}
