using System.Numerics;
using FutureCop.Game;

namespace FutureCop.View;

/// <summary>
/// Scene node view consumed by <see cref="SceneSoundVoiceTable"/> (<c>SoundObj</c> in
/// <c>gAssignSceneSoundVoice.c:16-27</c>, <c>SndSlotActor</c> in
/// <c>gUpdateSoundSlotTimers.c:4-9</c>).
/// </summary>
internal interface ISceneSoundNode
{
    /// <summary>Assigned slot index in <see cref="SceneSoundVoiceTable"/> (<c>node +0x4B</c>, <c>-1</c> when free).</summary>
    sbyte VoiceSlot { get; set; }

    /// <summary>Retail record id (<c>node +0x54</c>, u16), OR'd with <c>0x40000000</c> as the channel owner key.</summary>
    int OwnerId { get; }

    /// <summary>Positional sound id (<c>node +0x57</c>).</summary>
    byte VoiceId { get; }

    /// <summary>Position-update / spin gate (<c>node +0x56</c>, s8).</summary>
    sbyte SpinUpdate { get; }

    /// <summary>Emitter world X (<c>node +0x34</c>).</summary>
    int SoundX { get; }

    /// <summary>Emitter world Z (<c>node +0x3C</c>).</summary>
    int SoundZ { get; }
}

/// <summary>
/// One slot of the 32-entry emitter voice table <c>D_8009F930</c>
/// (<c>VoiceSlot</c> in <c>gAssignSceneSoundVoice.c:4-9</c>).
/// </summary>
internal struct SceneVoiceSlot
{
    public ISceneSoundNode? Owner;
    public short Timer;
    public sbyte Voice;
}

/// <summary>
/// Port of the 32-slot scene sound voice table <c>D_8009F930</c>:
/// <list type="bullet">
/// <item><description><c>gInitSceneNodeAndVoicePools</c> (<c>func_8008347C</c>, <c>gInitSceneNodeAndVoicePools.c:50-60</c>): initializes the 32-bit free mask to <c>0xFFFFFFFF</c>.</description></item>
/// <item><description><c>gAssignSceneSoundVoice</c> (<c>func_8008363C</c>, <c>gAssignSceneSoundVoice.c:55-100</c>): allocates the lowest free bit with timer <c>300</c>, or refreshes an assigned slot to <c>900</c> with a position update gated by <c>+0x56 != 0</c>.</description></item>
/// <item><description><c>gUpdateSoundSlotTimers</c> (<c>func_8008352C</c>, <c>gUpdateSoundSlotTimers.c:50-80</c>): ticks slot timers by <c>elapsed</c>, resets active timed-out slots to <c>300</c>, and frees inactive ones.</description></item>
/// </list>
/// </summary>
internal sealed class SceneSoundVoiceTable
{
    public const int SlotCount = 32;
    public const short InitialTimer = 300;
    public const short RefreshTimer = 900;
    public const short ActiveResetTimer = 300;
    public const int OwnerKeyFlag = 0x40000000;

    private readonly SceneVoiceSlot[] _slots = new SceneVoiceSlot[SlotCount];
    private readonly Func<byte, int, int, int, int, int> _allocChannel;
    private readonly Action<int, int, int, int, int> _setChannelPosition;
    private readonly Func<int, int, int> _isChannelActive;
    private readonly Action<int, int> _stopChannel;

    public SceneSoundVoiceTable(
        Func<byte, int, int, int, int, int> allocChannel,
        Action<int, int, int, int, int> setChannelPosition,
        Func<int, int, int> isChannelActive,
        Action<int, int> stopChannel)
    {
        _allocChannel = allocChannel ?? throw new ArgumentNullException(nameof(allocChannel));
        _setChannelPosition = setChannelPosition ?? throw new ArgumentNullException(nameof(setChannelPosition));
        _isChannelActive = isChannelActive ?? throw new ArgumentNullException(nameof(isChannelActive));
        _stopChannel = stopChannel ?? throw new ArgumentNullException(nameof(stopChannel));
    }

    /// <summary>32-bit free-slot bitmask (<c>D_8009F930->free</c>); bit <c>i == 1</c> means slot <c>i</c> is free.</summary>
    public uint FreeMask { get; set; } = uint.MaxValue;

    /// <summary>The 32 voice slots (<c>D_8009F930->slots</c>).</summary>
    public SceneVoiceSlot[] Slots => _slots;

    /// <summary>Retail owner key tag: <c>(u16)ownerId | 0x40000000</c> (<c>gAssignSceneSoundVoice.c:72,98</c>).</summary>
    public static int MakeOwnerKey(int ownerId) => (ownerId & 0xFFFF) | OwnerKeyFlag;

    /// <summary>
    /// Allocates or refreshes a scene node's positional voice slot
    /// (<c>gAssignSceneSoundVoice</c>, <c>func_8008363C</c>, <c>gAssignSceneSoundVoice.c:55-100</c>).
    /// </summary>
    public void Assign(ISceneSoundNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (node.VoiceSlot < 0)
        {
            uint free = FreeMask;
            if (free == 0)
                return;

            int ownerKey = MakeOwnerKey(node.OwnerId);
            int voice = _allocChannel(node.VoiceId, ownerKey, node.SoundX, node.SoundZ, -1);
            if (voice < 0)
                return;

            int bit = BitOperations.TrailingZeroCount(free);
            FreeMask = free & ~(1u << bit);
            node.VoiceSlot = (sbyte)bit;
            _slots[bit] = new SceneVoiceSlot
            {
                Owner = node,
                Timer = InitialTimer,
                Voice = unchecked((sbyte)voice),
            };
        }
        else
        {
            int slotIndex = node.VoiceSlot;
            _slots[slotIndex].Timer = RefreshTimer;
            if (node.SpinUpdate != 0)
            {
                int ownerKey = MakeOwnerKey(node.OwnerId);
                _setChannelPosition(ownerKey, node.SoundX, node.SoundZ, -1, _slots[slotIndex].Voice);
            }
        }
    }

    /// <summary>
    /// Decrements slot timers and releases slots whose channel is no longer active
    /// (<c>gUpdateSoundSlotTimers</c>, <c>func_8008352C</c>, <c>gUpdateSoundSlotTimers.c:50-80</c>).
    /// </summary>
    public void UpdateTimers(int elapsed)
    {
        uint bit = 1;
        uint mask = FreeMask;
        uint pending = mask;
        int index = 0;

        if (mask != uint.MaxValue)
        {
            do
            {
                _slots[index].Timer = unchecked((short)(_slots[index].Timer - elapsed));
                if ((pending & bit) == 0)
                {
                    if (_slots[index].Timer < 0)
                    {
                        var owner = _slots[index].Owner;
                        if (owner is not null)
                        {
                            int ownerKey = MakeOwnerKey(owner.OwnerId);
                            sbyte voice = _slots[index].Voice;
                            if ((byte)_isChannelActive(ownerKey, voice) != 0)
                            {
                                _slots[index].Timer = ActiveResetTimer;
                            }
                            else
                            {
                                mask |= bit;
                                owner.VoiceSlot = -1;
                                _stopChannel(ownerKey, voice);
                            }
                        }
                        else
                        {
                            mask |= bit;
                        }
                    }
                }
                pending |= bit;
                bit <<= 1;
                index++;
            } while (pending != uint.MaxValue);
        }

        FreeMask = mask;
    }
}

internal sealed class ScenePropVoiceNode : ISceneSoundNode
{
    private readonly SceneProp _prop;
    private int _soundX;
    private int _soundZ;

    public ScenePropVoiceNode(SceneProp prop)
    {
        _prop = prop;
        (_soundX, _soundZ) = prop.SoundPosition(0);
    }

    public sbyte VoiceSlot { get; set; } = -1;
    public int OwnerId => _prop.Id;
    public byte VoiceId => _prop.Voice;
    public sbyte SpinUpdate => unchecked((sbyte)_prop.Spin);
    public int SoundX => _soundX;
    public int SoundZ => _soundZ;

    public void UpdatePosition(int frameTime)
    {
        if (_prop.Spin != 0)
            (_soundX, _soundZ) = _prop.SoundPosition(frameTime);
    }
}

public sealed partial class LevelScene
{
    private SceneSoundVoiceTable? _sceneSoundVoices;
    private readonly Dictionary<SceneProp, ScenePropVoiceNode> _scenePropVoiceNodes = new();

    internal SceneSoundVoiceTable SceneSoundVoices => _sceneSoundVoices ??= CreateSceneSoundVoiceTable();

    internal ScenePropVoiceNode? FindScenePropVoiceNode(SceneProp prop) =>
        _scenePropVoiceNodes.TryGetValue(prop, out var node) ? node : null;

    private SceneSoundVoiceTable CreateSceneSoundVoiceTable() =>
        new(
            allocChannel: (sound, ownerKey, x, z, _) =>
            {
                if (SfxMixer is not { } mixer) return -1;
                var (lx, lz, langle) = SoundListener?.Invoke() ?? DefaultSoundListener();
                return mixer.AllocPositionalChannel(sound, ownerKey, x, z, lx, lz, langle);
            },
            setChannelPosition: (_, x, z, _, voice) =>
            {
                if (SfxMixer is not { } mixer) return;
                var (lx, lz, langle) = SoundListener?.Invoke() ?? DefaultSoundListener();
                mixer.SetPositionalChannelPosition(voice, x, z, lx, lz, langle);
            },
            isChannelActive: (_, voice) =>
            {
                if (SfxMixer is not { } mixer) return 0;
                var (lx, lz, langle) = SoundListener?.Invoke() ?? DefaultSoundListener();
                return mixer.IsPositionalChannelActive(voice, lx, lz, langle) ? 1 : 0;
            },
            stopChannel: (_, voice) => SfxMixer?.StopPositionalChannel(voice));

    private void AssignSceneSoundVoice(SceneProp prop)
    {
        if (!_scenePropVoiceNodes.TryGetValue(prop, out var node))
        {
            node = new ScenePropVoiceNode(prop);
            _scenePropVoiceNodes[prop] = node;
        }
        node.UpdatePosition(_purchaseFrameTime);
        SceneSoundVoices.Assign(node);
    }

    private void UpdateSceneSoundSlotTimers(int elapsed) =>
        _sceneSoundVoices?.UpdateTimers(elapsed);
}
