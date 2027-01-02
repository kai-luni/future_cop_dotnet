namespace FutureCop.Game;

/// <summary>Type-26 command pass, gProcessType26StateCommands.c:45-76 (func_8002B4B4).</summary>
internal static class Type26StateCommands
{
    internal static void Process(EntityCommandQueue? queue, ref byte state, ref byte flags,
        short speedLimit, RailPathMover? rail)
    {
        if (queue is null) return;
        for (int i = 0; i < EntityCommandQueue.SlotCount;)
        {
            var (op, arg) = queue[i];
            if (op == 0) break;
            switch (op)
            {
                case 0x5A:
                    state = arg;
                    Dispatch(ref state, flags, speedLimit, rail, arg);
                    break;
                case 0x5B:
                    if (arg != 0) flags &= 0xFE;
                    else
                    {
                        flags |= 0xFE;
                        SyncCountdown(speedLimit, rail);
                    }
                    break;
                default:
                    i++;
                    continue;
            }
            queue.RemoveAt(i); // gRemoveEntityCommand.c:40-58
        }
    }

    // gDispatchType26Command.c:95-224. The queue writes state before entering the dispatcher,
    // so 7/8 reject immediately and command 1 has a null target; 2..4 and >=8 are no-ops.
    private static void Dispatch(ref byte state, byte flags, short speedLimit, RailPathMover? rail, byte command)
    {
        if (state is 7 or 8) return;
        if (command == 0 && rail is not null)
        {
            if ((flags & 1) == 0) rail.BaseSpeed = unchecked((short)(speedLimit >> 2));
            if (rail.TargetSpeed > rail.BaseSpeed) rail.TargetSpeed = rail.BaseSpeed;
            rail.Flags &= 0xF0FFFFFFu;
        }
        else if (command == 5 && rail is not null)
            rail.TargetSpeed = 0;
        else if (command == 6)
        {
            // The original dereferences the path table and current node unconditionally.
            if (rail?.Network is not { } network || (uint)rail.CurIndex >= (uint)network.Nodes.Length)
                throw new InvalidOperationException("Type-26 state command 6 requires its current path node.");
            var current = network.Nodes[rail.CurIndex];
            int best = 0x7FFF0000, bestIndex = -1;
            for (int i = network.Nodes.Length - 1; i >= 0; i--)
            {
                var node = network.Nodes[i];
                if ((node.NodeFlags & 3) != 1) continue;
                int distance = Math.Abs((int)node.X - current.X) + Math.Abs((int)node.Z - current.Z);
                if (distance < best) { best = distance; bestIndex = i; }
            }
            if (bestIndex >= 0)
            {
                state = 6;
                rail.TargetArg = (short)bestIndex;
                rail.Flags = (rail.Flags & 0xF0FFFFFFu) | 0x06000000u;
                SyncCountdown(speedLimit, rail);
            }
        }
    }

    // gSyncCountdownFields.c:28-38, both fields are signed halfwords.
    private static void SyncCountdown(short speedLimit, RailPathMover? rail)
    {
        if (rail is null) return;
        if (rail.BaseSpeed != speedLimit) rail.BaseSpeed = speedLimit;
        rail.TargetSpeed = rail.BaseSpeed;
    }
}
