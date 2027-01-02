using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class PlayerLockAndWeaponActionTests
{
    private static MenuFlow StartMission()
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        string disc = Path.GetDirectoryName(Path.GetDirectoryName(mission))!;
        var flow = new MenuFlow(Path.Combine(disc, "CW", "FE.MIS"), SceneKind.Level,
            TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        foreach (uint key in new uint[] { 116, 116, 36, 36, 36, 36, 36 })
            flow.HandleKey(key);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        var walker = flow.Level!.Walker!;
        walker.Angle = 0;
        walker.AxisX = 0;
        walker.AxisZ = 0x10000;
        return flow;
    }

    private static void Frame(LevelScene level, uint pad = 0) =>
        level.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, pad, AnalogPad.Digital);

    [ConftTheory]
    [InlineData(0x05, 0x0D)]
    [InlineData(0x12, 0x11)]
    [InlineData(0x22, 0x05)]
    [InlineData(0x23, 0x0F)]
    [InlineData(0x24, 0x09)]
    public void ShippedActionConsumesAmmoAndDispatches(int id, int action)
    {
        var scene = StartMission().Level!;
        var weapons = scene.Weapons!;
        weapons.Equip(new byte[] { (byte)id, 1, 0 });
        int before = weapons.Slots.CounterOf(0, out bool reserve);
        Assert.Equal(action, weapons.RecordOf(0)!.Half(reserve).Action);
        Frame(scene, WeaponInput.PrimaryMask);
        Assert.Equal(before - 1, weapons.Slots.CounterOf(0, out _));
        Assert.Equal(weapons.RecordOf(0)!.Half(reserve).SoundId,
            Assert.Single(weapons.DrainSoundEvents()).SoundId);
        if (action is 5 or 9)
        {
            var shot = Assert.Single(weapons.Shots);
            Assert.Equal(action, shot.Definition.Action);
            if (action == 5) Assert.Equal(new[] { 0, 0, 0x10000 }, shot.Direction);
            else
            {
                var (x, y, z) = shot.Muzzle;
                var half = shot.Definition;
                var expected = LobMotion.Solve(half.SpeedWord << 4, new[] { x, y, z },
                    new[] { x, y, z + 0x10000 }, half.ArcWord << 4);
                MechMath.Normalize(expected);
                Assert.Equal(expected, shot.Direction);
            }

            var spawn = shot.Position.ToArray();
            scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
            Assert.NotEqual(spawn, shot.Position); // Kind 15 integrates gravity even from zero velocity.

        }
        else
        {
            Assert.Empty(weapons.Shots);
            if (action == 0x0F)
            {
                var cellEvent = Assert.Single(weapons.EffectSpawns);
                Assert.Equal((0xAA, 0x5C, 300), (cellEvent.Column, cellEvent.Kind, cellEvent.ParamWord));
            }
            else if (action == 0x0D)
            {
                Assert.True(weapons.DomeActive);
                scene.AdvanceSoloFrame(61, 0, WeaponInput.PrimaryMask, AnalogPad.Digital);
                Assert.False(weapons.DomeActive);
            }
            else if (action == 0x11)
            {
                var attachment = Assert.Single(weapons.EffectSpawns);
                // Bank-1 column 0x64 installs as kind 0x57 under retail loading (the reassembly: the
                // standalone-Cact kind-0x59 record routes to row 0, gLoadActorChunk.c:121-144).
                Assert.Equal((0x64, 0x57, 0x96), (attachment.Column, attachment.Kind, attachment.LifetimeTicks));
            }
        }
    }

    /// <summary>
    /// The three row lists of the loadout screen for a Precinct Assault session: gGameSession +0x5C
    /// == 1 swaps the special column to the four-row list and drops the heavy column to four rows
    /// (gInitSelectionIndices.c:53-60). Values are the retail row addresses of D_8009C030..D_8009C090.
    /// </summary>
    private static (uint Items, byte Count) LoadoutColumn(int column) => column switch
    {
        0 => (PrecinctAssaultData.LoadoutList0Address, 5),
        1 => (PrecinctAssaultData.LoadoutList1Address, 4),
        _ => (PrecinctAssaultData.LoadoutList2SplitOnAddress, 4),
    };

    private static int RowOf(uint list, byte value)
    {
        for (int row = 0; row < 5; row++)
            if (PrecinctAssaultData.LoadoutRowValue(list, row) == value) return row;
        return -1;
    }

    /// <summary>
    /// The shipped loadout rows carry all five ids, and every PA mission record lets the row be
    /// selected: unpacked from the retail row block and the mission records, not from a decoded
    /// script. The five rows are the select the player confirms (gFinalizeMissionLoadout.c:83-88).
    /// </summary>
    [ConftFact]
    public void LoadoutRowsOfferEveryShippedWeaponAndTheMissionLimitsAllowTheRow()
    {
        var file = new MisFile(LevelSceneRetirementTests.FindMission()!);
        var registry = WeaponCatalog.LoadRegistry(file);

        // D_8009B4E4 +0x19..+0x1B of the five Precinct Assault mission records
        // (D_8009B72C = { 3, 7, 10, 15, 6 }), the upper bound gInitSelectionIndices.c:72-84 clamps to.
        var limits = PrecinctAssaultData.MissionList(PrecinctAssaultData.PrecinctAssaultMissionListAddress)
            .Select(index => PrecinctAssaultData.MissionRecords[index])
            .Select(r => new[] { r.LoadoutMax0, r.LoadoutMax1, r.LoadoutMax2 })
            .ToArray();
        Assert.Equal(5, limits.Length);
        Assert.All(limits, l => Assert.Equal(new byte[] { 4, 3, 3 }, l));

        var shipped = new (int Id, int Column, int Row, int Action)[]
        {
            (0x05, 0, 0, 0x0D), (0x12, 1, 2, 0x11), (0x22, 2, 2, 0x05),
            (0x23, 2, 3, 0x0F), (0x24, 2, 0, 0x09),
        };
        foreach (var (id, column, row, action) in shipped)
        {
            var (items, count) = LoadoutColumn(column);
            Assert.True(row < count, $"id 0x{id:X2} row {row} is outside the {count}-row column");
            Assert.All(limits, l => Assert.True(row <= l[column],
                $"id 0x{id:X2} row {row} exceeds the column limit {l[column]}"));
            Assert.Equal((byte)id, PrecinctAssaultData.LoadoutRowValue(items, row));
            // The row byte is the id gResetPlayerWeaponLoadout hands to gRegistryFind.
            Assert.True(registry.ContainsKey((byte)id));
            Assert.Equal(action, registry[(byte)id].HalfA.Action);
        }

        // The split-off (Crime War) special list puts 0x23 on row 4, one past the PA limit of 3, so
        // the row only exists in the four-row list a PA session selects.
        Assert.Equal(4, RowOf(PrecinctAssaultData.LoadoutList2SplitOffAddress, 0x23));
    }

    /// <summary>
    /// Row 0 of a column - the row of ids 0x05 and 0x24 - only reaches the confirm while the column's
    /// unlock word is set: gInitSelectionIndices.c:70-84 puts the minimum at 1 otherwise and lifts an
    /// out-of-range start to it. The rows 1..3 ids are confirmed with and without the unlock. The
    /// restore is what a fresh profile reads, since gApplyPasswordUnlocks.c:222-227 and the profile
    /// load are the only writers of gGameSession +0x8C/+0x90/+0x94.
    /// </summary>
    [ConftFact]
    public void RowZeroOfAColumnOnlyReachesTheConfirmWithTheColumnUnlock()
    {
        var frontEnd = new PrecinctAssaultFrontEnd();
        frontEnd.SelectPrecinctAssault1P(3);
        frontEnd.ActiveMenu = PrecinctAssaultMenus.LevelSelect;
        frontEnd.HandleProfileListItem(3);
        frontEnd.HandleProfileListItem(3);
        frontEnd.ActiveMenu = PrecinctAssaultMenus.Loadout1P;
        Assert.Equal(1, frontEnd.Session.Split);

        foreach (var (id, column, row) in new[] { (0x05, 0, 0), (0x12, 1, 2), (0x24, 2, 0), (0x23, 2, 3) })
        {
            for (int c = 0; c < 3; c++) frontEnd.Session.LoadoutColumnUnlocked[c] = 0;
            frontEnd.Session.Loadout[column] = id;
            frontEnd.InitSelectionIndices();
            Assert.Equal(1, (int)frontEnd.LoadoutTable[column].Min);
            Assert.Equal((sbyte)Math.Max(row, 1), frontEnd.LoadoutSelection[column, 0]);
            if (row > 0) Assert.Equal(id, Confirmed(frontEnd, column));
            else Assert.NotEqual(id, Confirmed(frontEnd, column));

            frontEnd.Session.LoadoutColumnUnlocked[column] = 1;
            frontEnd.Session.Loadout[column] = id;
            frontEnd.InitSelectionIndices();
            Assert.Equal(0, (int)frontEnd.LoadoutTable[column].Min);
            Assert.Equal((sbyte)row, frontEnd.LoadoutSelection[column, 0]);
            Assert.Equal(id, Confirmed(frontEnd, column));
        }

        static int Confirmed(PrecinctAssaultFrontEnd fe, int column)
        {
            fe.FinalizeMissionLoadout(3, 0);
            Assert.Equal(5, fe.ScreenState);
            return fe.Session.Loadout[column];
        }
    }

    /// <summary>
    /// The loadout the host confirms reaches the live slot and fires there: the row is written into
    /// gGameSession +0x28..+0x30 (gFinalizeMissionLoadout.c:83-88), copied into the player block at
    /// +0x90 (gResetActorAndPlaceView.c:224-235), resolved by gResetPlayerWeaponLoadout.c:77-112 and
    /// dispatched by the solo frame. Two ids sit on row 0, which the row cursor only wraps to while
    /// the column's unlock word (gGameSession +0x8C/+0x90/+0x94, gApplyPasswordUnlocks.c:222-227) is
    /// set - gInitSelectionIndices.c:70-84 keeps the minimum at 1 otherwise.
    /// </summary>
    [ConftTheory]
    [InlineData(0x05, 0, 0, 0x0D)]
    [InlineData(0x12, 1, 2, 0x11)]
    [InlineData(0x22, 2, 2, 0x05)]
    [InlineData(0x23, 2, 3, 0x0F)]
    [InlineData(0x24, 2, 0, 0x09)]
    public void ConfirmedLoadoutRowEquipsTheShippedIdAndTheSoloFrameFiresIt(int id, int column, int row,
        int action)
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 2, beforeStart: frontEnd =>
        {
            // The unlock word opens row 0 of this column (the row of ids 0x05 and 0x24); the
            // selection then sits on that row the way the host's cursor leaves it.
            frontEnd.Session.LoadoutColumnUnlocked[column] = 1;
            frontEnd.LoadoutSelection[column, 0] = (sbyte)row;
        });
        var scene = flow.Level!;
        var weapons = scene.Weapons!;
        Assert.Equal(id, flow.FrontEnd.Session.Loadout[column]);
        Assert.Equal((byte)id, weapons.Slots.SlotIds[column]);
        Assert.Equal(action, weapons.RecordOf(column)!.HalfA.Action);

        int before = weapons.Slots.CounterOf(column, out _);
        uint mask = column switch
        {
            0 => WeaponInput.PrimaryMask,
            1 => WeaponInput.SecondaryMask,
            _ => WeaponInput.WeaponMask, // slot 2 fires while the weapon button phase is held
        };
        for (int i = 0; i < 3 && weapons.Slots.CounterOf(column, out _) == before; i++) Frame(scene, mask);
        Assert.Equal(before - 1, weapons.Slots.CounterOf(column, out _));
        switch (action)
        {
            case 5:
            case 9:
                Assert.Equal(action, Assert.Single(weapons.Shots).Definition.Action);
                break;
            case 0x0D:
                Assert.True(weapons.DomeActive);
                break;
            case 0x0F:
                Assert.Equal((0xAA, 0x5C, 300),
                    (Assert.Single(weapons.EffectSpawns).Column, weapons.EffectSpawns[0].Kind,
                        weapons.EffectSpawns[0].ParamWord));
                break;
            default:
                // Action 0x11: bank-1 column 0x64 is the kind-0x57 record under retail loading
                // (the reassembly; the raw scan had bled a kind-0x59 record into the cell).
                Assert.Equal((0x64, 0x57, 0x96),
                    (Assert.Single(weapons.EffectSpawns).Column, weapons.EffectSpawns[0].Kind,
                        weapons.EffectSpawns[0].LifetimeTicks));
                break;
        }
    }

    [ConftFact]
    public void LiveLockSlewsBothArmsAndFeedsMenuHud()
    {
        var flow = StartMission();
        var scene = flow.Level!;
        var walker = scene.Walker!;
        var neutral = scene.Parts[1].Matrix.W.ToArray();
        // Keep the test independent of the level's build order: place an opposing live entity
        // inside the acquisition cone but above and near the edge of the arm's aim arc.
        var target = new CaptureObjective(0x7000, walker.X + 13000, walker.Y + 80000,
            walker.Z + 64000, 1, 2, 0, 0, 0, 0, 0, team: 0x7F, flags: 0, health: 500);
        scene.Entities!.Spawn(target);
        Frame(scene);
        Assert.Equal((target.X, target.Y, target.Z), scene.HudLockedTarget);
        Assert.Equal(ScriptRender.Rotation(24, -24, 0).W, scene.Parts[1].Matrix.W);

        for (int i = 0; i < 16; i++) Frame(scene);
        Assert.Equal(ScriptRender.Rotation(128, -400, 0).W, scene.Parts[1].Matrix.W);

        scene.Weapons!.Equip(WeaponSlots.DefaultSlotIds);
        Frame(scene, WeaponInput.PrimaryMask | WeaponInput.SecondaryMask);
        var beam = Assert.Single(scene.Weapons.Beams);
        var shot = Assert.Single(scene.Weapons.Shots);
        Assert.Equal(Muzzle(beam.ArmSide), (beam.X, beam.Y, beam.Z));
        Assert.Equal(Muzzle(scene.Weapons.MuzzleSide), shot.Muzzle);

        scene.Render(flow.Camera);
        Assert.NotNull(flow.BuildHud().RadarFrame!.TargetLock);
        var recorder = new HudRadarDrawVectorTests.Recorder();
        HudDraw.Draw(recorder, flow.BuildHud(), scene.ScoreSession(flow.Session), scene.HudGlobals(flow.Globals));
        Assert.Contains(recorder.Packets, packet => packet.Split(' ')[1].Equals("66808080", StringComparison.Ordinal));

        LiveEntity.RetireBase(target, scene.Entities, true, false);
        Frame(scene);
        Assert.Null(scene.HudLockedTarget);
        Assert.Equal(ScriptRender.Rotation(104, -376, 0).W, scene.Parts[1].Matrix.W);
        for (int i = 0; i < 16; i++) Frame(scene);
        Assert.Equal(neutral, scene.Parts[1].Matrix.W);

        (int X, int Y, int Z) Muzzle(int armSide)
        {
            var arm = scene.Parts[armSide + 2];
            var point = PlayerAssembly.Point(arm.Model, arm.Frame, 0, arm.Matrix);
            return (walker.X + point.X, walker.Y + point.Y, walker.Z + point.Z);
        }
    }

    [ConftFact]
    public void R1CyclesBeforeSlotInputButAfterThisFramesPose()
    {
        var scene = StartMission().Level!;
        var walker = scene.Walker!;
        var first = Target(-8000, 50000, 0x7000);
        var second = Target(13000, 64000, 0x7001);
        Frame(scene);
        Assert.Equal((first.X, first.Y, first.Z), scene.HudLockedTarget);
        Assert.Equal(ScriptRender.Rotation(-24, -24, 0).W, scene.Parts[1].Matrix.W);

        Frame(scene, WeaponInput.FireMask);
        Assert.Equal((second.X, second.Y, second.Z), scene.HudLockedTarget);
        Assert.Equal(ScriptRender.Rotation(-48, -48, 0).W, scene.Parts[1].Matrix.W);
        Frame(scene, WeaponInput.FireMask);
        Assert.Equal((second.X, second.Y, second.Z), scene.HudLockedTarget);
        Assert.Equal(ScriptRender.Rotation(-24, -72, 0).W, scene.Parts[1].Matrix.W);

        CaptureObjective Target(int dx, int dz, int id)
        {
            var target = new CaptureObjective(id, walker.X + dx, walker.Y + 60000,
                walker.Z + dz, 1, 2, 0, 0, 0, 0, 0, team: 0x7F, flags: 0, health: 500);
            scene.Entities!.Spawn(target);
            return target;
        }
    }
}
