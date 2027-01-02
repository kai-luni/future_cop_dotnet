namespace FutureCop.Game;

/// <summary>
/// The four packed (kind, value) entry slots at obj+0x0C that gSendEntityCommand fills
/// (<c>8004DA84.c:57-63</c>) and the per-frame consumers read and compact via
/// gRemoveEntityCommand (<c>8002A5B4.c:40-58</c>): the entry pass of func_8004CECC
/// (<c>8004CECC.c:72-240</c>), the linked-prop variant pass (<c>gDispatchModelVariantCommands.c:65-95</c>),
/// and the attack scheduler pass (<c>gStepAttackScheduler.c:162-167</c> -&gt;
/// <c>gApplyAttackCommands.c:61-108</c>). A slot whose kind is zero is free, so kind 0 is never a command.
/// </summary>
public sealed class EntityCommandQueue
{
    /// <summary>Number of packed two-byte entries (func_8004DA84's four-slot loop, 8004DA84.c:57).</summary>
    public const int SlotCount = 4;

    private readonly byte[] _kinds = new byte[SlotCount];
    private readonly byte[] _values = new byte[SlotCount];

    internal byte[] RawOps => _kinds;
    internal byte[] RawArgs => _values;

    /// <summary>Number of occupied entries: retail ends the walk at the first zero kind (:237-240).</summary>
    public int Count
    {
        get
        {
            int count = 0;
            while (count < SlotCount && _kinds[count] != 0) count++;
            return count;
        }
    }

    /// <summary>The (kind, value) pair at <paramref name="index"/>.</summary>
    public (byte Kind, byte Value) this[int index] => (_kinds[index], _values[index]);

    /// <summary>Stores the pair in the first slot whose kind is zero (<c>8004DA84.c:57-63</c>).</summary>
    public bool TryEnqueue(byte kind, byte value)
    {
        if (kind == 0) return false;
        for (int index = 0; index < SlotCount; index++)
        {
            if (_kinds[index] != 0) continue;
            _kinds[index] = kind;
            _values[index] = value;
            return true;
        }
        return false;
    }

    /// <summary>
    /// gRemoveEntityCommand (func_8002A5B4, called from <c>8004CECC.c:232</c>): shifts the following
    /// entries over the removed one and clears the trailing opcode (the argument is unchanged).
    /// </summary>
    public void RemoveAt(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, SlotCount);
        for (int next = index; next < SlotCount - 1; next++)
        {
            _kinds[next] = _kinds[next + 1];
            _values[next] = _values[next + 1];
        }
        _kinds[^1] = 0; // gRemoveEntityCommand clears the opcode only, not the trailing argument.
    }
}
