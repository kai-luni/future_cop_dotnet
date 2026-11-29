using FutureCop.Game;

namespace FutureCop.View;

public enum MatchOutcome { Victory, Defeat }

public sealed partial class LevelScene
{
    // gBindGameSessionPointers (80069B1C) binds session +0xEC, pointer-bank word 2, to
    // gScreenResetFlag. RPNS op 30 writes the same word that the screen loop decrements.
    private const int ScreenCountdown = 2;
    private const int ResultWord = 0x40 / 4;
    private const int DefeatWord = 0x44 / 4;

    /// <summary>The solo Precinct Assault result, latched when the retail screen countdown expires.</summary>
    public MatchOutcome? MatchResult { get; private set; }

    private static void InitializeMatchResults(RpnsVmState vm)
    {
        // The solo Sky Captain Cact header action sets +0x44 to 1 and +0x40 to 0
        // (gCreateModuleAssetFromHeader; CONFT.MIS Cact 287, file offset 0x18AAE6).
        // The scene does not run the general SHDR script pass; mirror just its result setup.
        vm.GameSession[ResultWord] = 0;
        vm.GameSession[DefeatWord] = 1;
    }

    private void AdvanceMatchResults(int dt)
    {
        if (_skyCaptain?.Record is not { Id: > 0 } || _purchasePads is not { } pads) return;
        var vm = pads.VmState;
        int remaining = vm.SessionPointerBank[ScreenCountdown];
        if (remaining <= 0) return;

        // 80028618 calls 80027D9C after the gameplay frame, so even the frame whose script
        // starts the countdown subtracts its full delta. Expiry stores -1 and enters results (0xD).
        remaining -= dt;
        vm.SessionPointerBank[ScreenCountdown] = remaining > 0 ? remaining : -1;
        if (remaining > 0) return;

        // 80028164 chooses the P1 LOSER label on equality, WINNER otherwise. In CONFT.MIS
        // the red goal action writes +0x40 = 1; the blue goal leaves the boot value of 0.
        MatchResult = vm.GameSession[ResultWord] == vm.GameSession[DefeatWord]
            ? MatchOutcome.Defeat : MatchOutcome.Victory;
    }
}
