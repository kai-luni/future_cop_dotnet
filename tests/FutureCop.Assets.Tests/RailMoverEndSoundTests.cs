using System;
using System.Collections.Generic;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 132 producer 2: the mover-stop end sound of gStepMoverObject.c:219-223 (the stopped arm
/// of func_8002F30C): inside flag 0x400000 the mover clears the flag and, when its end sound is
/// non-zero, plays gPlayPositionalSoundEffect(endSound, x, z, -1) once. The port's landing is
/// RailPathMover's dead-end stop arm (gStepPathMover, 8005027C.c: the NextIndex &lt; 0 branch that
/// raises flag 0x40 and zeroes the speed); the retail rail motion code itself carries no sound
/// call, so nothing arms EndSound or the flag in production and the emit is latent (see
/// <see cref="RailPathMover.EndSound"/>).
///
/// The fixture is a two-node network: node 0 points at node 1, node 1 has no neighbour, so
/// SelectNextPathNode returns -2 at the dead end and the mover comes to rest in the stop arm.
/// </summary>
public sealed class RailMoverEndSoundTests
{
    private static RailPathMover DeadEndMover()
    {
        PathNode[] nodes =
        {
            new() { X = 0, Y = 0, Z = 0, Neighbor0 = 1 },
            new() { X = 16, Y = 0, Z = 0 }, // no neighbour: dead end
        };
        var network = new PathNetwork(7, nodes);
        var record = new EntityRecord(1, 5, 0, 0, 0, 0, 100, 0, EntityContainer.Csac, 0, 0,
            new byte[0x47], new[] { 0, 0, 0 }, Array.Empty<ResourceReference>());
        var mover = new RailPathMover();
        mover.Initialize(record, network, () => 0);
        Assert.Equal(1, mover.CurIndex); // Initialize aimed the 16-cell segment at node 1
        mover.TargetSpeed = 0x1000;
        mover.CurrentSpeed = 0x1000;     // one step of 0x1000 runs Progress to the segment end
        return mover;
    }

    [Fact]
    public void StopBehindTheSoundFlagPlaysTheEndSoundOnceAtTheMoverPosition()
    {
        var mover = DeadEndMover();
        mover.Flags |= 0x400000u; // the travel-sound flag of gStepMoverObject.c:219
        mover.EndSound = 0x2F;
        var plays = new List<(int Id, int X, int Z, int Arg)>();
        mover.PlayEndSound = (id, x, z, arg) => plays.Add((id, x, z, arg));

        mover.Step(1, () => 0); // runs to the dead end and stops

        var play = Assert.Single(plays);
        Assert.Equal((0x2F, mover.X, mover.Z, -1), play); // :223 plays at the mover's x/z
        Assert.Equal(0u, mover.Flags & 0x400000u);        // :221 cleared the flag

        mover.Step(1, () => 0); // stopped again: the flag is gone, so no replay
        Assert.Single(plays);
    }

    [Fact]
    public void StopWithoutTheSoundFlagIsSilent()
    {
        var mover = DeadEndMover();
        mover.EndSound = 0x2F; // no 0x400000: the guard of :219 keeps the end sound silent
        var plays = 0;
        mover.PlayEndSound = (_, _, _, _) => plays++;

        mover.Step(1, () => 0);

        Assert.Equal(0, plays);
        Assert.Equal(0x40u, mover.Flags & 0x40u); // the stop still happened, just quietly
    }

    [Fact]
    public void ZeroEndSoundClearsTheFlagWithoutPlaying()
    {
        var mover = DeadEndMover();
        mover.Flags |= 0x400000u;
        mover.EndSound = 0; // :222 requires a non-zero end sound
        var plays = 0;
        mover.PlayEndSound = (_, _, _, _) => plays++;

        mover.Step(1, () => 0);

        Assert.Equal(0, plays);
        Assert.Equal(0u, mover.Flags & 0x400000u); // :221 still clears the flag
    }
}
