namespace FutureCop.Game;

/// <summary>
/// Ports the retail eight-slot script event ring <c>D_800A0BC0</c> (length at <c>+0</c>, head at
/// <c>+2</c>, eight <c>{s16 value, u8 state, u8[5]}</c> slots) and its two producers:
/// <c>gAppendScriptEvent</c> (<c>func_800298EC</c>, <c>gAppendScriptEvent.c:50</c>) and
/// <c>gQueueScriptEvent</c> (<c>func_80029974</c>, <c>gQueueScriptEvent.c:58</c>), plus the
/// entity-tagged producer <c>gQueueEntityStreamRequest</c> (<c>func_80029A60</c>,
/// <c>gQueueEntityStreamRequest.c:53</c>). The first two producers gate on the screen state word
/// <c>D_8009FA00</c> (unsigned, below 5) and on the voice volume probe <c>func_800452C8</c>
/// (nonzero); both are injected as delegates. The entity producer shares only the screen state gate
/// and adds its own queue and <c>D_8009F6B8</c> guards. The consumer side is split:
/// <see cref="TakeNext"/> is the index/count step of <c>gServiceStreamRequestQueue</c>, its busy gate
/// (<see cref="Flags"/>) and stream deadline (<see cref="StreamDeadline"/>) are serviced by the scene's
/// <c>func_80027D9C</c> port on the frame path, and the audio transition itself (<c>gOutStreamId</c>,
/// <c>func_80029520</c>) is not ported.
/// </summary>
public sealed class ScriptEventRing
{
    /// <summary>Number of slots in the ring.</summary>
    public const int Capacity = 8;

    private readonly short[] _values = new short[Capacity];
    private readonly byte[] _states = new byte[Capacity];
    private readonly object?[] _entities = new object?[Capacity];

    private readonly Func<uint> _screenState;
    private readonly Func<int> _voiceVolume;

    /// <param name="screenState">
    /// Screen state word <c>D_8009FA00</c>; both producers require it to be below 5 (unsigned).
    /// </param>
    /// <param name="voiceVolume">
    /// Voice volume probe <c>func_800452C8</c>; both producers require a nonzero result.
    /// </param>
    public ScriptEventRing(Func<uint> screenState, Func<int> voiceVolume)
    {
        ArgumentNullException.ThrowIfNull(screenState);
        ArgumentNullException.ThrowIfNull(voiceVolume);
        _screenState = screenState;
        _voiceVolume = voiceVolume;
    }

    /// <summary>
    /// Pending event count at <c>D_800A0BC0 + 0</c>. Settable so a host can seed the ring the way
    /// the C harnesses seed the global (<c>leaf_ui_r4_harness.c:383</c>).
    /// </summary>
    public int Count { get; set; }

    /// <summary>Head index at <c>D_800A0BC0 + 2</c>; moved backwards by <see cref="Queue"/>.</summary>
    public int Head { get; set; }

    /// <summary>
    /// Pad status flag byte <c>D_8009F6B8</c> (<c>gBitFieldState</c>): bit <c>0x40</c> latches,
    /// any other bit of <c>0x70</c> stops the portrait stream, see <see cref="Queue"/>.
    /// </summary>
    public byte Flags { get; set; }

    /// <summary>Latch byte <c>D_8009F6C0</c> (<c>gLatchFlag</c>); set to 1 by the <c>0x40</c> path.</summary>
    public byte Latch { get; set; }

    /// <summary>
    /// Portrait stream deadline <c>D_8009F6C4</c> (<c>gPortraitStreamDeadline</c>): the consumer sets
    /// it to the frame tick counter plus <c>0xBB8</c> when it starts a stream
    /// (<c>gServiceStreamRequestQueue.c:122</c>) and <c>gUpdatePortraitStream</c> ends that stream
    /// once the deadline is nonzero and below the counter: the deadline is cleared, the guarded stop
    /// <see cref="StopPortraitStreamAndVoice"/> runs and, while the <c>0x40</c> bit is set,
    /// <see cref="Flags"/> is zeroed and the stream id takes <c>-1</c>
    /// (<c>gUpdatePortraitStream.c:44-49</c>, serviced with the ring consumer on the scene's frame path).
    /// Zero means no stream is running. The <c>0xBB8</c> expiry is retail's load-timeout fallback,
    /// standing in for the unported audio start, not the normal end of a stream: on a normal load
    /// <c>gParseStreamedModuleChunks.c:164-165</c> clears the deadline and the <c>0x40</c> bit when
    /// the last chunk arrives, and the <c>0x10</c>/<c>0x20</c> bits (<c>gStepSynchronizedPortrait.c:56-70</c>,
    /// <c>gMarkPortraitVoiceStopped.c:35-37</c>) hold the gate only until the voice ends. The VAGM
    /// restart that follows the expiry in the C (<c>gUpdatePortraitStream.c:51-56</c>) is not ported.
    /// </summary>
    public int StreamDeadline { get; set; }

    /// <summary>
    /// Register guard byte <c>D_8009F69C</c> (<c>gRegisterGuard</c>): latched to 1 by
    /// <see cref="StopPortraitStreamAndVoice"/> (<c>gStopPortraitStreamAndVoice.c:40</c>) and cleared
    /// when the consumer starts the next request (<c>gServiceStreamRequestQueue.c:121</c>, the scene's
    /// <c>func_80027D9C</c> port on the frame path) or by module stream init (<c>gInitModuleStream.c:144</c>). While it is nonzero the
    /// stop is a no-op, so one preemption releases the voice once until the next stream start.
    /// </summary>
    public byte RegisterGuard { get; set; }

    /// <summary>
    /// Tracked voice release <c>gStopTrackedSoundVoice</c> (<c>func_80023E84</c>): the inner call of
    /// <see cref="StopPortraitStreamAndVoice"/> (<c>gStopPortraitStreamAndVoice.c:41</c>), which
    /// releases the tracked voice handle <c>D_800A0A80</c>; the <c>gMarkPortraitVoiceStopped</c> tail
    /// that clears bit <c>0x10</c> of <see cref="Flags"/> stays with the stop
    /// (<see cref="MarkPortraitVoiceStopped"/>), not with this hook. Unbound while the host has no
    /// tracked voice; the state transition around it does not depend on this hook.
    /// </summary>
    public Action? ReleaseTrackedVoice { get; set; }

    /// <summary>
    /// Entity state hook <c>gSetType34StreamState</c> (<c>func_80041DC4</c>), called by
    /// <see cref="QueueEntityStreamRequest"/> with the requesting entity and the request value before
    /// the slot is written (<c>gQueueEntityStreamRequest.c:71,80</c>). Retail only acts on entities
    /// of kind <c>0x22</c> (<c>gSetType34StreamState.c:36-41</c>); unbound when the host has no such
    /// entity state.
    /// </summary>
    public Action<object?, int>? SetType34StreamState { get; set; }

    /// <summary>Value word (<c>s16</c>) of slot <paramref name="index"/>.</summary>
    public short GetValue(int index) => _values[index];

    /// <summary>State byte (<c>u8</c>) of slot <paramref name="index"/>; 0 on a fresh entry.</summary>
    public byte GetState(int index) => _states[index];

    /// <summary>
    /// Entity pointer (<c>unk04</c>) of slot <paramref name="index"/>. Only meaningful when
    /// <see cref="GetState"/> is 1 (<c>gQueueEntityStreamRequest.c:75,88</c>); the 12/13 producers
    /// leave it untouched, as retail does.
    /// </summary>
    public object? GetEntity(int index) => _entities[index];

    /// <summary>
    /// Consumer step of <c>gServiceStreamRequestQueue</c> (<c>func_80029C34</c>,
    /// <c>gServiceStreamRequestQueue.c:121-123</c>): returns the event at the head and advances it
    /// with <c>index = (index + 1) &amp; 7</c> and <c>count - 1</c>. Only the index and count move
    /// here; the retail audio transition the rest of that function performs is not ported.
    /// </summary>
    /// <returns>The head event value, or null when the ring is empty.</returns>
    public short? TakeNext()
    {
        if (Count <= 0)
            return null;
        short value = _values[Head];
        Head = (Head + 1) & 7;
        Count--;
        return value;
    }

    /// <summary>
    /// Test seam standing in for the C harnesses writing the <c>D_800A0BC0</c> global directly
    /// (<c>leaf_ui_r4_harness.c:383-386</c>); production code never calls it.
    /// </summary>
    internal void SeedSlot(int index, short value, byte state, object? entity = null)
    {
        _values[index] = value;
        _states[index] = state;
        _entities[index] = entity;
    }

    /// <summary>
    /// <c>gAppendScriptEvent</c> (<c>func_800298EC</c>, <c>gAppendScriptEvent.c:50</c>): appends
    /// <paramref name="value"/> at slot <c>(Head + Count) &amp; 7</c> with a cleared state byte and
    /// grows the count, when the screen state is below 5, the voice volume is nonzero and fewer
    /// than 8 events are pending. A full ring drops the value silently.
    /// </summary>
    public void Append(int value)
    {
        if (_screenState() >= 5)
            return;
        if (_voiceVolume() == 0)
            return;
        int pending = Count;
        if (pending >= Capacity)
            return;
        int slot = (Head + pending) & 7;
        _values[slot] = (short)value;
        _states[slot] = 0;
        Count++;
    }

    /// <summary>
    /// <c>gQueueScriptEvent</c> (<c>func_80029974</c>, <c>gQueueScriptEvent.c:58</c>): same two
    /// guards as <see cref="Append"/>, then either a direct <see cref="Append"/> when the ring is
    /// empty (<c>Count &lt;= 0</c>) and <c>Flags &amp; 0x70 == 0</c>, or the latch path when
    /// <c>Flags &amp; 0x40</c> is set (<see cref="Latch"/> = 1), otherwise the guarded stop
    /// <see cref="StopPortraitStreamAndVoice"/> before the insert. The insert writes slot
    /// <c>Head - 1</c> (wrapping to 7), moves the head and caps the count at 8.
    /// </summary>
    public void Queue(int value)
    {
        if (_screenState() >= 5 || _voiceVolume() == 0)
            return;

        if (Count <= 0 && (Flags & 0x70) == 0)
        {
            Append(value);
            return;
        }

        if ((Flags & 0x40) != 0)
            Latch = 1;
        else
            StopPortraitStreamAndVoice();

        int index = Head - 1;
        if (index < 0)
            index = 7;
        _values[index] = (short)value;
        _states[index] = 0;
        Head = index;
        if (Count < Capacity)
            Count++;
    }

    /// <summary>
    /// <c>gQueueEntityStreamRequest</c> (<c>func_80029A60</c>, <c>gQueueEntityStreamRequest.c:53-97</c>):
    /// queues an event tagged with the requesting <paramref name="entity"/> in the slot's state byte
    /// (<c>unk02 = 1</c>). A normal request (<paramref name="priority"/> false) is rejected while
    /// any request is pending (<c>:58-60</c>) or while <c>Flags &amp; 0x70</c> is set (<c>:61-63</c>);
    /// both modes are rejected at screen state 5 or above (<c>:66-68</c>). Otherwise the entity hook
    /// runs, then the request is appended at <c>(Head + Count) &amp; 7</c> when the ring is empty or
    /// the request is normal (<c>:70-77</c>); a priority request on a non-empty ring first stops the
    /// current stream (<c>:79</c>), then runs the entity hook (<c>:80</c>) and prepends at
    /// <c>Head - 1</c> (wrapping to 7), where the count stays capped at 8 (<c>:82-94</c>).
    /// </summary>
    /// <returns>1 when queued, 0 when rejected by a guard.</returns>
    public int QueueEntityStreamRequest(int value, object? entity, bool priority)
    {
        if (!priority)
        {
            if (Count > 0)
                return 0; // :58-60
            if ((Flags & 0x70) != 0)
                return 0; // :61-63
        }

        if (_screenState() >= 5)
            return 0; // :66-68

        if (!priority || Count <= 0)
        {
            SetType34StreamState?.Invoke(entity, value); // :71

            int slot = (Head + Count) & 7; // :73
            _values[slot] = (short)value;
            _states[slot] = 1;
            _entities[slot] = entity;
            Count++; // :77
        }
        else
        {
            StopPortraitStreamAndVoice(); // :79
            SetType34StreamState?.Invoke(entity, value); // :80

            int index = Head - 1; // :82
            if (index < 0)
                index = 7;
            _values[index] = (short)value;
            _states[index] = 1;
            _entities[index] = entity;
            Head = index; // :90

            if (Count < Capacity)
                Count++; // :92-94
        }

        return 1; // :97
    }

    /// <summary>
    /// <c>gMarkPortraitVoiceStopped</c> (<c>func_80029720</c>, <c>gMarkPortraitVoiceStopped.c:31-39</c>):
    /// the tracked voice teardown. It clears <c>0x10</c> of the shared flag byte and, with the value
    /// read before that clear lacking <c>0x20</c>, sets <c>0x08</c> as well. It is the last statement of
    /// <c>gStopTrackedSoundVoice</c> (<c>gStopTrackedSoundVoice.c:68</c>), the voice release of
    /// <see cref="StopPortraitStreamAndVoice"/>, so that stop always clears the <c>0x10</c> latch and
    /// opens the <c>0x70</c> gate of the request queue again. The bank end of
    /// <c>PortraitPlayback.Step</c> calls it too.
    /// </summary>
    public void MarkPortraitVoiceStopped()
    {
        byte state = Flags;
        Flags = (byte)(state & 0xEF);
        if ((state & 0x20) == 0)
            Flags = (byte)((state & 0xEF) | 0x08);
    }

    /// <summary>
    /// <c>gStopPortraitStreamAndVoice</c> (<c>func_80029DD8</c>, <c>gStopPortraitStreamAndVoice.c:35-46</c>):
    /// runs only while <see cref="RegisterGuard"/> is 0. It latches the guard, releases the tracked
    /// voice through <see cref="ReleaseTrackedVoice"/> whose tail is <see cref="MarkPortraitVoiceStopped"/>
    /// (<c>gStopTrackedSoundVoice.c:55-69</c>), clears <see cref="StreamDeadline"/> and
    /// <see cref="Latch"/>, and only then rewrites <see cref="Flags"/> as <c>(old &amp; 0xDF) | 0x08</c>
    /// with the value read after that mark (clears <c>0x20</c>, sets <c>0x08</c>). A set guard skips
    /// the whole body. Retail callers besides <see cref="Queue"/>: <c>func_80025B7C</c>,
    /// <c>func_80029A60</c>, <c>func_80029EB8</c> and <c>func_8002A26C</c>.
    /// </summary>
    public void StopPortraitStreamAndVoice()
    {
        if (RegisterGuard != 0)
            return;
        RegisterGuard = 1;
        ReleaseTrackedVoice?.Invoke();
        MarkPortraitVoiceStopped();
        byte flag = Flags;
        StreamDeadline = 0;
        Latch = 0;
        Flags = (byte)((flag & 0xDF) | 0x8);
    }
}
