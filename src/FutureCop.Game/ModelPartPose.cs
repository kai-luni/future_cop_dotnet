using FutureCop.Assets;

namespace FutureCop.Game;

/// <summary>Model instance frame and engine row-vector basis and origin, not the coarse box centre.</summary>
public readonly record struct ModelPartPose(Model Model, int Frame, Gte.Mat Matrix)
{
    internal static readonly int[] Identity = { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 };
}
