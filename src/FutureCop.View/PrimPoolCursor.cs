namespace FutureCop.View;

/// <summary>
/// The 0x34-byte primitive pool cursor of one submitted view: gPrimPoolNext (D_8009F9F0) against
/// gPrimPoolEnd (D_8009FA28), counted in slots from the frame's pool base.
/// </summary>
/// <remarks>
/// <para>
/// gPrimPoolEnd is the address of the <em>last</em> slot, base + (count - 1) * 0x34
/// (gAllocateRenderBuffers.c:100-106, gSubmitRenderFrame.c:384-394), and every emitter takes its slot
/// as <c>next &gt;= end ? next : next++</c> (gDrawMapCellNode.c:196,283). So count - 1 packets advance
/// the cursor; every later one is written over the slot at the end and leaves the cursor there.
/// </para>
/// <para>
/// gSubmitRenderFrame links the ordering table from <c>next - 0x34</c> down to the base
/// (gSubmitRenderFrame.c:137,149-162,229-248), so the reused end slot is never linked: a packet that
/// did not advance the cursor is not drawn.
/// </para>
/// </remarks>
public sealed class PrimPoolCursor
{
    /// <summary>gFrameBlockCount of a mission: gInitializeMissionModule.c:198 allocates 0x898 slots.</summary>
    public const int MissionSlots = 0x898;

    /// <param name="slots">gFrameBlockCount, the slots of one packet buffer.</param>
    /// <param name="used">Slots the earlier layers of the same view already took.</param>
    public PrimPoolCursor(int slots, int used = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slots);
        ArgumentOutOfRangeException.ThrowIfNegative(used);
        End = slots - 1;
        Next = Math.Min(used, End);
    }

    /// <summary>gPrimPoolNext as a slot index.</summary>
    public int Next { get; private set; }

    /// <summary>gPrimPoolEnd as a slot index: the last slot of the buffer.</summary>
    public int End { get; }

    /// <summary>
    /// <c>gPrimPoolNext &gt;= gPrimPoolEnd ? gPrimPoolNext : gPrimPoolNext++</c>. Returns the slot the
    /// packet is written to; <paramref name="linked"/> is false when that is the reused end slot,
    /// which gSubmitRenderFrame does not link.
    /// </summary>
    public int Take(out bool linked)
    {
        linked = Next < End;
        return linked ? Next++ : Next;
    }
}
