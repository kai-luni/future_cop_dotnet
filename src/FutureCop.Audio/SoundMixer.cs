namespace FutureCop.Assets;

/// <summary>
/// Real-time stereo PCM software mixer for retail PS1 sound effects.
/// Models the PS1 voice lifecycle from gPlayNonpositionalSoundEffect (80046C84.c),
/// gRefreshPlayerWeaponSound (80046CF0.c), gPlayNextBankSample (8004772C.c),
/// and the 30-tick voice refresh timeout with 1-tick grace in func_800462D0 (800462D0.c:180-211).
/// The mixer starts in the retail sound state of gInitSoundState (80044F8C.c): the three volume
/// words at 0x40, so every voice is bounded by the D_8009F330 word rather than the 0x7F maximum.
/// </summary>
public sealed class SoundMixer
{
    public const int DefaultOutputSampleRate = 22050;
    public const int WeaponLoopRefreshTicks = 30;
    public const int MaxPlayerWeaponSlots = 3;
    public const int MaxVoices = 16;
    /// <summary>Maximum active positional channels in D_800A1160: D_8009F720 &lt; 0x1E
    /// (<c>gAllocPositionalSoundChannel.c:60</c>).</summary>
    public const int MaxPositionalChannels = 0x1E;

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

    private sealed class Voice
    {
        public Voice(DecodedSoundSample sample) => Sample = sample;
        public DecodedSoundSample Sample;
        public byte BankIndex;
        public double Position;
        public double Step;
        public float LeftGain;
        public float RightGain;
        public int TicksRemaining; // >0 for timed weapon loops, -1 for untimed voices
        public int GraceTick;      // unk4 = 1 in 80046CF0.c:87,108; decremented first in 800462D0.c:192-193
        public bool IsPlayerWeaponLoop;
        public int? EntityLoopStream;
        public byte EntityLoopTrack;
        public int? PositionalChannelIndex;
        public bool IsOneShot => !IsPlayerWeaponLoop && EntityLoopStream is null && PositionalChannelIndex is null;
    }

    private struct PositionalChannelState
    {
        public int OwnerKey;
        public byte EffectId;
        public int X;
        public int Z;
        public int Priority;
    }

    private readonly object _gate = new();
    private readonly SoundBank _bank;
    private readonly List<Voice> _voices = new(MaxVoices);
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
                X = sourceX,
                Z = sourceZ,
                Priority = 0,
            };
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
                _positionalChannels[idx].Priority = mix.Volume;
            started = PlayOneShotEntryLocked(entry, mix.Volume, pan, positionalChannelIndex);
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
            ch.Priority = 0;
            RemovePositionalVoiceLocked(channelIndex);
            return;
        }

        ch.Priority = mix.Volume;
        int pan = mix.PanFromListener
            ? SpatialSound.ComputePan(mix.Dx, mix.Dz, listenerAngle)
            : mix.Pan;
        int voiceIndex = _voices.FindIndex(v => v.PositionalChannelIndex == channelIndex);
        if (voiceIndex >= 0)
        {
            var voice = _voices[voiceIndex];
            (voice.LeftGain, voice.RightGain) = ComputeGains(mix.Volume, pan, voice.Sample);
        }
        else if (_bank.LookupWeaponState(ch.EffectId) is { Samples.Count: > 0 } entry)
        {
            PlayOneShotEntryLocked(entry, mix.Volume, pan, channelIndex);
        }
    }

    private void RemovePositionalVoiceLocked(int channelIndex)
    {
        for (int i = _voices.Count - 1; i >= 0; i--)
        {
            if (_voices[i].PositionalChannelIndex == channelIndex)
                _voices.RemoveAt(i);
        }
    }

    private bool PlayOneShotEntry(SoundBankEntry? entry, int volume, int pan)
    {
        if (entry == null || entry.Samples.Count == 0) return false;
        lock (_gate)
            return PlayOneShotEntryLocked(entry, volume, pan, positionalChannelIndex: null);
    }

    private bool PlayOneShotEntryLocked(SoundBankEntry entry, int volume, int pan, int? positionalChannelIndex)
    {
        var sample = SelectNextSampleLocked(entry);
        if (_voices.Count >= MaxVoices)
        {
            int evict = _voices.FindIndex(v => v.IsOneShot);
            if (evict >= 0) _voices.RemoveAt(evict);
            else return false;
        }
        var (lg, rg) = ComputeGains(volume, pan, sample);
        _voices.Add(new Voice(sample)
        {
            BankIndex = entry.BankIndex,
            Position = 0.0,
            Step = sample.SampleRateHz / OutputSampleRate,
            LeftGain = lg,
            RightGain = rg,
            TicksRemaining = -1,
            GraceTick = 0,
            IsPlayerWeaponLoop = false,
            PositionalChannelIndex = positionalChannelIndex,
        });
        return true;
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
                    var (lg, rg) = ComputeGains(level, pan, v.Sample);
                    v.LeftGain = lg;
                    v.RightGain = rg;
                    v.TicksRemaining = WeaponLoopRefreshTicks;
                    v.GraceTick = 1;
                    return true;
                }
            }
            if (activeLoops >= MaxPlayerWeaponSlots)
                return false;

            var sample = SelectNextSampleLocked(entry);
            if (_voices.Count >= MaxVoices)
            {
                int evict = _voices.FindIndex(v => v.IsOneShot);
                if (evict >= 0) _voices.RemoveAt(evict);
                else return false;
            }
            var (leftGain, rightGain) = ComputeGains(level, pan, sample);
            _voices.Add(new Voice(sample)
            {
                BankIndex = entry.BankIndex,
                Position = 0.0,
                Step = sample.SampleRateHz / OutputSampleRate,
                LeftGain = leftGain,
                RightGain = rightGain,
                TicksRemaining = WeaponLoopRefreshTicks,
                GraceTick = 1,
                IsPlayerWeaponLoop = true
            });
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
                    (current.LeftGain, current.RightGain) = ComputeGains(level, pan, current.Sample);
                    return;
                }
                _voices.RemoveAt(index);
            }
            if (track == 0xFF) return;

            // func_80046E88 resolves entity tracks in D_800A1830, not the effects table.
            var entry = _bank.LookupWeaponState(track);
            if (entry is null || entry.Samples.Count == 0) return;
            var sample = SelectNextSampleLocked(entry);
            if (!sample.Loops) return;

            if (_voices.Count >= MaxVoices)
            {
                int evict = _voices.FindIndex(v => v.IsOneShot);
                if (evict < 0) return;
                _voices.RemoveAt(evict);
            }
            var (leftGain, rightGain) = ComputeGains(level, pan, sample);
            _voices.Add(new Voice(sample)
            {
                BankIndex = entry.BankIndex,
                Step = sample.SampleRateHz / OutputSampleRate,
                LeftGain = leftGain,
                RightGain = rightGain,
                TicksRemaining = -1,
                EntityLoopStream = stream,
                EntityLoopTrack = track,
            });
        }
    }

    /// <summary>
    /// Advances voice refresh timers by one audio update of <paramref name="deltaTicks"/>
    /// matching func_800462D0 (800462D0.c:187-206): a freshly refreshed voice consumes its
    /// grace flag (unk4) first, then counts down status (0x1E = 30) by deltaTicks.
    /// </summary>
    public void StepTicks(int deltaTicks = 1)
    {
        if (deltaTicks <= 0) return;
        lock (_gate)
        {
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
                        v.TicksRemaining -= deltaTicks;
                        if (v.TicksRemaining <= 0)
                            _voices.RemoveAt(i);
                    }
                }
            }
        }
    }

    public void StopAll()
    {
        lock (_gate)
        {
            _voices.Clear();
            for (int i = 0; i < _positionalChannels.Length; i++)
            {
                _positionalChannels[i].OwnerKey = -1;
                _positionalChannels[i].Priority = 0;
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
                    var pcm = v.Sample.Pcm;
                    int idx0 = (int)v.Position;
                    if (idx0 >= pcm.Length)
                    {
                        _voices.RemoveAt(vi);
                        continue;
                    }

                    double frac = v.Position - idx0;
                    short s0 = pcm[idx0];
                    short s1;
                    if (idx0 + 1 < pcm.Length)
                        s1 = pcm[idx0 + 1];
                    else if (v.Sample.Loops && v.Sample.LoopStartSample is int ls && ls < pcm.Length)
                        s1 = pcm[ls];
                    else
                        s1 = 0;

                    float sampleVal = (float)(s0 + (s1 - s0) * frac);
                    left += sampleVal * v.LeftGain;
                    right += sampleVal * v.RightGain;

                    v.Position += v.Step;
                    if (v.Position >= pcm.Length)
                    {
                        if (v.Sample.Loops && v.Sample.LoopStartSample is int loopStart && loopStart < pcm.Length)
                        {
                            int loopLen = pcm.Length - loopStart;
                            v.Position = loopStart + ((v.Position - pcm.Length) % loopLen);
                        }
                        else
                        {
                            _voices.RemoveAt(vi);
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
