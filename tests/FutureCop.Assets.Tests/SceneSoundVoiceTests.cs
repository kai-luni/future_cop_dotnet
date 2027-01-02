using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 154: deferred Cact scene nodes assign and refresh their positional voice slot
/// (<c>gDrawCellWindowModels.c:236-237</c> -> <c>gAssignSceneSoundVoice</c> / <c>func_8008363C</c>)
/// and release expired/inactive slots (<c>gUpdateSoundSlotTimers</c> / <c>func_8008352C</c>).
/// </summary>
public sealed class SceneSoundVoiceTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;
    private static SoundBank ConftBank() => SoundBank.FromMisFile(Conft);

    private sealed class StubSoundNode : ISceneSoundNode
    {
        public sbyte VoiceSlot { get; set; } = -1;
        public int OwnerId { get; set; }
        public byte VoiceId { get; set; }
        public sbyte SpinUpdate { get; set; }
        public int SoundX { get; set; }
        public int SoundZ { get; set; }
    }

    // ------------------------------------------------ @leaf 8008363C vectors
    // (tests/host/leaf_core_harness.c:245-335, gAssignSceneSoundVoice.c:55-100)

    [Fact]
    public void AssignSceneSoundVoice_MatchesLeaf8008363CVectors()
    {
        int allocCalls = 0;
        int allocRet = 9;
        var allocArgs = new int[5];
        int posCalls = 0;
        var posArgs = new int[5];

        var table = new SceneSoundVoiceTable(
            allocChannel: (sound, ownerKey, x, z, fifth) =>
            {
                allocCalls++;
                allocArgs[0] = sound;
                allocArgs[1] = ownerKey;
                allocArgs[2] = x;
                allocArgs[3] = z;
                allocArgs[4] = fifth;
                return allocRet;
            },
            setChannelPosition: (ownerKey, x, z, fourth, voice) =>
            {
                posCalls++;
                posArgs[0] = ownerKey;
                posArgs[1] = x;
                posArgs[2] = z;
                posArgs[3] = fourth;
                posArgs[4] = voice;
            },
            isChannelActive: (_, _) => 0,
            stopChannel: (_, _) => { });

        var obj = new StubSoundNode();

        // No free slot: nothing allocated, slots untouched.
        for (int i = 0; i < SceneSoundVoiceTable.SlotCount; i++)
            table.Slots[i] = new SceneVoiceSlot { Timer = unchecked((short)0xA5A5), Voice = unchecked((sbyte)0xA5) };
        table.FreeMask = 0;
        obj.VoiceSlot = -1;
        allocCalls = 0;
        allocRet = 9;
        table.Assign(obj);
        Assert.Equal(0, allocCalls);
        Assert.Equal(-1, obj.VoiceSlot);
        for (int i = 0; i < SceneSoundVoiceTable.SlotCount; i++)
        {
            Assert.Null(table.Slots[i].Owner);
            Assert.Equal(unchecked((short)0xA5A5), table.Slots[i].Timer);
            Assert.Equal(unchecked((sbyte)0xA5), table.Slots[i].Voice);
        }

        // Free bits 5 and 7 (0xA0): bit 5 is taken, timer 300, slot 7 untouched.
        table.FreeMask = 0xA0u;
        obj.VoiceSlot = -1;
        obj.VoiceId = 0x21;
        obj.OwnerId = 0x0123;
        obj.SoundX = 1000;
        obj.SoundZ = -2000;
        allocCalls = 0;
        allocRet = 9;
        table.Assign(obj);
        Assert.Equal(1, allocCalls);
        Assert.Equal(0x21, allocArgs[0]);
        Assert.Equal(0x40000123, allocArgs[1]);
        Assert.Equal(1000, allocArgs[2]);
        Assert.Equal(-2000, allocArgs[3]);
        Assert.Equal(-1, allocArgs[4]);
        Assert.Equal(0x80u, table.FreeMask);
        Assert.Equal(5, obj.VoiceSlot);
        Assert.Same(obj, table.Slots[5].Owner);
        Assert.Equal((short)300, table.Slots[5].Timer);
        Assert.Equal((sbyte)9, table.Slots[5].Voice);
        Assert.Equal(unchecked((short)0xA5A5), table.Slots[7].Timer);

        // Only bit 31 free (0x80000000u).
        table.FreeMask = 0x80000000u;
        obj.VoiceSlot = -1;
        allocRet = 3;
        table.Assign(obj);
        Assert.Equal(31, obj.VoiceSlot);
        Assert.Equal(0u, table.FreeMask);
        Assert.Equal((sbyte)3, table.Slots[31].Voice);

        // Bit 0 (0xFFFFFFFFu).
        table.FreeMask = uint.MaxValue;
        obj.VoiceSlot = -1;
        table.Assign(obj);
        Assert.Equal(0, obj.VoiceSlot);
        Assert.Equal(0xFFFFFFFEu, table.FreeMask);

        // Allocation fails (-1): slot and mask unchanged.
        table.FreeMask = 0x10u;
        obj.VoiceSlot = -1;
        allocRet = -1;
        table.Assign(obj);
        Assert.Equal(-1, obj.VoiceSlot);
        Assert.Equal(0x10u, table.FreeMask);

        // Refresh without position update (+0x56 == 0).
        table.Slots[3].Timer = 7;
        table.Slots[3].Voice = 0x15;
        obj.VoiceSlot = 3;
        obj.SpinUpdate = 0;
        posCalls = 0;
        allocCalls = 0;
        table.Assign(obj);
        Assert.Equal((short)900, table.Slots[3].Timer);
        Assert.Equal(0, posCalls);
        Assert.Equal(0, allocCalls);

        // Refresh with position update (+0x56 != 0).
        obj.SpinUpdate = 1;
        obj.OwnerId = 0x0456;
        obj.SoundX = 11;
        obj.SoundZ = 22;
        table.Assign(obj);
        Assert.Equal(1, posCalls);
        Assert.Equal(0x40000456, posArgs[0]);
        Assert.Equal(11, posArgs[1]);
        Assert.Equal(22, posArgs[2]);
        Assert.Equal(-1, posArgs[3]);
        Assert.Equal(0x15, posArgs[4]);

        // Slot 0 is a valid existing slot.
        table.FreeMask = uint.MaxValue;
        table.Slots[0].Timer = 1;
        obj.VoiceSlot = 0;
        obj.SpinUpdate = 0;
        allocCalls = 0;
        table.Assign(obj);
        Assert.Equal((short)900, table.Slots[0].Timer);
        Assert.Equal(0, allocCalls);
        Assert.Equal(uint.MaxValue, table.FreeMask);
    }

    // ------------------------------------------------ @leaf 8008352C vectors
    // (tests/host/leaf_hw_free_a_harness.c:1235-1296, gUpdateSoundSlotTimers.c:50-80)

    [Fact]
    public void UpdateSoundSlotTimers_MatchesLeaf8008352CVectors()
    {
        var activeReturns = new Queue<int>();
        var activeOwnerArgs = new List<int>();
        var activeVoiceArgs = new List<int>();
        var stopOwnerArgs = new List<int>();
        var stopVoiceArgs = new List<int>();

        var table = new SceneSoundVoiceTable(
            allocChannel: (_, _, _, _, _) => -1,
            setChannelPosition: (_, _, _, _, _) => { },
            isChannelActive: (ownerKey, voice) =>
            {
                activeOwnerArgs.Add(ownerKey);
                activeVoiceArgs.Add(voice);
                return activeReturns.Count > 0 ? activeReturns.Dequeue() : 0;
            },
            stopChannel: (ownerKey, voice) =>
            {
                stopOwnerArgs.Add(ownerKey);
                stopVoiceArgs.Add(voice);
            });

        // Full mask (0xFFFFFFFF): skips loop entirely.
        table.FreeMask = uint.MaxValue;
        table.Slots[0].Timer = 42;
        table.UpdateTimers(5);
        Assert.Equal((short)42, table.Slots[0].Timer);
        Assert.Empty(activeOwnerArgs);

        // Mask = 0xFFFFFFEA (bits 0, 2, 4 active/unmasked; bits 1, 3, 5..31 masked).
        var actors = new StubSoundNode[6];
        for (int i = 0; i < 6; i++)
        {
            actors[i] = new StubSoundNode
            {
                VoiceSlot = (sbyte)(10 + i),
                OwnerId = 0x100 + i,
            };
            table.Slots[i] = new SceneVoiceSlot
            {
                Owner = actors[i],
                Voice = (sbyte)(i + 3),
            };
        }

        table.FreeMask = 0xFFFFFFEAu;
        table.Slots[0].Timer = 5;    // 5 - 5 = 0 (not < 0): no query
        table.Slots[1].Timer = 20;   // masked: decremented to 15, no query
        table.Slots[2].Timer = 2;    // 2 - 5 = -3 < 0: active ret=1 -> reset 300
        table.Slots[3].Timer = -10;  // masked: decremented to -15, no query
        table.Slots[4].Timer = 1;    // 1 - 5 = -4 < 0: active ret=0x100 -> (u8)==0 -> stop!
        table.Slots[5].Timer = 99;   // beyond highest 0-bit: loop stops before slot 5

        activeReturns.Enqueue(1);
        activeReturns.Enqueue(0x100); // non-zero s32, zero u8!

        table.UpdateTimers(5);

        Assert.Equal((short)0, table.Slots[0].Timer);
        Assert.Equal((short)15, table.Slots[1].Timer);
        Assert.Equal((short)300, table.Slots[2].Timer);
        Assert.Equal((short)-15, table.Slots[3].Timer);
        Assert.Equal((short)-4, table.Slots[4].Timer);
        Assert.Equal((short)99, table.Slots[5].Timer);

        Assert.Equal(new[] { 0x40000102, 0x40000104 }, activeOwnerArgs);
        Assert.Equal(new[] { 5, 7 }, activeVoiceArgs);

        Assert.Equal(new[] { 0x40000104 }, stopOwnerArgs);
        Assert.Equal(new[] { 7 }, stopVoiceArgs);
        Assert.Equal((sbyte)12, actors[2].VoiceSlot);
        Assert.Equal((sbyte)-1, actors[4].VoiceSlot);
        Assert.Equal(0xFFFFFFFAu, table.FreeMask);
    }

    // ------------------------------------------------ Live LevelScene + CONFT regressions

    private static LevelScene CreateConftScene(out SoundMixer mixer)
    {
        var scene = new LevelScene(Conft);
        scene.EnableObjectives();
        mixer = new SoundMixer(ConftBank());
        scene.SfxMixer = mixer;
        return scene;
    }

    [ConftFact]
    public void EligibleConftVoiceNode_AssignsPositionalVoiceAndRefreshesWithoutReallocating()
    {
        var scene = CreateConftScene(out var mixer);
        // CONFT record 143: model 55, Flags 0x42, Voice 84, Spin 0, at (700672, 839674), bucket (5, 6).
        var prop = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 143);
        Assert.Equal((byte)84, prop.Voice);
        Assert.Equal((byte)0, prop.Spin);
        var (sx, sz) = prop.SoundPosition();

        int ground = LevelGround.Height(scene.Map, prop.X, 0x100000, prop.Z, out _);
        scene.AttachWalker(new MechBody { X = prop.X, Y = ground, Z = prop.Z, Form = 0 });
        // Listener offset east of prop 143 within 0x1FFFF so pan & attenuation come from SoundListener.
        scene.SoundListener = () => (sx + 0x800, sz, 0);

        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        var play = Assert.Single(mixer.RecentPlays, p =>
            p.Kind == SoundMixer.SoundPlayKind.Positional && p.SourceX == sx && p.SourceZ == sz);
        Assert.Equal(prop.Voice, play.Id);
        Assert.True(play.Started);
        // Bound D_8009F330 = 0x40 from gInitSoundState (80044F8C.c:48).
        var expectedMix = SpatialSound.ComputeAttenuation(sx, sz, sx + 0x800, sz, 0x40);
        Assert.Equal(expectedMix.Volume, play.Volume);
        Assert.Equal(SpatialSound.ComputePan(expectedMix.Dx, expectedMix.Dz, 0), play.Pan);
        Assert.True(mixer.ActiveVoiceCount > 0);

        var node = scene.FindScenePropVoiceNode(prop);
        Assert.NotNull(node);
        Assert.True(node!.VoiceSlot >= 0);
        int assignedSlot = node.VoiceSlot;
        Assert.Equal((short)300, scene.SceneSoundVoices.Slots[assignedSlot].Timer);
        Assert.Equal(0x40000000 | prop.Id, SceneSoundVoiceTable.MakeOwnerKey(node.OwnerId));
        Assert.Equal(0u, scene.SceneSoundVoices.FreeMask & (1u << assignedSlot));

        // Repeat visit: refreshes the same owner slot to 900 without issuing a second allocation play.
        int playsBeforeRefresh = mixer.RecentPlays.Count;
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        Assert.Equal(playsBeforeRefresh, mixer.RecentPlays.Count);
        Assert.Equal(assignedSlot, node.VoiceSlot);
        Assert.Equal((short)900, scene.SceneSoundVoices.Slots[assignedSlot].Timer);
    }

    [ConftFact]
    public void NodeOutsideEligibleWindow_NeitherRequestsNorRefreshesVoice()
    {
        var scene = CreateConftScene(out var mixer);
        // Prop 86 is at bucket (9, 6); prop 143 is at bucket (5, 6). Placing the walker at prop 143
        // puts prop 143 in the center of the 5x5 cell window (rows 3..7) while prop 86 (row 9) stays
        // outside the eligible window.
        var prop86 = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 86);
        var prop143 = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 143);
        var (sx86, sz86) = prop86.SoundPosition();
        var (sx143, sz143) = prop143.SoundPosition();

        int ground143 = LevelGround.Height(scene.Map, prop143.X, 0x100000, prop143.Z, out _);
        scene.AttachWalker(new MechBody { X = prop143.X, Y = ground143, Z = prop143.Z, Form = 0 });
        scene.SoundListener = () => (sx143, sz143, 0);

        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        // Prop 86 (outside 5x5 cell window) never requested a voice.
        Assert.Null(scene.FindScenePropVoiceNode(prop86));
        Assert.DoesNotContain(mixer.RecentPlays, p => p.SourceX == sx86 && p.SourceZ == sz86);

        // Prop 143 (inside 5x5 cell window) was assigned slot with timer 300.
        var node143 = scene.FindScenePropVoiceNode(prop143);
        Assert.NotNull(node143);
        int slot143 = node143!.VoiceSlot;
        Assert.True(slot143 >= 0);
        Assert.Equal((short)300, scene.SceneSoundVoices.Slots[slot143].Timer);

        // Move walker across the map to prop 86 (bucket (9, 6), window rows 7..11) so prop 143
        // (row 5) leaves the eligible 5x5 window.
        int ground86 = LevelGround.Height(scene.Map, prop86.X, 0x100000, prop86.Z, out _);
        scene.AttachWalker(new MechBody { X = prop86.X, Y = ground86, Z = prop86.Z, Form = 0 });
        int playsBeforeFarRender = mixer.RecentPlays.Count;

        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        // Only newly visible props (like 86/92/94/98 at bucket (9,6)) request a voice; prop 143
        // (outside the window) neither requests nor refreshes its slot.
        Assert.Contains(mixer.RecentPlays.Skip(playsBeforeFarRender), p => p.SourceX == sx86 && p.SourceZ == sz86);
        Assert.DoesNotContain(mixer.RecentPlays.Skip(playsBeforeFarRender), p => p.SourceX == sx143 && p.SourceZ == sz143);
        Assert.Equal((short)300, scene.SceneSoundVoices.Slots[slot143].Timer);
    }

    [ConftFact]
    public void RefreshPositionUpdateGate_RespectsSpinByteOnConftRecords()
    {
        var scene = CreateConftScene(out var mixer);
        // Prop 335: Spin == 16 (+0x56 != 0), Voice == 85, at (983296, 1126786), bucket (7, 8).
        var spinning = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 335);
        Assert.Equal((byte)16, spinning.Spin);
        Assert.Equal((byte)85, spinning.Voice);

        var (sx, sz) = spinning.SoundPosition();
        int ground = LevelGround.Height(scene.Map, spinning.X, 0x100000, spinning.Z, out _);
        scene.AttachWalker(new MechBody { X = spinning.X, Y = ground, Z = spinning.Z, Form = 0 });

        // First render: listener at source (pan = center, full volume).
        scene.SoundListener = () => (sx, sz, 0);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        var spinNode = scene.FindScenePropVoiceNode(spinning)!;
        Assert.NotNull(spinNode);
        int spinSlot = spinNode.VoiceSlot;
        Assert.True(spinSlot >= 0);
        int channelIndex = scene.SceneSoundVoices.Slots[spinSlot].Voice;

        // Isolate prop 335's voice on the mixer and verify centered stereo mix initially.
        var centered = new short[256];
        mixer.MixInto(centered);
        Assert.Contains(centered, static sample => sample != 0);

        // Move listener outside audible range (> 0x1FFFF) and render again.
        // Because Spin != 0 (+0x56 != 0), the refresh branch calls gSetSoundChannelPosition,
        // updating the channel's mix against the listener without reallocating.
        int playsBeforeRefresh = mixer.RecentPlays.Count;
        scene.SoundListener = () => (sx + 0x30000, sz, 0);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        Assert.Equal(playsBeforeRefresh, mixer.RecentPlays.Count);
        Assert.Equal((short)900, scene.SceneSoundVoices.Slots[spinSlot].Timer);
        Assert.False(mixer.IsPositionalChannelActive(channelIndex, sx + 0x30000, sz, 0));

        // Contrast with non-spinning prop 143 (+0x56 == 0): moving listener does NOT trigger
        // SetPositionalChannelPosition on refresh, so the active voice stays unaffected until timer expiry.
        var nonSpinning = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 143);
        Assert.Equal((byte)0, nonSpinning.Spin);
        var (nsx, nsz) = nonSpinning.SoundPosition();
        int nsGround = LevelGround.Height(scene.Map, nonSpinning.X, 0x100000, nonSpinning.Z, out _);
        scene.AttachWalker(new MechBody { X = nonSpinning.X, Y = nsGround, Z = nonSpinning.Z, Form = 0 });
        scene.SoundListener = () => (nsx, nsz, 0);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        int voicesAfterAlloc = mixer.ActiveVoiceCount;
        var nsNode = scene.FindScenePropVoiceNode(nonSpinning)!;
        int nsSlot = nsNode.VoiceSlot;
        Assert.True(voicesAfterAlloc > 0);

        // Refresh prop 143 while listener is far away: +0x56 == 0 skips SetPositionalChannelPosition,
        // so the already-started mixer voice is not torn down during the refresh itself.
        scene.SoundListener = () => (nsx + 0x30000, nsz, 0);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        Assert.Equal((short)900, scene.SceneSoundVoices.Slots[nsSlot].Timer);
        Assert.Equal(voicesAfterAlloc, mixer.ActiveVoiceCount);
    }

    [ConftFact]
    public void TimerExpiry_FreesSlotStopsVoiceAndAllowsLowestSlotReuse()
    {
        var scene = CreateConftScene(out var mixer);
        var prop = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 143);
        var (sx, sz) = prop.SoundPosition();
        int ground = LevelGround.Height(scene.Map, prop.X, 0x100000, prop.Z, out _);
        scene.AttachWalker(new MechBody { X = prop.X, Y = ground, Z = prop.Z, Form = 0 });
        scene.SoundListener = () => (sx, sz, 0);

        // Visit 1: allocate (timer 300). Visit 2: refresh (timer 900).
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        var node = scene.FindScenePropVoiceNode(prop)!;
        int firstSlot = node.VoiceSlot;
        Assert.True(firstSlot >= 0);

        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.Equal((short)900, scene.SceneSoundVoices.Slots[firstSlot].Timer);
        Assert.True(mixer.ActiveVoiceCount > 0);

        // Move walker & listener to prop 121 (bucket (10, 4)): outside prop 143's 5x5 cell window
        // and > 0x1FFFF away (~718,000 world units). Note: prop 121 has Voice == 84 too, so verify
        // specifically prop 143's slot expiry and its stopped channel.
        var prop121 = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 121);
        int farGround = LevelGround.Height(scene.Map, prop121.X, 0x100000, prop121.Z, out _);
        scene.AttachWalker(new MechBody { X = prop121.X, Y = farGround, Z = prop121.Z, Form = 0 });
        scene.SoundListener = () => (prop121.X + 0x40000, prop121.Z, 0);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        // Clear any voice started by prop 121 so MixInto isolates prop 143's voice lifecycle,
        // or check prop 143's slot/channel directly; actually if SoundListener is +0x40000 from prop121,
        // prop 121 is out of range (Started: false) so only prop 143's voice is in _voices!

        // Advance exactly 900 ticks (timer reaches 0, not < 0 yet): slot remains held.
        for (int i = 0; i < 90; i++)
            scene.AdvanceSoloFrame(10, 0, 0, AnalogPad.Digital);

        Assert.Equal((short)0, scene.SceneSoundVoices.Slots[firstSlot].Timer);
        Assert.Equal(firstSlot, node.VoiceSlot);

        // One more tick pushes timer < 0: out-of-range channel is inactive -> slot freed and voice stopped.
        scene.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);

        Assert.Equal((sbyte)-1, node.VoiceSlot);
        Assert.NotEqual(0u, scene.SceneSoundVoices.FreeMask & (1u << firstSlot));
        var silence = new short[256];
        mixer.MixInto(silence);
        Assert.DoesNotContain(silence, static sample => sample != 0);

        // Return to prop 143: freed lowest slot is reused and a fresh positional play is emitted.
        int playsBeforeReturn = mixer.RecentPlays.Count;
        scene.AttachWalker(new MechBody { X = prop.X, Y = ground, Z = prop.Z, Form = 0 });
        scene.SoundListener = () => (sx, sz, 0);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        Assert.True(mixer.RecentPlays.Count > playsBeforeReturn);
        Assert.Equal(firstSlot, node.VoiceSlot);
        Assert.Equal((short)300, scene.SceneSoundVoices.Slots[firstSlot].Timer);
    }

    [ConftFact]
    public void ActiveChannel_ResetsTimerTo300WhenListenerRemainsWithinRange()
    {
        var scene = CreateConftScene(out var mixer);
        var prop = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 143);
        var (sx, sz) = prop.SoundPosition();
        int ground = LevelGround.Height(scene.Map, prop.X, 0x100000, prop.Z, out _);
        scene.AttachWalker(new MechBody { X = prop.X, Y = ground, Z = prop.Z, Form = 0 });
        scene.SoundListener = () => (sx, sz, 0);

        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        var node = scene.FindScenePropVoiceNode(prop)!;
        int slot = node.VoiceSlot;
        Assert.Equal((short)300, scene.SceneSoundVoices.Slots[slot].Timer);

        // Advance 301 ticks without re-rendering: listener is still within 0x1FFFF, so
        // gUpdateSoundSlotTimers resets the slot timer to 300 instead of freeing it.
        for (int i = 0; i < 30; i++)
            scene.AdvanceSoloFrame(10, 0, 0, AnalogPad.Digital);
        scene.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);

        Assert.Equal(slot, node.VoiceSlot);
        Assert.Equal((short)300, scene.SceneSoundVoices.Slots[slot].Timer);
        Assert.True(mixer.ActiveVoiceCount > 0);
    }

    [ConftFact]
    public void ExpiryUsesPreviousAudibleAssignmentWhenListenerMovesOut()
    {
        CheckExpiryBoundary(previouslyAudible: true);
    }

    [ConftFact]
    public void ExpiryUsesPreviousSilentAssignmentWhenListenerMovesIn()
    {
        CheckExpiryBoundary(previouslyAudible: false);
    }

    private static void CheckExpiryBoundary(bool previouslyAudible)
    {
        var scene = CreateConftScene(out var mixer);
        var prop = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 143);
        var (sx, sz) = prop.SoundPosition();
        int ground = LevelGround.Height(scene.Map, prop.X, 0x100000, prop.Z, out _);
        scene.AttachWalker(new MechBody { X = prop.X, Y = ground, Z = prop.Z, Form = 0 });
        int listenerX = sx;
        scene.SoundListener = () => (listenerX, sz, 0);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        var node = scene.FindScenePropVoiceNode(prop)!;
        Assert.NotNull(node);
        int slot = node.VoiceSlot;
        Assert.True(slot >= 0);
        int channel = scene.SceneSoundVoices.Slots[slot].Voice;
        Assert.True(channel >= 0);
        Assert.Same(node, scene.SceneSoundVoices.Slots[slot].Owner);
        Assert.Equal((0x40000000 | prop.Id, prop.Voice), mixer.PositionalChannel(channel));
        Assert.Equal((short)300, scene.SceneSoundVoices.Slots[slot].Timer);

        listenerX = previouslyAudible ? sx : sx + 0x30000;
        for (int i = 0; i < 30; i++)
            scene.AdvanceSoloFrame(10, 0, 0, AnalogPad.Digital);
        Assert.Equal((short)0, scene.SceneSoundVoices.Slots[slot].Timer);
        Assert.Equal(slot, node.VoiceSlot);
        Assert.Same(node, scene.SceneSoundVoices.Slots[slot].Owner);
        Assert.Equal(channel, scene.SceneSoundVoices.Slots[slot].Voice);
        Assert.Equal((0x40000000 | prop.Id, prop.Voice), mixer.PositionalChannel(channel));
        Assert.Equal(previouslyAudible, mixer.IsPositionalChannelActiveSnapshot(channel));
        var voice = mixer.ActiveVoices.Where(v => v.OwnerChannel == channel).ToArray();
        if (previouslyAudible)
            Assert.True(Assert.Single(voice).Priority > 0);
        else
            Assert.Empty(voice);

        // The crossing occurs only on the expiry frame; no render refreshes the slot.
        listenerX = previouslyAudible ? sx + 0x30000 : sx;
        scene.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);
        if (previouslyAudible)
        {
            Assert.Equal(slot, node.VoiceSlot);
            Assert.Same(node, scene.SceneSoundVoices.Slots[slot].Owner);
            Assert.Equal(channel, scene.SceneSoundVoices.Slots[slot].Voice);
            Assert.Equal((short)300, scene.SceneSoundVoices.Slots[slot].Timer);
            Assert.Equal(0u, scene.SceneSoundVoices.FreeMask & (1u << slot));
            Assert.Equal((0x40000000 | prop.Id, prop.Voice), mixer.PositionalChannel(channel));
            Assert.False(mixer.IsPositionalChannelActiveSnapshot(channel));
        }
        else
        {
            Assert.Equal(-1, node.VoiceSlot);
            Assert.NotEqual(0u, scene.SceneSoundVoices.FreeMask & (1u << slot));
            Assert.Null(mixer.PositionalChannel(channel));
        }
        Assert.DoesNotContain(mixer.ActiveVoices, v => v.OwnerChannel == channel);
    }

    [ConftFact]
    public void AllocationRejection_ChannelPoolExhaustionAndInvalidVoiceLeaveSlotFree()
    {
        var bank = ConftBank();
        var mixer = new SoundMixer(bank);

        // Unresolvable voice id (0x45) aborts without claiming a slot.
        var table = new SceneSoundVoiceTable(
            allocChannel: (sound, ownerKey, x, z, _) => mixer.AllocPositionalChannel(sound, ownerKey, x, z, 0, 0, 0),
            setChannelPosition: (_, x, z, _, voice) => mixer.SetPositionalChannelPosition(voice, x, z, 0, 0, 0),
            isChannelActive: (_, voice) => mixer.IsPositionalChannelActive(voice, 0, 0, 0) ? 1 : 0,
            stopChannel: (_, voice) => mixer.StopPositionalChannel(voice));

        var invalid = new StubSoundNode { OwnerId = 1, VoiceId = 0x45, SoundX = 10, SoundZ = 20 };
        table.Assign(invalid);
        Assert.Equal((sbyte)-1, invalid.VoiceSlot);
        Assert.Equal(uint.MaxValue, table.FreeMask);

        // Fill all 30 positional channels (D_800A1160 limit 0x1E = 30).
        for (int i = 0; i < SoundMixer.MaxPositionalChannels; i++)
        {
            int ch = mixer.AllocPositionalChannel(84, 0x40000000 | (i + 10), 0x50000, 0, 0, 0, 0);
            Assert.Equal(i, ch);
        }

        // 31st allocation using valid voice 84 fails channel allocation (-1) and leaves table free mask intact.
        var valid = new StubSoundNode { OwnerId = 99, VoiceId = 84, SoundX = 10, SoundZ = 20 };
        table.Assign(valid);
        Assert.Equal((sbyte)-1, valid.VoiceSlot);
        Assert.Equal(uint.MaxValue, table.FreeMask);
    }
}
