using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The player-versus-player contact of todo 248: the rival branch of func_8005220C and
/// func_80052098 with func_80061CAC, func_80058378 and func_80051EB8 below it.
/// tests/golden/mech-contact.vectors is printed by the unchanged decomp units under qemu
/// (tests/host/mech/regen_contact_vectors.sh), never by this port.
/// </summary>
public sealed class MechContactVectorAttribute : TheoryAttribute
{
    public MechContactVectorAttribute()
    {
        if (Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL") == "1") return;
        if (MechContactTests.FindMission() == null)
            Skip = "Retail mission PA/CONFT.MIS is absent.";
    }
}

public sealed class MechContactRetailAttribute : FactAttribute
{
    public MechContactRetailAttribute()
    {
        if (Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL") == "1") return;
        if (MechContactTests.FindMission() == null)
            Skip = "Retail mission PA/CONFT.MIS is absent.";
    }
}

public class MechContactTests
{
    private const int WalkerHeight = 294;

    /// <summary>
    /// The Precinct Assault mission of the two-player session, or null. The contact path reads no
    /// terrain, so the map the walker world is built over is only a host for the bodies.
    /// </summary>
    public static string? FindMission() => LevelSceneRetirementTests.FindMission();

    private static readonly Lazy<LevelMap> Map = new(() => LevelMap.FromMisFile(FindMission()!));

    public sealed record ContactCase(int Line, string Kind, Dictionary<string, int> Inputs,
        Dictionary<string, int> Out)
    {
        public int In(string name) => Inputs[name];
    }

    private static readonly Lazy<List<ContactCase>> Vectors = new(Load);

    private static string VectorPath => Path.Combine(AppContext.BaseDirectory, "golden", "mech-contact.vectors");

    private static List<ContactCase> Load()
    {
        var cases = new List<ContactCase>();
        int n = 0;
        foreach (var raw in File.ReadLines(VectorPath))
        {
            n++;
            var text = raw.Split('#')[0].Trim();
            if (text.Length == 0 || text.StartsWith("MIS ", StringComparison.Ordinal)) continue;
            var tokens = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            Assert.Contains(tokens[0], new[] { "CONTACT", "HITMIRROR" });
            int sep = Array.IndexOf(tokens, "->");
            Assert.True(sep > 0, $"line {n}: missing '->'");
            var input = new Dictionary<string, int>();
            foreach (var token in tokens[1..sep])
            {
                int eq = token.IndexOf('=');
                Assert.True(eq > 0, $"line {n}: token {token} is not name=value");
                input[token[..eq]] = Number(token[(eq + 1)..]);
            }
            var output = new Dictionary<string, int>();
            foreach (var token in tokens[(sep + 1)..])
            {
                int eq = token.IndexOf('=');
                Assert.True(eq > 0, $"line {n}: token {token} is not name=value");
                output[token[..eq]] = Number(token[(eq + 1)..]);
            }
            cases.Add(new ContactCase(n, tokens[0], input, output));
        }
        Assert.NotEmpty(cases);
        return cases;
    }

    private static ContactCase Case(params (string Name, int Value)[] inputs) =>
        new(0, "CONTACT", inputs.ToDictionary(x => x.Name, x => x.Value), new Dictionary<string, int>());

    private static int Number(string t)
    {
        bool neg = t.StartsWith('-');
        if (neg) t = t[1..];
        long v = t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? Convert.ToInt64(t[2..], 16) : long.Parse(t);
        return unchecked((int)(neg ? -v : v));
    }

    public static IEnumerable<object[]> Cases() =>
        Vectors.Value.Where(c => c.Kind == "CONTACT").Select(c => new object[] { c.Line });

    /// <summary>The func_80058378 mirror cases of the same file (the HITMIRROR kind).</summary>
    public static IEnumerable<object[]> MirrorCases() =>
        Vectors.Value.Where(c => c.Kind == "HITMIRROR").Select(c => new object[] { c.Line });

    private static ContactCase At(int line) => Vectors.Value.Single(c => c.Line == line);

    /// <summary>
    /// One player body in the state the harness builds: the transform words, the three radius
    /// words of func_800518A8 and the proxy part record (state + 0x2EC) the case selects.
    /// </summary>
    private static MechBody Body(int x, int y, int z, int radius, int height, int width,
        bool box, bool quarter, int port)
    {
        var body = new MechBody
        {
            X = x, Y = y, Z = z,
            ContactX = x, ContactY = y, ContactZ = z,
            ContactRadius = radius, ContactHeight = (short)height, ContactWidth = (short)width,
            Port = (sbyte)port,
        };
        int[] basis = quarter
            ? new[] { 0, 0, -0x10000, 0, 0x10000, 0, 0x10000, 0, 0 }
            : new[] { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 };
        basis.CopyTo(body.Basis, 0);
        if (box) { for (int i = 3; i < body.ContactPart.Length; i++) body.ContactPart[i] = 32; }
        return body;
    }

    /// <summary>
    /// The harness case: two players, the second one offset by the case delta, the rival carrying
    /// func_80052098's damage word 7 and runtime id 2 (obj +0x1A / +0x08).
    /// </summary>
    private static (MechBody Self, MechBody Rival, MechWorld World, List<(int Amount, int Source)> Hits,
        ContactCase Case) Arrange(ContactCase v)
    {
        bool box = v.In("box") != 0, quarter = v.In("rot") != 0;
        var self = Body(v.In("sx"), v.In("sy"), v.In("sz"), v.In("r"), v.In("h"), v.In("w"), box, quarter, 0);
        var rival = Body(v.In("sx") + v.In("dx"), v.In("sy") + v.In("dy"), v.In("sz") + v.In("dz"),
            v.In("r"), v.In("h"), v.In("w"), box, quarter, 1);
        var world = new MechWorld(Map.Value)
        {
            Players = 2,
            Rival = body => ReferenceEquals(body, self) ? rival : self,
            EntityWords = body => ReferenceEquals(body, rival)
                ? new MechEntityWords(2, 7, v.In("fl"))
                : new MechEntityWords(1, 0, 0),
        };
        var hits = new List<(int, int)>();
        world.PlayerHit = (target, amount, source) =>
        {
            Assert.Same(self, target);
            hits.Add((amount, source));
        };
        return (self, rival, world, hits, v);
    }

    /// <summary>
    /// func_8005220C with two players: the resolve result, the func_80061CAC mask of the pair, the
    /// damage arguments of func_80058378 and the impulse func_80051EB8 leaves behind. The C's
    /// <c>tests</c> count (how often the narrow phase was reached) has no port counterpart.
    /// </summary>
    [MechContactVector, MemberData(nameof(Cases))]
    public void RivalContactMatchesRetail(int line)
    {
        var v = At(line);
        var (self, rival, world, hits, _) = Arrange(v);

        int ret = MechContact.CheckPlayerContactHits(self, world);

        Assert.Equal(v.Out["ret"], ret);
        Assert.True(self.ContactCoord.HasValue, "checkPlayerContactHits must write the info coord");
        // The C counts the narrow phase (tests): a skipped rival, a coarse miss or a zero part
        // record leaves its mask at zero, so only a reached part test carries a value to compare.
        var b = rival.ContactCoord ?? MechContact.InfoCoord(rival);
        uint mask = EntityPairCollision.PartHitMask(self.ContactCoord.Value, b);
        if (v.Out["tests"] != 0) Assert.Equal(unchecked((uint)v.Out["mask"]), mask);
        if (v.Out["hd"] == 0 && v.Out["hs"] == 0) Assert.Empty(hits);
        else Assert.Equal(new[] { (v.Out["hd"], v.Out["hs"]) }, hits);
        Assert.Equal(v.Out["ix"], self.ImpulseX);
        Assert.Equal(v.Out["iz"], self.ImpulseZ);
    }

    /// <summary>
    /// The record state the harness gives every case: the info coord carries the transform of the
    /// body and the one-part proxy model func_800516A0 binds, so func_80061CAC takes mode 3.
    /// </summary>
    [MechContactVector, MemberData(nameof(Cases))]
    public void InfoCoordCarriesTheProxyModelAndTheBodyTransform(int line)
    {
        var v = At(line);
        var (self, _, world, _, _) = Arrange(v);
        MechContact.CheckPlayerContactHits(self, world);
        Assert.True(self.ContactCoord.HasValue, "checkPlayerContactHits must write the info coord");
        var coord = self.ContactCoord.Value;
        var pose = coord.PartPose;
        Assert.True(pose.HasValue);
        Assert.True(pose.Value.Model.UsesCollisionParts);
        Assert.Equal(1, pose.Value.Model.CollisionPartCount);
        Assert.Equal(0x10, pose.Value.Model.CollisionPartStride);
        Assert.Equal(0, pose.Value.Frame);
        Assert.Equal((self.X, self.Y, self.Z),
            (pose.Value.Matrix.Tx, pose.Value.Matrix.Ty, pose.Value.Matrix.Tz));
        Assert.Equal((self.ContactX, self.ContactY, self.ContactZ), (coord.X, coord.Y, coord.Z));
        Assert.Equal(new[] { v.In("r"), v.In("h"), v.In("w") },
            new[] { coord.Radius, (int)coord.Height, (int)coord.Width });
    }

    /// <summary>
    /// func_8005220C:1-3: with one player and the empty candidate list of the port the function
    /// returns before it copies the record, so a solo session keeps the fallback state untouched.
    /// </summary>
    [MechContactRetail]
    public void SoloSessionReturnsBeforeTheRecordCopy()
    {
        var self = Body(0, 0, 0, 1760, WalkerHeight, 25, box: true, quarter: false, port: 0);
        var rival = Body(0, 0, 0, 1760, WalkerHeight, 25, box: true, quarter: false, port: 1);
        var world = new MechWorld(Map.Value) { Players = 1, Rival = _ => rival };
        int hits = 0;
        world.PlayerHit = (_, _, _) => hits++;
        Assert.Equal(0, MechContact.CheckPlayerContactHits(self, world));
        Assert.Null(self.ContactCoord);
        Assert.Equal(0, hits);
    }

    /// <summary>
    /// func_8005220C:138 skips a rival whose obj +0x24 carries bit 2, before func_80052098 runs.
    /// </summary>
    [MechContactRetail]
    public void FlaggedRivalIsSkipped()
    {
        foreach (int flags in new[] { 4, 5, 0x14 })
        {
            var (self, _, world, hits, _) = Arrange(Case(
                ("sx", 0), ("sy", 0), ("sz", 0), ("dx", 0), ("dy", 0), ("dz", 0),
                ("r", 1760), ("h", WalkerHeight), ("w", 25),
                ("box", 1), ("rot", 0), ("fl", flags), ("inv", 0)));
            Assert.Equal(0, MechContact.CheckPlayerContactHits(self, world));
            Assert.Empty(hits);
            Assert.Equal(0, self.ImpulseX);
            Assert.Equal(0, self.ImpulseZ);
        }
    }

    /// <summary>
    /// The zero part record a fresh state block holds is the retail gate: the coarse cylinder of
    /// func_80052098 passes but func_80061CAC (mode 3, one zero-extent box per side) finds no pair,
    /// so two overlapping players take no damage and no push in either form. This is the case the
    /// production two-player session runs.
    /// </summary>
    [MechContactVector, MemberData(nameof(Cases))]
    public void ZeroPartRecordNeverResolves(int line)
    {
        var v = At(line);
        if (v.In("box") != 0) return;
        var (self, _, world, hits, _) = Arrange(v);
        Assert.Equal(0, MechContact.CheckPlayerContactHits(self, world));
        Assert.Empty(hits);
        Assert.Equal((0, 0), (self.ImpulseX, self.ImpulseZ));
    }

    /// <summary>The vector file covers both forms, both part records and the flagged rival.</summary>
    [Fact]
    public void VectorFileCoversBothFormsAndBothPartRecords()
    {
        Assert.Contains(Vectors.Value, c => c.In("h") == WalkerHeight && c.In("box") == 0);
        Assert.Contains(Vectors.Value, c => c.In("h") == WalkerHeight && c.In("box") == 1);
        Assert.Contains(Vectors.Value, c => c.In("h") < WalkerHeight && c.In("box") == 0);
        Assert.Contains(Vectors.Value, c => c.In("h") < WalkerHeight && c.In("box") == 1);
        Assert.Contains(Vectors.Value, c => (c.In("fl") & 4) != 0);
        Assert.Contains(Vectors.Value, c => c.Out["ret"] == 1);
        Assert.Contains(Vectors.Value, c => c.Out["mask"] == unchecked((int)0x80008000));
        // The func_80058378 mirror covers the gate open and closed, one player, an overkill, an
        // amount the health function drops, and both of the partner's own health gates.
        Assert.Contains(Vectors.Value, c => c.Kind == "HITMIRROR" && c.In("pc") >= 2 && c.In("sp") == 0
            && c.In("amt") > 0 && c.Out["h1"] < 100);
        Assert.Contains(Vectors.Value, c => c.Kind == "HITMIRROR" && c.In("sp") != 0 && c.Out["h1"] == 100);
        Assert.Contains(Vectors.Value, c => c.Kind == "HITMIRROR" && c.In("pc") < 2 && c.Out["h1"] == 100);
        Assert.Contains(Vectors.Value, c => c.Kind == "HITMIRROR" && c.In("amt") <= 0 && c.Out["h0"] == 100);
        Assert.Contains(Vectors.Value, c => c.Kind == "HITMIRROR" && c.Out["h0"] < 0 && c.Out["s0"] != 0);
        Assert.Contains(Vectors.Value, c => c.Kind == "HITMIRROR" && c.In("inv1") != 0 && c.Out["h1"] == 100);
        Assert.Contains(Vectors.Value, c => c.Kind == "HITMIRROR" && c.In("t1") != 0 && c.Out["h1"] == 100);
    }

    /// <summary>
    /// func_80058378 (gApplyPlayerHitDamage.c) through the production damage entry
    /// <see cref="PlayerUnit.ApplyHit"/>: the func_80058210 health word, gauge charge and damaged
    /// bit of the hit unit, and its own mirror of the same amount to the other D_8009FA58 entry
    /// while <c>gPlayerCount &gt;= 2</c> and <c>gGameSession-&gt;unk5C == 0</c> (:99-109). The C
    /// calls func_80058210 on the partner, not :78, so the partner gains no damaged bit (f1) and no
    /// source word (s1), and the partner's own health gates decide its share. The replay needs no
    /// archive: the two units and their hooks are the whole input.
    /// </summary>
    [Theory, MemberData(nameof(MirrorCases))]
    public void HitDamageMirrorsToTheOtherPlayer(int line)
    {
        var v = At(line);
        var slots = new PlayerUnit?[2];
        var sharing = new CoOpSharing(v.In("pc"), v.In("sp") != 0);
        for (int slot = 0; slot < 2; slot++)
        {
            int index = slot;
            slots[slot] = new PlayerUnit(index + 1, 0, 0, index * 1024, 100, new PlayerUnitHooks
            {
                PlayerEntities = slots,
                Sharing = () => sharing,
                // D_8009FA8C[(info + 0xC1) of the damaged unit]: only the partner's flag is a case input.
                Invulnerable = unit => ReferenceEquals(unit, slots[1]) && v.In("inv1") != 0,
            })
            {
                SlotC1 = (byte)index,
            };
        }
        slots[1]!.Invulnerability326 = (short)v.In("t1");

        slots[0]!.ApplyHit(v.In("amt"), unchecked((uint)v.In("src")));

        Assert.Equal(v.Out["h0"], (int)slots[0]!.Health);
        Assert.Equal(v.Out["h1"], (int)slots[1]!.Health);
        Assert.Equal(v.Out["g0"], slots[0]!.GaugeCharge);
        Assert.Equal(v.Out["g1"], slots[1]!.GaugeCharge);
        Assert.Equal(unchecked((uint)v.Out["f0"]) & LiveEntity.DamagedFlag,
            slots[0]!.Flags & LiveEntity.DamagedFlag);
        Assert.Equal(unchecked((uint)v.Out["f1"]) & LiveEntity.DamagedFlag,
            slots[1]!.Flags & LiveEntity.DamagedFlag);
        Assert.Equal(unchecked((uint)v.Out["s0"]), slots[0]!.SourceUnitWord);
        Assert.Equal(unchecked((uint)v.Out["s1"]), slots[1]!.SourceUnitWord);
    }

    private static LevelScene SplitScene()
    {
        var scene = new LevelScene(FindMission()!);
        scene.EnableMechMovement();
        scene.EnableSecondPlayer();
        Assert.Equal(2, scene.WalkerWorld!.Players);
        return scene;
    }

    private static void SplitFrame(LevelScene scene, uint flags = 0) =>
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, flags, AnalogPad.Digital, 0, AnalogPad.Digital);

    /// <summary>
    /// func_80055988:177-251 of player 1 in a split session: the L1 + R1 chord starts the
    /// transform, the held lock walks state + 0xBC to 0x10000 and func_800518A8 writes the hover
    /// contact words on the way.
    /// </summary>
    private static void MorphToHover(LevelScene scene, MechBody body)
    {
        scene.HeldPadWord = MechPlayer.FormChord;
        SplitFrame(scene, MechPlayer.FormChord);
        scene.HeldPadWord = 0;
        for (int step = 0; step < 400 && body.Lock != 0; step++) SplitFrame(scene);
        Assert.Equal(1, body.Form);
        Assert.Equal(0, body.Lock);
    }

    /// <summary>
    /// The production two-player frame: both player bodies write the info coord func_8005220C
    /// copies, so both carry the proxy model and their own transform after a split frame. The
    /// port-only pass-through fallback left the record unwritten.
    /// </summary>
    [MechContactRetail]
    public void SplitSessionWritesBothInfoCoords()
    {
        var scene = SplitScene();
        var first = scene.Walker!;
        var second = scene.SecondPlayer!;
        for (int i = 0; i < 2; i++) SplitFrame(scene);

        foreach (var body in new[] { first, second })
        {
            Assert.True(body.ContactCoord.HasValue, "the split frame must write the info coord");
            var coord = body.ContactCoord.Value;
            var pose = coord.PartPose;
            Assert.True(pose.HasValue);
            Assert.True(pose.Value.Model.UsesCollisionParts);
            Assert.Equal(1, pose.Value.Model.CollisionPartCount);
            Assert.Equal(0x10, pose.Value.Model.CollisionPartStride);
            // The record is written inside the last substep and the centre is refreshed after the
            // tick (func_800588D4:286), so it trails the body by at most one frame.
            Assert.InRange(Math.Abs(pose.Value.Matrix.Tx - body.X), 0, 0x2000);
            Assert.InRange(Math.Abs(pose.Value.Matrix.Ty - body.Y), 0, 0x2000);
            Assert.InRange(Math.Abs(pose.Value.Matrix.Tz - body.Z), 0, 0x2000);
            Assert.InRange(Math.Abs(coord.X - body.ContactX), 0, 0x2000);
            Assert.Equal(WalkerHeight, coord.Height);
            Assert.NotEqual(0, coord.Width);
        }
        Assert.Equal(0, first.ContactPart[0]);
    }

    /// <summary>
    /// Driving player 1 into player 2 in a production split session: the retail record resolves no
    /// pair (see <see cref="ZeroPartRecordNeverResolves"/>), so neither body is damaged and neither
    /// gains an impulse in either form, while both records keep tracking their bodies.
    /// </summary>
    [MechContactRetail]
    public void OverlappingPlayersTakeNoDamageInEitherForm()
    {
        foreach (bool hover in new[] { false, true })
        {
            var scene = SplitScene();
            var first = scene.Walker!;
            var second = scene.SecondPlayer!;
            if (hover) MorphToHover(scene, first);
            int healthOne = scene.PlayerUnit!.Health;
            int healthTwo = scene.SecondPlayerUnit!.Health;

            second.X = first.X + 0x100;
            second.Y = first.Y;
            second.Z = first.Z;
            scene.SecondPlayerUnit.WorldX = second.X;
            scene.SecondPlayerUnit.WorldY = second.Y;
            scene.SecondPlayerUnit.WorldZ = second.Z;
            for (int i = 0; i < 4; i++) SplitFrame(scene);

            Assert.Equal(healthOne, scene.PlayerUnit.Health);
            Assert.Equal(healthTwo, scene.SecondPlayerUnit.Health);
            Assert.Equal((0, 0), (first.ImpulseX, first.ImpulseZ));
            Assert.Equal((0, 0), (second.ImpulseX, second.ImpulseZ));
            Assert.True(first.ContactCoord.HasValue);
            Assert.True(second.ContactCoord.HasValue);
        }
    }

    /// <summary>
    /// func_80058378:99-109 mirrors an amount to the other D_8009FA58 entry only while
    /// <c>gPlayerCount &gt;= 2</c> and <c>gGameSession-&gt;unk5C == 0</c>. The shipped two-player
    /// session of the package is Precinct Assault: its selector stores players 2 / split 1
    /// (gSelectPrecinctAssault2P.c:51-52), which is the session word
    /// <c>LevelScene.EnableFiring</c> reads (LevelScene.cs:551), so the gate stays closed and a hit
    /// on player 1 leaves player 2 whole - as retail resolves it in that mode. The co-operative
    /// selector that stores split 0 (gSelectCrimeWar2P.c:50-51) is ported by todo 270 and pinned by
    /// <see cref="CoOpSessionMirrorsTheDamageToThePartner"/>.
    /// </summary>
    [MechContactRetail]
    public void ShippedTwoPlayerSessionDoesNotMirrorDamage()
    {
        var frontEnd = new PrecinctAssaultFrontEnd();
        frontEnd.SelectPrecinctAssault2P(3);
        Assert.Equal(2, frontEnd.Session.Players);
        Assert.Equal(1, frontEnd.Session.Split);

        // The call order of MenuFlow.StartScene: EnableFiring(session), then EnableSecondPlayer.
        var scene = new LevelScene(FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring(frontEnd.Session);
        scene.EnableSecondPlayer();
        Assert.Equal(2, scene.WalkerWorld!.Players);

        int healthOne = scene.PlayerUnit!.Health;
        int healthTwo = scene.SecondPlayerUnit!.Health;
        scene.PlayerUnit.ApplyHit(5, 0x8001);

        Assert.Equal(healthOne - 5, scene.PlayerUnit.Health);
        Assert.Equal(healthTwo, scene.SecondPlayerUnit.Health);
    }

    /// <summary>
    /// The co-operative entry of the front end (func_8007A450 gSelectCrimeWar2P, gSelectCrimeWar2P.c:50-51:
    /// players 2, split 0) is the session word func_80058378:99 reads as
    /// <c>gGameSession-&gt;unk5C == 0</c>: a hit on player 1 also runs func_80058210 on player 2,
    /// and a hit on player 2 on player 1 (the index rule skips the damaged slot), while the partner
    /// gains neither the damaged bit nor the source word. The scene is started in the MenuFlow order
    /// (EnableFiring(session), then EnableSecondPlayer); MenuFlow has no Crime War level start yet
    /// (docs/todo/270), so the package's two-player level is the host of that session.
    /// </summary>
    [MechContactRetail]
    public void CoOpSessionMirrorsTheDamageToThePartner()
    {
        var frontEnd = new PrecinctAssaultFrontEnd();
        frontEnd.SelectCrimeWar2P(3);
        Assert.Equal(2, frontEnd.Session.Players);
        Assert.Equal(0, frontEnd.Session.Split);

        var scene = new LevelScene(FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring(frontEnd.Session);
        scene.EnableSecondPlayer();
        Assert.Equal(2, scene.WalkerWorld!.Players);

        var first = scene.PlayerUnit!;
        var second = scene.SecondPlayerUnit!;
        int healthOne = first.Health;
        int healthTwo = second.Health;
        int chargeOne = first.GaugeCharge;
        int chargeTwo = second.GaugeCharge;

        // gApplyPlayerHitDamage.c:78 then :99-109: the amount reaches both players. This is the entry
        // LevelScene binds to the rival contact (MechWorld.PlayerHit).
        first.ApplyHit(5, 0x8001);

        Assert.Equal(healthOne - 5, first.Health);
        Assert.Equal(healthTwo - 5, second.Health);
        Assert.True(second.GaugeCharge > chargeTwo, "the partner must run the func_80058210 charge");
        Assert.True(first.GaugeCharge > chargeOne);
        Assert.Equal(0u, second.SourceUnitWord);
        Assert.Equal(0u, second.Flags & LiveEntity.DamagedFlag);
        Assert.NotEqual(0u, first.Flags & LiveEntity.DamagedFlag);

        // The same mirror from the other slot: info+0xC1 == 1 skips index 1, so player 1 takes it.
        int oneAfterFirst = first.Health;
        int twoAfterFirst = second.Health;
        second.ApplyHit(7, 0x8002);

        Assert.Equal(twoAfterFirst - 7, second.Health);
        Assert.Equal(oneAfterFirst - 7, first.Health);
        Assert.Equal(0u, first.SourceUnitWord);
    }
}
