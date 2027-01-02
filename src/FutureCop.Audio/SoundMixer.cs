namespace FutureCop.Assets;

/// <summary>
/// Real-time stereo PCM software mixer for retail PS1 sound effects.
/// Models the PS1 voice lifecycle from gPlayNonpositionalSoundEffect (80046C84.c),
/// gRefreshPlayerWeaponSound (80046CF0.c), gPlayNextBankSample (8004772C.c),
/// and the 30-tick voice refresh timeout with 1-tick grace in func_800462D0 (800462D0.c:180-211).
/// Voices come from the 24-voice pool of gAllocPrioritySoundVoice (func_80046B04): a request takes
/// a free voice while its bank is below the bank record's cap and otherwise steals the weakest
/// voice, which is the global priority list head (slot 0xFF) or the bank head. gInitSoundPools
/// reserves two of the 24 at init as the D_800A1810 stream handles (class 2, bank 0xFF, priority
/// 0x11F), which no steal path and no halt can take, so 22 voices serve every other request.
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
    /// <summary>Retail movie left SPU voice mask (<c>1 &lt;&lt; 22</c>, voice 22; <c>gPlayVideoFile.c:231</c>).</summary>
    public const uint MovieLeftVoiceMask = 0x400000u;
    /// <summary>Retail movie right SPU voice mask (<c>1 &lt;&lt; 23</c>, voice 23; <c>gPlayVideoFile.c:231</c>).</summary>
    public const uint MovieRightVoiceMask = 0x800000u;
    /// <summary>Retail mode-4 movie SPU pitch (<c>gMovieDestStrideB = 0x800</c> = 22050 Hz;
    /// <c>gOpenVideoLayer.c:101</c>, <c>gPlayVideoFile.c:231</c>, <c>gMovieAudioSetVoiceAttrs.c:88</c>).</summary>
    public const int MovieMode4Pitch = 0x800;
    /// <summary>Retail per-channel movie ADPCM ring capacity (<c>0x3C00</c> bytes;
    /// <c>gMovieAudioChunkPush.c:71,80</c>, <c>gMovieAudioChunkPushSplit.c:54,57</c>).</summary>
    public const int MovieRingCapacityBytes = 0x3C00;
    /// <summary>Retail SPU DMA transfer block size per movie channel (<c>0x300</c> bytes = 48 ADPCM frames = 1344 samples;
    /// <c>gMovieAudioStart.c:58-72</c>, <c>gServiceMovieAudioIrq.c:81-97</c>, <c>gStepMovieAudioSecondChannelTransfer.c:43</c>).</summary>
    public const int MovieTransferBlockBytes = 0x300;
    /// <summary>Retail SPU common volume set by <c>gMovieAudioSetVoiceAttrs.c:81-82</c>.</summary>
    public const int MovieSpuCommonVolume = 0x3FFF;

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
        /// <summary>Volume byte +0x04: the request arg0 at allocation (gAllocPrioritySoundVoice.c:92),
        /// then the effective volume the last gSetSoundVoiceMixParameters adopted - the requested
        /// base halved while D_8009F738 is set (gSetSoundVoiceMixParameters.c:38-42).</summary>
        public int Volume;
        /// <summary>Saved base volume byte +0x05 (the baseVolume of gSetSoundVoiceMixParameters.c:38):
        /// the volume the last mix request asked for, before the D_8009F738 half-volume shift.
        /// gAllocPrioritySoundVoice sets it to -1 (voice->unk5 = -1), which is also the skip value
        /// of gUpdateSoundVoiceListMix (gUpdateSoundVoiceListMix.c:38).</summary>
        public int BaseVolume = -1;
        /// <summary>Mix pan byte +0x06 (the pan of gSetSoundVoiceMixParameters.c:43): the pan the last
        /// mix adopted, which gUpdateSoundVoiceListMix forwards back on a list refresh
        /// (gUpdateSoundVoiceListMix.c:39).</summary>
        public int MixPan;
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
        /// <summary>Whether the retained D_800A1810 handle is keyed on. A start re-submits the bank
        /// sample on the handle (gPlayNextBankSample.c:57-68) and sets this; a 0xFF stop queues the
        /// channel key-off through func_800243F8 (gQueueVoiceChannelRelease.c:29-30) and clears it,
        /// retaining the handle voice exactly like the C (gApplyAnimationSoundEvent.c:79,
        /// gSetEntityLoopingSound.c:52-56).</summary>
        public bool EntityLoopPlaying;
        /// <summary>The owner channel word +0x18 that gReleaseSoundVoice clears
        /// (gReleaseSoundVoice.c:121-122): non-null marks a voice of a tracked channel, which is the
        /// one state that makes a class-0 bank head stealable (gAllocPrioritySoundVoice.c:81).</summary>
        public int? PositionalChannelIndex;
    }

    /// <summary>One active voice as gAllocPrioritySoundVoice (func_80046B04) left it, with the mix
    /// bytes gSetSoundVoiceMixParameters (func_800477D8) maintains and the gains MixAdditive consumes.</summary>
    /// <param name="BankIndex">Bank slot word +0x00 (0xFF: no bank).</param>
    /// <param name="Volume">Volume byte +0x04: arg0 of the request at allocation, then the effective
    /// volume the last mix adopted (the requested base halved while D_8009F738 is set).</param>
    /// <param name="Class">Voice class byte +0x0C (arg2 of the request).</param>
    /// <param name="Priority">Priority word +0x08 (the C's <c>time</c>).</param>
    /// <param name="Generation">Generation word +0x10 (D_8009F33C sequence).</param>
    /// <param name="OwnerChannel">The owner word +0x18: a tracked positional channel, or null.</param>
    /// <param name="BaseVolume">Saved base byte +0x05: the volume the last mix requested before the
    /// D_8009F738 shift; -1 until the first mix (gAllocPrioritySoundVoice.c voice->unk5 = -1).</param>
    /// <param name="LeftGain">Left gain MixAdditive consumes for this voice.</param>
    /// <param name="RightGain">Right gain MixAdditive consumes for this voice.</param>
    public readonly record struct ActiveVoice(
        byte BankIndex, int Volume, int Class, int Priority, int Generation, int? OwnerChannel,
        int BaseVolume, float LeftGain, float RightGain);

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
                        v.Generation, v.PositionalChannelIndex, v.BaseVolume, v.LeftGain, v.RightGain);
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
    // gInitSoundChannelList / gReleaseSoundChannel: free channels form a LIFO list.
    private readonly Stack<int> _freeChannels = new(MaxPositionalChannels);

    /// <summary>D_8009F33C gNextSoundVoiceGeneration: every allocation stores this word in the
    /// voice's +0x10 field and advances it, wrapping 0 to 1 (gAllocPrioritySoundVoice.c:100-104).
    /// Retail only initialises it in the data segment and never rewrites it, so the setter exists
    /// to reach the wrap; the advance itself lives in the allocator.</summary>
    public int NextVoiceGeneration { get; set; } = 1;
    private readonly Dictionary<byte, int> _bankCursors = new();
    private readonly PositionalChannelState[] _positionalChannels = CreatePositionalChannels();
    private MovieStreamState? _movie;
    private int _totalMovieChunksReceived;

    /// <summary>Snapshot of the mixer's dedicated movie SPU voice pair (voices 22 and 23,
    /// <c>0x400000</c> / <c>0x800000</c>, <c>gPlayVideoFile.c:231</c>, <c>gMovieAudioSetVoiceAttrs.c:80-98</c>).</summary>
    public readonly record struct MovieVoiceStatus(
        uint LeftVoiceMask,
        uint RightVoiceMask,
        int Pitch,
        int AudioMode,
        int ChannelVolume,
        bool KeyedOn,
        bool ClockEnabled,
        int ChunksReceived,
        int OrdinaryChunksReceived,
        int SplitChunksReceived,
        int RingBufferedBytes,
        long MixedOutputFrames,
        uint AudioClock);

    private sealed class MovieStreamState
    {
        public uint LeftVoiceMask = MovieLeftVoiceMask;
        public uint RightVoiceMask = MovieRightVoiceMask;
        public int Pitch = MovieMode4Pitch;
        public int AudioMode;
        public int ChannelVolume;
        public bool KeyedOn;
        public bool ClockEnabled;
        public bool Stopped;
        public int ChunksReceived;
        public int OrdinaryChunksReceived;
        public int SplitChunksReceived;
        public long MixedOutputFrames;
        public double ConsumedSourceSamples;
        public readonly byte[] LeftRing = new byte[MovieRingCapacityBytes];
        public readonly byte[] RightRing = new byte[MovieRingCapacityBytes];
        public readonly byte[] ScratchLeft = new byte[MovieTransferBlockBytes];
        public readonly byte[] ScratchRight = new byte[MovieTransferBlockBytes];
        public long RingWriteBytes;
        public long RingReadBytes;
        public PsAdpcmState LeftAdpcm = new();
        public PsAdpcmState RightAdpcm = new();
        public short[] DecodedLeft = Array.Empty<short>();
        public short[] DecodedRight = Array.Empty<short>();
        public double DecodedPosition;
        public int DecodedLength;
    }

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

    /// <summary>func_80045238 gSetVagmVolumeSetting (gSetVagmVolumeSetting.c:42-54): clamps to
    /// 0..0x7F, stores D_8009F334 and forwards the stored value to func_80024730, which refreshes
    /// both VAGM channel mixes on this mixer while the stream command state is nonzero.</summary>
    public void SetVagmVolumeSetting(int volume)
    {
        lock (_gate)
        {
            VagmVolumeSetting = ClampVolume(volume);
            SetVagmAudioStreamVolume(VagmVolumeSetting);              // :53 func_80024730
        }
    }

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

    /// <summary>func_800453B8 gInitSoundPools: re-links all 24 pool voices into the free list and
    /// clears every active list head (gInitSoundPools.c:74-95, asm 800453DC-80045454), then reserves
    /// the two D_800A1810 stream handles with gAllocReservedStreamVoice (gInitSoundPools.c:97-101,
    /// asm 8004545C-80045474; gAllocReservedStreamVoice.c:25-27, asm 80046AE0-80046AF0 =
    /// gAllocPrioritySoundVoice(0x7F, 0xA, 2, 0xFF)). Each reserved voice keeps bank 0xFF and class 2,
    /// so it sits on the class-2 list D_8009F754 only - neither the priority-list nor the bank-head
    /// steal path of gAllocPrioritySoundVoice.c:70-86 can take it, and gSoundHaltAllVoices walks only
    /// D_8009F744/D_8009F74C - leaving 22 of the 24 voices for every other request. The bank sample
    /// cursors live in the loaded bank records and are not touched. Unlike gSoundHaltAllVoices
    /// (gSoundHaltAllVoices.c:68-70) the init calls no tracked stop - func_80023E84 appears only
    /// there - so a re-init never raises <see cref="TrackedVoiceStopped"/> and leaves the tracked
    /// handle untouched, and it clears gVolumeLimitSelector unconditionally (gInitSoundPools.c:103)
    /// rather than under the flag18 condition of gStopTrackedSoundVoice.c:62-64.</summary>
    private void InitSoundPools()
    {
        lock (_gate)
        {
            // gInitSoundPools.c:72-104: the re-link drops every active voice and clears the list
            // heads (:74-87); the channel-list reset (gInitSoundChannelList, :89) returns the
            // positional channels to their boot state. No StopAll delegation: that is
            // gSoundHaltAllVoices, whose func_80023E84 call (gSoundHaltAllVoices.c:70) would stop
            // the tracked voice and raise TrackedVoiceStopped.
            _voices.Clear();
            _priorityList.Clear();
            _bankLists.Clear();
            _channelQueue.Clear();
            _freeChannels.Clear();
            for (int i = _positionalChannels.Length - 1; i >= 0; i--)
                _freeChannels.Push(i);
            for (int i = 0; i < _positionalChannels.Length; i++)
            {
                _positionalChannels[i].OwnerKey = -1;
                _positionalChannels[i].Priority = 0;
                _positionalChannels[i].AttenuatedVolume = 0;
                _positionalChannels[i].Voice = null;
            }
            HalfVolumeLimit = false;                     // :103 gVolumeLimitSelector = 0
            // The re-linked pool drops the previous handle pair, re-reserved here; each re-init
            // consumes two generation words like the retail boot (gInitSoundPools.c:97-101).
            for (int stream = 0; stream < 2; stream++)
            {
                var voice = AllocPriorityVoiceLocked(0x7F, 0xA, 0, 2, AnyBankSlot, ownerChannel: null)!;
                voice.EntityLoopStream = stream;
            }
        }
    }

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

    public SoundMixer(int outputSampleRate = DefaultOutputSampleRate)
        : this(SoundBank.FromMisBytes(Array.Empty<byte>()), outputSampleRate)
    {
    }

    public SoundMixer(SoundBank bank, int outputSampleRate = DefaultOutputSampleRate)
    {
        ArgumentNullException.ThrowIfNull(bank);
        if (outputSampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(outputSampleRate));
        _bank = bank;
        OutputSampleRate = outputSampleRate;
        CvkServices = new CvkBankServices(this) { RestartVagmStreamOnTimeout = RestartVagmStreamOnTimeout };
        InitSoundState();
        // gLoadQueuedAssets.c:203-206: every Cshd/Cvkh/Cvkb node of the archive goes to
        // gRegisterCvkChunk. No SPU transfer is ported, so the upload adapter is unbound and each
        // pair ends in the failed-upload arm of gRegisterSoundBank.c:59; playback keeps using the
        // statically decoded tables of the bank.
        foreach (var node in bank.CvkChunks)
            CvkServices.RegisterCvkChunk(node);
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
    /// The one-shot cues of func_80047088 (:73 track | 0x38, :78 stream->track + 0x32, :90 0x3D) played
    /// through gPlayNonpositionalSoundEffect(id, object) with the emitting entity as owner, including the
    /// caller-side trim that :74-76 and :91-93 apply to the returned voice (asm 80047104-80047114,
    /// 80047198-800471A4): voice[2] -= 0x64 lowers the voice's +0x08 priority word in place, without
    /// relinking its lists, exactly like the C. :78 passes no trim.
    /// </summary>
    /// <param name="effectId">Sound effect id, resolved against the SE table D_800A1880 with
    /// limit 0x45 (ids &gt;= 0x46 route to D_800A18D0).</param>
    /// <param name="ownerMode">The owner entity's signed data +0xC1 byte
    /// (<c>PlayerUnit.SlotC1</c> of the emitting player).</param>
    /// <param name="trim">True for the :73/:90 cues whose returned voice takes the 0x64 priority trim.</param>
    public bool PlayAnimationEffectForOwner(byte effectId, sbyte? ownerMode, bool trim)
    {
        var mix = SpatialSound.ComputeOrigin(MusicVolume, ownerMode, SoundSpatialMode, StereoSoundMode);
        var entry = _bank.LookupEffect(effectId);
        Voice? voice;
        lock (_gate)
        {
            voice = null;
            if (entry is not null && entry.Samples.Count != 0)
                voice = PlayOneShotEntryLocked(entry, mix.Volume, mix.Pan, positionalChannelIndex: null);
            if (voice is not null && trim)
                voice.Priority = unchecked(voice.Priority - 0x64);
        }
        RecordPlay(new SoundPlay(SoundPlayKind.Effect, effectId, mix.Volume, mix.Pan, 0, 0, voice is not null));
        return voice is not null;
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
            // gPlaySoundIdOnVoice.c:78 -> gPlayNextBankSample.c:63-64 submits the adopted mix.
            ApplyVoiceMixLocked(voice, level, 0x40);
            RecordPlay(new SoundPlay(SoundPlayKind.High, track, level, 0x40, 0, 0, true));
            return true;
        }
    }

    /// <summary>
    /// func_80047800 gUpdateSoundVoiceMix (gUpdateSoundVoiceMix.c:38-42) through func_800477D8: remixes
    /// a live voice and recomputes its gains without reallocating it, applying the D_8009F738
    /// base/effective split. The pan stays the voice's own +0x06 byte, because the C passes
    /// <c>voice-&gt;pan</c> back in; the priority word is untouched.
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
            ApplyVoiceMixLocked(voice, volume, voice.MixPan);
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

        int channelIndex;
        lock (_gate)
        {
            if (_freeChannels.Count == 0)
                return -1;
            channelIndex = _freeChannels.Pop();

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

    /// <summary>Reads the assigned channel's stored priority without remixing
    /// (<c>gIsSoundChannelActive</c>, <c>func_80045768</c>).</summary>
    public bool IsPositionalChannelActiveSnapshot(int channelIndex)
    {
        if ((uint)channelIndex >= MaxPositionalChannels) return false;
        lock (_gate)
        {
            var ch = _positionalChannels[channelIndex];
            return ch.OwnerKey != -1 && ch.Priority != 0;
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
            _freeChannels.Push(channelIndex);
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
            // The per-frame channel remix of gUpdateSoundVoiceAssignments.c:301-302
            // (gUpdateSoundVoiceMix with the current attenuated volume), with the D_8009F738 split.
            ApplyVoiceMixLocked(voice, mix.Volume, pan);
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
        voice.BaseVolume = -1;                              // voice->unk5 = -1: no saved base until the first mix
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
        // gPlaySpatialSoundBankSlot.c:85 -> gPlayNextBankSample.c:63-64 submits the adopted mix.
        ApplyVoiceMixLocked(voice, volume, pan);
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
                    // C's refresh path only resets the slot timers (gRefreshPlayerWeaponSound.c:87-95);
                    // the port re-submits the requested level, through the same func_800477D8 split.
                    ApplyVoiceMixLocked(v, level, pan);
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
            // gRefreshPlayerWeaponSound.c:110 -> gPlaySpatialSoundBankSlot -> gPlayNextBankSample.c:63-64.
            ApplyVoiceMixLocked(voice, level, pan);
            voice.TicksRemaining = WeaponLoopRefreshTicks;
            voice.GraceTick = 1;
            voice.IsPlayerWeaponLoop = true;
            return true;
        }
    }

    /// <summary>
    /// Keys a sample on or off the retained D_800A1810[stream] handle. Both retail loop starters -
    /// func_800471C4 gSetEntityLoopingSound and the func_80047088 :87 start - reach func_80046E88 with
    /// the stream's own handle, so no voice is allocated or released here (gPlaySoundIdOnVoice.c:66-73
    /// takes the handle != 0 path; asm 80047160-8004716C, 8004724C-80047258). 0xFF queues the channel
    /// key-off through func_800243F8 (gQueueVoiceChannelRelease.c:29-30) and retains the handle voice;
    /// a start re-submits the bank sample on it (gPlayNextBankSample.c:57-68).
    /// </summary>
    /// <param name="volume">Voice volume; null reads <see cref="MusicVolume"/> (D_8009F330).</param>
    /// <param name="ownerMode">The owning entity's signed data +0xC1 byte, which func_80046E88 forwards
    /// as the object argument: the (0, 0) origin mix of gComputeSpatialSoundAttenuation.c:69-87 pans the
    /// loop by that byte in a stereo two-listener frame. Null keeps the explicit <paramref name="pan"/>.</param>
    public void SetEntityLoop(int stream, byte track, int? volume = null, int pan = 0x40, sbyte? ownerMode = null)
    {
        int level = volume ?? MusicVolume;
        if (ownerMode is not null)
            pan = SpatialSound.ComputeOrigin(level, ownerMode, SoundSpatialMode, StereoSoundMode).Pan;
        lock (_gate)
        {
            // D_800A1810 holds exactly the two handles gInitSoundPools reserves (gInitSoundPools.c:97-101).
            var voice = _voices.Find(v => v.EntityLoopStream == stream);
            if (voice is null) return;
            if (track == 0xFF)
            {
                voice.EntityLoopPlaying = false;
                voice.EntityLoopTrack = 0xFF;
                return;
            }

            // func_80046E88 resolves entity tracks in D_800A1830, not the effects table.
            var entry = _bank.LookupWeaponState(track);
            if (entry is null || entry.Samples.Count == 0) return;
            var sample = SelectNextSampleLocked(entry);
            if (!sample.Loops)
            {
                // The starter rejects the record (func_80024358 reads the sample's flag byte); with a
                // supplied handle gPlaySoundIdOnVoice releases nothing - its release is guarded on its
                // own $16 result, which stays 0 on the handle path (gPlaySoundIdOnVoice.c:75-82) - so
                // the retained handle simply keys nothing.
                return;
            }
            voice.Sample = sample;
            voice.Position = 0.0;
            voice.Step = sample.SampleRateHz / OutputSampleRate;
            // func_80046E88 handle path -> gPlayNextBankSample.c:57-64 re-submits the adopted mix.
            ApplyVoiceMixLocked(voice, level, pan);
            voice.EntityLoopTrack = track;
            voice.EntityLoopPlaying = true;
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
                    // gUpdateSoundVoiceAssignments.c:301-302: gUpdateSoundVoiceMix(channel->voice,
                    // channel->unk15, channel->unk14, -1) - the current attenuated volume becomes the
                    // saved base, so a repeat frame never compounds the D_8009F738 shift.
                    ApplyVoiceMixLocked(existing, ch.AttenuatedVolume, pan);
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
        // :150-154: the raw delta is gFrameTickCounter - gLastSoundUpdateTick, and the update then
        // stores the counter as the new last tick. The hosts pass that delta, so the counter the
        // stream poll of :213 reads is the last tick plus the unclamped delta.
        _lastSoundUpdateTick = CvkServices.FrameTickCounter = unchecked(_lastSoundUpdateTick + deltaTicks);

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

        // :213 func_8002441C (gServiceAudioStreamStop -> gPollAudioStreamStop): the deferred
        // stream stop and deadline dispatch runs after the weapon-loop timers and before the
        // D_8009F744 decay.
        CvkServices.ServiceAudioStreamStop();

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
    /// <see cref="StreamAudioFlag"/>, releases the priority-list (D_8009F744) and class-0 (D_8009F74C)
    /// voices and clears positional channels. The class-2 list D_8009F754 is never walked
    /// (gSoundHaltAllVoices.c:89-99), so the reserved D_800A1810 handles survive the halt - keyed off,
    /// because the halt's 0x27 request to each player entity (gSoundHaltAllVoices.c:76-83) reaches
    /// func_80047088 :79 and queues their channel key-off through func_800243F8. The tracked voice
    /// (:69-71) and the VAGM stream (:72) stop first.</summary>
    public void StopAll()
    {
        lock (_gate)
        {
            StreamAudioFlag = false;                                  // :68
            // :70 func_80023E84, whose tail marks the portrait voice stopped through TrackedVoiceStopped.
            StopTrackedSoundVoiceLocked(mark: true);
            ShutdownVagmAudioStream(0);                               // :72 func_80024630(0)
            for (int i = _voices.Count - 1; i >= 0; i--)
            {
                var voice = _voices[i];
                if (voice.VoiceClass == 2)
                {
                    voice.EntityLoopPlaying = false;
                    voice.EntityLoopTrack = 0xFF;
                }
                else
                {
                    ReleaseVoiceLocked(voice);
                }
            }
            _priorityList.Clear();
            _bankLists.Clear();
            _channelQueue.Clear();
            _freeChannels.Clear();
            for (int i = _positionalChannels.Length - 1; i >= 0; i--)
                _freeChannels.Push(i);
            for (int i = 0; i < _positionalChannels.Length; i++)
            {
                _positionalChannels[i].OwnerKey = -1;
                _positionalChannels[i].Priority = 0;
                _positionalChannels[i].AttenuatedVolume = 0;
                _positionalChannels[i].Voice = null;
            }
            if (_movie != null)
            {
                _movie.KeyedOn = false;
                _movie.ClockEnabled = false;
                _movie.Stopped = true;
                Monitor.PulseAll(_gate);
            }
        }
    }

    // ------------------------------------------------ module-stream SPU upload (func_80023CA4) and the VAGM stream (func_8002A16C / func_800244A4)

    /// <summary>
    /// <c>gSpuBufferPtr</c> (<c>D_8009F278</c>) as a boolean. The mixer models the booted retail sound
    /// system, so the base is present unless a host clears it;
    /// <c>gUploadCvkSpuDataAndWait.c:42</c> and <c>gStartTrackedSoundVoice.c:52</c> both require it.
    /// </summary>
    public bool SpuBasePresent { get; set; } = true;

    /// <summary>
    /// <c>gCvkSystemActive</c> (<c>D_8009F26C</c>): the CVK driver enable that
    /// <c>gAcquireTrackedSoundVoice.c:61</c> and <c>gInitializeVagmAudioStream.c:56</c> check. Present
    /// while the mixer models the booted sound system.
    /// </summary>
    public bool CvkSystemActive { get; set; } = true;

    /// <summary>
    /// The CVK bank band and the <c>D_800A0968</c> stream words of this mixer. The constructor builds
    /// it and submits the bank's CVK chunks to it. <c>func_800462D0</c> calls <c>func_8002441C</c>
    /// (<c>gServiceAudioStreamStop</c>) at <c>gUpdateSoundVoiceAssignments.c:213</c> - after the
    /// weapon-loop timer block (:180-211) and before the D_8009F744 priority decay (:216-225).
    /// </summary>
    public CvkBankServices CvkServices { get; }

    /// <summary><c>D_8009F344</c> <c>gLastSoundUpdateTick</c>.</summary>
    private int _lastSoundUpdateTick;

    /// <summary>
    /// The <c>gStartVagmAudioStream(1)</c> call of <c>gRestartVagmStreamOnTimeout.c:30</c>. The start
    /// needs the module reader's words, which the reader's owner holds
    /// (<see cref="StartVagmAudioStream"/>). No host binds it yet, so an expired stream is shut down
    /// but not restarted (todo 338).
    /// </summary>
    public Action<int>? RequestVagmStreamStart { get; set; }

    /// <summary>
    /// The <c>gStreamStartPending[0] = 1</c> write of <c>gResetVagmStreamState.c:37-39</c>, the module
    /// reader's stop byte (<c>D_800A0B70 + 0x20</c>), which the owner makes unless its load bit
    /// <c>0x40</c> is set. No host binds it yet (todo 338).
    /// </summary>
    public Action? MarkVagmReaderStopped { get; set; }

    /// <summary>
    /// <c>gCvkSpuUploadCursor</c> (<c>D_8009F9BC</c>) as a byte count. The absolute SPU address is not
    /// modeled - only the mode-1 reset and the per-upload advance of
    /// <c>gUploadCvkSpuDataAndWait.c:43,54</c> are.
    /// </summary>
    public long SpuUploadCursor { get; private set; }

    /// <summary>
    /// <c>func_80023CA4</c> <c>gUploadCvkSpuDataAndWait</c> (<c>gUploadCvkSpuDataAndWait.c:37-59</c>):
    /// requires the SPU base, resets the upload cursor for mode 1, rounds the payload up to 64 bytes
    /// (<c>:44</c>) and advances the cursor by the rounded count on success (<c>:54</c>).
    /// </summary>
    /// <param name="payloadSize">The upload byte count (the <c>VAGB</c> arm passes <c>size - 0x18</c>).</param>
    /// <param name="mode">The chunk index; 1 resets the cursor to the SPU base.</param>
    /// <returns>The rounded byte count uploaded, or 0 when the SPU base is absent.</returns>
    public int UploadCvkSpuData(int payloadSize, int mode)
    {
        lock (_gate)
        {
            if (!SpuBasePresent) return 0;
            if (mode == 1) SpuUploadCursor = 0;                 // cursor = gSpuBufferPtr (address not modeled)
            int rounded = (payloadSize + 63) >> 6 << 6;         // :44 size = (size + 63) >> 6 << 6
            SpuUploadCursor += rounded;                         // :54 gCvkSpuUploadCursor += size
            return rounded;
        }
    }

    /// <summary><c>D_8009F6DC</c> <c>gCallGateFlag</c>, the VAGM stream state word.</summary>
    public int VagmCallGate { get; private set; }

    /// <summary><c>func_8002A58C</c> <c>gIsVagmAudioStreamActive</c>: the call gate is nonzero.</summary>
    public bool VagmStreamActive => VagmCallGate != 0;

    /// <summary><c>D_8009F6E0</c> <c>gVagmPrimeBlockCount</c>.</summary>
    public int VagmPrimeBlockCount { get; private set; }

    /// <summary><c>D_8009F6E4</c> <c>gVagmNextChunkIndex</c>, the reposition block index.</summary>
    public int VagmNextChunkIndex { get; private set; }

    /// <summary><c>D_8009F648</c> <c>gStreamCommandState</c>, written by the VAGM initialize.</summary>
    public int VagmCommandState { get; private set; }

    /// <summary><c>D_8009F64C</c> <c>gStreamBlockDeficitScale</c> (<c>0x1C2</c> from the initialize).</summary>
    public int VagmDeficitScale { get; private set; }

    /// <summary>Whether <c>gConfigureAudioStreaming</c> accepted the VAGM stream configuration.</summary>
    public bool VagmStreamConfigured => CvkServices.StreamConfigured;

    /// <summary>Whether the VAGM channel pair was started (<c>gStartAudioStreamChannels</c>).</summary>
    public bool VagmStreamStarted => CvkServices.StreamActive != 0;

    /// <summary>The configured VAGM stream rate (<c>0x37B4</c>, <c>gInitializeVagmAudioStream.c:67</c>).</summary>
    public int VagmStreamRate { get; private set; }

    /// <summary>The configured VAGM block size (<c>0x2FC0</c>, <c>gInitializeVagmAudioStream.c:67</c>).</summary>
    public int VagmStreamBlockBytes { get; private set; }

    /// <summary>The per-channel mix <c>gStoreStreamChannelMix</c> latched: volume and pan.</summary>
    public (int Volume, int Pan) VagmChannelMix0 { get; private set; }

    /// <summary>The second channel's mix (<c>gInitializeVagmAudioStream.c:77-82</c>).</summary>
    public (int Volume, int Pan) VagmChannelMix1 { get; private set; }

    /// <summary>func_80024730 gSetVagmAudioStreamVolume (gSetVagmAudioStreamVolume.c:31-42):
    /// with D_8009F648 nonzero, queries the stereo selector (func_800451E0) and mixes channel 0
    /// then channel 1 - pans 0/0x7F in stereo (:35-36), 0x40/0x40 in mono (:38-39). A zero
    /// command state skips the query and both mixes (:33). The volume is forwarded unchanged;
    /// the store below clamps it (the raw forwarding probes of leaf_vsound_r5_harness.c
    /// test_set_vagm_volume sit below the public setter's clamp).</summary>
    private void SetVagmAudioStreamVolume(int volume)
    {
        if (VagmCommandState == 0) return;                            // :33
        if (StereoSoundMode)                                          // :34 func_800451E0 != 0
        {
            ApplyStreamChannelMix(0, volume, 0);                      // :35
            ApplyStreamChannelMix(1, volume, 0x7F);                   // :36
        }
        else
        {
            ApplyStreamChannelMix(0, volume, 0x40);                   // :38
            ApplyStreamChannelMix(1, volume, 0x40);                   // :39
        }
    }

    /// <summary>func_8002283C gApplyStreamChannelMix (gApplyStreamChannelMix.c:68-96): stores
    /// the channel mix via func_800227BC before the active/voice checks (:84-90), then applies
    /// the stored pan/level to a bound voice and submits the SPU mix with pitch -1 (:92-96).
    /// The store is the whole modeled effect: the active-voice SPU submission tail has no port
    /// counterpart (no SPU emulation; C-only coverage in leaf_entity_harness.c test_stream_mix,
    /// @leaf 8002283C). The C channel clamp to 0..2 (:70-80) spans a third gMixerState record
    /// the port does not model; the setter chain and the initialize only select channels 0/1.</summary>
    private void ApplyStreamChannelMix(int channel, int left, int right)
    {
        StoreStreamChannelMix(channel, left, right);                  // :84, before the active/voice checks
    }

    /// <summary>func_800227BC gStoreStreamChannelMix (gStoreStreamChannelMix.c:60-101): clamps
    /// level and pan independently to 0..0x7F (:66-86) and writes the selected channel record
    /// (mixer offsets +0x2C/+0x30, 0x24-byte stride, :99-100). Both the initialize
    /// (gInitializeVagmAudioStream.c:78-82) and the live setter chain store through here.</summary>
    private void StoreStreamChannelMix(int channel, int left, int right)
    {
        var mix = (ClampVolume(left), ClampVolume(right));            // :66-86, the same asymmetric clamp
        if (channel == 0)
            VagmChannelMix0 = mix;
        else if (channel == 1)
            VagmChannelMix1 = mix;
    }

    private readonly bool[] _vagmRing = new bool[4];   // D_800A0C50 gVagmRing, occupancy only
    private int _vagmWriteIndex;                        // D_8009F6D4 gVagmWriteIndex
    private int _vagmReadIndex;                         // D_8009F6CC gVagmReadIndex

    /// <summary>
    /// The <c>unk0C</c> write of <c>gStartVagmAudioStream</c> (<c>gStartVagmAudioStream.c:67</c>):
    /// <c>p-&gt;unk0C = -1</c>, the active-stream word of <c>D_800A0B70</c>. -1 is what disables the read
    /// callback's <c>RVWS</c> stop (<c>gCompleteModuleBufferRead.c:94</c> checks
    /// <c>state-&gt;unk0c != -1</c> before recycling a second <c>RVWS</c>-headed buffer). The C function
    /// performs the write itself, so the start records it here and the module reader applies it to its
    /// live word.
    /// </summary>
    public int VagmStartActiveStreamId { get; private set; }

    /// <summary>
    /// The <c>unk20</c> write of <c>gStartVagmAudioStream</c> (<c>gStartVagmAudioStream.c:68</c>):
    /// <c>p-&gt;unk20 = 0</c>, clearing the module read's stop byte so the repositioned read can run.
    /// </summary>
    public bool VagmStartReadStopped { get; private set; }

    /// <summary>
    /// The <c>unk08</c> write of <c>gStartVagmAudioStream</c> (<c>gStartVagmAudioStream.c:69</c>):
    /// <c>p-&gt;unk08 = p-&gt;unk4C + p-&gt;unk48 + gVagmNextChunkIndex * 0x6000</c>, the repositioned module
    /// read position. <see cref="VagmNextChunkIndex"/> never leaves 0 in the port:
    /// <c>gDequeueVagmChunk</c> (<c>func_8002A398</c>) derives it from the index and total words of the
    /// dequeued block, which <see cref="QueueVagmBlock"/> does not receive. The index term contributes 0.
    /// </summary>
    public int VagmStartReadPosition { get; private set; }

    /// <summary>
    /// <c>func_8002A16C</c> <c>gStartVagmAudioStream</c> (<c>gStartVagmAudioStream.c:46-71</c>): with a
    /// non-zero low byte of <paramref name="arg0"/> the volume is <c>gGetVagmVolumeSetting</c>
    /// (<c>D_8009F334</c>, <see cref="VagmVolumeSetting"/>), otherwise 1 (:50-54). The start arms only while the
    /// stream state is armed, the volume is positive, the module read has stopped and the load bit is
    /// clear (:58-59); it then moves the call gate to 3 (from 0, resetting the prime count, :60-62) or 4 (:64)
    /// and performs the reader-word writes of :67-69 itself, recorded in
    /// <see cref="VagmStartActiveStreamId"/> (<c>unk0C = -1</c>, :67),
    /// <see cref="VagmStartReadStopped"/> (<c>unk20 = 0</c>, :68) and
    /// <see cref="VagmStartReadPosition"/> (<c>unk08 = unk4C + unk48 + gVagmNextChunkIndex * 0x6000</c>, :69).
    /// </summary>
    /// <param name="arg0">The start argument (the <c>VAGB</c> completion passes 1).</param>
    /// <param name="streamArmed"><c>state-&gt;unk44</c> of <c>D_800A0B70</c>: the mission <c>CTRL</c>
    /// chunk's <c>+0x0C</c> word, nonzero when the module stream is armed.</param>
    /// <param name="readStopped"><c>state-&gt;unk20</c>: the module read's stop byte.</param>
    /// <param name="loadBitSet"><c>gBitFieldState &amp; 0x40</c>, the load bit of the request.</param>
    /// <param name="streamBase"><c>state-&gt;unk4C</c>: the module stream base the <c>CTRL</c> arm stored
    /// (<c>gParseStreamedModuleChunks.c:126-131</c>), the first term of the :69 reposition.</param>
    /// <param name="vagmBase"><c>state-&gt;unk48</c>: the <c>CTRL</c> chunk's <c>+0x10</c> word
    /// (<c>gParseStreamedModuleChunks.c:126-131</c>), the second term of the :69 reposition.</param>
    /// <returns>True when the start armed; the module reader then applies the recorded writes to its live
    /// <c>D_800A0B70</c> words.</returns>
    public bool StartVagmAudioStream(int arg0, bool streamArmed, bool readStopped, bool loadBitSet,
        int streamBase = 0, int vagmBase = 0)
    {
        lock (_gate)
        {
            int value = (arg0 & 0xFF) != 0 ? VagmVolumeSetting : 1;   // :50-54 func_80045288
            if (!streamArmed || value <= 0 || !readStopped || loadBitSet) return false; // :58-59
            if (VagmCallGate == 0)                                    // :60-62
            {
                VagmCallGate = 3;
                VagmPrimeBlockCount = 0;
            }
            else
            {
                VagmCallGate = 4;                                     // :64
            }
            VagmStartActiveStreamId = -1;                             // :67 p->unk0C = -1
            VagmStartReadStopped = false;                             // :68 p->unk20 = 0
            VagmStartReadPosition = streamBase + vagmBase + VagmNextChunkIndex * 0x6000; // :69
            return true;
        }
    }

    /// <summary>
    /// <c>func_800244A4</c> <c>gInitializeVagmAudioStream</c> (<c>gInitializeVagmAudioStream.c:51-89</c>):
    /// requires the CVK enable, stops a configured stream, sets the command state and the deficit
    /// scale, configures the two-channel stream (rate <c>0x37B4</c>, block <c>0x2FC0</c>, 3 blocks),
    /// takes the first queued block, primes the stream and starts the channels with the volume-setting
    /// mix - pans 0 and <c>0x7F</c> in stereo mode (:77-79), <c>0x40</c> and <c>0x40</c> otherwise
    /// (:81-82). An empty ring returns 0 with the stream configured but not active (:71-72). The two
    /// <c>gShutdownVagmAudioStream(0)</c> failure arms (:69, :74) have no counterpart: see
    /// <see cref="CvkBankServices.ConfigureAudioStreaming"/> and
    /// <see cref="CvkBankServices.PrimeAudioStream"/>.
    /// </summary>
    public int InitializeVagmAudioStream()
    {
        lock (_gate)
        {
            if (!CvkSystemActive) return 0;                           // :56
            if (VagmStreamConfigured)                                 // :57-58 func_800226D8
                CvkServices.StopAudioStreamAndClearChannels?.Invoke();
            VagmCommandState = 1;                                     // :64
            VagmDeficitScale = 0x1C2;                                 // :65
            VagmStreamRate = 0x37B4;                                  // :67 gConfigureAudioStreaming(1, 0x37B4, 2, 0x2FC0, 3, ...)
            VagmStreamBlockBytes = 0x2FC0;
            CvkServices.ConfigureAudioStreaming((uint)VagmStreamRate, (uint)VagmStreamBlockBytes);
            if (!DequeueVagmBlock()) return 0;                        // :71-72 gReplaceVagmAudioStreamBuffer(4)
            CvkServices.PrimeAudioStream();                           // :73
            int volume = VagmVolumeSetting;                           // func_80045288
            if (StereoSoundMode)                                      // :77-79 func_800451E0 != 0
            {
                StoreStreamChannelMix(0, volume, 0);                  // :78 func_800227BC
                StoreStreamChannelMix(1, volume, 0x7F);               // :79
            }
            else                                                      // :81-82
            {
                StoreStreamChannelMix(0, volume, 0x40);               // :81
                StoreStreamChannelMix(1, volume, 0x40);               // :82
            }
            CvkServices.StartAudioStreamChannels();                   // :84, result not read
            return 1;                                                 // the nonzero dequeued block
        }
    }

    /// <summary><c>func_8002A398</c> <c>gDequeueVagmChunk</c> (<c>gDequeueVagmChunk.c:35-55</c>), ring
    /// occupancy only: frees the read slot and advances the read index, or returns false when the slot
    /// is empty.</summary>
    private bool DequeueVagmBlock()
    {
        if (!_vagmRing[_vagmReadIndex]) return false;                 // :41-42
        _vagmRing[_vagmReadIndex] = false;                            // :47
        _vagmReadIndex = (_vagmReadIndex + 1) & 3;                    // :48-51
        return true;
    }

    /// <summary>
    /// <c>func_80024630</c> <c>gShutdownVagmAudioStream</c> (<c>gShutdownVagmAudioStream.c:41-58</c>):
    /// requires the CVK enable (:43); in command state 1 (:44) a nonzero argument only requests the stop
    /// for the next stream poll (:45-46) and zero stops at once (:48), then the state clears (:50); the
    /// stream state reset runs either way (:56). All six retail call sites pass 0 (80024558, 8002458C,
    /// 8002A24C, 80047580, 8007CAB4, 80080A1C), so shipped code never makes the deferred request.
    /// </summary>
    public void ShutdownVagmAudioStream(int defer)
    {
        lock (_gate)
        {
            if (!CvkSystemActive) return;                             // :43
            if (VagmCommandState == 1)                                // :44
            {
                if (defer != 0)
                    CvkServices.StreamStopRequest = 1;                // :46 gMarkAudioStreamStopPending
                else
                    CvkServices.StopAudioStreamAndClearChannels?.Invoke(); // :48
                VagmCommandState = 0;                                 // :50
            }
            ResetVagmStreamState();                                   // :56 func_8002A544
        }
    }

    /// <summary><c>func_8002A544</c> <c>gResetVagmStreamState</c> (<c>gResetVagmStreamState.c:34-43</c>):
    /// with the call gate set, marks the reader stopped, drains the ring (<c>gDrainVagmRing</c>,
    /// <c>func_8002A49C</c>) and clears the gate.</summary>
    private void ResetVagmStreamState()
    {
        if (VagmCallGate == 0) return;                                // :36
        MarkVagmReaderStopped?.Invoke();                              // :37-39
        while (DequeueVagmBlock()) { }                                // :40, the same slot and index steps
        VagmCallGate = 0;                                             // :41
    }

    /// <summary><c>func_8002A23C</c> <c>gRestartVagmStreamOnTimeout</c>
    /// (<c>gRestartVagmStreamOnTimeout.c:26-32</c>), the expiry callee of the stream poll.</summary>
    private void RestartVagmStreamOnTimeout()
    {
        if (VagmCallGate == 0) return;                                // :28
        ShutdownVagmAudioStream(0);                                   // :29
        RequestVagmStreamStart?.Invoke(1);                            // :30
    }

    /// <summary>
    /// The sound side of the parser's <c>VAGM</c> arm (<c>gParseStreamedModuleChunks.c:134-157</c>):
    /// queues a block into the four-slot ring <c>D_800A0C50</c> while the call gate is neither 0 nor
    /// 2 and the write slot is free, wraps the write index at four, counts prime blocks while the gate
    /// is 3 and initializes the stream at two primes (gate back to 1 on success); any other gate value
    /// becomes 1. The block's own index/total words drive the parser side's last-block reposition
    /// (PortraitPlayback.VagmArm), not this queue.
    /// </summary>
    /// <returns>True when the block was queued.</returns>
    public bool QueueVagmBlock()
    {
        lock (_gate)
        {
            if (VagmCallGate == 0 || VagmCallGate == 2 || _vagmRing[_vagmWriteIndex]) return false;
            _vagmRing[_vagmWriteIndex] = true;
            _vagmWriteIndex = (_vagmWriteIndex + 1) & 3;
            if (VagmCallGate == 3)
            {
                VagmPrimeBlockCount++;
                if (VagmPrimeBlockCount >= 2)
                {
                    if (InitializeVagmAudioStream() == 0) ResetVagmStreamState(); // :148
                    else VagmCallGate = 1;                            // :149
                }
            }
            else
            {
                VagmCallGate = 1;
            }
            return true;
        }
    }

    // ------------------------------------------------ tracked portrait voice (D_800A0A80 gAssetHandle, func_80024064 / func_80023F08 / func_80023D78 / func_80023E84)

    private Voice? _trackedVoice;
    private int _trackedSerial;
    private int _trackedState;
    private int _trackedId = -1;
    private int _trackedDeadline;
    private int _trackedDelay;
    private bool _trackedFlag18;

    /// <summary>
    /// The <c>gMarkPortraitVoiceStopped</c> tail of <c>gStopTrackedSoundVoice</c>
    /// (<c>gStopTrackedSoundVoice.c:68</c>, <c>func_80029720</c>), invoked on every stop this mixer
    /// runs itself. The host binds it to the owner of the shared flag byte <c>D_8009F6B8</c>; stops
    /// driven through the request ring's ReleaseTrackedVoice hook use
    /// <see cref="ReleaseTrackedVoiceHandle"/> instead, because that ring stop performs the mark itself.
    /// </summary>
    public Action? TrackedVoiceStopped { get; set; }

    /// <summary><c>gIsTrackedSoundPlaying</c> (<c>func_80024170</c>): the handle state word is 1.</summary>
    public bool TrackedVoicePlaying => _trackedState == 1;

    /// <summary>The handle's id word <c>+0x0C</c> (the stream id, or -1).</summary>
    public int TrackedVoiceId => _trackedId;

    /// <summary>The handle's delay word <c>+0x14</c> (<c>gAcquireTrackedSoundVoice.c:78-80</c>).</summary>
    public int TrackedVoiceDelay => _trackedDelay;

    /// <summary>The handle's deadline word <c>+0x10</c> (<c>gStartTrackedSoundVoice.c:75</c>).</summary>
    public int TrackedVoiceDeadline => _trackedDeadline;

    /// <summary>The handle's mix-selector byte <c>+0x18</c> (<c>gAcquireTrackedSoundVoice.c:69-75</c>).</summary>
    public bool TrackedVoiceFlag18 => _trackedFlag18;

    /// <summary><c>D_8009F738</c> <c>gVolumeLimitSelector</c>, set by <c>gComputeTrackedVoiceVolume</c>
    /// through <c>gEnableHalfVolumeForSoundVoices</c> and cleared by
    /// <c>gClearVolumeLimitAndRefreshVoices</c>; while set, every mix halves the requested base into
    /// the effective volume (gSetSoundVoiceMixParameters.c:39-41).</summary>
    public bool HalfVolumeLimit { get; private set; }

    /// <summary>func_800477D8 gSetSoundVoiceMixParameters (gSetSoundVoiceMixParameters.c:36-45) with
    /// the adopted-value submit of gUpdateSoundVoiceMix (func_800243C4) and gPlayNextBankSample
    /// (func_80024358) modeled as the gain recomputation: stores the requested volume as the saved
    /// base +0x05, shifts it into the effective +0x04 while D_8009F738 is set, keeps the pan +0x06
    /// and recomputes the gains from the adopted effective volume. Priority, bank cursor and
    /// playback position are untouched.</summary>
    private void ApplyVoiceMixLocked(Voice voice, int volume, int pan)
    {
        voice.BaseVolume = volume;                               // :38 baseVolume = volume
        int effective = HalfVolumeLimit ? volume >> 1 : volume;   // :39-41 D_8009F738 half-volume shift
        voice.Volume = effective;                                 // :42 volume = effective
        voice.MixPan = pan;                                       // :43 pan
        if (voice.Sample is { } sample)
            (voice.LeftGain, voice.RightGain) = ComputeGains(effective, pan, sample);
    }

    /// <summary>The port's stand-in for the C class lists D_8009F74C (class 0) and D_8009F754
    /// (class 2), which gLinkActiveSoundVoice head-inserts; the port keeps no separate lists, so the
    /// walk filters the allocation-ordered <see cref="_voices"/>. The list refresh remixes each
    /// voice from its own saved base, so the order difference is unobservable.</summary>
    private List<Voice> ClassListLocked(byte voiceClass) => _voices.FindAll(v => v.VoiceClass == voiceClass);

    /// <summary>func_8004530C gUpdateSoundVoiceListMix (gUpdateSoundVoiceListMix.c:35-43): walks one
    /// active list and remixes every voice whose saved base byte +0x05 is not -1 through
    /// gUpdateSoundVoiceMix with the voice's own pan +0x06 and saved base, so the effective volume
    /// follows D_8009F738 from the saved base instead of compounding the shift on a repeat
    /// refresh.</summary>
    private void RefreshVoiceListMixLocked(List<Voice> list)
    {
        for (int i = 0; i < list.Count; i++)
        {
            var voice = list[i];
            if (voice.BaseVolume == -1) continue;                       // :38 skip note == -1
            ApplyVoiceMixLocked(voice, voice.BaseVolume, voice.MixPan); // :39 func_80047800(voice, +6, +5, +7)
        }
    }

    /// <summary>func_800452D4 gEnableHalfVolumeForSoundVoices (gEnableHalfVolumeForSoundVoices.c:30-35):
    /// sets D_8009F738 and refreshes the class-0 list D_8009F74C then the class-2 list D_8009F754.
    /// The priority list D_8009F744 is not walked, so a class-1 one-shot already playing keeps its
    /// current mix on entry.</summary>
    private void EnableHalfVolumeForSoundVoicesLocked()
    {
        HalfVolumeLimit = true;                                           // :32 gVolumeLimitSelector = 1
        RefreshVoiceListMixLocked(ClassListLocked(LoopVoiceClass));       // :33 gUpdateSoundVoiceListMix(gVoiceList)
        RefreshVoiceListMixLocked(ClassListLocked(2));                    // :34 gUpdateSoundVoiceListMix(gClass2SoundVoiceList)
    }

    /// <summary>func_80045370 gClearVolumeLimitAndRefreshVoices (gClearVolumeLimitAndRefreshVoices.c:32-40):
    /// when D_8009F738 is set, clears it and refreshes the priority list D_8009F744, the class-0 list
    /// D_8009F74C and the class-2 list D_8009F754, restoring every saved base as the effective volume -
    /// including a priority voice that was started under the limit.</summary>
    private void ClearVolumeLimitAndRefreshVoicesLocked()
    {
        if (!HalfVolumeLimit) return;                                     // :34 the set flag gates the walk
        HalfVolumeLimit = false;                                          // :35 gVolumeLimitSelector = 0
        RefreshVoiceListMixLocked(_priorityList);                         // :36 gUpdateSoundVoiceListMix(gVoicePriorityList)
        RefreshVoiceListMixLocked(ClassListLocked(LoopVoiceClass));       // :37 gUpdateSoundVoiceListMix(gVoiceList)
        RefreshVoiceListMixLocked(ClassListLocked(2));                    // :38 gUpdateSoundVoiceListMix(gClass2SoundVoiceList)
    }

    /// <summary>
    /// <c>func_80045028</c> <c>gIsTrackedSoundId</c>: the id matches <c>D_800A1800</c>
    /// (<see cref="VolumeLevelsHead"/>) and that word is not -1. No port writer ever sets
    /// <see cref="VolumeLevelsHead"/> (it stays -1 from <see cref="InitSoundState"/>), so this never
    /// matches and the handle's flag18 mix arm is unreachable - recorded in todo 167.
    /// </summary>
    private bool IsTrackedSoundId(int mode) => VolumeLevelsHead != -1 && mode == VolumeLevelsHead;

    /// <summary>
    /// <c>func_80024064</c> <c>gAcquireTrackedSoundVoice</c> (<c>gAcquireTrackedSoundVoice.c:56-85</c>):
    /// requires the CVK enable, stops a playing tracked voice, clears the deadline, allocates a voice
    /// with <c>gAllocPrioritySoundVoice(0x7F, 0xA, 0, 0xFF)</c> (volume <c>0x7F</c>, priority shift
    /// <c>0xA</c>, class 0, any bank), binds the handle to it (serial = the voice's generation word)
    /// and stores the delay <c>arg1 / 21</c>, capped to <c>0x834</c> from <c>0xBB9</c>.
    /// </summary>
    /// <param name="streamId">arg0: the stream id, validated through <see cref="IsTrackedSoundId"/>.</param>
    /// <param name="audioByteCount">arg1: the <c>VAGB</c> byte count the delay derives from.</param>
    /// <returns>1 when a voice was acquired, 0 otherwise.</returns>
    public int AcquireTrackedSoundVoice(int streamId, int audioByteCount)
    {
        lock (_gate)
        {
            if (!CvkSystemActive) return 0;                           // :61
            if (_trackedState == 1) StopTrackedSoundVoiceLocked(mark: true); // :62-63 func_80024170
            _trackedDeadline = 0;                                     // :65 unk10 = 0
            var voice = AllocPriorityVoiceLocked(0x7F, 0xA, 0, LoopVoiceClass, AnyBankSlot,
                ownerChannel: null);                                  // :66 func_80046B04(0x7F, 0xA, 0, 0xFF)
            if (voice is not null)
            {
                _trackedVoice = voice;                                // :68 gBindSoundVoiceHandle
                _trackedSerial = voice.Generation;
                _trackedFlag18 = IsTrackedSoundId(streamId);          // :69-75 func_80045028
                _trackedId = _trackedFlag18 ? streamId : -1;
                _trackedDelay = audioByteCount / 21;                  // :78 unk14 = arg1 / 21
                if (_trackedDelay >= 0xBB9) _trackedDelay = 0x834;    // :79-80
            }
            return voice is not null ? 1 : 0;
        }
    }

    /// <summary><c>func_800474C4</c> <c>gValidateSoundVoiceHandle</c>: the resource is live and its
    /// serial (generation) still matches the handle's.</summary>
    private bool ValidateTrackedHandleLocked() =>
        _trackedVoice is not null && _voices.Contains(_trackedVoice) && _trackedVoice.Generation == _trackedSerial;

    /// <summary><c>func_80045050</c> <c>gComputeTrackedVoiceVolume</c> (gComputeTrackedVoiceVolume.c:32-45):
    /// the voice volume word scaled by 1.5 and clamped to <c>0x7F</c>; when non-zero it calls
    /// <c>gEnableHalfVolumeForSoundVoices</c> (:42), which sets the half-volume limit
    /// <c>D_8009F738</c> and refreshes the class-0 and class-2 lists.</summary>
    private int ComputeTrackedVoiceVolume()
    {
        int volume = VoiceVolumeBase;                                 // func_800452C8 reads D_8009F338
        if (volume != 0)
        {
            volume += volume >> 1;
            if (volume >= 0x80) volume = 0x7F;
            EnableHalfVolumeForSoundVoicesLocked();                   // :42 func_800452D4
        }
        return volume;
    }

    /// <summary>
    /// <c>func_80023F08</c> <c>gStartTrackedSoundVoice</c> (<c>gStartTrackedSoundVoice.c:45-80</c>):
    /// stops the voice when the SPU base is absent, validates the handle, picks the mix - the
    /// flag18 arm needs the tracked-source slot table of <c>func_80045164</c>, which the port does not
    /// have and which <see cref="IsTrackedSoundId"/> makes unreachable, so that arm fail-stops - else
    /// the scaled voice volume with pan <c>0x40</c> (<c>:61-62</c>, forwarded to
    /// <c>params.volume</c>/<c>params.pan</c> at <c>:66-67</c>, which the port does not model) -
    /// then starts the channel voice at pitch
    /// <c>0x400</c> (the channel allocation is modeled as succeeding while the SPU base is present),
    /// sets state 1 and the deadline <c>frameTick + delay</c>.
    /// </summary>
    /// <param name="frameTick">The caller's <c>gFrameTickCounter</c> (<c>D_8009FA2C</c>).</param>
    /// <returns>True when the handle state is 1 after the call.</returns>
    public bool StartTrackedSoundVoice(int frameTick)
    {
        lock (_gate)
        {
            CvkServices.FrameTickCounter = frameTick;
            if (!SpuBasePresent) StopTrackedSoundVoiceLocked(mark: true); // :52
            if (ValidateTrackedHandleLocked())                             // :53 func_800474C4 == 1
            {
                Voice? resource = _trackedVoice;
                int mixVolume;
                if (_trackedFlag18)
                {
                    // :55-59 func_800450A4 needs the func_80045164 slot table (not ported); flag18 is
                    // unreachable because D_800A1800 never leaves -1, so the arm fail-stops as the C
                    // does when the mix lookup finds no slot.
                    resource = null;
                    StopTrackedSoundVoiceLocked(mark: true);
                    mixVolume = 0;
                }
                else
                {
                    // :61-62 mix[0] = gComputeTrackedVoiceVolume(), mix[1] = 0x40; the C forwards
                    // both to params.volume/params.pan (:66-67) for gAllocateSoundChannelVoice
                    // (:68), which the port does not model - the volume call's func_800452D4 side
                    // effect (D_8009F738 set plus the class-0/class-2 list refresh) is kept, so the
                    // pan local is dropped.
                    mixVolume = ComputeTrackedVoiceVolume();               // :61 func_80045050
                }
                if (resource is not null)
                {
                    // :65-68 params.pitch = 0x400; gAllocateSoundChannelVoice(100, owner, params, spu)
                    // is modeled as succeeding while the SPU base is present (no channel hardware).
                    if (!SpuBasePresent)
                    {
                        ReleaseTrackedHandleLocked();                      // :68-69 func_800474F0
                    }
                    else
                    {
                        _trackedState = 1;                                 // :74
                        _trackedDeadline = frameTick + _trackedDelay;       // :75 time = tick + delay
                    }
                }
            }
            return _trackedState == 1;
        }
    }

    /// <summary>
    /// <c>func_80023D78</c> <c>gUpdateTrackedSoundVoice</c> (<c>gUpdateTrackedSoundVoice.c:65-91</c>),
    /// called from the sound update <c>func_800462D0</c>: a deadline outside
    /// <c>tick .. tick + 0xBB8</c> - which is how a started voice ends, once the tick passes
    /// <c>start + delay</c> - or an active state with no deadline stops the voice through
    /// <c>gStopTrackedSoundVoice</c>, whose tail marks the portrait voice stopped. The flag18 mix
    /// refresh of <c>:80-90</c> is unreachable in the port (see <see cref="StartTrackedSoundVoice"/>).
    /// </summary>
    /// <param name="frameTick">The caller's <c>gFrameTickCounter</c>.</param>
    public void UpdateTrackedSoundVoice(int frameTick)
    {
        lock (_gate)
        {
            // This call is part of func_800462D0, so the caller's absolute counter is also the last
            // update tick (gUpdateSoundVoiceAssignments.c:150-154): it corrects the accumulated value.
            _lastSoundUpdateTick = CvkServices.FrameTickCounter = frameTick;
            if (_trackedDeadline != 0)
            {
                if (_trackedDeadline > frameTick + 0xBB8 || _trackedDeadline < frameTick) // :70-71
                {
                    _trackedDeadline = 0;
                    StopTrackedSoundVoiceLocked(mark: true);               // :73 func_80023E84
                }
            }
            else if (_trackedState != 0)                                   // :75-78
            {
                _trackedDeadline = 0;
                StopTrackedSoundVoiceLocked(mark: true);
            }
        }
    }

    /// <summary><c>func_800474F0</c> <c>gReleaseValidatedSoundVoiceHandle</c>: releases the handle's
    /// voice when it is still live and its serial matches, and clears the handle.</summary>
    private void ReleaseTrackedHandleLocked()
    {
        if (ValidateTrackedHandleLocked()) ReleaseVoiceLocked(_trackedVoice!);
        _trackedVoice = null;
    }

    /// <summary>
    /// The body of <c>func_80023E84</c> <c>gStopTrackedSoundVoice</c>
    /// (<c>gStopTrackedSoundVoice.c:55-69</c>): for state 1 releases the owner's voices (modeled as the
    /// tracked voice itself - the port does not model the owner byte <c>+0x0D</c> or
    /// <c>func_80022240</c>'s owner walk), clears the state and, with flag18 clear, runs
    /// <c>gClearVolumeLimitAndRefreshVoices</c> (clearing <see cref="HalfVolumeLimit"/> and refreshing
    /// the priority, class-0 and class-2 lists);
    /// then releases the validated handle, clears the deadline and - unless the caller performs the
    /// mark itself - invokes <see cref="TrackedVoiceStopped"/> for the <c>gMarkPortraitVoiceStopped</c>
    /// tail of <c>:68</c>.
    /// </summary>
    private void StopTrackedSoundVoiceLocked(bool mark)
    {
        if (_trackedState == 1)
        {
            if (_trackedVoice is not null) ReleaseVoiceLocked(_trackedVoice); // :58-59 func_80022240(owner)
            _trackedState = 0;                                                 // :61
            if (!_trackedFlag18) ClearVolumeLimitAndRefreshVoicesLocked();   // :62-63 func_80045370
        }
        ReleaseTrackedHandleLocked();                                          // :66 func_800474F0
        _trackedDeadline = 0;                                                  // :67 unk10 = 0
        if (mark) TrackedVoiceStopped?.Invoke();                               // :68 func_80029720
    }

    /// <summary><c>func_80023E84</c> <c>gStopTrackedSoundVoice</c> in full, mark tail included.</summary>
    public void StopTrackedSoundVoice()
    {
        lock (_gate) StopTrackedSoundVoiceLocked(mark: true);
    }

    /// <summary>
    /// <c>func_80023E84</c> without the <c>gMarkPortraitVoiceStopped</c> tail: the release
    /// the request ring's ReleaseTrackedVoice hook expects, because the ring's
    /// StopPortraitStreamAndVoice performs the mark itself
    /// (<c>gStopPortraitStreamAndVoice.c:41-45</c> reads the flags after the release).
    /// </summary>
    public void ReleaseTrackedVoiceHandle()
    {
        lock (_gate) StopTrackedSoundVoiceLocked(mark: false);
    }

    // ------------------------------------------------ movie audio streaming (voices 22 & 23, gInitMovieAudio.c / gMovieAudioStart.c)

    /// <summary>Current state of the mixer's movie voice pair.</summary>
    public MovieVoiceStatus MovieStatus
    {
        get
        {
            lock (_gate)
            {
                if (_movie is not { } m)
                    return new MovieVoiceStatus(MovieLeftVoiceMask, MovieRightVoiceMask, MovieMode4Pitch, 0,
                        VoiceVolumeBase * 127, false, false, 0, 0, 0, 0, 0, 0);
                return new MovieVoiceStatus(
                    m.LeftVoiceMask,
                    m.RightVoiceMask,
                    m.Pitch,
                    m.AudioMode,
                    m.ChannelVolume,
                    m.KeyedOn,
                    m.ClockEnabled,
                    m.ChunksReceived,
                    m.OrdinaryChunksReceived,
                    m.SplitChunksReceived,
                    (int)(m.RingWriteBytes - m.RingReadBytes),
                    m.MixedOutputFrames,
                    ReadMovieAudioClockLocked(m));
            }
        }
    }

    /// <summary>Chunks received by the mixer across all movie sessions since construction.</summary>
    public int TotalMovieChunksReceived
    {
        get { lock (_gate) return _totalMovieChunksReceived; }
    }

    /// <summary>
    /// Retail gScaleMovieAudioClock (func_800867B0, gScaleMovieAudioClock.c:47-75): converts a
    /// consumed ADPCM byte count into movie clock ticks for the configured audio mode and SPU pitch.
    /// Mode 0 with pitch 0x800 uses <c>bytes * 0x14D0 / 0x1117</c> (5328 / 4375 = 59.94 * 256 / 12600).
    /// </summary>
    public static uint ScaleMovieAudioClock(ulong adpcmBytes, int audioMode, int pitch)
    {
        if (audioMode == 1)
            return unchecked((uint)((adpcmBytes * 0x40UL) / 0x3FUL));
        if (audioMode == 0)
        {
            if (pitch == MovieMode4Pitch)
                return unchecked((uint)((adpcmBytes * 0x14D0UL) / 0x1117UL));
            return unchecked((uint)((adpcmBytes * 0x6D440UL) / 0x82BA3UL));
        }
        return 0u;
    }

    /// <summary>
    /// Retail gInitMovieAudio (func_80087824, gInitMovieAudio.c:62-95) + gMovieAudioSetVoiceAttrs
    /// (func_80086C74, gMovieAudioSetVoiceAttrs.c:80-98) + gMovieSetAudioMode (func_80086F08,
    /// gMovieSetAudioMode.c:30-33): zeroes the dual 0x3C00-byte rings, predictors and clock, and
    /// configures the movie SPU voice pair (0x400000 / 0x800000, pitch 0x800, volume VoiceVolumeBase * 127).
    /// </summary>
    public void InitMovieAudio(uint leftVoiceMask = MovieLeftVoiceMask, uint rightVoiceMask = MovieRightVoiceMask,
        int pitch = MovieMode4Pitch, int audioMode = 0)
    {
        if (pitch <= 0) throw new ArgumentOutOfRangeException(nameof(pitch));
        lock (_gate)
        {
            _movie = CreateMovieStreamLocked(leftVoiceMask, rightVoiceMask, pitch, audioMode);
            Monitor.PulseAll(_gate);
        }
    }

    private MovieStreamState CreateMovieStreamLocked(uint leftVoiceMask, uint rightVoiceMask, int pitch, int audioMode) =>
        new()
        {
            LeftVoiceMask = leftVoiceMask,
            RightVoiceMask = rightVoiceMask,
            Pitch = pitch,
            AudioMode = audioMode,
            ChannelVolume = VoiceVolumeBase * 127,
        };

    /// <summary>
    /// Retail gMovieAudioChunkPush (func_80086FE4, gMovieAudioChunkPush.c:39-108): unpacks an
    /// ordinary Ad10/Ad11/ad10/ad11/ad20/ad21 chunk and writes both channels into the bounded
    /// 0x3C00-byte movie ring buffers, waiting for consumer space when full.
    /// </summary>
    public void PushMovieAudioChunk(ReadOnlySpan<byte> chunk, Action? onRingFull = null)
    {
        var channels = MovieAudioChunk.Unpack(chunk);
        EnqueueMovieChannels(channels.Left, channels.Right, split: false, onRingFull);
    }

    /// <summary>
    /// Retail gMovieAudioChunkPushSplit (func_80087430, gMovieAudioChunkPushSplit.c:35-69): unpacks
    /// a split au00/au01 chunk (15-to-16 padded ADPCM per channel) and writes both channels into
    /// the bounded 0x3C00-byte movie ring buffers, waiting for consumer space when full.
    /// </summary>
    public void PushMovieSplitAudioChunk(ReadOnlySpan<byte> chunk, Action? onRingFull = null)
    {
        var channels = MovieAudioChunk.Unpack(chunk);
        EnqueueMovieChannels(channels.Left, channels.Right, split: true, onRingFull);
    }

    private void EnqueueMovieChannels(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right, bool split, Action? onRingFull)
    {
        int length = Math.Min(left.Length, right.Length);
        int offset = 0;
        while (offset < length)
        {
            int segment = Math.Min(length - offset, MovieRingCapacityBytes);
            while (true)
            {
                bool pumpOutsideLock = false;
                lock (_gate)
                {
                    var m = _movie ??= CreateMovieStreamLocked(MovieLeftVoiceMask, MovieRightVoiceMask, MovieMode4Pitch, 0);
                    if (m.Stopped) return;
                    long free = MovieRingCapacityBytes - (m.RingWriteBytes - m.RingReadBytes);
                    if (free >= segment)
                    {
                        WriteRingLocked(m.LeftRing, m.RingWriteBytes, left.Slice(offset, segment));
                        WriteRingLocked(m.RightRing, m.RingWriteBytes, right.Slice(offset, segment));
                        m.RingWriteBytes += segment;
                        break;
                    }
                    if (onRingFull == null)
                    {
                        Monitor.Wait(_gate, 5);
                        continue;
                    }
                    pumpOutsideLock = true;
                }
                if (pumpOutsideLock)
                {
                    long beforeRead;
                    lock (_gate) beforeRead = _movie?.RingReadBytes ?? 0;
                    onRingFull!();
                    lock (_gate)
                    {
                        if (_movie == null || _movie.Stopped) return;
                        if (_movie.RingReadBytes == beforeRead && !_movie.KeyedOn)
                            throw new InvalidOperationException("Movie audio ring buffer filled before StartMovieAudio was called.");
                    }
                }
            }
            offset += segment;
        }

        lock (_gate)
        {
            var m = _movie ??= CreateMovieStreamLocked(MovieLeftVoiceMask, MovieRightVoiceMask, MovieMode4Pitch, 0);
            m.ChunksReceived++;
            if (split) m.SplitChunksReceived++;
            else m.OrdinaryChunksReceived++;
            _totalMovieChunksReceived++;
        }
    }

    private static void WriteRingLocked(byte[] ring, long writePos, ReadOnlySpan<byte> source)
    {
        int dstOffset = (int)(writePos % MovieRingCapacityBytes);
        int first = Math.Min(source.Length, MovieRingCapacityBytes - dstOffset);
        source.Slice(0, first).CopyTo(ring.AsSpan(dstOffset, first));
        if (first < source.Length)
            source.Slice(first).CopyTo(ring.AsSpan(0, source.Length - first));
    }

    private static void ReadRingLocked(byte[] ring, long readPos, Span<byte> destination)
    {
        int srcOffset = (int)(readPos % MovieRingCapacityBytes);
        int first = Math.Min(destination.Length, MovieRingCapacityBytes - srcOffset);
        ring.AsSpan(srcOffset, first).CopyTo(destination.Slice(0, first));
        if (first < destination.Length)
            ring.AsSpan(0, destination.Length - first).CopyTo(destination.Slice(first));
    }

    /// <summary>Retail gMovieAudioStart (func_80086DB4, gMovieAudioStart.c:51-84): keys on the
    /// configured movie voice pair (0x400000 | 0x800000).</summary>
    public void StartMovieAudio()
    {
        lock (_gate)
        {
            var m = _movie ??= CreateMovieStreamLocked(MovieLeftVoiceMask, MovieRightVoiceMask, MovieMode4Pitch, 0);
            m.Stopped = false;
            m.KeyedOn = true;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Retail gMovieAudioClockEnable (func_80086F1C, gMovieAudioClockEnable.c:35-38).</summary>
    public void EnableMovieAudioClock()
    {
        lock (_gate)
        {
            var m = _movie ??= CreateMovieStreamLocked(MovieLeftVoiceMask, MovieRightVoiceMask, MovieMode4Pitch, 0);
            m.ClockEnabled = true;
        }
    }

    /// <summary>Retail gMovieAudioClockDisable (func_80086F30, gMovieAudioClockEnable.c:42-45).</summary>
    public void DisableMovieAudioClock()
    {
        lock (_gate)
        {
            if (_movie != null) _movie.ClockEnabled = false;
        }
    }

    /// <summary>Retail gMovieAudioClockRead (func_80086F44, gMovieAudioClockRead.c:36-39): returns
    /// the current audio-derived movie clock in ticks.</summary>
    public uint ReadMovieAudioClock()
    {
        lock (_gate)
            return _movie is { } m ? ReadMovieAudioClockLocked(m) : 0u;
    }

    /// <summary>Waits briefly for <see cref="MixAdditive"/> to advance the movie audio clock.</summary>
    public void WaitForMovieAudioClock()
    {
        lock (_gate)
        {
            if (_movie == null || _movie.Stopped) return;
            Monitor.Wait(_gate, 5);
        }
    }

    /// <summary>Retail gShutdownMovieAudio / gHaltMovieAudioStream (func_80087750 / func_800876EC,
    /// gHaltMovieAudioStream.c:38-44, gShutdownMovieAudio.c:57-78): keys off voices 22 and 23,
    /// disables the movie clock, discards unread ring bytes and wakes any waiter.</summary>
    public void StopMovieAudio()
    {
        lock (_gate)
        {
            if (_movie == null) return;
            _movie.KeyedOn = false;
            _movie.ClockEnabled = false;
            _movie.Stopped = true;
            _movie.RingReadBytes = _movie.RingWriteBytes;
            _movie.DecodedLength = 0;
            _movie.DecodedPosition = 0;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Creates the production <see cref="IMovieAudioClock"/> transport bound to this mixer.</summary>
    public SoundMixerMovieClock CreateMovieAudioClock(int pitch = MovieMode4Pitch, int audioMode = 0, Action? onWait = null) =>
        new(this, pitch, audioMode, onWait);

    private static uint ReadMovieAudioClockLocked(MovieStreamState m)
    {
        ulong playedSamples = (ulong)Math.Max(0.0, m.ConsumedSourceSamples);
        ulong playedAdpcmBytes = (playedSamples * 16UL) / 28UL;
        return ScaleMovieAudioClock(playedAdpcmBytes, m.AudioMode, m.Pitch);
    }

    private bool HasActiveMovieStreamLocked() => _movie is { KeyedOn: true, Stopped: false };

    private static void DecodeNextMovieBlockLocked(MovieStreamState m)
    {
        int available = (int)(m.RingWriteBytes - m.RingReadBytes);
        int toRead = Math.Min(available, MovieTransferBlockBytes) & ~15;
        if (toRead < 16)
        {
            m.DecodedLength = 0;
            m.DecodedPosition = 0;
            return;
        }
        ReadRingLocked(m.LeftRing, m.RingReadBytes, m.ScratchLeft.AsSpan(0, toRead));
        ReadRingLocked(m.RightRing, m.RingReadBytes, m.ScratchRight.AsSpan(0, toRead));
        m.RingReadBytes += toRead;
        m.DecodedLeft = m.LeftAdpcm.Decode(m.ScratchLeft.AsSpan(0, toRead));
        m.DecodedRight = m.RightAdpcm.Decode(m.ScratchRight.AsSpan(0, toRead));
        m.DecodedPosition = m.DecodedLength > 0 ? Math.Max(0.0, m.DecodedPosition - m.DecodedLength) : 0.0;
        m.DecodedLength = m.DecodedLeft.Length;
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
            bool movieActive = HasActiveMovieStreamLocked();
            if (_voices.Count == 0 && !movieActive) return;

            MovieStreamState? movie = movieActive ? _movie : null;
            double movieStep = movie != null
                ? (movie.Pitch * SoundBank.SpuBaseSampleRate / SoundBank.SpuUnityPitch) / OutputSampleRate
                : 0.0;
            // gMovieAudioSetVoiceAttrs.c:80-87: common volume 0x3FFF, left/right channel volume VoiceVolumeBase * 127.
            float movieGain = movie != null ? movie.ChannelVolume / (float)MovieSpuCommonVolume : 0f;

            for (int f = 0; f < frames; f++)
            {
                float left = stereoOutput[f * 2];
                float right = stereoOutput[f * 2 + 1];
                for (int vi = _voices.Count - 1; vi >= 0; vi--)
                {
                    var v = _voices[vi];
                    // A retained D_800A1810 handle whose channel is keyed off is silent: func_800243F8
                    // queued the key-off, but the handle voice itself stays allocated.
                    if (v.EntityLoopStream is not null && !v.EntityLoopPlaying) continue;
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

                if (movie != null)
                {
                    if (movie.DecodedPosition >= movie.DecodedLength)
                        DecodeNextMovieBlockLocked(movie);

                    if (movie.DecodedPosition < movie.DecodedLength)
                    {
                        int idx = (int)movie.DecodedPosition;
                        if (movieStep == 1.0)
                        {
                            left += movie.DecodedLeft[idx] * movieGain;
                            right += movie.DecodedRight[idx] * movieGain;
                        }
                        else
                        {
                            double frac = movie.DecodedPosition - idx;
                            short l0 = movie.DecodedLeft[idx];
                            short l1 = idx + 1 < movie.DecodedLength ? movie.DecodedLeft[idx + 1] : l0;
                            short r0 = movie.DecodedRight[idx];
                            short r1 = idx + 1 < movie.DecodedLength ? movie.DecodedRight[idx + 1] : r0;
                            left += (float)(l0 + (l1 - l0) * frac) * movieGain;
                            right += (float)(r0 + (r1 - r0) * frac) * movieGain;
                        }
                        movie.DecodedPosition += movieStep;
                        // gServiceMovieAudioIrq.c:102-106: retail writes the movie clock word
                        // (gMovieAudioState+0x7B24) only from the SPU IRQ service, and only when the
                        // consumed-bytes table entry is nonzero; on an underrun the service uploads
                        // the embedded fallback silence buffer (:91-97) with no clock entry, so the
                        // clock holds. The consumed count therefore advances only for output frames
                        // that actually mixed decoded samples - advancing it per mixed frame on an
                        // empty ring free-ran the clock ahead of the demux's frame deadlines
                        // (gMovieStreamDemux.c:185-187).
                        movie.ConsumedSourceSamples += movieStep;
                        movie.MixedOutputFrames++;
                    }
                }

                stereoOutput[f * 2] = (short)Math.Clamp((int)MathF.Round(left), short.MinValue, short.MaxValue);
                stereoOutput[f * 2 + 1] = (short)Math.Clamp((int)MathF.Round(right), short.MinValue, short.MaxValue);
            }

            if (movie != null)
                Monitor.PulseAll(_gate);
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

/// <summary>
/// Production <see cref="IMovieAudioClock"/> transport on the <see cref="WveMoviePlayer"/> seam:
/// delivers movie audio chunks directly into <see cref="SoundMixer"/>'s bounded 0x3C00-byte SPU
/// voice 22/23 stream and paces video deadlines off that mixer's audio clock instead of a host timer.
/// </summary>
public sealed class SoundMixerMovieClock : IMovieAudioClock
{
    private readonly Action? _onWait;

    public SoundMixer Mixer { get; }
    public int Pitch { get; }
    public int AudioMode { get; }

    public SoundMixerMovieClock(SoundMixer mixer, int pitch = SoundMixer.MovieMode4Pitch, int audioMode = 0, Action? onWait = null)
    {
        ArgumentNullException.ThrowIfNull(mixer);
        if (pitch <= 0) throw new ArgumentOutOfRangeException(nameof(pitch));
        Mixer = mixer;
        Pitch = pitch;
        AudioMode = audioMode;
        _onWait = onWait;
    }

    public void Reset() => Mixer.InitMovieAudio(SoundMixer.MovieLeftVoiceMask, SoundMixer.MovieRightVoiceMask, Pitch, AudioMode);

    public void PushAudio(ReadOnlyMemory<byte> chunk) => Mixer.PushMovieAudioChunk(chunk.Span, _onWait);

    public void PushSplitAudio(ReadOnlyMemory<byte> chunk) => Mixer.PushMovieSplitAudioChunk(chunk.Span, _onWait);

    public void StartAudio() => Mixer.StartMovieAudio();

    public void EnableClock() => Mixer.EnableMovieAudioClock();

    public void StopAudio() => Mixer.StopMovieAudio();

    public uint Read() => Mixer.ReadMovieAudioClock();

    public void Wait()
    {
        if (_onWait != null) _onWait();
        else Mixer.WaitForMovieAudioClock();
    }
}
