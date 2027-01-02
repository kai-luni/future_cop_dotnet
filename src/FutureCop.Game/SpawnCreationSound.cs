namespace FutureCop.Game;

/// <summary>
/// The creation sound of a spawn-table object: the <c>object-&gt;soundId11 != 0</c> tail of
/// gSpawnObjectFromTable (func_8003E984, <c>gSpawnObjectFromTable.c:424-478</c>), run once for each
/// object the table constructs.
/// </summary>
/// <remarks>
/// <para>
/// The sound id is the object's <c>+0x11</c> byte. Every constructor gSpawnObjectFromTable
/// dispatches to (kinds 0x57..0x5E, <c>gSpawnObjectFromTable.c:315-341</c>) runs
/// gInitSpawnMotionState (func_8003C14C), which copies it from the spawn <em>definition</em>
/// record's <c>+0x16</c> byte (<c>gInitSpawnMotionState.c:94</c>, <c>dest-&gt;unk11 = src-&gt;unk16</c>);
/// gSetupParticleEmitter (func_80043430) does the same for kind 0x5E
/// (<c>gSetupParticleEmitter.c:122</c>). The definition is the <c>D_800A7040</c> record payload,
/// so the byte is <see cref="SpawnTableRecord.Payload"/>[<see cref="DefinitionSoundOffset"/>].
/// </para>
/// <para>
/// Branches, in retail order: types <c>0x3D..0x44</c> and <c>0x64..0x76</c> play the sound
/// non-positionally (gPlayNonpositionalSoundEffect, func_80046C84) for the player within
/// <see cref="PlayerRange"/> (gApproxVectorLength, func_80019F54); every other type plays it
/// positionally (gPlayPositionalSoundEffect, func_80047284) with channel <c>-1</c>. Both measure
/// from the parent anchor's holder target (<c>parent-&gt;holder34</c>, the owner's <c>+0x50</c>
/// position) when the object has one, else from the object's own matrix translation.
/// </para>
/// </remarks>
public static class SpawnCreationSound
{
    /// <summary>Spawn definition byte copied to object <c>+0x11</c> (gInitSpawnMotionState.c:94).</summary>
    public const int DefinitionSoundOffset = 0x16;

    /// <summary>Player distance gate of the non-positional branch (gSpawnObjectFromTable.c:453-474).</summary>
    public const int PlayerRange = 0x1FFFF;

    /// <summary>
    /// The object's <c>soundId11</c> for a spawn definition record: payload byte
    /// <see cref="DefinitionSoundOffset"/>, or 0 when the record is too short to carry it.
    /// </summary>
    public static byte SoundIdOf(ReadOnlySpan<byte> definition) =>
        definition.Length > DefinitionSoundOffset ? definition[DefinitionSoundOffset] : (byte)0;

    /// <summary>
    /// True for the spawn types whose creation sound takes the non-positional, player-relative
    /// branch: <c>(type &gt;= 0x3D &amp;&amp; type &lt; 0x45) || (type &gt;= 0x64 &amp;&amp; type &lt; 0x77)</c>
    /// (gSpawnObjectFromTable.c:430).
    /// </summary>
    public static bool IsPlayerRelativeType(int type) =>
        (type >= 0x3D && type < 0x45) || (type >= 0x64 && type < 0x77);

    /// <summary>
    /// Runs gSpawnObjectFromTable.c:424-478 for one constructed object.
    /// </summary>
    /// <param name="type">The spawn type (table column) gSpawnObjectFromTable was called with.</param>
    /// <param name="soundId">The object's <c>soundId11</c>; zero emits nothing (:424).</param>
    /// <param name="anchor">The holder target's position when the object has a parent anchor
    /// with a holder (:425-428), else the object's matrix translation words 9/10/11.</param>
    /// <param name="playerCount">gPlayerCount (D_8009FA0C).</param>
    /// <param name="player1">gPlayerEntities (D_8009FA58) <c>+0x50</c> position.</param>
    /// <param name="player2">gPlayerEntity2 (D_8009FA5C) <c>+0x50</c> position; read only when
    /// <paramref name="playerCount"/> is at least 2.</param>
    /// <param name="playNonPositional">gPlayNonpositionalSoundEffect(id, player): the second
    /// argument is the position the distance gate measured and, at the same time, the owning player
    /// entity retail forwards as the effect's owner (<c>:451</c> gPlayerEntities, <c>:453</c>
    /// gPlayerEntity2, <c>:468</c> gPlayerEntities), i.e. the pool slot 0 or 1.</param>
    /// <param name="playPositional">gPlayPositionalSoundEffect(id, x, z, -1).</param>
    public static void Emit(int type, byte soundId, (int X, int Y, int Z) anchor, int playerCount,
        (int X, int Y, int Z) player1, (int X, int Y, int Z)? player2,
        Action<int, int> playNonPositional, Action<int, int, int, int> playPositional)
    {
        ArgumentNullException.ThrowIfNull(playNonPositional);
        ArgumentNullException.ThrowIfNull(playPositional);
        if (soundId == 0) return;

        if (!IsPlayerRelativeType(type))
        {
            // :475-477: positional at the anchor's x/z, channel -1.
            playPositional(soundId, anchor.X, anchor.Z, -1);
            return;
        }

        int dist = EnemyMath.ApproxVectorLength(Delta(anchor, player1));
        if (playerCount >= 2)
        {
            if (player2 is not { } second)
                throw new ArgumentException("gPlayerCount >= 2 needs the second player entity.", nameof(player2));
            int dist2 = EnemyMath.ApproxVectorLength(Delta(anchor, second));
            // :451-457: retail only plays when the first player is strictly nearer; when it is not,
            // neither player is tried (the else-if sits inside the dist < dist2 arm).
            if (dist < dist2)
            {
                if (dist <= PlayerRange) playNonPositional(soundId, 0);
                else if (dist2 <= PlayerRange) playNonPositional(soundId, 1);
            }
        }
        else if (dist <= PlayerRange)
        {
            // :468-471: the single player within range.
            playNonPositional(soundId, 0);
        }
    }

    private static int[] Delta((int X, int Y, int Z) anchor, (int X, int Y, int Z) player) => new[]
    {
        unchecked(anchor.X - player.X),
        unchecked(anchor.Y - player.Y),
        unchecked(anchor.Z - player.Z),
    };
}
