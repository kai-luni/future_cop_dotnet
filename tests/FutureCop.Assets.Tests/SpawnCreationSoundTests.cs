using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 132: the spawn-table creation sound, the <c>soundId11 != 0</c> tail of
/// gSpawnObjectFromTable (func_8003E984, <c>gSpawnObjectFromTable.c:424-478</c>). The object's
/// <c>+0x11</c> byte comes from the spawn definition's <c>+0x16</c> byte
/// (<c>gInitSpawnMotionState.c:94</c>), so the sound id is read from the D_800A7040 record payload.
///
/// The production test drives the player retirement of a CONFT scene: gRetirePlayerUnit.c:98-99
/// spawns columns 3 and 9 of bank 1 at the player, the scene records them on the shared
/// gSpawnTypeAtOwner queue, <see cref="LevelEnemyFire"/> drains it on the next frame and the scene
/// plays the creation sound through its own <see cref="LevelScene.SfxMixer"/>. No test step calls
/// the sound producer or sets the sound id.
/// </summary>
public sealed class SpawnCreationSoundTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;

    private static LevelScene StartScene()
    {
        var scene = new LevelScene(Conft) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        return scene;
    }

    private static void Frame(LevelScene scene)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, PadButtons.None, PadMapping.Default);
        uint translated = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
        scene.HeldButtons = PadButtons.None;
        scene.HeldPadWord = translated;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, translated, AnalogPad.Digital);
    }

    /// <summary>D_800A7040[row][column] as installed last in file order (gInstallSpawnRecord replaces the slot).</summary>
    private static SpawnTableRecord? InstalledRecord(int row, byte column) =>
        EnemySpawnTable.ScanBankRecords(File.ReadAllBytes(Conft), row).LastOrDefault(r => r.Column == column);

    [ConftFact]
    public void PlayerRetirementDebrisPlaysItsCreationSoundPositionallyAtTheDeathPosition()
    {
        // Retail data: bank-1 column 3 (gRetirePlayerUnit.c:98) carries definition +0x16 = 0x19,
        // column 9 (:99) carries 0 - the same retirement spawns both producer branches: a non-zero
        // id plays once, a zero id emits nothing (gSpawnObjectFromTable.c:424).
        var owner = Assert.IsType<SpawnTableRecord>(InstalledRecord(1, LevelScene.RetireDebrisColumnOwner));
        var child = Assert.IsType<SpawnTableRecord>(InstalledRecord(1, LevelScene.RetireDebrisColumnChild));
        byte expected = SpawnCreationSound.SoundIdOf(owner.Payload);
        Assert.Equal(0x19, expected);
        Assert.Equal(0, SpawnCreationSound.SoundIdOf(child.Payload));
        // Neither column is a player-relative type, so retail takes the positional call (:473).
        Assert.False(SpawnCreationSound.IsPlayerRelativeType(LevelScene.RetireDebrisColumnOwner));
        Assert.False(SpawnCreationSound.IsPlayerRelativeType(LevelScene.RetireDebrisColumnChild));

        var scene = StartScene();
        var bank = SoundBank.FromMisFile(Conft);
        Assert.NotNull(bank.LookupEffect(expected));
        var mixer = new SoundMixer(bank);
        scene.SfxMixer = mixer;
        Assert.NotNull(scene.EnemyFire);
        var unit = Assert.IsType<PlayerUnit>(scene.PlayerUnit);
        Frame(scene);
        int x = unit.WorldX, z = unit.WorldZ;
        // Listener 0x800 east of the death position: the sound must be panned by its source.
        scene.SoundListener = () => (x + 0x800, z, 0);
        int before = mixer.RecentPlays.Count;

        Assert.Equal(1, unit.Retire());
        Frame(scene);

        var atDeath = mixer.RecentPlays.Skip(before).Where(p =>
            p.Kind == SoundMixer.SoundPlayKind.Positional && (p.SourceX, p.SourceZ) == (x, z)).ToArray();
        // Changed expectation: this asserted a single sound. gSpawnObjectFromTable.c:486-502 spawns
        // the definition's child type (+0x15) recursively with the same parent, and column 3's child
        // is column 6 (kind 0x57, +0x24 = 0, no 0x800 flag) with soundId11 0x26, so retail plays two
        // creation sounds at the death position, parent first (:424 runs before :500). Column 9
        // names child 8 but its +0x24 word is non-zero (0x8000), which stops the immediate chain
        // (:490-492), so it still plays nothing.
        Assert.Equal(6, owner.ChildColumn);
        var chained = Assert.IsType<SpawnTableRecord>(InstalledRecord(1, 6));
        Assert.Equal(0x26, SpawnCreationSound.SoundIdOf(chained.Payload));
        Assert.Equal(8, child.ChildColumn);
        Assert.NotEqual(0, BitConverter.ToInt32(child.Payload, 0x24));
        Assert.Equal(new[] { expected, (byte)0x26 }, atDeath.Select(p => (byte)p.Id).ToArray());
        Assert.All(atDeath, p => Assert.True(p.Started));
        var play = atDeath[0];
        Assert.True(play.Started);
        Assert.True(mixer.ActiveVoiceCount > 0, "the creation sound did not drain into a mixer voice");
        Assert.True(play.Volume < 0x7F, $"volume {play.Volume} should be attenuated by the 0x800 offset");
        Assert.Equal(SpatialSound.ComputePan(-0x800, 0, 0), play.Pan);

        // One spawn, one sound: the drained queue does not replay it on later frames.
        Frame(scene);
        Assert.Single(mixer.RecentPlays.Skip(before).Where(p =>
            p.Kind == SoundMixer.SoundPlayKind.Positional && p.Id == expected && (p.SourceX, p.SourceZ) == (x, z)));
        Assert.Single(mixer.RecentPlays.Skip(before).Where(p =>
            p.Kind == SoundMixer.SoundPlayKind.Positional && p.Id == 0x26 && (p.SourceX, p.SourceZ) == (x, z)));
    }

    // ------------------------------------------------ gSpawnObjectFromTable.c:424-478 branch table
    // Logic vectors for the branch the shipped enemy-fire and retirement spawns never reach: no
    // shipped row-0 enemy column in 0x3D..0x44 / 0x64..0x76 carries a non-zero +0x16 byte (M4A1's
    // 0x64 is the only one in range and its id is 0). These pin the retail branch order, not wiring.

    private static (List<(int Id, int Player)> NonPositional, List<(int Id, int X, int Z, int Arg)> Positional)
        Run(int type, byte id, (int, int, int) anchor, int count, (int, int, int) p1, (int, int, int)? p2)
    {
        var non = new List<(int, int)>();
        var pos = new List<(int, int, int, int)>();
        SpawnCreationSound.Emit(type, id, anchor, count, p1, p2,
            (s, p) => non.Add((s, p)), (s, sx, sz, arg) => pos.Add((s, sx, sz, arg)));
        return (non, pos);
    }

    [Theory]
    [InlineData(0x3C, false)]
    [InlineData(0x3D, true)]
    [InlineData(0x44, true)]
    [InlineData(0x45, false)]
    [InlineData(0x63, false)]
    [InlineData(0x64, true)]
    [InlineData(0x76, true)]
    [InlineData(0x77, false)]
    public void PlayerRelativeTypeRangesMatchTheRetailBounds(int type, bool relative) =>
        Assert.Equal(relative, SpawnCreationSound.IsPlayerRelativeType(type));

    [Fact]
    public void ZeroSoundIdEmitsNothingOnEitherBranch()
    {
        foreach (int type in new[] { 3, 0x3D, 0x64 })
        {
            var (non, pos) = Run(type, 0, (1, 2, 3), 1, (1, 2, 3), null);
            Assert.Empty(non);
            Assert.Empty(pos);
        }
    }

    [Fact]
    public void PositionalTypesPlayAtTheAnchorXzWithChannelMinusOne()
    {
        var (non, pos) = Run(3, 0x19, (0x12345, 0x777, -0x5432), 1, (0, 0, 0), null);
        Assert.Empty(non);
        Assert.Equal(new[] { (0x19, 0x12345, -0x5432, -1) }, pos);
    }

    [Fact]
    public void SinglePlayerNonPositionalIsGatedAt0x1FFFF()
    {
        // gApproxVectorLength: max + (mid + min) / 4 - an axis-aligned delta is its own length.
        Assert.Equal(new[] { (0x10, 0) }, Run(0x64, 0x10, (0x1FFFF, 0, 0), 1, (0, 0, 0), null).NonPositional);
        var far = Run(0x64, 0x10, (0x20000, 0, 0), 1, (0, 0, 0), null);
        Assert.Empty(far.NonPositional);
        Assert.Empty(far.Positional);
    }

    [Fact]
    public void MinimumWordAnchorPlaysOneNonPositionalCueThroughTheWrappedLength()
    {
        // gSpawnObjectFromTable.c:457-469 measures anchor - player with gApproxVectorLength
        // and compares the signed return with 0x1FFFF (:468-471). The PS1 negu wraps
        // int.MinValue (asm/us/main.s:12098-12110), so the anchor (int.MinValue,0,0) against
        // a player at zero yields -536870912, which passes the signed <= 0x1FFFF gate and
        // plays exactly one non-positional cue with no positional call. The positive 0x20000
        // out-of-range control stays silent in SinglePlayerNonPositionalIsGatedAt0x1FFFF.
        var (non, pos) = Run(0x64, 0x10, (int.MinValue, 0, 0), 1, (0, 0, 0), null);
        Assert.Equal(new[] { (0x10, 0) }, non);
        Assert.Empty(pos);
    }

    [Fact]
    public void TwoPlayerNonPositionalOnlyPlaysWhenTheFirstPlayerIsStrictlyNearer()
    {
        // :449-455 (asm 8003F078-8003F0A8): dist < dist2 first; then P1 within range, else P2
        // within range. When P2 is nearer or equal, nothing plays at all.
        Assert.Equal(new[] { (0x10, 0) },
            Run(0x3D, 0x10, (0, 0, 0), 2, (0x100, 0, 0), (0x200, 0, 0)).NonPositional);
        Assert.Empty(Run(0x3D, 0x10, (0, 0, 0), 2, (0x200, 0, 0), (0x100, 0, 0)).NonPositional);
        Assert.Empty(Run(0x3D, 0x10, (0, 0, 0), 2, (0x100, 0, 0), (0x100, 0, 0)).NonPositional);
        Assert.Empty(Run(0x3D, 0x10, (0, 0, 0), 2, (0x20000, 0, 0), (0x30000, 0, 0)).NonPositional);
    }
}
