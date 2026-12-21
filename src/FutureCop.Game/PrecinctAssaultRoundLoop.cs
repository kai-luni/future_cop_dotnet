namespace FutureCop.Assets;

/// <summary>
/// The 1P Precinct Assault round loop between two mission module runs: the results-screen exit of
/// gFinishScreenModule (func_80025B7C) and the round-limit check gGameMain (func_80076A2C) applies
/// after every module returns. The round word itself is <see cref="PrecinctAssaultSession.LevelRow"/>
/// (<c>gGameSession +0x4C</c>), advanced by the first 1P results draw
/// (gDrawPlayerResultsScreen.c:111-117).
/// </summary>
public static class PrecinctAssaultRoundLoop
{
    /// <summary><c>gGameSession-&gt;unk10 = 0</c>: back to the front-end bootstrap module.</summary>
    public const int FrontEnd = 0;

    /// <summary>
    /// <c>gGameSession-&gt;unk10 = 1</c>: gGameMain's switch has no case for it, so the pending state
    /// stays non-zero, the loop continues (gGameMain.c:280-298) and runs <c>gFrontEndModuleName</c> -
    /// the same mission - again (:263).
    /// </summary>
    public const int ReloadMission = 1;

    /// <summary>The round word value that ends a 1P Precinct Assault run (gGameMain.c:274).</summary>
    public const int RoundLimit = 10;

    /// <summary>
    /// gFinishScreenModule state 9 (gFinishScreenModule.c:115-121): <see cref="FrontEnd"/> when the
    /// result words <c>+0x40</c> and <c>+0x44</c> are equal, otherwise <see cref="ReloadMission"/>.
    /// </summary>
    public static int FinishResultsState(int word40, int word44) =>
        word40 == word44 ? FrontEnd : ReloadMission;

    /// <summary>
    /// gGameMain.c:274-276, run after the module returned: a 1P Precinct Assault session
    /// (<c>+0x5C == 1</c>, <c>+0x0C == 1</c>) whose round word reached 10 goes to the front end
    /// whatever the module asked for. Every other state passes through unchanged.
    /// </summary>
    public static int ApplyRoundLimit(int state, PrecinctAssaultSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.LevelRow == RoundLimit && session.Split == 1 && session.Players == 1
            ? FrontEnd
            : state;
    }
}
