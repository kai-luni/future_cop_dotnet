using FutureCop.Game;
using FutureCop.Game.Mech;

namespace FutureCop.View;

public sealed partial class LevelScene
{
    private readonly WeaponInput _playerWeaponInput = new();

    private void AdvancePlayerCapture(MechBody walker, uint padWord, bool pollSpecial)
    {
        // The weapons path has already decoded the shared action if it ran. Like the retail
        // poll, the standalone path leaves the phase untouched while control +0x310 is locked.
        if (pollSpecial && walker.Frozen == 0)
            _playerWeaponInput.PollSpecial(padWord);

        // The region pass offers message 10 after gWeaponSlotInput updates control +0x40.
        // gTryCaptureObjective.c:140-148 requires that phase to be 0 for a player.
        if (_objectives is not { } objectives ||
            CaptureCandidate.IsSpecialActionBlocked(_playerWeaponInput.SpecialPhase))
            return;

        // gTryCaptureObjective.c:169 adds the player's model instance radius to the distance limit.
        objectives.Touch(new CaptureCandidate(Actor.Id, 1, _playerTeam, walker.X, walker.Y, walker.Z,
            PlayerCollisionRadius));
    }
}
