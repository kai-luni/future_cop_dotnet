using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 218: per-player gauge edge cues from the 20-byte gauge record (<c>+0x13</c>) and owning
/// player entity (<c>gPlayerEntities[object-&gt;side]</c>), covering <c>func_8005A190</c>
/// (<c>gSetEntityGaugeValue.c</c>), <c>func_8005A154</c> (<c>gPlayGaugeEdgeSound.c</c>), and the
/// production split update in <see cref="LevelScene.AdvanceSplitFrame"/>.
/// </summary>
public sealed class GaugeEdgeCueTests
{
    internal static LevelScene CreateSplitScene(out SoundMixer mixer)
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        // The shipped two-player session stores players 2 / split 1 (gSelectPrecinctAssault2P.c:51-52);
        // that +0x5C word is the one LevelScene.EnableFiring reads, and with it func_80058378:99-109
        // mirrors no hit onto the other player (docs/todo/248). The options keep the boot defaults.
        var session = new PrecinctAssaultSession
        {
            Players = 2,
            Split = 1,
            PlayerOption = WeaponSlots.DefaultDifficulty,
            PlayerOption2 = WeaponSlots.DefaultDifficulty,
        };
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring(session);
        scene.EnableSecondPlayer();
        mixer = new SoundMixer(SoundBank.FromMisFile(mission));
        scene.SfxMixer = mixer;
        return scene;
    }

    private static void StepSplit(LevelScene scene) =>
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

    [Fact]
    public void SetValueMatchesHostLeaf8005A190Vectors()
    {
        // Transferred from tests/host/leaf_fewmore_b_harness.c:597-625 (@leaf 8005A190).
        var gauge = new GaugeEdgeState
        {
            Limit = 80,
            Unk08 = 123,
            Sound = 47,
        };
        const sbyte side = 1;
        int[] playerEntities = { 19, 27 };
        var calls = new List<(byte Id, int Owner)>();

        void Drive(int value) => GaugeEdgeState.SetValue<int>(side, gauge, value, playerEntities,
            (id, owner) => calls.Add((id, owner)));

        int[] inputs = { 80, 25, 5, 0, -7 };
        int[] expectedCounts = { 0, 1, 1, 2, 2 };
        byte[] expectedStates = { 2, 1, 1, 0, 0 };
        int[] expectedValues = { 80, 25, 5, 0, 0 };

        for (int i = 0; i < inputs.Length; i++)
        {
            Drive(inputs[i]);
            Assert.Equal(expectedValues[i], gauge.Value);
            Assert.Equal(expectedStates[i], gauge.State);
            Assert.Equal(expectedCounts[i], calls.Count);
        }

        Assert.Equal(new[] { ((byte)47, 27), ((byte)47, 27) }, calls);
        Assert.Equal(123, gauge.Unk08);
    }

    [Fact]
    public void PlayEdgeSoundMatchesHostLeaf8005A154Vectors()
    {
        // Transferred from tests/host/leaf_ui_r4_harness.c:252-314 (@leaf 8005A154).
        int[] players = { unchecked((int)0x8F123456u), 0x23456789 };

        void Check(sbyte side, byte sound, int expectedOwner)
        {
            byte[] raw = new byte[GaugeEdgeState.RecordSize];
            Array.Fill(raw, (byte)0x5A);
            raw[GaugeEdgeState.SoundOffset] = sound;

            var gauge = GaugeEdgeState.FromTemplate(raw);
            int beforeMax = gauge.Max;
            int beforeValue = gauge.Value;
            int beforeUnk08 = gauge.Unk08;
            int beforeLimit = gauge.Limit;
            byte beforeState = gauge.State;

            var calls = new List<(byte Id, int Owner)>();
            GaugeEdgeState.PlayEdgeSound<int>(side, gauge, players, (id, owner) => calls.Add((id, owner)));

            var call = Assert.Single(calls);
            Assert.Equal(sound, call.Id);
            Assert.Equal(expectedOwner, call.Owner);
            Assert.Equal(beforeMax, gauge.Max);
            Assert.Equal(beforeValue, gauge.Value);
            Assert.Equal(beforeUnk08, gauge.Unk08);
            Assert.Equal(beforeLimit, gauge.Limit);
            Assert.Equal(beforeState, gauge.State);
            Assert.Equal(sound, gauge.Sound);
            Assert.Equal(new[] { unchecked((int)0x8F123456u), 0x23456789 }, players);
        }

        Check(0, 0xE3, unchecked((int)0x8F123456u));
        Check(1, 0x34, 0x23456789);
    }

    [RetailFact]
    public void DefaultTemplateMatchesRetailSlus8009AFA0()
    {
        string exePath = Path.Combine(LevelTerrainTests.FindDisc()!, "SLUS_007.39");
        byte[] exe = File.ReadAllBytes(exePath);
        byte[] retailTemplate = exe.AsSpan(GaugeEdgeState.DefaultTemplateFileOffset, GaugeEdgeState.RecordSize).ToArray();

        Assert.Equal(retailTemplate, GaugeEdgeState.DefaultTemplateBytes);
        var gauge = GaugeEdgeState.FromTemplate(retailTemplate);
        Assert.Equal(0x0E, gauge.Sound);
        Assert.Equal(GaugeEdgeState.DefaultSound, gauge.Sound);
    }

    [ConftFact]
    public void SplitUpdateOnlyP2CrossesLimitThenZeroPlaysTwoP2CuesAndLeavesP1Unchanged()
    {
        var scene = CreateSplitScene(out var mixer);
        var p1 = scene.PlayerUnit!;
        var p2 = scene.SecondPlayerUnit!;
        var cues = new List<(byte Id, PlayerUnit? Owner)>();
        scene.OnPlayerOneShot = (id, owner) => cues.Add((id, owner));

        Assert.Equal(2, scene.PlayerGaugeState);
        Assert.Equal(2, scene.SecondPlayerGaugeState);
        int limit = (int)p2.MaxHealth / 3;

        // Moving P2 to exact limit stays in state 2 with no cue.
        p2.ApplyHit(p2.Health - limit, 0);
        StepSplit(scene);
        Assert.Equal(2, scene.SecondPlayerGaugeState);
        Assert.Equal(2, scene.PlayerGaugeState);
        Assert.Empty(cues);

        // Crossing below limit fires the 1st P2 cue; P1 remains untouched.
        p2.Invulnerability326 = 0;
        p2.ApplyHit(1, 0);
        StepSplit(scene);
        Assert.Equal(1, scene.SecondPlayerGaugeState);
        Assert.Equal(2, scene.PlayerGaugeState);
        Assert.Single(cues);
        Assert.Equal(GaugeEdgeState.DefaultSound, cues[0].Id);
        Assert.Same(p2, cues[0].Owner);

        // Staying positive in state 1 emits no extra cue.
        p2.Invulnerability326 = 0;
        p2.ApplyHit(1, 0);
        StepSplit(scene);
        Assert.Equal(1, scene.SecondPlayerGaugeState);
        Assert.Single(cues);

        // Reaching zero fires the 2nd P2 cue; P1 remains untouched.
        p2.Invulnerability326 = 0;
        p2.ApplyHit(p2.Health, 0);
        StepSplit(scene);
        Assert.Equal(0, scene.SecondPlayerGaugeState);
        Assert.Equal(2, scene.PlayerGaugeState);
        Assert.Equal(2, cues.Count);
        Assert.Equal(GaugeEdgeState.DefaultSound, cues[1].Id);
        Assert.Same(p2, cues[1].Owner);

        // Once negative, the next deferred pass retires P2 and refills health before the player tick
        // republishes the gauge (gProcessDeferredEntityUpdates.c:54-60; gRetirePlayerUnit.c:110-112).
        p2.Invulnerability326 = 0;
        p2.ApplyHit(5, 0);
        StepSplit(scene);
        Assert.True(p2.Dead);
        Assert.Equal(p2.MaxHealth, p2.Health);
        Assert.Equal(2, scene.SecondPlayerGaugeState);
        Assert.Equal(2, scene.PlayerGaugeState);
        Assert.Equal(3, cues.Count);
        Assert.Equal(PlayerUnit.DeathSound, cues[2].Id);
        Assert.Same(p2, cues[2].Owner);

        // Mono playback through SoundMixer recorded both gauge cues.
        Assert.Equal(2, mixer.RecentPlays.Count(p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == GaugeEdgeState.DefaultSound));
    }

    [ConftFact]
    public void SplitUpdateUsesRecordCueByteAndOwnerFollowsSwappedPlayer()
    {
        var scene = CreateSplitScene(out _);
        var p1 = scene.PlayerUnit!;
        var p2 = scene.SecondPlayerUnit!;
        var cues = new List<(byte Id, PlayerUnit? Owner)>();
        scene.OnPlayerOneShot = (id, owner) => cues.Add((id, owner));

        // Synthetic discriminator cue bytes at gauge +0x13 (not the default 0x0E).
        scene.GetPlayerGauge(0).Sound = 0x34;
        scene.GetPlayerGauge(1).Sound = 47;

        // First move only P1 across limit then zero: owner must follow P1 (not a constant P2 slot),
        // cue must be 0x34 from P1's record, and P2's independent state must stay 2.
        int p1Limit = (int)p1.MaxHealth / 3;
        p1.ApplyHit(p1.Health - (p1Limit - 1), 0);
        StepSplit(scene);
        p1.Invulnerability326 = 0;
        p1.ApplyHit(p1.Health, 0);
        StepSplit(scene);

        Assert.Equal(0, scene.PlayerGaugeState);
        Assert.Equal(2, scene.SecondPlayerGaugeState);
        Assert.Equal(2, cues.Count);
        Assert.All(cues, c =>
        {
            Assert.Equal((byte)0x34, c.Id);
            Assert.Same(p1, c.Owner);
        });

        // Now move P2 across limit then zero while P1 stays at 0: independent state still fires
        // both P2 cues with P2's record byte (47) and owner P2 (not constant P1, not shared state).
        cues.Clear();
        int p2Limit = (int)p2.MaxHealth / 3;
        p2.ApplyHit(p2.Health - (p2Limit - 1), 0);
        StepSplit(scene);
        p2.Invulnerability326 = 0;
        p2.ApplyHit(p2.Health, 0);
        StepSplit(scene);

        Assert.Equal(0, scene.SecondPlayerGaugeState);
        Assert.Equal(2, cues.Count);
        Assert.All(cues, c =>
        {
            Assert.Equal((byte)47, c.Id);
            Assert.Same(p2, c.Owner);
        });
    }
}
