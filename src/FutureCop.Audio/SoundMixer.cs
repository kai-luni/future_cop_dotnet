namespace FutureCop.Assets;

/// <summary>
/// Real-time stereo PCM software mixer for retail PS1 sound effects.
/// Models the PS1 voice lifecycle from gPlayNonpositionalSoundEffect (80046C84.c),
/// gRefreshPlayerWeaponSound (80046CF0.c), gPlayNextBankSample (8004772C.c),
/// and the 30-tick voice refresh timeout with 1-tick grace in func_800462D0 (800462D0.c:180-211).
/// Voices come from the 24-voice pool of gAllocPrioritySoundVoice (func_80046B04): a request takes
/// a free voice while its bank is below the bank record's cap and otherwise steals the weakest
/// voice, which is the global priority list head (slot 0xFF) or the bank head.
/// The mixer starts in the retail sound state of gInitSoundState (80044F8C.c): the three volume
/// words at 0x40, so every voice is bounded by the D_8009F330 word rather than the 0x7F maximum.
/// </summary>
public sealed class SoundMixer
{
    public const int DefaultOutputSampleRate = 22050;
    public const int WeaponLoopRefreshTicks = 30;
    public const int MaxPlayerWeaponSlots = 3;
    /// <summary>Voices in the pool D_800AACC8 that gInitSoundPools links into the free list
    /// D_8009F73C (<c>gFreeSoundVoiceCount = 0x18</c>, gInitSoundPools.c:74, :81).</summary>
    public const int MaxVoices = 0x18;
    /// <summary>Bank slot 0xFF: "any bank", the request bypasses every bank cap and can only steal
    /// from the global priority list (<c>gAllocPrioritySoundVoice.c:70-77</c>).</summary>
    public const int AnyBankSlot = 0xFF;
    /// <summary>Priority bonus of the class-1 one-shot request (<c>+ 0x64</c>,
    /// <c>gAllocPrioritySoundVoice.c:96-99</c>).</summary>
    public const int ClassOnePriorityBonus = 0x64;
    /// <summary>Voice class arg2 of gAllocPrioritySoundVoice for the one-shot entries
    /// (gPlayNonpositionalSoundEffect.c:46, gPlayPositionalSoundEffect.c:36): the priority list.</summary>
    private const byte OneShotVoiceClass = 1;
    /// <summary>Voice class arg2 of gAllocPrioritySoundVoice for the looping entries
    /// (gRefreshPlayerWeaponSound.c:110, gPlaySoundIdOnVoice.c:71): the class-0 list.</summary>
    private const byte LoopVoiceClass = 0;
    /// <summary>Maximum active positional channels in D_800A1160: D_8009F720 &lt; 0x1E
    /// (<c>gAllocPositionalSoundChannel.c:60</c>).</summary>
    public const int MaxPositionalChannels = 0x1E;
    /// <summary>Frame-delta clamp in gUpdateSoundVoiceAssignments (<c>0x12C</c>,
    /// <c>gUpdateSoundVoiceAssignments.c:163-166</c>).</summary>
    public const int MaxVoiceUpdateDeltaTicks = 0x12C;
    /// <summary>Maximum simultaneously active tracked positional channels in
    /// gUpdateSoundVoiceAssignments (<c>active &lt; 8</c>, <c>gUpdateSoundVoiceAssignments.c:295</c>).</summary>
    public const int MaxActivePositionalChannels = 8;

    /// <summary>Which public entry produced a <see cref="SoundPlay"/>.</summary>
    public enum SoundPlayKind
    {
        /// <summary><see cref="PlayEffect"/> (gPlayNonpositionalSoundEffect, 80046C84.c).</summary>
        Effect,
        /// <summary><see cref="PlayHigh"/> / <see cref="PlayTransferredHigh"/> (D_800A18D0 ids).</summary>
        High,
        /// <summary><see cref="PlayPositionalEffect"/> (gPlayPositionalSoundEffect, 80047284.c).</summary>
        Positional,
    }

    /// <summary>What the last public play entry did, so hosts and tests can observe the wiring.</summary>
    /// <param name="Kind">The entry that was called.</param>
    /// <param name="Id">The effect id as passed in.</param>
    /// <param name="Volume">The volume handed to the voice (attenuated for positional plays).</param>
    /// <param name="Pan">The pan handed to the voice (listener-relative for positional plays).</param>
    /// <param name="SourceX">World X of a positional source, 0 for non-positional entries.</param>
    /// <param name="SourceZ">World Z of a positional source, 0 for non-positional entries.</param>
    /// <param name="Started">True when a voice was actually started.</param>
    public readonly record struct SoundPlay(
        SoundPlayKind Kind, int Id, int Volume, int Pan, int SourceX, int SourceZ, bool Started);

    /// <summary>The last play entry's outcome; null before the first play call.</summary>
    public SoundPlay? LastPlay { get; private set; }

    private readonly List<SoundPlay> _recentPlays = new(RecentPlayCapacity);

    /// <summary>Capacity of <see cref="RecentPlays"/>.</summary>
    public const int RecentPlayCapacity = 32;

    /// <summary>The most recent play entries, oldest first, so hosts and tests can observe wiring.</summary>
    public IReadOnlyList<SoundPlay> RecentPlays => _recentPlays;

    private void RecordPlay(SoundPlay play)
    {
        LastPlay = play;
        _recentPlays.Add(play);
        if (_recentPlays.Count > RecentPlayCapacity) _recentPlays.RemoveAt(0);
    }

    /// <summary>
    /// A voice handle a caller holds across frames: what gAllocVoiceForSoundId (func_80046A58) returns,
    /// gPlaySoundIdOnVoice (func_80046E88) starts, gUpdateSoundVoiceMix (func_80047800) remixes and
    /// gStopSoundVoiceHandle (func_80046A34) releases. Retail stores that handle in the s32 words the
    /// callers own - the front-end music preview keeps it in D_8009F91C
    /// (gHandleMusicPreviewMenu.c:118-158).
    /// </summary>
    public sealed class SoundVoiceHandle
    {
        internal readonly Voice Voice;
        internal SoundVoiceHandle(Voice voice) => Voice = voice;
    }

    internal sealed class Voice
    {
        public DecodedSoundSample? Sample;
        /// <summary>Bank slot +0x00 of the voice; <see cref="AnyBankSlot"/> for a voice no bank
        /// record owns (gAllocPrioritySoundVoice.c:91).</summary>
        public byte BankIndex;
        /// <summary>Volume arg0 of the request, stored at +0x04 (gAllocPrioritySoundVoice.c:92).</summary>
        public int Volume;
        /// <summary>Voice class arg2, stored in the +0x0C byte whose value selects the active list
        /// (gLinkActiveSoundVoice.c:68-108): 0 and 2 keep their own list, every other value uses the
        /// priority list. The same byte gates the bank-head steal (node->pan == 1, :81).</summary>
        public byte VoiceClass;
        /// <summary>Priority word +0x08 (the C's <c>time</c>): volume + (bank unk13 &lt;&lt; 4), plus
        /// <see cref="ClassOnePriorityBonus"/> for class 1 (gAllocPrioritySoundVoice.c:86-99).</summary>
        public int Priority;
        /// <summary>Generation word +0x10 (gAllocPrioritySoundVoice.c:100-101).</summary>
        public int Generation;
        public double Position;
        public double Step;
        public float LeftGain;
        public float RightGain;
        public int TicksRemaining = -1; // >0 for timed weapon loops, -1 for untimed voices
        public int GraceTick;           // unk4 = 1 in 80046CF0.c:87,108; decremented first in 800462D0.c:192-193
        public bool IsPlayerWeaponLoop;
        public int? EntityLoopStream;
        public byte EntityLoopTrack;
        /// <summary>The owner channel word +0x18 that gReleaseSoundVoice clears
        /// (gReleaseSoundVoice.c:121-122): non-null marks a voice of a tracked channel, which is the
        /// one state that makes a class-0 bank head stealable (gAllocPrioritySoundVoice.c:81).</summary>
        public int? PositionalChannelIndex;
    }

    /// <summary>One active voice as gAllocPrioritySoundVoice (func_80046B04) left it.</summary>
    /// <param name="BankIndex">Bank slot word +0x00 (0xFF: no bank).</param>
    /// <param name="Volume">Volume word +0x04 (arg0 of the request).</param>
    /// <param name="Class">Voice class byte +0x0C (arg2 of the request).</param>
    /// <param name="Priority">Priority word +0x08 (the C's <c>time</c>).</param>
    /// <param name="Generation">Generation word +0x10 (D_8009F33C sequence).</param>
    /// <param name="OwnerChannel">The owner word +0x18: a tracked positional channel, or null.</param>
    public readonly record struct ActiveVoice(
        byte BankIndex, int Volume, int Class, int Priority, int Generation, int? OwnerChannel);

    /// <summary>The active voices in allocation order, oldest first.</summary>
    public IReadOnlyList<ActiveVoice> ActiveVoices
    {
        get
        {
            lock (_gate)
            {
                var voices = new ActiveVoice[_voices.Count];
                for (int i = 0; i < _voices.Count; i++)
                {
                    var v = _voices[i];
                    voices[i] = new ActiveVoice(v.BankIndex, v.Volume, v.VoiceClass, v.Priority,
                        v.Generation, v.PositionalChannelIndex);
                }
                return voices;
            }
        }
    }

    private struct PositionalChannelState
    {
        public int OwnerKey;
        public byte EffectId;
        public byte BankIndex;
        public byte PriorityShift;
        public byte BankCapacity;
        public int X;
        public int Z;
        public int AttenuatedVolume;
        public int Priority;
        public Voice? Voice;
    }

    private readonly object _gate = new();
    private readonly SoundBank _bank;
    private readonly List<Voice> _voices = new(MaxVoices);
    /// <summary>D_8009F744 gVoicePriorityList: active voices with class != 0 &amp;&amp; class != 2,
    /// inserted in ascending priority with equal priorities kept ahead
    /// (<c>gLinkActiveSoundVoice.c:76-94</c>).</summary>
    private readonly List<Voice> _priorityList = new(MaxVoices);
    /// <summary>D_800A7938[bank].head: per-bank voices inserted in ascending priority
    /// (<c>gInsertSoundBankVoiceByPriority.c:56-74</c>).</summary>
    private readonly Dictionary<int, List<Voice>> _bankLists = new();
    /// <summary>D_8009F728..D_8009F72C: active positional channel queue ordered by descending
    /// priority (<c>gQueueSoundChannelByPriority.c:42-73</c>).</summary>
    private readonly List<int> _channelQueue = new(MaxPositionalChannels);

    /// <summary>D_8009F33C gNextSoundVoiceGeneration: every allocation stores this word in the
    /// voice's +0x10 field and advances it, wrapping 0 to 1 (gAllocPrioritySoundVoice.c:100-104).
    /// Retail only initialises it in the data segment and never rewrites it, so the setter exists
    /// to reach the wrap; the advance itself lives in the allocator.</summary>
    public int NextVoiceGeneration { get; set; } = 1;
    private readonly Dictionary<byte, int> _bankCursors = new();
    private readonly PositionalChannelState[] _positionalChannels = CreatePositionalChannels();

    private static PositionalChannelState[] CreatePositionalChannels()
    {
        var channels = new PositionalChannelState[MaxPositionalChannels];
        for (int i = 0; i < channels.Length; i++)
            channels[i].OwnerKey = -1;
        return channels;
    }

    public int OutputSampleRate { get; }

    // ------------------------------------------------ retail sound state (gInitSoundState, 80044F8C.c)

    /// <summary>Master SE volume word D_8009F330 (gMusicVolume): written by gSetSfxVolume
    /// (func_800451F8) and multiplied into every attenuation branch of
    /// gComputeSpatialSoundAttenuation (func_800458E8), so it bounds every SFX voice.</summary>
    public int MusicVolume { get; private set; }
    /// <summary>Effect volume word D_8009F334 (gMusicVolumeSetting, func_80045238).</summary>
    public int VagmVolumeSetting { get; private set; }
    /// <summary>Voice volume base word D_8009F338 (gVoiceVolumeBase, func_80045294).</summary>
    public int VoiceVolumeBase { get; private set; }
    /// <summary>Stereo pan enable D_8009F730 (gSoundModeFlag, func_800451B4).</summary>
    public bool StereoSoundMode { get; private set; }
    /// <summary>Listener count D_8009F734 (gSoundSpatialMode, func_800451EC).</summary>
    public int SoundSpatialMode { get; private set; }
    /// <summary>Slot list head D_800A1800[0] (gVolumeLevels[0]); -1 marks the list empty.</summary>
    public int VolumeLevelsHead { get; private set; }
    /// <summary>Stream audio flag D_8009F739 (gStreamAudioFlag).</summary>
    public bool StreamAudioFlag { get; private set; }
    /// <summary>Sound processing enable D_8009F340 (gSoundProcessingEnabled).</summary>
    public bool SoundProcessingEnabled { get; private set; }

    private readonly List<string> _initSoundStateCalls = new(6);

    /// <summary>The retail function names in the order the last <see cref="InitSoundState"/> call
    /// invoked them, as the @leaf 80044F8C harness marker pins them (leaf_spu_r3_harness.c).</summary>
    public IReadOnlyList<string> InitSoundStateCalls => _initSoundStateCalls;

    /// <summary>func_800451B4 gSetStereoSoundMode: D_8009F730 = (enable != 0).</summary>
    public void SetStereoSoundMode(int enable) => StereoSoundMode = enable != 0;

    /// <summary>func_800451EC gSetSoundSpatialMode: stores D_8009F734.</summary>
    public void SetSoundSpatialMode(int value) => SoundSpatialMode = value;

    /// <summary>func_800451F8 gSetSfxVolume: clamps to 0..0x7F and stores D_8009F330.</summary>
    public void SetSfxVolume(int volume) => MusicVolume = ClampVolume(volume);

    /// <summary>func_80045238 gSetVagmVolumeSetting: clamps to 0..0x7F, stores D_8009F334 and
    /// hands it to the SPU mixer entry func_80024730 (a hardware register write without a port
    /// counterpart).</summary>
    public void SetVagmVolumeSetting(int volume) => VagmVolumeSetting = ClampVolume(volume);

    /// <summary>func_80045294 gSetVoiceVolume: clamps to 0..0x7F and stores D_8009F338.</summary>
    public void SetVoiceVolume(int volume) => VoiceVolumeBase = ClampVolume(volume);

    private static int ClampVolume(int volume) => volume >= 0 ? (volume < 0x80 ? volume : 0x7F) : 0;

    /// <summary>func_80047690 gSetAudioPlaybackEnabled: enables <see cref="StreamAudioFlag"/>
    /// (D_8009F739 = 1) or halts all active voices via <see cref="StopAll"/> (gSoundHaltAllVoices(0),
    /// <c>gSetAudioPlaybackEnabled.c:31-39</c>).</summary>
    public void SetAudioPlaybackEnabled(bool enable)
    {
        if (enable)
            StreamAudioFlag = true;
        else
            StopAll();
    }

    /// <summary>func_800453B8 gInitSoundPools: empties the voice pool and the positional channel
    /// list. The bank sample cursors live in the loaded bank records and are not touched.</summary>
    private void InitSoundPools() => StopAll();

    /// <summary>
    /// gInitSoundState (func_80044F8C): stereo mode on, spatial mode 0, the three volume words at
    /// 0x40, empty sound pools, slot list head -1, stream flag clear and processing enabled. The
    /// constructor runs it; call it again to return to the retail initial state.
    /// </summary>
    public void InitSoundState()
    {
        _initSoundStateCalls.Clear();
        _initSoundStateCalls.Add("func_800451B4"); SetStereoSoundMode(1);
        _initSoundStateCalls.Add("func_800451EC"); SetSoundSpatialMode(0);
        _initSoundStateCalls.Add("func_800451F8"); SetSfxVolume(0x40);
        _initSoundStateCalls.Add("func_80045238"); SetVagmVolumeSetting(0x40);
        _initSoundStateCalls.Add("func_80045294"); SetVoiceVolume(0x40);
        _initSoundStateCalls.Add("func_800453B8"); InitSoundPools();
        VolumeLevelsHead = -1;
        StreamAudioFlag = false;
        SoundProcessingEnabled = true;
    }

    public SoundMixer(SoundBank bank, int outputSampleRate = DefaultOutputSampleRate)
    {
        ArgumentNullException.ThrowIfNull(bank);
        if (outputSampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(outputSampleRate));
        _bank = bank;
        OutputSampleRate = outputSampleRate;
        InitSoundState();
    }

    public int ActiveVoiceCount
    {
        get { lock (_gate) return _voices.Count; }
    }

    public int ActiveWeaponLoopCount
    {
        get
        {
            lock (_gate)
            {
                int count = 0;
                for (int i = 0; i < _voices.Count; i++)
                    if (_voices[i].IsPlayerWeaponLoop) count++;
                return count;
            }
        }
    }

    public byte? ActiveWeaponLoopBankIndex
    {
        get
        {
            lock (_gate)
            {
                var v = _voices.Find(x => x.IsPlayerWeaponLoop);
                return v?.BankIndex;
            }
        }
    }

    public int GetWeaponLoopTicksRemaining(byte stateId)
    {
        var entry = _bank.LookupWeaponState(stateId);
        if (entry == null) return 0;
        lock (_gate)
        {
            var v = _voices.Find(x => x.IsPlayerWeaponLoop && x.BankIndex == entry.BankIndex);
            return v?.TicksRemaining ?? 0;
        }
    }

    /// <summary>
    /// Plays a nonpositional sound effect matching gPlayNonpositionalSoundEffect (80046C84.c).
    /// IDs &gt;= 0x46 automatically resolve via D_800A18D0 (80045494.c:47-50). The voice volume is
    /// the (0, 0) mix of gPlaySpatialSoundBankSlot: the D_8009F330 word (func_800458E8.c:88-91).
    /// </summary>
    /// <param name="volume">Voice volume; null reads <see cref="MusicVolume"/> (D_8009F330).</param>
    public bool PlayEffect(byte effectId, int? volume = null, int pan = 0x40)
    {
        int level = volume ?? MusicVolume;
        var entry = _bank.LookupEffect(effectId);
        bool started = PlayOneShotEntry(entry, level, pan);
        RecordPlay(new SoundPlay(SoundPlayKind.Effect, effectId, level, pan, 0, 0, started));
        return started;
    }

    /// <summary>
    /// Plays a nonpositional sound effect that carries an owner entity, matching
    /// gPlayNonpositionalSoundEffect (id, owner) (80046C84.c:39-47): the owner reaches
    /// gPlaySpatialSoundBankSlot as its arg3 entity pointer (gPlayNonpositionalSoundEffect.c:46) and
    /// then func_800458E8 as <c>extra</c> (gPlaySpatialSoundBankSlot.c:79-85), whose (0, 0) origin
    /// branch (<see cref="SpatialSound.ComputeOrigin"/>) pans by the owner's data +0xC1 mode byte in
    /// a stereo two-listener frame. Volume is the D_8009F330 word and no distance is measured.
    /// </summary>
    /// <param name="effectId">Sound effect id, resolved against the SE table D_800A1880 with
    /// limit 0x45 (ids &gt;= 0x46 route to D_800A18D0).</param>
    /// <param name="ownerMode">The owner entity's signed data +0xC1 byte
    /// (<c>PlayerUnit.SlotC1</c> of the emitting player).</param>
    /// <param name="volume">Voice volume; null reads <see cref="MusicVolume"/> (D_8009F330).</param>
    public bool PlayEffectForOwner(byte effectId, sbyte? ownerMode, int? volume = null)
    {
        int level = volume ?? MusicVolume;
        var mix = SpatialSound.ComputeOrigin(level, ownerMode, SoundSpatialMode, StereoSoundMode);
        var entry = _bank.LookupEffect(effectId);
        bool started = PlayOneShotEntry(entry, mix.Volume, mix.Pan);
        RecordPlay(new SoundPlay(SoundPlayKind.Effect, effectId, mix.Volume, mix.Pan, 0, 0, started));
        return started;
    }

    /// <summary>
    /// Plays a high-table sound effect from D_800A18D0 (0x46..0x81, e.g. FE.MIS menu sounds) at
    /// the D_8009F330 word like every other SFX voice.
    /// </summary>
    /// <param name="volume">Voice volume; null reads <see cref="MusicVolume"/> (D_8009F330).</param>
    public bool PlayHigh(byte highId, int? volume = null, int pan = 0x40)
    {
        int level = volume ?? MusicVolume;
        var entry = _bank.LookupHigh(highId);
        bool started = PlayOneShotEntry(entry, level, pan);
        RecordPlay(new SoundPlay(SoundPlayKind.High, highId, level, pan, 0, 0, started));
        return started;
    }

    /// <summary>
    /// func_80046A58 gAllocVoiceForSoundId (gAllocVoiceForSoundId.c:36-47): resolves <paramref name="id"/>
    /// through the id table (func_80045494 against D_800A1830 with limit 0x47, so ids &gt;= 0x46 come from
    /// D_800A18D0) and allocates a voice for (volume, priorityShift, voiceClass) without starting a
    /// sample. The caller starts the sample with <see cref="PlaySoundIdOnVoice"/> and owns the handle
    /// until it calls <see cref="StopVoiceHandle"/>.
    /// </summary>
    /// <param name="volume">Initial volume forwarded to gAllocPrioritySoundVoice (voice +0x04 and the
    /// priority base).</param>
    /// <param name="priorityShift">arg1 of gAllocPrioritySoundVoice: the priority gains
    /// <c>priorityShift &lt;&lt; 4</c>.</param>
    /// <param name="voiceClass">arg2 of gAllocPrioritySoundVoice: 0 and 2 keep their own active list,
    /// 1 uses the priority list (+0x64).</param>
    /// <param name="id">Sound effect or track id, resolved like func_80045494.</param>
    /// <returns>The handle, or null when the id does not resolve or the pool refuses the allocation.</returns>
    public SoundVoiceHandle? AllocVoiceForSoundId(int volume, int priorityShift, int voiceClass, byte id)
    {
        var entry = _bank.LookupWeaponState(id);
        if (entry == null || entry.Samples.Count == 0) return null;
        lock (_gate)
        {
            var voice = AllocPriorityVoiceLocked(volume, priorityShift, entry.Flags5, (byte)voiceClass,
                entry.BankIndex, ownerChannel: null);
            return voice is null ? null : new SoundVoiceHandle(voice);
        }
    }

    /// <summary>
    /// func_80046E88 gPlaySoundIdOnVoice (gPlaySoundIdOnVoice.c:52-88) for a caller-held handle: starts
    /// the bank sample of <paramref name="track"/> on the voice already allocated for it. The call site
    /// passes the (0, 0) source, so the volume is the D_8009F330 word of func_800458E8 and the pan the
    /// centre byte of func_800460D4.
    /// </summary>
    /// <param name="handle">Handle from <see cref="AllocVoiceForSoundId"/>.</param>
    /// <param name="track">Track id whose bank sample is started.</param>
    /// <returns>True when the sample started.</returns>
    public bool PlaySoundIdOnVoice(SoundVoiceHandle handle, byte track)
    {
        ArgumentNullException.ThrowIfNull(handle);
        var entry = _bank.LookupWeaponState(track);
        if (entry == null || entry.Samples.Count == 0) return false;
        lock (_gate)
        {
            var voice = handle.Voice;
            if (!_voices.Contains(voice)) return false;
            int level = MusicVolume;
            var sample = SelectNextSampleLocked(entry);
            voice.Sample = sample;
            voice.Position = 0.0;
            voice.Step = sample.SampleRateHz / OutputSampleRate;
            (voice.LeftGain, voice.RightGain) = ComputeGains(level, 0x40, sample);
            RecordPlay(new SoundPlay(SoundPlayKind.High, track, level, 0x40, 0, 0, true));
            return true;
        }
    }

    /// <summary>
    /// func_80047800 gUpdateSoundVoiceMix (gUpdateSoundVoiceMix.c:38-42) through func_800477D8: rewrites
    /// the volume of a live voice and recomputes its gains without reallocating it. The pan stays the
    /// voice's own, because the C passes <c>voice-&gt;pan</c> back in; the priority word is untouched.
    /// </summary>
    /// <param name="handle">Handle whose voice is remixed.</param>
    /// <param name="volume">New volume word.</param>
    public void UpdateVoiceMix(SoundVoiceHandle handle, int volume)
    {
        ArgumentNullException.ThrowIfNull(handle);
        lock (_gate)
        {
            var voice = handle.Voice;
            if (!_voices.Contains(voice) || voice.Sample is null) return;
            voice.Volume = volume;
            (voice.LeftGain, voice.RightGain) = ComputeGains(volume, 0x40, voice.Sample);
        }
    }

    /// <summary>func_80046A34 gStopSoundVoiceHandle: releases the voice of a handle through
    /// gReleaseSoundVoice (gReleaseSoundVoice.c:72-124). A handle of a voice an allocator already stole
    /// is a no-op.</summary>
    public void StopVoiceHandle(SoundVoiceHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        lock (_gate) ReleaseVoiceLocked(handle.Voice);
    }

    /// <summary>
    /// Plays a sound effect at a world position, matching gPlayPositionalSoundEffect
    /// (func_80047284.c) over gPlaySpatialSoundBankSlot (func_80046F9C.c): an id that resolves to
    /// the 0xFF slot starts no voice, otherwise the voice gets the distance-attenuated volume and
    /// listener-relative pan of func_800458E8 / func_800460D4. A (0, 0) source is non-positional
    /// (at the listener: full volume, center pan), and a source beyond 0x1FFFF starts no voice.
    /// </summary>
    /// <param name="effectId">Sound effect id, resolved against the SE table D_800A1880 with
    /// limit 0x45 (ids &gt;= 0x46 route to D_800A18D0).</param>
    /// <param name="sourceX">Source world X (gPlaySpatialSoundBankSlot arg0).</param>
    /// <param name="sourceZ">Source world Z (gPlaySpatialSoundBankSlot arg1).</param>
    /// <param name="listenerX">Listener world X (D_800A1920[0].position[0]).</param>
    /// <param name="listenerZ">Listener world Z (D_800A1920[0].position[2]).</param>
    /// <param name="listenerAngle">Listener yaw in 4096-step units (D_800A1920[0].angle).</param>
    /// <param name="masterVolume">Master SE volume (D_8009F330 gMusicVolume); null reads
    /// <see cref="MusicVolume"/>.</param>
    public bool PlayPositionalEffect(byte effectId, int sourceX, int sourceZ,
        int listenerX, int listenerZ, int listenerAngle, int? masterVolume = null) =>
        PlayPositionalCore(effectId, sourceX, sourceZ, listenerX, listenerZ, listenerAngle, masterVolume ?? MusicVolume, positionalChannelIndex: null);

    /// <summary>
    /// The two-listener form of gPlayPositionalSoundEffect (func_80047284.c) over
    /// gPlaySpatialSoundBankSlot (func_80046F9C.c) for a split session: it hands both live
    /// player records (D_800A1920[0]/[1]) to func_800458E8 and func_800460D4, whose
    /// gSoundSpatialMode == 2 branches measure both listeners, mix at the greater attenuated
    /// volume, and pan from both views rotated by their own live angles. With any other
    /// <see cref="SoundSpatialMode"/> the call keeps the single-listener mix, like the C switch
    /// only reaching case 2 for a two-listener count.
    /// </summary>
    /// <param name="secondListenerX">Second player world X (D_800A1920[1].position[0]).</param>
    /// <param name="secondListenerZ">Second player world Z (D_800A1920[1].position[2]).</param>
    /// <param name="secondListenerAngle">Second listener yaw in 4096-step units (D_800A1920[1].angle).</param>
    public bool PlayPositionalEffect(byte effectId, int sourceX, int sourceZ,
        int listenerX, int listenerZ, int listenerAngle,
        int secondListenerX, int secondListenerZ, int secondListenerAngle, int? masterVolume = null) =>
        PlayPositionalCore(effectId, sourceX, sourceZ, listenerX, listenerZ, listenerAngle,
            masterVolume ?? MusicVolume, positionalChannelIndex: null,
            secondListenerX, secondListenerZ, secondListenerAngle);

    /// <summary>
    /// Allocates a tracked positional channel (<c>gAllocPositionalSoundChannel</c>,
    /// <c>func_80045678</c>) and routes the initial playback request through the shared
    /// positional sound path. Returns the channel index (<c>0..29</c>), or <c>-1</c> when the
    /// effect id cannot be resolved or all 30 channels are busy.
    /// </summary>
    public int AllocPositionalChannel(byte effectId, int ownerKey, int sourceX, int sourceZ,
        int listenerX, int listenerZ, int listenerAngle, int? masterVolume = null)
    {
        int bound = masterVolume ?? MusicVolume;
        // gResolveSoundRecordIndex(sound, D_800A1830, 0x47) (gAllocPositionalSoundChannel.c:56-59):
        // the 0xFF slot returns -1 without a channel or voice.
        var entry = _bank.LookupWeaponState(effectId);
        if (entry == null || entry.Samples.Count == 0)
        {
            RecordPlay(new SoundPlay(SoundPlayKind.Positional, effectId, 0, SpatialSound.CenterPan,
                sourceX, sourceZ, false));
            return -1;
        }

        int channelIndex = -1;
        lock (_gate)
        {
            for (int i = 0; i < _positionalChannels.Length; i++)
            {
                if (_positionalChannels[i].OwnerKey == -1)
                {
                    channelIndex = i;
                    break;
                }
            }
            if (channelIndex < 0)
                return -1;

            _positionalChannels[channelIndex] = new PositionalChannelState
            {
                OwnerKey = ownerKey,
                EffectId = effectId,
                BankIndex = entry.BankIndex,
                PriorityShift = entry.Flags4,
                BankCapacity = entry.Flags5,
                X = sourceX,
                Z = sourceZ,
                AttenuatedVolume = 0,
                Priority = 0,
                Voice = null,
            };
            QueueChannelByPriorityLocked(channelIndex);
        }

        PlayPositionalCore(effectId, sourceX, sourceZ, listenerX, listenerZ, listenerAngle, bound, channelIndex);
        return channelIndex;
    }

    /// <summary>
    /// Updates a tracked positional channel's world coordinates (<c>gSetSoundChannelPosition</c>,
    /// <c>func_8004572C</c>) and refreshes its active voice attenuation and pan without
    /// reallocating the channel.
    /// </summary>
    public void SetPositionalChannelPosition(int channelIndex, int sourceX, int sourceZ,
        int listenerX, int listenerZ, int listenerAngle, int? masterVolume = null)
    {
        if ((uint)channelIndex >= MaxPositionalChannels) return;
        int bound = masterVolume ?? MusicVolume;
        lock (_gate)
        {
            ref var ch = ref _positionalChannels[channelIndex];
            if (ch.OwnerKey == -1) return;
            ch.X = sourceX;
            ch.Z = sourceZ;
            UpdatePositionalChannelMixLocked(channelIndex, ref ch, listenerX, listenerZ, listenerAngle, bound);
        }
    }

    /// <summary>
    /// Tests whether a tracked positional channel is allocated and audible
    /// (<c>gIsSoundChannelActive</c>, <c>func_80045768</c>, paired with the range check of
    /// <c>gUpdateSoundVoiceAssignments</c>, <c>func_800462D0:248-254</c>).
    /// </summary>
    public bool IsPositionalChannelActive(int channelIndex,
        int listenerX, int listenerZ, int listenerAngle, int? masterVolume = null)
    {
        if ((uint)channelIndex >= MaxPositionalChannels) return false;
        int bound = masterVolume ?? MusicVolume;
        lock (_gate)
        {
            ref var ch = ref _positionalChannels[channelIndex];
            if (ch.OwnerKey == -1) return false;
            UpdatePositionalChannelMixLocked(channelIndex, ref ch, listenerX, listenerZ, listenerAngle, bound);
            return ch.Priority != 0;
        }
    }

    /// <summary>
    /// The owner id (channel->id) and sound id of an allocated positional channel, or null when
    /// the channel is free (id == -1, <c>gStopSoundChannelByIndex.c:56-59</c>).
    /// </summary>
    public (int Owner, byte Sound)? PositionalChannel(int index)
    {
        if ((uint)index >= MaxPositionalChannels) return null;
        lock (_gate)
        {
            var ch = _positionalChannels[index];
            return ch.OwnerKey == -1 ? null : (ch.OwnerKey, ch.EffectId);
        }
    }

    /// <summary>
    /// Stops and frees a tracked positional channel and removes its voice
    /// (<c>gStopSoundChannelByIndex</c>, <c>func_800457B8</c>). Like the C (arg0 is ignored,
    /// <c>gStopSoundChannelByIndex.c:48-63</c>) only the index selects the channel; the caller's
    /// sound/owner word does not gate the stop.
    /// </summary>
    public void StopPositionalChannel(int channelIndex)
    {
        if ((uint)channelIndex >= MaxPositionalChannels) return;
        lock (_gate)
        {
            ref var ch = ref _positionalChannels[channelIndex];
            if (ch.OwnerKey == -1) return;
            ch.OwnerKey = -1;
            ch.Priority = 0;
            ch.AttenuatedVolume = 0;
            _channelQueue.Remove(channelIndex); // gReleaseSoundChannel (func_80045548)
            RemovePositionalVoiceLocked(channelIndex);
        }
    }

    private bool PlayPositionalCore(byte effectId, int sourceX, int sourceZ,
        int listenerX, int listenerZ, int listenerAngle, int masterVolume, int? positionalChannelIndex,
        int? secondListenerX = null, int? secondListenerZ = null, int? secondListenerAngle = null)
    {
        // gResolveSoundRecordIndex(id, D_800A1880, 0x45): a null entry is the 0xFF slot and aborts
        // without a voice (func_80047284.c:21-23). A tracked channel plays the record its
        // allocation resolved in D_800A1830 (limit 0x47, gAllocPositionalSoundChannel.c:56, :66).
        var entry = positionalChannelIndex is null
            ? _bank.LookupEffect(effectId)
            : _bank.LookupWeaponState(effectId);
        if (entry == null || entry.Samples.Count == 0)
        {
            RecordPlay(new SoundPlay(SoundPlayKind.Positional, effectId, 0, SpatialSound.CenterPan,
                sourceX, sourceZ, false));
            return false;
        }
        // gComputeSpatialSoundAttenuation (func_800458E8): 0 means inaudible, no voice is started.
        // Case 2 of the C switch measures both listener records; the tracked-channel callers have
        // no second listener and keep case 1.
        bool splitListeners = SoundSpatialMode == 2
            && secondListenerX is int secondX && secondListenerZ is int secondZ
            && secondListenerAngle is int;
        var mix = splitListeners
            ? SpatialSound.ComputeAttenuation(sourceX, sourceZ, listenerX, listenerZ,
                secondListenerX!.Value, secondListenerZ!.Value, masterVolume)
            : SpatialSound.ComputeAttenuation(sourceX, sourceZ, listenerX, listenerZ, masterVolume);
        if (!mix.Audible)
        {
            RecordPlay(new SoundPlay(SoundPlayKind.Positional, effectId, 0, SpatialSound.CenterPan,
                sourceX, sourceZ, false));
            return false;
        }
        // gComputeSpatialSoundPan (func_800460D4) fills the pan when the mix flag stayed clear.
        mix = SpatialSound.ComputePan(mix, listenerAngle,
            splitListeners ? secondListenerAngle : null,
            splitListeners ? 2 : 1);
        int pan = mix.Pan;
        bool started;
        lock (_gate)
        {
            if (positionalChannelIndex is int idx)
            {
                _positionalChannels[idx].AttenuatedVolume = mix.Volume;
                _positionalChannels[idx].Priority = mix.Volume + (entry.Flags4 << 4);
                _channelQueue.Remove(idx);
                QueueChannelByPriorityLocked(idx);
            }
            var startedVoice = PlayOneShotEntryLocked(entry, mix.Volume, pan, positionalChannelIndex);
            if (positionalChannelIndex is int chIdx)
                _positionalChannels[chIdx].Voice = startedVoice;
            started = startedVoice is not null;
        }
        RecordPlay(new SoundPlay(SoundPlayKind.Positional, effectId, mix.Volume, pan, sourceX, sourceZ, started));
        return started;
    }

    private void UpdatePositionalChannelMixLocked(int channelIndex, ref PositionalChannelState ch,
        int listenerX, int listenerZ, int listenerAngle, int masterVolume)
    {
        var mix = SpatialSound.ComputeAttenuation(ch.X, ch.Z, listenerX, listenerZ, masterVolume);
        if (!mix.Audible || mix.Volume == 0)
        {
            ch.AttenuatedVolume = 0;
            ch.Priority = 0;
            RemovePositionalVoiceLocked(channelIndex);
            return;
        }

        ch.AttenuatedVolume = mix.Volume;
        ch.Priority = mix.Volume + (ch.PriorityShift << 4);
        int pan = mix.PanFromListener
            ? SpatialSound.ComputePan(mix.Dx, mix.Dz, listenerAngle)
            : mix.Pan;
        var voice = ch.Voice;
        if (voice is not null)
        {
            (voice.LeftGain, voice.RightGain) = ComputeGains(mix.Volume, pan, voice.Sample!);
            if (voice.Priority != ch.Priority)
            {
                // gUpdateSoundVoiceAssignments.c:304-308: re-bucket in bank priority list.
                voice.Priority = ch.Priority;
                ReinsertBankVoiceLocked(voice);
            }
        }
        else if (_bank.LookupWeaponState(ch.EffectId) is { Samples.Count: > 0 } entry)
        {
            ch.Voice = PlayOneShotEntryLocked(entry, mix.Volume, pan, channelIndex);
        }
    }

    private void RemovePositionalVoiceLocked(int channelIndex)
    {
        for (int i = _voices.Count - 1; i >= 0; i--)
        {
            if (_voices[i].PositionalChannelIndex == channelIndex)
                ReleaseVoiceLocked(_voices[i]);
        }
        _positionalChannels[channelIndex].Voice = null;
    }

    private void QueueChannelByPriorityLocked(int channelIndex)
    {
        // gQueueSoundChannelByPriority (func_800455DC, gQueueSoundChannelByPriority.c:42-73).
        int priority = _positionalChannels[channelIndex].Priority;
        if (priority == 0)
        {
            _channelQueue.Add(channelIndex);
            return;
        }
        int index = 0;
        while (index < _channelQueue.Count && _positionalChannels[_channelQueue[index]].Priority >= priority)
            index++;
        _channelQueue.Insert(index, channelIndex);
    }

    /// <summary>
    /// func_80046B04 gAllocPrioritySoundVoice (gAllocPrioritySoundVoice.c:59-107): allocates a voice
    /// for a request of priority <paramref name="volume"/> + (<paramref name="priorityShift"/> &lt;&lt; 4)
    /// on bank <paramref name="slot"/>, or on any bank for 0xFF. The request takes a free voice while
    /// the bank holds fewer voices than its cap; otherwise it steals the bank head (the global
    /// priority list head for slot 0xFF) only when that voice's priority is strictly lower and, for a
    /// bank, the head is class 1 or belongs to a tracked channel. The allocated voice carries the
    /// slot, the volume, the class, the priority (+ <see cref="ClassOnePriorityBonus"/> for class 1)
    /// and a fresh generation, and stays sample-less until its caller starts a bank sample.
    /// </summary>
    /// <param name="volume">Request volume (arg0), also the priority base.</param>
    /// <param name="priorityShift">arg1, the bank record's unk13 byte (the entry's
    /// <see cref="SoundBankEntry.Flags4"/>): the priority gains <c>priorityShift &lt;&lt; 4</c>.</param>
    /// <param name="bankCapacity">The bank record's unk14 cap (the entry's
    /// <see cref="SoundBankEntry.Flags5"/>) for <paramref name="slot"/>; ignored for 0xFF.</param>
    /// <param name="voiceClass">arg2: 0 and 2 keep their own active list, 1 uses the priority
    /// list (+0x64) - gLinkActiveSoundVoice.c:68-108.</param>
    /// <param name="slot">Bank slot 0..0xFE, or <see cref="AnyBankSlot"/> (0xFF) for any bank.</param>
    /// <returns>True when a voice was allocated.</returns>
    public bool AllocPriorityVoice(int volume, int priorityShift, int bankCapacity, int voiceClass, int slot) =>
        AllocPriorityVoice(volume, priorityShift, bankCapacity, voiceClass, slot, ownerChannel: null);

    private bool AllocPriorityVoice(int volume, int priorityShift, int bankCapacity, int voiceClass,
        int slot, int? ownerChannel)
    {
        lock (_gate)
            return AllocPriorityVoiceLocked(volume, priorityShift, bankCapacity, (byte)voiceClass,
                slot, ownerChannel) is not null;
    }

    /// <summary>The lock-held body of func_80046B04; returns the new voice or null.</summary>
    private Voice? AllocPriorityVoiceLocked(int volume, int priorityShift, int bankCapacity,
        byte voiceClass, int slot, int? ownerChannel)
    {
        int value = volume + (priorityShift << 4);          // gAllocPrioritySoundVoice.c:67
        int bank = slot & 0xFF;
        Voice? voice = null;                                // :65, the 80046B0C clear
        if (slot == AnyBankSlot || BankVoiceCountLocked(bank) < bankCapacity)  // :70, unsigned bytes
        {
            voice = PopFreeVoiceLocked();
            if (voice is null)
            {
                // :72-78: the weakest class-1/other voice of D_8009F744, only when strictly lower.
                var node = PriorityListHeadLocked();
                if (node != null && node.Priority < value)
                {
                    ReleaseVoiceLocked(node);
                    voice = PopFreeVoiceLocked();
                }
            }
        }
        else
        {
            // :79-86: the bank head, only when strictly lower and class 1 or owned by a channel.
            var node = BankHeadLocked(bank);
            if (node != null && node.Priority < value && (node.VoiceClass == OneShotVoiceClass || node.PositionalChannelIndex is not null))
            {
                ReleaseVoiceLocked(node);
                voice = PopFreeVoiceLocked();
            }
        }

        if (voice is null) return null;

        voice.BankIndex = (byte)bank;                       // :91 sw 0x0
        voice.Volume = volume;                              // :92 sb 0x4
        voice.VoiceClass = voiceClass;                      // :93 sb 0xC
        voice.PositionalChannelIndex = ownerChannel;        // :94 sw 0x18
        voice.Priority = value;                             // :95 sw 0x8
        if (voiceClass == OneShotVoiceClass)
            voice.Priority = value + ClassOnePriorityBonus; // :96-99
        voice.Generation = NextVoiceGeneration;             // :100 sw 0x10
        int next = unchecked(NextVoiceGeneration + 1);      // :101-104
        NextVoiceGeneration = next == 0 ? 1 : next;
        _voices.Add(voice);                                 // :105-106 gLinkActiveSoundVoice
        if (voiceClass is not (0 or 2))
            InsertSortedByPriority(_priorityList, voice);
        if (bank != AnyBankSlot)
            InsertSortedByPriority(GetOrCreateBankListLocked(bank), voice);
        return voice;
    }

    private static void InsertSortedByPriority(List<Voice> list, Voice voice)
    {
        int index = 0;
        while (index < list.Count && voice.Priority >= list[index].Priority)
            index++;
        list.Insert(index, voice);
    }

    private List<Voice> GetOrCreateBankListLocked(int bank)
    {
        if (!_bankLists.TryGetValue(bank, out var list))
        {
            list = new List<Voice>();
            _bankLists[bank] = list;
        }
        return list;
    }

    private void ReinsertBankVoiceLocked(Voice voice)
    {
        if (voice.BankIndex == AnyBankSlot) return;
        if (_bankLists.TryGetValue(voice.BankIndex, out var list))
        {
            list.Remove(voice);
            InsertSortedByPriority(list, voice);
        }
    }

    /// <summary>func_8004665C gPopFreeSoundVoice (gPopFreeSoundVoice.c:33-45): the free list holds
    /// the voices the pool has left, so an empty pool yields null.</summary>
    private Voice? PopFreeVoiceLocked() => _voices.Count < MaxVoices ? new Voice() : null;

    /// <summary>func_80046698 gReleaseSoundVoice (gReleaseSoundVoice.c:72-124): unlinks the voice
    /// from its active list (D_8009F744/4C/54), returns it to the free pool, unlinks its bank
    /// list (func_80046804) and clears its owner channel's handle (+0x28).</summary>
    private void ReleaseVoiceLocked(Voice voice)
    {
        if (!_voices.Remove(voice)) return;
        if (voice.VoiceClass is not (0 or 2))
            _priorityList.Remove(voice);
        if (voice.BankIndex != AnyBankSlot && _bankLists.TryGetValue(voice.BankIndex, out var bankList))
            bankList.Remove(voice);
        if (voice.PositionalChannelIndex is int channelIndex &&
            (uint)channelIndex < MaxPositionalChannels &&
            ReferenceEquals(_positionalChannels[channelIndex].Voice, voice))
        {
            _positionalChannels[channelIndex].Voice = null;
        }
    }

    /// <summary>The head of D_8009F744: the earliest lowest-priority voice whose class is neither
    /// 0 nor 2, ordered at insertion by gLinkActiveSoundVoice (func_80046870).</summary>
    private Voice? PriorityListHeadLocked() => _priorityList.Count > 0 ? _priorityList[0] : null;

    /// <summary>The head of D_800A7938[bank]->head, ordered by
    /// gInsertSoundBankVoiceByPriority (func_800469A0).</summary>
    private Voice? BankHeadLocked(int bank) =>
        _bankLists.TryGetValue(bank, out var list) && list.Count > 0 ? list[0] : null;

    /// <summary>The bank record's voice count +0x12, incremented by func_800469A0 and decremented by
    /// func_80046804.</summary>
    private int BankVoiceCountLocked(int bank) =>
        _bankLists.TryGetValue(bank, out var list) ? list.Count : 0;

    private bool PlayOneShotEntry(SoundBankEntry? entry, int volume, int pan)
    {
        if (entry == null || entry.Samples.Count == 0) return false;
        lock (_gate)
            return PlayOneShotEntryLocked(entry, volume, pan, positionalChannelIndex: null) is not null;
    }

    private Voice? PlayOneShotEntryLocked(SoundBankEntry entry, int volume, int pan, int? positionalChannelIndex)
    {
        // gPlaySpatialSoundBankSlot allocates first (func_80046F9C.c:82) and only then starts the
        // bank sample through func_8004772C, so a rejected allocation does not advance the cursor.
        // The class is 1 for the one-shot callers (gPlayNonpositionalSoundEffect.c:46) and 0 for a
        // tracked channel (gUpdateSoundVoiceAssignments.c:321).
        byte voiceClass = positionalChannelIndex is null ? OneShotVoiceClass : LoopVoiceClass;
        var voice = AllocPriorityVoiceLocked(volume, entry.Flags4, entry.Flags5, voiceClass,
            entry.BankIndex, positionalChannelIndex);
        if (voice is null) return null;
        var sample = SelectNextSampleLocked(entry);
        voice.Sample = sample;
        voice.Position = 0.0;
        voice.Step = sample.SampleRateHz / OutputSampleRate;
        (voice.LeftGain, voice.RightGain) = ComputeGains(volume, pan, sample);
        return voice;
    }

    /// <summary>Plays a retained front-end sample after the scene audio stream has started, at
    /// this mixer's D_8009F330 word.</summary>
    public bool PlayTransferredHigh(byte highId, SoundMixer source)
    {
        ArgumentNullException.ThrowIfNull(source);
        int level = MusicVolume;
        bool started = PlayOneShotEntry(source._bank.LookupHigh(highId), level, 0x40);
        RecordPlay(new SoundPlay(SoundPlayKind.High, highId, level, 0x40, 0, 0, started));
        return started;
    }

    /// <summary>
    /// Refreshes or starts a player continuous weapon sound voice from D_800A1830
    /// (gRefreshPlayerWeaponSound, 80046CF0.c:67-117) through gPlaySpatialSoundBankSlot(0, 0, ...)
    /// at the D_8009F330 word. Up to 3 concurrent slots per player.
    /// </summary>
    /// <param name="volume">Voice volume; null reads <see cref="MusicVolume"/> (D_8009F330).</param>
    public bool RefreshWeaponLoop(byte stateId, int? volume = null, int pan = 0x40)
    {
        int level = volume ?? MusicVolume;
        var entry = _bank.LookupWeaponState(stateId);
        if (entry == null || entry.Samples.Count == 0) return false;
        lock (_gate)
        {
            int activeLoops = 0;
            for (int i = 0; i < _voices.Count; i++)
            {
                var v = _voices[i];
                if (!v.IsPlayerWeaponLoop) continue;
                activeLoops++;
                if (v.BankIndex == entry.BankIndex)
                {
                    var (lg, rg) = ComputeGains(level, pan, v.Sample!);
                    v.LeftGain = lg;
                    v.RightGain = rg;
                    v.TicksRemaining = WeaponLoopRefreshTicks;
                    v.GraceTick = 1;
                    return true;
                }
            }
            if (activeLoops >= MaxPlayerWeaponSlots)
                return false;

            // gRefreshPlayerWeaponSound hands state to gPlaySpatialSoundBankSlot(0, 0, s2, object, 0)
            // (gRefreshPlayerWeaponSound.c:110), so the loop is class 0 with no owner channel.
            var voice = AllocPriorityVoiceLocked(level, entry.Flags4, entry.Flags5, LoopVoiceClass,
                entry.BankIndex, ownerChannel: null);
            if (voice is null) return false;
            var sample = SelectNextSampleLocked(entry);
            voice.Sample = sample;
            voice.Position = 0.0;
            voice.Step = sample.SampleRateHz / OutputSampleRate;
            (voice.LeftGain, voice.RightGain) = ComputeGains(level, pan, sample);
            voice.TicksRemaining = WeaponLoopRefreshTicks;
            voice.GraceTick = 1;
            voice.IsPlayerWeaponLoop = true;
            return true;
        }
    }

    /// <summary>
    /// Switches the untimed voice of an entity stream (func_800471C4). The same track can update
    /// its gain without restarting; 0xFF stops only this stream. func_80046E88 takes the (0, 0)
    /// mix, so the voice volume is the D_8009F330 word.
    /// </summary>
    /// <param name="volume">Voice volume; null reads <see cref="MusicVolume"/> (D_8009F330).</param>
    public void SetEntityLoop(int stream, byte track, int? volume = null, int pan = 0x40)
    {
        int level = volume ?? MusicVolume;
        lock (_gate)
        {
            int index = _voices.FindIndex(v => v.EntityLoopStream == stream);
            if (index >= 0)
            {
                var current = _voices[index];
                if (current.EntityLoopTrack == track)
                {
                    (current.LeftGain, current.RightGain) = ComputeGains(level, pan, current.Sample!);
                    return;
                }
                ReleaseVoiceLocked(current);
            }
            if (track == 0xFF) return;

            // func_80046E88 resolves entity tracks in D_800A1830, not the effects table.
            var entry = _bank.LookupWeaponState(track);
            if (entry is null || entry.Samples.Count == 0) return;
            // gPlaySoundIdOnVoice hands gAllocPrioritySoundVoice a $16 result of 0
            // (gPlaySoundIdOnVoice.c:71), so an entity loop is class 0 with no owner channel.
            var voice = AllocPriorityVoiceLocked(level, entry.Flags4, entry.Flags5, LoopVoiceClass,
                entry.BankIndex, ownerChannel: null);
            if (voice is null) return;
            var sample = SelectNextSampleLocked(entry);
            if (!sample.Loops)
            {
                // The starter rejects the record and the caller frees the handle again
                // (gPlaySoundIdOnVoice.c:75-82).
                ReleaseVoiceLocked(voice);
                return;
            }
            voice.Sample = sample;
            voice.Step = sample.SampleRateHz / OutputSampleRate;
            (voice.LeftGain, voice.RightGain) = ComputeGains(level, pan, sample);
            voice.EntityLoopStream = stream;
            voice.EntityLoopTrack = track;
        }
    }

    /// <summary>
    /// Advances voice refresh timers and decays D_8009F744 one-shot priorities by one audio update
    /// of <paramref name="deltaTicks"/> matching func_800462D0 (gUpdateSoundVoiceAssignments.c:134-225):
    /// clamps delta to 0..0x12C, expires player weapon-loop slots after grace + 30 ticks via
    /// gReleaseSoundVoice, and subtracts delta from every positive D_8009F744 priority.
    /// </summary>
    public void StepTicks(int deltaTicks = 1)
    {
        lock (_gate)
        {
            StepVoiceTimersAndDecayLocked(deltaTicks);
        }
    }

    /// <summary>
    /// Full per-frame update of func_800462D0 (<c>gUpdateSoundVoiceAssignments</c>,
    /// <c>gUpdateSoundVoiceAssignments.c:130-352</c>): runs <see cref="StepTicks"/> and, when
    /// <see cref="StreamAudioFlag"/> is set and positional channels are allocated, recomputes their
    /// priorities against the live listener, re-sorts descending, keeps at most
    /// <see cref="MaxActivePositionalChannels"/> (8) audible channels active with class-0 voices,
    /// and releases excess or zero-priority channel voices via gReleaseSoundVoice.
    /// </summary>
    /// <remarks>
    /// Every channel is measured by gComputeSpatialSoundAttenuation (func_800458E8), whose case 2
    /// reads both D_800A1920 listener records, and panned by gComputeSpatialSoundPan
    /// (func_800460D4), which rotates each listener's own delta by that listener's view yaw. A split
    /// frame therefore passes the second listener's X/Z and yaw, exactly like
    /// <see cref="PlayPositionalEffect(byte, int, int, int, int, int, int, int, int, int?)"/>.
    /// </remarks>
    public void UpdateVoiceAssignments(int deltaTicks, int listenerX, int listenerZ, int listenerAngle,
        int? masterVolume = null, int? secondListenerX = null, int? secondListenerZ = null,
        int? secondListenerAngle = null)
    {
        int bound = masterVolume ?? MusicVolume;
        // The C switch reaches case 2 only for a two-listener frame (D_8009F734 == 2), and the pan
        // branch (gComputeSpatialSoundPan.c:44-48) then needs the second record's yaw as well.
        bool splitListeners = SoundSpatialMode == 2
            && secondListenerX is not null && secondListenerZ is not null
            && secondListenerAngle is not null;
        int secondX = secondListenerX ?? 0;
        int secondZ = secondListenerZ ?? 0;
        int secondAngle = secondListenerAngle ?? 0;
        lock (_gate)
        {
            if (!SoundProcessingEnabled) return;
            StepVoiceTimersAndDecayLocked(deltaTicks);
            if (_channelQueue.Count == 0 || !StreamAudioFlag) return;

            // gUpdateSoundVoiceAssignments.c:236-278: walk tail-to-head, recompute priority, rebuild queue.
            var snapshot = new List<int>(_channelQueue.Count);
            for (int i = _channelQueue.Count - 1; i >= 0; i--)
            {
                int chIdx = _channelQueue[i];
                ref var ch = ref _positionalChannels[chIdx];
                if (ch.OwnerKey == -1) continue;
                snapshot.Add(chIdx);
                var mix = splitListeners
                    ? SpatialSound.ComputeAttenuation(ch.X, ch.Z, listenerX, listenerZ, secondX, secondZ, bound)
                    : SpatialSound.ComputeAttenuation(ch.X, ch.Z, listenerX, listenerZ, bound);
                if (mix.Audible && mix.Volume > 0)
                {
                    ch.AttenuatedVolume = mix.Volume;
                    ch.Priority = mix.Volume + (ch.PriorityShift << 4);
                }
                else
                {
                    ch.AttenuatedVolume = 0;
                    ch.Priority = 0;
                }
            }

            _channelQueue.Clear();
            for (int i = 0; i < snapshot.Count; i++)
                QueueChannelByPriorityLocked(snapshot[i]);

            // gUpdateSoundVoiceAssignments.c:287-351: keep at most 8 nonzero-priority channels voiced.
            int active = 0;
            for (int i = 0; i < _channelQueue.Count; i++)
            {
                int chIdx = _channelQueue[i];
                ref var ch = ref _positionalChannels[chIdx];
                if (active >= MaxActivePositionalChannels || ch.Priority == 0)
                {
                    if (ch.Voice is { } release)
                        ReleaseVoiceLocked(release);
                    continue;
                }

                var mix = splitListeners
                    ? SpatialSound.ComputeAttenuation(ch.X, ch.Z, listenerX, listenerZ, secondX, secondZ, bound)
                    : SpatialSound.ComputeAttenuation(ch.X, ch.Z, listenerX, listenerZ, bound);
                // gUpdateSoundVoiceAssignments.c:300,328: gComputeSpatialSoundPan(&channel->unk14)
                // fills the pan from the mix deltas when the stereo pan flag cleared the mix flag.
                mix = SpatialSound.ComputePan(mix, listenerAngle,
                    splitListeners ? secondAngle : (int?)null, splitListeners ? 2 : 1);
                int pan = mix.Pan;

                if (ch.Voice is { } existing)
                {
                    (existing.LeftGain, existing.RightGain) = ComputeGains(ch.AttenuatedVolume, pan, existing.Sample!);
                    active++;
                    if (existing.Priority != ch.Priority)
                    {
                        existing.Priority = ch.Priority;
                        ReinsertBankVoiceLocked(existing);
                    }
                }
                else if (_bank.LookupWeaponState(ch.EffectId) is { Samples.Count: > 0 } entry)
                {
                    var voice = PlayOneShotEntryLocked(entry, ch.AttenuatedVolume, pan, chIdx);
                    if (voice is not null)
                    {
                        ch.Voice = voice;
                        active++;
                    }
                }
            }
        }
    }

    private void StepVoiceTimersAndDecayLocked(int deltaTicks)
    {
        if (!SoundProcessingEnabled) return;                        // gUpdateSoundVoiceAssignments.c:134-136
        int delta = deltaTicks < 0                                  // :160-173: clamp [0, 0x12C]
            ? 0
            : (deltaTicks < 0x12D ? deltaTicks : MaxVoiceUpdateDeltaTicks);

        // :180-211: D_800A10E0[0..5] weapon-loop grace and 30-tick expiry -> gReleaseSoundVoice.
        for (int i = _voices.Count - 1; i >= 0; i--)
        {
            var v = _voices[i];
            if (v.TicksRemaining > 0)
            {
                if (v.GraceTick > 0)
                {
                    v.GraceTick--;
                }
                else
                {
                    v.TicksRemaining -= delta;
                    if (v.TicksRemaining <= 0)
                        ReleaseVoiceLocked(v);
                }
            }
        }

        // :216-225 (asm 800463FC-8004642C): D_8009F744 priority decay without re-linking.
        if (delta > 0)
        {
            for (int i = 0; i < _priorityList.Count; i++)
            {
                var v = _priorityList[i];
                if (v.Priority > 0)
                    v.Priority -= delta;
            }
        }
    }

    /// <summary>gSoundHaltAllVoices (func_80047554, gSoundHaltAllVoices.c:62-105): clears
    /// <see cref="StreamAudioFlag"/>, releases all active voices and clears positional channels.</summary>
    public void StopAll()
    {
        lock (_gate)
        {
            StreamAudioFlag = false;
            _voices.Clear();
            _priorityList.Clear();
            _bankLists.Clear();
            _channelQueue.Clear();
            for (int i = 0; i < _positionalChannels.Length; i++)
            {
                _positionalChannels[i].OwnerKey = -1;
                _positionalChannels[i].Priority = 0;
                _positionalChannels[i].AttenuatedVolume = 0;
                _positionalChannels[i].Voice = null;
            }
        }
    }

    /// <summary>
    /// Clears <paramref name="stereoOutput"/> and mixes active voices into it (interleaved stereo S16).
    /// </summary>
    public void MixInto(Span<short> stereoOutput)
    {
        if ((stereoOutput.Length & 1) != 0)
            throw new ArgumentException("Stereo output buffer length must be even.", nameof(stereoOutput));
        stereoOutput.Clear();
        MixAdditive(stereoOutput);
    }

    /// <summary>
    /// Mixes active voices additively into existing stereo S16 PCM (e.g. menu SFX over menu music).
    /// </summary>
    public void MixAdditive(Span<short> stereoOutput)
    {
        if ((stereoOutput.Length & 1) != 0)
            throw new ArgumentException("Stereo output buffer length must be even.", nameof(stereoOutput));
        int frames = stereoOutput.Length / 2;
        if (frames == 0) return;

        lock (_gate)
        {
            if (_voices.Count == 0) return;

            for (int f = 0; f < frames; f++)
            {
                float left = stereoOutput[f * 2];
                float right = stereoOutput[f * 2 + 1];
                for (int vi = _voices.Count - 1; vi >= 0; vi--)
                {
                    var v = _voices[vi];
                    // A voice allocated without a bank sample never keyed on in retail
                    // (func_8004772C starts the sample after the allocation), so it is silent.
                    if (v.Sample is not { } sample) continue;
                    var pcm = sample.Pcm;
                    // Retail has no voice-end release: nothing reads SPU ENDX (0x19C) and the only
                    // jal func_80046698 sites are func_800457B8, func_800462D0 x2, func_80046A34,
                    // func_80046B04, func_80046E88, func_80046F9C and func_80047554 x2
                    // (asm/us/main.s), so a finished voice keeps its pool slot, silent, until a
                    // decayed-priority steal (gAllocPrioritySoundVoice.c:70-86).
                    int idx0 = (int)v.Position;
                    if (idx0 >= pcm.Length)
                    {
                        v.Position = pcm.Length;
                        continue;
                    }

                    double frac = v.Position - idx0;
                    short s0 = pcm[idx0];
                    short s1;
                    if (idx0 + 1 < pcm.Length)
                        s1 = pcm[idx0 + 1];
                    else if (sample.Loops && sample.LoopStartSample is int ls && ls < pcm.Length)
                        s1 = pcm[ls];
                    else
                        s1 = 0;

                    float sampleVal = (float)(s0 + (s1 - s0) * frac);
                    left += sampleVal * v.LeftGain;
                    right += sampleVal * v.RightGain;

                    v.Position += v.Step;
                    if (v.Position >= pcm.Length)
                    {
                        if (sample.Loops && sample.LoopStartSample is int loopStart && loopStart < pcm.Length)
                        {
                            int loopLen = pcm.Length - loopStart;
                            v.Position = loopStart + ((v.Position - pcm.Length) % loopLen);
                        }
                        else
                        {
                            // The sample played out: the voice stays allocated and silent.
                            v.Position = pcm.Length;
                        }
                    }
                }

                stereoOutput[f * 2] = (short)Math.Clamp((int)MathF.Round(left), short.MinValue, short.MaxValue);
                stereoOutput[f * 2 + 1] = (short)Math.Clamp((int)MathF.Round(right), short.MinValue, short.MaxValue);
            }
        }
    }

    private DecodedSoundSample SelectNextSampleLocked(SoundBankEntry entry)
    {
        // Rotating cursor matching gPlayNextBankSample (8004772C.c:57-62).
        int cursor = (_bankCursors.TryGetValue(entry.BankIndex, out int prev) ? prev : 0) + 1;
        if (cursor >= entry.Samples.Count) cursor = 0;
        _bankCursors[entry.BankIndex] = cursor;
        return entry.Samples[cursor];
    }

    private static (float Left, float Right) ComputeGains(int volume, int pan, DecodedSoundSample sample)
    {
        // Channel balance and sample gains follow 800223B0.c:40-48; 0.7 leaves mixing headroom.
        int level = Math.Clamp(volume, 0, 127);
        int product = (Math.Clamp(pan, 0, 127) - 64) * level;
        int offset = product >> 6;
        int left = (level - (offset & (-offset >> 31))) * sample.LeftVolume >> 7;
        int right = (level + (offset & (product >> 31))) * sample.RightVolume >> 7;
        return (left / 127f * 0.7f, right / 127f * 0.7f);
    }
}
