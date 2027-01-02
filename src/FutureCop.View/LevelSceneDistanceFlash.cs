using FutureCop.Assets;
using FutureCop.Game;

namespace FutureCop.View;

public sealed partial class LevelScene
{
    // D_8009FA44 (gSetPlayerFadeTimersByDistance, 80025D6C).
    private readonly short[] _playerFadeTimers = new short[2];
    private readonly byte[] _displayPlayerFade = new byte[2];

    internal IReadOnlyList<short> PlayerFadeTimers => _playerFadeTimers;

    private void SetPlayerFadeTimersByDistance((int X, int Y, int Z) position)
    {
        if (_playerUnit is null) return;
        int[] source = { position.X, position.Y, position.Z };
        void Set(int slot, PlayerUnit player)
        {
            int distance = ShotMotion.OctagonalDistance(source, new[] { player.WorldX, player.WorldY, player.WorldZ });
            int value = distance < 0x6000 ? 0x168 : Math.Max(0, 0x168 - ((distance - 0x6000) >> 8));
            _playerFadeTimers[slot] = (short)value;
        }
        Set(0, _playerUnit);
        if (_secondPlayerUnit is { } second && (_walkerWorld?.Players ?? 1) >= 2) Set(1, second);
    }

    // gTickPlayerTransitionFade (80026F68): preserve the existing retirement path; only its
    // zero arm consumes this timer. The rendered value is snapshotted before late spawns.
    private void TickPlayerTransitionFades(int dt, int players)
    {
        Array.Clear(_displayPlayerFade);
        for (int i = 0; i < players; i++)
        {
            if (_teamRetired[i] != 0 || _playerFadeTimers[i] == 0) continue;
            int value = Math.Max(0, _playerFadeTimers[i] - (dt + dt / 2));
            _playerFadeTimers[i] = (short)value;
            _displayPlayerFade[i] = (byte)Math.Min(255, value);
        }
    }

    // gEmitScreenFadeBar (80026E9C): draw-mode E10006A0, semi-transparent additive TILE 62.
    // This sits after the region pass and before the host paints its HUD.
    private void DrawPlayerTransitionFade(ViewPass pass)
    {
        byte colour = _displayPlayerFade[pass.Player];
        if (colour == 0) return;
        int x0 = pass.ClipX0, x1 = pass.ClipX1;
        _gpuAbr = 1;
        if (Sink is { } sink)
        {
            sink.SemiTransparentFlatTriangle(x0, 0, x1, 0, x0, Height, colour, colour, colour, 1);
            sink.SemiTransparentFlatTriangle(x1, 0, x1, Height, x0, Height, colour, colour, colour, 1);
            return;
        }
        for (int y = 0; y < Height; y++)
            for (int x = x0; x < x1; x++)
            {
                int p = (y * Width + x) * 3;
                Rgb[p] = (byte)Math.Min(255, Rgb[p] + colour);
                Rgb[p + 1] = (byte)Math.Min(255, Rgb[p + 1] + colour);
                Rgb[p + 2] = (byte)Math.Min(255, Rgb[p + 2] + colour);
            }
    }
}
