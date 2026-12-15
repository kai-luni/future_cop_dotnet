using FutureCop.Assets;

namespace FutureCop.Game.Mech;

/// <summary>Record func_80053188 hands to the script dispatcher func_8005908C (message 0x0E).</summary>
public readonly record struct MechMessage(int Code, int Id, int Value, int Kind);

/// <summary>
/// The entity header words the rival contact reads: obj + 0x08 id (the damage source of
/// func_80052098:98), obj + 0x1A contact damage and obj + 0x24 flags (the <c>flags &amp; 4</c> skip
/// of func_8005220C:138).
/// </summary>
public readonly record struct MechEntityWords(int Id, int Word1A, int Flags);

/// <summary>
/// Retail PRNG: func_800197A8 gSeedPrng (LCG func_80019720 fills D_800A0480) and the additive
/// lagged-Fibonacci draw func_80019668.
/// </summary>
public sealed class RetailRandom
{
    private int _seed;
    private int _cursor;
    private readonly int[] _state = new int[0x14];

    public RetailRandom(int seed = 0x457) => Seed(seed);

    public void Seed(int seed)
    {
        _seed = seed;
        _cursor = 0x14;
        for (int i = 0; i < 0x14; i++) _state[i] = NextLcg();
        for (int i = 0; i < 0x14; i++) NextLcg(); // D_800A04D0 (gStateEntryTable), unused here
    }

    private int NextLcg()
    {
        unchecked
        {
            uint high = ((uint)_seed >> 16) * 16807;
            uint low = ((uint)_seed & 0xFFFF) * 16807;
            _seed = (int)(low + ((high & 0x7FFF) << 16) + (high >> 15));
            if (_seed < 0) _seed -= 0x7FFFFFFF;
            return _seed;
        }
    }

    /// <summary>func_80019668.</summary>
    public int Next()
    {
        unchecked
        {
            int i = _cursor - 1, j = _cursor + 2;
            if (i < 0) i = 0x13;
            else if (j >= 0x14) j = _cursor - 0x12;
            _cursor = i;
            return _state[i] += _state[j];
        }
    }
}

/// <summary>
/// Global state the walker tick reads besides its own entity: terrain, player count, the session
/// words, invulnerability flags, the pads, the PRNG, the dynamic-object ground hook, and sinks for
/// the side effects that are recorded but not executed here (sounds, script messages, model frames,
/// rumble). Audio playback itself (func_80046E88 / SPU) is not part of the player path.
/// </summary>
public sealed class MechWorld
{
    public MechWorld(LevelMap map) => Map = map;

    public LevelMap Map { get; }
    /// <summary>
    /// D_8009FA0C. 1 selects the solo frame, 2 the split frame of gRunSessionFrame. With 2 the
    /// ticks run the rival branch of func_8005220C (see <see cref="MechContact"/>); the actor
    /// candidate list D_800A8DC0 stays empty, so only the rival pair can report a contact.
    /// </summary>
    public int Players { get; set; } = 1;

    /// <summary>
    /// D_8009FA58[1 - playerIndex]: the other player's body, or null outside a two-player session.
    /// Bound by the viewer once both players exist; the rival test of func_8005220C uses the
    /// coord record that body wrote on its own last tick.
    /// </summary>
    public Func<MechBody, MechBody?>? Rival { get; set; }

    /// <summary>obj + 0x08/+0x1A/+0x24 of a player entity (<see cref="MechEntityWords"/>).</summary>
    public Func<MechBody, MechEntityWords>? EntityWords { get; set; }

    /// <summary>func_80058378 gApplyPlayerHitDamage(target, amount, source) of the rival contact.</summary>
    public Action<MechBody, int, int>? PlayerHit { get; set; }
    /// <summary>gGameSession + 0x08 / + 0x98 per player side (fall-damage divisor, attribute-1 rescue).</summary>
    public int[] SessionMode { get; } = new int[2];
    /// <summary>D_8009FA8C per player side.</summary>
    public bool[] Invulnerable { get; } = new bool[2];
    /// <summary>Pads by port (func_8001E7B8 input).</summary>
    public AnalogPad[] Pads { get; } = { AnalogPad.Centred, AnalogPad.Centred };
    /// <summary>
    /// The mission's primary stream func_80019668. A level hands its one per-level generator here
    /// (todo 246); a standalone world keeps its own default-seeded instance.
    /// </summary>
    public RetailRandom Random { get; set; } = new();
    /// <summary>
    /// The value func_800549F0 holds in $s1 (its entity pointer). func_80067914 reads it as an
    /// uninitialised best distance when the ceiling ray crosses several straight walls in one
    /// sub-tile; any PS1 KSEG0 address is negative, which the default reproduces.
    /// </summary>
    public int EntityRegister { get; set; } = unchecked((int)0x800E0000);
    /// <summary>func_80047088 (sound/stream events of the animation): recorded, not executed.</summary>
    public Action<int>? SoundEvent { get; set; }
    /// <summary>func_8005908C(0x0E, ...) from surface attributes: recorded, not executed.</summary>
    public Action<MechMessage>? ScriptMessage { get; set; }
    /// <summary>func_800175F8(self + 0x28, frame): model frame of the body instance.</summary>
    public Action<int>? ModelFrame { get; set; }
    /// <summary>func_800175F8(companion + 0x28, companion + 0xAC) from func_80055988:247.</summary>
    public Action<int>? CompanionFrame { get; set; }

    /// <summary>
    /// func_8006320C gFindGroundObjectAtPosition over the object queue D_800A31A0 (objects with
    /// flag 0x20000000 and their model boxes). Null = empty queue. Owned by the mission side.
    /// </summary>
    public Func<Vec3, GroundObjectHit?>? GroundObjects { get; set; }

    /// <summary>
    /// func_80046C84(id, unit): non-positional sound effect (0x2A = transformation refused). The
    /// emitting body is the effect's owner (gUpdatePlayerFormAndMotion.c:182 passes <c>obj</c>), and
    /// this world is shared by both players of a split session, so the hook carries it instead of
    /// letting the sink assume the first one; the owner's +0xC1 byte decides the origin pan
    /// (func_800458E8, gComputeSpatialSoundAttenuation.c:69-87).
    /// </summary>
    public Action<MechBody, int>? Sound { get; set; }

    /// <summary>D_800A1810[stream].track, the looping sound bound to each stream (func_800471C4).</summary>
    public int[] LoopingTracks { get; } = new int[2];

    /// <summary>func_80046E88 start (track) and func_800243F8 stop (0xFF) of a stream's looping sound.</summary>
    public Action<int, int>? LoopingSound { get; set; }

    /// <summary>
    /// func_800471C4 gSetEntityLoopingSound(track, unit): no-op for the current track, otherwise the
    /// stream switches to <paramref name="track"/> (0xFF = stop only).
    /// </summary>
    public void SetLoopingSound(int stream, int track)
    {
        if (track == LoopingTracks[stream]) return;
        LoopingTracks[stream] = track;
        LoopingSound?.Invoke(stream, track);
    }

    /// <summary>func_8001E930(unit, flag): small rumble on/off while the form change runs.</summary>
    public Action<int>? Rumble { get; set; }

    /// <summary>D_8009F9A0: an attached entity; non-null keeps func_80055988 from toggling the form.</summary>
    public object? Focus { get; set; }

    /// <summary>func_8004D958(D_8009F9A0): retire the focus entity (Start while it is attached).</summary>
    public Action<object>? RetireEntity { get; set; }
}
