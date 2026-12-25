using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 344 residual: selectors 1-5 of the base message-12 field query
/// (<c>gEntityBaseHandler.c:101-102</c> -> <c>gQueryBaseEntityField</c>, <c>func_8002AB8C</c>,
/// <c>gQueryBaseEntityField.c:61-94</c>). Selectors 1/2/3/4 read the s32 words at
/// +0x50/+0x54/+0x58/+0x84 and selector 5 is the two-player surface distance of :72-85
/// (func_8001A4E8 on the +0x5C vectors, minus both +0x68 radii, minimum kept, sign cleared).
/// The C leaf fixture is <c>tests/host/leaf_fewmore_b_harness.c:54-76</c> (@leaf 8002AB8C) of the
/// decompilation repository; docs/todo/344-base-entity-health-group-and-team-queries.md.
/// </summary>
public sealed class BaseEntityFieldSelectorTests
{
    /// <summary>Message 12 of the base handler (<c>gEntityBaseHandler.c:101-102</c>).</summary>
    private const int FieldQueryMessage = 12;

    /// <summary>
    /// A concrete base-delegating receiver carrying the exact words of the C leaf fixture
    /// (<c>leaf_fewmore_b_harness.c:60-67</c>): unk1C = -312, unk50 = 11, unk54 = 22, unk58 = -33,
    /// unk84 = -44, unk17 = 250, unk18 = 131, unk68 = 7 and the +0x5C vector at the origin.
    /// </summary>
    private sealed class FixtureEntity : LiveEntity
    {
        public override int RecordId => 245;
        public override int DispatchType => 11;
        public override (int X, int Z) GroundPosition => (11, -33);   // +0x50 / +0x58
        public override int Word54 => 22;                              // +0x54
        public override int Word84 => -44;                             // +0x84
        public override CollisionCoord? PairCoord { get; } = new CollisionCoord(0, 0, 0, 7, 0, 0);
        public override int HandleMessage(int message, EntityWorld world, object? data) =>
            BaseHandler(message, this, world, data);
    }

    /// <summary>
    /// The world with the D_8009FA58 adapter bound to the C leaf fixture's two players
    /// (<c>leaf_fewmore_b_harness.c:69-73</c>): slot 0 at (-40, 0, 0) radius 2, slot 1 at
    /// (0, 0, 30) radius 6.
    /// </summary>
    private static EntityWorld FixtureWorld()
    {
        var world = new EntityWorld();
        world.PlayerEntitySlot = slot => slot switch
        {
            0 => new PlayerQuerySlot(-40, 0, 0, 2),
            1 => new PlayerQuerySlot(0, 0, 30, 6),
            _ => null,
        };
        return world;
    }

    /// <summary>
    /// Transfers the host cases of <c>leaf_fewmore_b_harness.c:66-76</c> through the production
    /// message-12 handler: selectors 0-4 and 7/8 answer the fixture words (-312, 11, 22, -33, -44,
    /// 250, 131), selector 5 answers 17 (the nearer of the two players supplies the surface
    /// distance), the unsupported selectors 6/9 and any other answer 0, and no field changes.
    /// </summary>
    [Fact]
    public void SelectorsZeroThroughNine_MatchTheCLeafFixture_WithoutSideEffects()
    {
        var world = FixtureWorld();
        var entity = new FixtureEntity { Health = -312, MaxHealth = -312, Group17 = 250, Team18 = 131 };
        world.Spawn(entity);

        Assert.Equal(-312, entity.HandleMessage(FieldQueryMessage, world, 0)); // :62-63
        Assert.Equal(11, entity.HandleMessage(FieldQueryMessage, world, 1));   // :64-65, +0x50
        Assert.Equal(22, entity.HandleMessage(FieldQueryMessage, world, 2));   // :66-67, +0x54
        Assert.Equal(-33, entity.HandleMessage(FieldQueryMessage, world, 3));  // :68-69, +0x58
        Assert.Equal(-44, entity.HandleMessage(FieldQueryMessage, world, 4)); // :70-71, +0x84
        Assert.Equal(17, entity.HandleMessage(FieldQueryMessage, world, 5));   // :72-85
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, 6));    // :90-93
        Assert.Equal(250, entity.HandleMessage(FieldQueryMessage, world, 7)); // :86-87
        Assert.Equal(131, entity.HandleMessage(FieldQueryMessage, world, 8)); // :88-89
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, 9));    // :90-93
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, 10));
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, -1));
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, null));

        // No side effects (:48-49): the queries change no field of the object or the player table.
        Assert.Equal(-312, entity.Health);
        Assert.Equal(-312, entity.MaxHealth);
        Assert.Equal(250, entity.Group17);
        Assert.Equal(131, entity.Team18);
        Assert.Equal((11, -33), entity.GroundPosition);
        Assert.Equal(22, entity.Word54);
        Assert.Equal(-44, entity.Word84);
    }

    /// <summary>
    /// The selector-5 arm of <c>gQueryBaseEntityField.c:72-85</c>: both D_8009FA58 entries are
    /// iterated in slot order, the distance func_8001A4E8 between the +0x5C vectors minus both
    /// +0x68 radii keeps the minimum (:77-81), and the result returns with its sign cleared
    /// (<c>min - ((min &gt;&gt; 31) &amp; min)</c>, :83) - an overlapping gap answers 0. Moving
    /// slot 0 from -40 to -8 (the host's second case, <c>leaf_fewmore_b_harness.c:74-75</c>)
    /// makes its gap -1, so the minimum goes negative and the answer clamps to 0.
    /// </summary>
    [Fact]
    public void SelectorFive_IteratesBothPlayerSlots_KeepsTheMinimumAndClearsTheSign()
    {
        var world = new EntityWorld();
        int slot0X = -40;
        world.PlayerEntitySlot = slot => slot switch
        {
            0 => new PlayerQuerySlot(slot0X, 0, 0, 2),
            1 => new PlayerQuerySlot(0, 0, 30, 6),
            _ => null,
        };
        var entity = new FixtureEntity { Health = 1 };
        world.Spawn(entity);

        // Slot 0 gap: |0-(-40)| - (7+2) = 31; slot 1 gap: 30 - (7+6) = 17 -> min 17.
        Assert.Equal(17, entity.HandleMessage(FieldQueryMessage, world, 5));
        // Slot 0 nearer than slot 1: the minimum follows the nearer slot.
        slot0X = -10; // gap 10 - 9 = 1
        Assert.Equal(1, entity.HandleMessage(FieldQueryMessage, world, 5));
        // Overlap: gap -1 -> sign cleared to 0 (the host's clamped case).
        slot0X = -8; // gap 8 - 9 = -1
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, 5));
        // A deep overlap still clamps to 0, never negative.
        slot0X = 0; // gap 0 - 9 = -9
        Assert.Equal(0, entity.HandleMessage(FieldQueryMessage, world, 5));
        // No side effects on the object's own radius word.
        Assert.Equal(7, entity.PairCoord!.Value.Radius);
    }

    /// <summary>
    /// The solo second slot of D_8009FA58: retail leaves <c>gPlayerEntities[1]</c> null (cleared by
    /// gRetireAndFreeAllEntities, written only by gInitPlayerUnit's slot registration) and
    /// func_8002AB8C dereferences both entries unconditionally (asm 0x8002AC20-0x8002AC64), reading
    /// the null page at absolute 0x5C/0x68 - contents outside the port's evidence. The port refuses
    /// the read instead of inventing a value; no shipped script issues selector 5 (todo 344 census).
    /// </summary>
    [Fact]
    public void SelectorFive_WithAnEmptySecondSlot_RefusesTheNullPageRead()
    {
        var world = new EntityWorld();
        world.PlayerEntitySlot = slot => slot == 0 ? new PlayerQuerySlot(-40, 0, 0, 2) : null;
        var entity = new FixtureEntity { Health = 1 };
        world.Spawn(entity);

        Assert.Throws<InvalidOperationException>(
            () => entity.HandleMessage(FieldQueryMessage, world, 5));

        // A world without the adapter at all answers null for both slots and refuses the same way.
        var unbound = new EntityWorld();
        unbound.Spawn(entity);
        Assert.Throws<InvalidOperationException>(
            () => entity.HandleMessage(FieldQueryMessage, unbound, 5));

        // The other selectors never touch the player table.
        Assert.Equal(11, entity.HandleMessage(FieldQueryMessage, unbound, 1));
        Assert.Equal(1, entity.HandleMessage(FieldQueryMessage, unbound, 0));
    }

    /// <summary>
    /// The production tag route of the same query: gSendMessageByTag (func_8004DE80) walks
    /// D_8009FA40 in list order and sends message 12 to the first +0x14 match, so selectors 1-5
    /// answer through <see cref="EntityWorld.SendMessageByTag"/> exactly as through the direct
    /// handler, and a tag without a match answers 0.
    /// </summary>
    [Fact]
    public void SendMessageByTag_DeliversSelectorsOneThroughFiveToTheFirstMatch()
    {
        var world = FixtureWorld();
        var entity = new FixtureEntity { Health = -312, Group17 = 250, Team18 = 131 };
        world.Spawn(entity);

        Assert.Equal(11, world.SendMessageByTag(245, 1));
        Assert.Equal(22, world.SendMessageByTag(245, 2));
        Assert.Equal(-33, world.SendMessageByTag(245, 3));
        Assert.Equal(-44, world.SendMessageByTag(245, 4));
        Assert.Equal(17, world.SendMessageByTag(245, 5));
        Assert.Equal(0, world.SendMessageByTag(0xBEEF, 1)); // no match answers 0
    }

    /// <summary>
    /// The RPNS op-47 route of the same query (80069D68.c:372-378): with the tag in <c>b</c> the
    /// first matching entity answers through gSendMessageByTag and the VM pushes the signed
    /// answer; with <c>b == 0</c> the script-owning entity answers itself. The script pushes the
    /// tag, then the selector, then op 47 stores the answer in var 60.
    /// </summary>
    [Fact]
    public void RpnsOp47_PushesTheSelectorAnswerThroughTheProductionCallbacks()
    {
        var world = FixtureWorld();
        var entity = new FixtureEntity { Health = -312, Group17 = 250, Team18 = 131 };
        world.Spawn(entity);

        var state = new RpnsVmState();
        // The LevelScene wiring (LevelScene.cs, the op-47 comment block): a zero tag asks the
        // script-owning entity itself, any other tag the first D_8009FA40 match.
        state.OnSelfMessageQuery = (owner, arg) =>
            owner is null ? 0 : owner.HandleMessage(FieldQueryMessage, world, arg);
        state.OnQueryMessageByTag = (tag, arg) => world.SendMessageByTag(tag, arg);

        // push 245 (op 3, 16-bit immediate, high byte first), push 2 (op 0x80|2), op 47,
        // var60 = answer, stop.
        byte[] script = { 0x03, 0x00, 0xF5, 0x82, 0x2F, 0xBC, 0x20, 0x00 };
        Assert.Equal(1, RpnsScriptVm.Execute(script, state, arg1: 0, arg2: -1, entity));
        Assert.Equal(22, state.ScriptVars[60]); // selector 2 of tag 245 -> +0x54 = 22

        // b == 0: the script-owning entity answers itself (selector 4 -> +0x84 = -44).
        byte[] selfScript = { 0x80, 0x84, 0x2F, 0xBC, 0x20, 0x00 }; // push 0 (tag), push 4, op 47
        Assert.Equal(1, RpnsScriptVm.Execute(selfScript, state, arg1: 0, arg2: -1, entity));
        Assert.Equal(-44, state.ScriptVars[60]);
    }

    /// <summary>PA/CONFT.MIS, the mission of the actor-245 routing tests.</summary>
    private const string Conft = "PA/CONFT.MIS";

    /// <summary>CW/M2C.MIS, a Crime War mission with a second player actor for split scenes.</summary>
    private const string M2C = "CW/M2C.MIS";

    /// <summary>
    /// The production player adapter on a solo scene: the level scene binds
    /// <see cref="EntityWorld.PlayerEntitySlot"/> to its real <c>_playerEntitySlots</c>, slot 0
    /// answers the live player unit and slot 1 is empty (solo), so selector 5 through the
    /// production message-12 handler refuses the null-page read while selectors 1-3 answer the
    /// queried entity's real position words.
    /// </summary>
    [MissionFact(Conft)]
    public void LevelSceneSolo_BindsTheRealPlayerSlots_AndRefusesTheEmptySecondSlot()
    {
        string mission = RetailMissions.Find(Conft)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var world = scene.Entities!;

        Assert.NotNull(world.PlayerEntitySlot);       // the scene bound the real adapter
        Assert.NotNull(world.PlayerEntitySlot(0));    // slot 0 is the real player unit
        Assert.Null(world.PlayerEntitySlot(1));       // solo leaves the second entry empty

        var actor = world.Units.OfType<CactType11Entity>().Single(e => e.RecordId == 245);
        Assert.Equal(actor.X, actor.HandleMessage(FieldQueryMessage, world, 1)); // +0x50
        Assert.Equal(actor.Y, actor.HandleMessage(FieldQueryMessage, world, 2)); // +0x54
        Assert.Equal(actor.Z, actor.HandleMessage(FieldQueryMessage, world, 3)); // +0x58
        Assert.Throws<InvalidOperationException>(
            () => actor.HandleMessage(FieldQueryMessage, world, 5));
    }

    /// <summary>
    /// The production player adapter on a split scene: both D_8009FA58 entries are the scene's
    /// real player units, and selector 5 through the production message-12 handler answers the
    /// cleared minimum gap to the nearer slot - recomputed here independently from the adapter's
    /// own outputs (largest axis delta plus a quarter of the other two, minus both radii, sign
    /// cleared) - and follows the nearer slot when the first player walks away.
    /// </summary>
    [MissionFact(M2C)]
    public void LevelSceneSplit_SelectorFiveUsesBothRealPlayerSlots()
    {
        string mission = RetailMissions.Find(M2C)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        var frontEnd = new PrecinctAssaultFrontEnd();
        frontEnd.SelectCrimeWar2P(3);
        scene.EnableFiring(frontEnd.Session);
        scene.EnableSecondPlayer();
        var world = scene.Entities!;

        Assert.NotNull(world.PlayerEntitySlot(0));
        Assert.NotNull(world.PlayerEntitySlot(1));   // split fills the second entry

        var probe = new FixtureEntity { Health = 1 };
        world.Spawn(probe);

        var before0 = world.PlayerEntitySlot(0)!.Value;
        int expected = ExpectedGap(probe, before0, world.PlayerEntitySlot(1)!.Value);
        Assert.Equal(expected, probe.HandleMessage(FieldQueryMessage, world, 5));

        // The adapter reads live coordinates: walking the first player moves slot 0's answer,
        // and the query follows the recomputed minimum over both real slots.
        var walker = scene.Walker!;
        walker.X = unchecked(walker.X + 0x4000000);
        var after0 = world.PlayerEntitySlot(0)!.Value;
        Assert.NotEqual(before0.X, after0.X);
        int expectedMoved = ExpectedGap(probe, after0, world.PlayerEntitySlot(1)!.Value);
        Assert.Equal(expectedMoved, probe.HandleMessage(FieldQueryMessage, world, 5));
    }

    /// <summary>
    /// The selector-5 arithmetic written out independently of the production code:
    /// func_8001A4E8 (largest absolute axis delta plus a quarter of the other two) between the
    /// +0x5C vectors, minus both +0x68 radii, minimum over the two slots, sign cleared.
    /// </summary>
    private static int ExpectedGap(FixtureEntity probe, PlayerQuerySlot a, PlayerQuerySlot b)
    {
        var self = probe.PairCoord!.Value;
        int gapA = Approx(self.X - a.X, self.Y - a.Y, self.Z - a.Z) - (self.Radius + a.Radius);
        int gapB = Approx(self.X - b.X, self.Y - b.Y, self.Z - b.Z) - (self.Radius + b.Radius);
        int min = Math.Min(gapA, gapB);
        return min - ((min >> 31) & min);
    }

    private static int Approx(int dx, int dy, int dz)
    {
        int x = Math.Abs(dx), y = Math.Abs(dy), z = Math.Abs(dz);
        if (x < y) (x, y) = (y, x);
        if (x < z) (x, z) = (z, x);
        return x + ((y + z) >> 2);
    }
}
