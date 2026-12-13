using System.Buffers.Binary;
using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Tests for the type-35 radar marker entity (<see cref="Type35MarkerEntity"/>, port of
/// <c>gHandleType35Msg</c> func_800426A8 / <c>gInitType35Entity</c> func_80042504 /
/// <c>gStepType35Commands</c> func_800425BC / <c>gSetPlayerInfoTarget</c> func_800423F0), RPNS
/// opcode 58 (<c>gSendCommandByTeam</c> func_8004DDF4 via <c>80069D68.c:386-388</c>) and the HUD
/// feed of <see cref="HudPlayerBlock.RadarMarkers"/>. Docs: docs/todo/93-radar-objective-blips.md,
/// docs/todo/94-rpns-op58-marker-commands.md.
/// </summary>
public sealed class Type35MarkerEntityTests
{
    private const int ConftMarkerId = 264;

    // CONFT.MIS RPNS offset of the type-14 pad script (record 151, scripts[2]) that ends with
    // gSendCommandByTag(264, 0x4C, 0x41) at 0x124 (80069D68.c:382-384 -> 8004DC64.c:46-62).
    private const int ConftRecolourScript = 0xf2;

    private static readonly byte[] ConftFlags = { 1, 2, 3, 3, 3, 3, 0, 0 };
    private static readonly short[] ConftPos =
    {
        0x0683, 0x0475, 0x0681, 0x0A8F, 0x0883, 0x087D, 0x0583, 0x0483,
        0x0486, 0x0586, 0x047A, 0x097C, 0x087D, 0x097C, 0, 0,
    };

    private static EntityRecord MarkerRecord(int id = ConftMarkerId, byte side = 0xFF, int mask = 0x12489,
        byte[]? flags = null, short[]? pos = null, int team = 0, uint recordFlags = 0x8F)
    {
        flags ??= (byte[])ConftFlags.Clone();
        pos ??= (short[])ConftPos.Clone();
        var src = new byte[0x54];
        BinaryPrimitives.WriteUInt16LittleEndian(src.AsSpan(0x00), (ushort)id);
        src[0x04] = Type35MarkerEntity.EntityType;
        BinaryPrimitives.WriteInt32LittleEndian(src.AsSpan(0x08), 0x1000);
        BinaryPrimitives.WriteInt32LittleEndian(src.AsSpan(0x10), 0x2000);
        BinaryPrimitives.WriteUInt32LittleEndian(src.AsSpan(0x14), recordFlags);
        BinaryPrimitives.WriteUInt16LittleEndian(src.AsSpan(0x18), 1);
        src[0x1C] = (byte)team;
        src[Type35MarkerEntity.DefSide] = side;
        BinaryPrimitives.WriteInt32LittleEndian(src.AsSpan(Type35MarkerEntity.DefMask), mask);
        for (int i = 0; i < Type35MarkerEntity.SlotCount; i++)
            src[Type35MarkerEntity.DefFlagBytes + i] = flags[i];
        for (int i = 0; i < pos.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(src.AsSpan(Type35MarkerEntity.DefPosWords + i * 2), pos[i]);
        return new EntityRecord(id, Type35MarkerEntity.EntityType, 0x1000, 0, 0x2000, recordFlags, 1, team,
            EntityContainer.Cact, 0, 0, src, new[] { 0, 0, 0 }, Array.Empty<ResourceReference>());
    }

    private static (EntityWorld World, Type35MarkerEntity Marker, PlayerInfoTargetTable Targets) Spawn(
        EntityRecord record)
    {
        var world = new EntityWorld();
        var marker = Type35MarkerEntity.FromRecord(record);
        var targets = new PlayerInfoTargetTable();
        marker.PlayerTargets = targets;
        world.Spawn(marker);
        return (world, marker, targets);
    }

    private static RadarMarkerNode NodeOf(Type35MarkerEntity marker)
    {
        var slots = new RadarMarkerSlot[RadarMarkers.MaxMarkerSlots];
        for (int i = 0; i < slots.Length; i++)
            slots[i] = new RadarMarkerSlot(marker.FlagBytes[i], marker.PosA(i), marker.PosB(i));
        return new RadarMarkerNode(marker.ActiveMask, slots);
    }

    [Fact]
    public void MessageOneReportsSizeAndMessageTwoCopiesTheDefinition()
    {
        var (world, marker, _) = Spawn(MarkerRecord());
        Assert.Equal(0xD0, marker.HandleMessage(1, world, null));       // gHandleType35Msg.c:25
        marker.HandleMessage(2, world, null);                             // gInitType35Entity
        Assert.Equal(Type35MarkerEntity.InitialFlagMask, marker.Flags & Type35MarkerEntity.InitialFlagMask);
        Assert.True((marker.Flags & LiveEntity.AlwaysActiveFlag) != 0);  // 0x20000D bit 3: always culled in
        Assert.Equal(-1, marker.Side);                                   // 0xFF -> both players
        Assert.True(marker.Active);                                      // activeA1 armed
        Assert.Equal(0x12489u, marker.ActiveMask);
        Assert.Equal(ConftFlags, marker.FlagBytes);
        Assert.Equal(0x0683, marker.PosA(0));
        Assert.Equal(0x0475, marker.PosB(0));
        Assert.Equal(0x097C, marker.PosB(5));
        Assert.Equal(0, marker.Team);
        Assert.Equal(Type35MarkerEntity.EntityType, marker.DispatchType);
    }

    [Theory]
    [InlineData(0, true, false)]
    [InlineData(1, false, true)]
    [InlineData(0xFF, true, true)]
    public void MessageSixAttachesThePlayerInfoTargetBySide(byte side, bool slot0, bool slot1)
    {
        var (world, marker, targets) = Spawn(MarkerRecord(side: side));
        marker.HandleMessage(2, world, null);
        world.CullActive(0, 0);
        world.BroadcastMessage(LiveObjectRegistry.MessageFrameTick, 1);  // message 6
        Assert.Equal(slot0, ReferenceEquals(targets[0], marker));
        Assert.Equal(slot1, ReferenceEquals(targets[1], marker));
        Assert.False(marker.Active);                                     // unkA1 cleared, gHandleType35Msg.c:46
    }

    [Fact]
    public void MessageFiveClearsTheTargetAndLaterMessageSixDoesNotReattach()
    {
        var (world, marker, targets) = Spawn(MarkerRecord(side: 0));
        marker.HandleMessage(2, world, null);
        world.CullActive(0, 0);
        world.BroadcastMessage(6, 1);
        Assert.Same(marker, targets[0]);
        Assert.Null(targets[1]);

        marker.HandleMessage(5, world, null);                            // gClearPlayerInfoTarget
        Assert.Null(targets[0]);

        world.BroadcastMessage(6, 1);                                    // unkA1 is 0 now: no re-attach
        Assert.Null(targets[0]);
    }

    [Fact]
    public void MessageSixAppliesColourCommand4CToTheFlagByteSlot()
    {
        var (world, marker, _) = Spawn(MarkerRecord());
        marker.HandleMessage(2, world, null);
        world.CullActive(0, 0);

        // gStepType35Commands.c:65-71: slot = arg >> 5, colour = arg & 0x1F, q[0xA8] = (q[0xA8] & 0xE0) | arg.
        Assert.True(marker.SendCommand(Type35MarkerEntity.CommandColourIndex, 0x41)); // slot 2, colour 1
        Assert.Equal(1, marker.Commands.Count);
        world.BroadcastMessage(6, 1);
        Assert.Equal(0, marker.Commands.Count);                          // consumed via func_8002A5B4
        Assert.Equal(1, marker.FlagBytes[2]);                            // (3 & 0xE0) | 1
        Assert.Equal(0x12489u, marker.ActiveMask);                       // untouched
        Assert.Equal(3, marker.FlagBytes[5]);

        Assert.True(marker.SendCommand(Type35MarkerEntity.CommandColourIndex, 0xA2)); // slot 5, colour 2
        world.BroadcastMessage(6, 1);
        Assert.Equal(2, marker.FlagBytes[5]);                            // (3 & 0xE0) | 2
    }

    [Fact]
    public void MessageSixAppliesMaskCommand4BToTheThreeBitLane()
    {
        var (world, marker, _) = Spawn(MarkerRecord());
        marker.HandleMessage(2, world, null);
        world.CullActive(0, 0);

        // gStepType35Commands.c:57-62: lane = arg >> 3, field = arg & 7 written at lane * 3.
        Assert.True(marker.SendCommand(Type35MarkerEntity.CommandMaskField, 0x15));   // lane 2, field 5
        world.BroadcastMessage(6, 1);
        uint expected = (0x12489u & ~(7u << 6)) | (5u << 6);
        Assert.Equal(expected, marker.ActiveMask);
        Assert.Equal(0, marker.Commands.Count);

        // Lane out of range (arg >> 3 >= 8) leaves the mask alone but still consumes the slot.
        Assert.True(marker.SendCommand(Type35MarkerEntity.CommandMaskField, 0xFF));
        world.BroadcastMessage(6, 1);
        Assert.Equal(expected, marker.ActiveMask);
        Assert.Equal(0, marker.Commands.Count);
    }

    [Fact]
    public void UnrecognizedCommandsStayQueuedWhile4B4CAreConsumedInOrder()
    {
        var (world, marker, _) = Spawn(MarkerRecord());
        marker.HandleMessage(2, world, null);
        world.CullActive(0, 0);

        marker.SendCommand(0x50, 1);
        marker.SendCommand(Type35MarkerEntity.CommandColourIndex, 0x41);
        marker.SendCommand(Type35MarkerEntity.CommandMaskField, 0x15);
        marker.SendCommand(0x51, 2);
        Assert.Equal(4, marker.Commands.Count);

        world.BroadcastMessage(6, 1);
        Assert.Equal(2, marker.Commands.Count);                          // 0x50/0x51 keep their slots
        Assert.Equal((0x50, 1), marker.Commands[0]);
        Assert.Equal((0x51, 2), marker.Commands[1]);
        Assert.Equal(1, marker.FlagBytes[2]);
        Assert.Equal((0x12489u & ~(7u << 6)) | (5u << 6), marker.ActiveMask);
    }

    [Fact]
    public void Op58InvokesSendCommandByTeamWithTeamKindValue()
    {
        // push 0 (team), push 0x4C (kind), push 0x41 (value), op 58 (0x3A), end.
        // 80069D68.c:386-388: gSendCommandByTeam(c, b, a) with c the first push.
        var script = new byte[] { 0x80, 0xCC, 0xC1, 0x3A, 0x00 };
        var state = new RpnsVmState();
        var calls = new List<(int Team, int Kind, int Value)>();
        state.OnCommandByTeam = (team, kind, value) => calls.Add((team, kind, value));

        RpnsScriptVm.Execute(script, state);

        // Without the op-58 case this callback never fires and the list stays empty.
        Assert.Equal(new[] { (0, 0x4C, 0x41) }, calls);
    }

    [Fact]
    public void Op58RecoloursTheMatchingTeamMarkersOnly()
    {
        var (world, team0, _) = Spawn(MarkerRecord(id: 264, team: 0));
        var (_, team1, _) = Spawn(MarkerRecord(id: 265, team: 1));
        world.Spawn(team1);
        var retired = Type35MarkerEntity.FromRecord(MarkerRecord(id: 266, team: 0));
        world.Spawn(retired);
        LiveEntity.Retire(retired, world);                               // runtime id 0: skipped

        var script = new byte[] { 0x80, 0xCC, 0xC1, 0x3A, 0x00 };        // team 0, kind 0x4C, value 0x41
        var state = new RpnsVmState();
        state.OnCommandByTeam = (team, kind, value) =>
            EntityCommandDispatch.SendCommandByTeam(world.Units, team, kind, value,
                (entity, k, v) => ((Type35MarkerEntity)entity).SendCommand((byte)k, (byte)v));

        RpnsScriptVm.Execute(script, state);

        Assert.Equal(1, team0.Commands.Count);                           // gSendCommandByTeam.c:42-45
        Assert.Equal((0x4C, 0x41), team0.Commands[0]);
        Assert.Equal(0, team1.Commands.Count);
        Assert.Equal(0, retired.Commands.Count);
    }

    [ConftFact]
    public void ConftType35RecordSpawnsAndTheRealPadScriptRecoloursItsMarker()
    {
        var path = LevelSceneRetirementTests.FindMission()!;
        var file = new MisFile(path);
        var record = MissionEntities.Load(file).Single(r => r.Type == Type35MarkerEntity.EntityType);

        // Shipped data: exactly one type-35 Cact record per PA map, 0x54 source bytes.
        Assert.Equal(ConftMarkerId, record.Id);
        Assert.Equal(EntityContainer.Cact, record.Container);
        Assert.Equal(0x54, record.Source.Length);

        var (world, marker, targets) = Spawn(record);
        Assert.Equal(0xD0, marker.HandleMessage(1, world, null));
        marker.HandleMessage(2, world, null);
        Assert.Equal(-1, marker.Side);                                   // 0xFF: attaches both players
        Assert.Equal(0x12489u, marker.ActiveMask);
        Assert.Equal(ConftFlags, marker.FlagBytes);
        Assert.Equal(0x0683, marker.PosA(0));
        Assert.Equal(0x0475, marker.PosB(0));

        world.CullActive(0, 0);
        world.BroadcastMessage(6, 1);
        Assert.Same(marker, targets[0]);
        Assert.Same(marker, targets[1]);

        // The real CONFT RPNS pad script 0xf2: it retires the old units and ends with
        // gSendCommandByTag(264, 0x4C, 0x41). Feed it through the VM exactly as the scene does.
        var pool = RpnsPool.Extract(file.Bytes);
        Assert.NotNull(pool);
        var state = new RpnsVmState();
        state.OnCommandByTag = (tag, op, arg) =>
        {
            if (tag == record.Id && op is Type35MarkerEntity.CommandColourIndex or Type35MarkerEntity.CommandMaskField)
                marker.SendCommand((byte)op, (byte)arg);
        };
        RpnsScriptVm.Execute(pool!.Slice(ConftRecolourScript), state);

        Assert.Equal(1, marker.Commands.Count);
        Assert.Equal((Type35MarkerEntity.CommandColourIndex, 0x41), marker.Commands[0]);

        world.BroadcastMessage(6, 1);                                    // message 6 applies the pair
        Assert.Equal(0, marker.Commands.Count);
        Assert.Equal(1, marker.FlagBytes[2] & 0x1F);                     // (3 & 0xE0) | 1
        Assert.Equal(0x12489u, marker.ActiveMask);

        // The node draws one blip per radar-active lane: mask 0x12489 = lanes {1,1,2,2,2,2,0,0},
        // so only lanes 0 and 1 (bit 0 of each 3-bit lane, mask 0x249249) draw triangles, coloured
        // by flags[0]=1 and flags[1]=2. The recoloured slot 2 stays minimap-only until a 0x4B lane
        // write activates it.
        var node = NodeOf(marker);
        var result = RadarMarkers.DrawRadarMarkers(new RadarReference(0, 0, 0), side: 0, frameTime: 0x100, node);
        Assert.Equal(2, result.Triangles.Count);
        uint blue = unchecked((uint)RadarMarkers.MarkerColorTable[1]) | RadarMarkers.PolyF3Opcode;
        uint red = unchecked((uint)RadarMarkers.MarkerColorTable[2]) | RadarMarkers.PolyF3Opcode;
        Assert.Equal(1, result.Triangles.Count(t => t.CodeWord == blue));  // slot 0
        Assert.Equal(1, result.Triangles.Count(t => t.CodeWord == red));   // slot 1
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0x400, 0)]
    [InlineData(0x800, 1)]
    [InlineData(0xC00, 1)]
    public void MarkerBlipSetSurvivesAnchoringAndHeadingChangesOfBothViews(int heading, int side)
    {
        var (_, marker, _) = Spawn(MarkerRecord());
        marker.HandleMessage(2, new EntityWorld(), null);
        var node = NodeOf(marker);

        var result = RadarMarkers.DrawRadarMarkers(
            new RadarReference(0x1000, 0x2000, unchecked((short)heading)), side, frameTime: 0x100, node);

        Assert.Equal(2, result.Triangles.Count);                         // radar-active lanes 0 and 1
        Assert.Equal(RadarMarkers.OriginXForSide(side), result.OriginX);
        // Colour comes from the marker flags, not from the objective team: flags[0]=1, flags[1]=2.
        var colours = result.Triangles.Select(t => t.CodeWord & 0x00FFFFFFu).OrderBy(c => c).ToArray();
        var expected = new[] { 1, 2 }
            .Select(i => unchecked((uint)RadarMarkers.MarkerColorTable[i]))
            .OrderBy(c => c).ToArray();
        Assert.Equal(expected, colours);
    }

    [ConftFact]
    public void SceneSpawnsTheMarkerAttachesItOnFrameAndRecoloursThroughTheLiveScriptPath()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();

        var marker = Assert.Single(scene.MarkerEntities);
        Assert.Equal(ConftMarkerId, marker.RecordId);
        Assert.Null(scene.RadarMarkerNodeFor(0));                       // nothing attached before frame 1

        Frame(scene, PadButtons.None);
        var node = scene.RadarMarkerNodeFor(0);
        Assert.NotNull(node);
        Assert.Equal(0x12489u, node.ActiveMask);
        Assert.Equal(ConftFlags, node.Slots.Select(s => s.Flags).ToArray());
        Assert.Equal(0x0683, node.Slots[0].PosA);
        Assert.Equal(0x0475, node.Slots[0].PosB);

        // The real CONFT pad script through the scene's own script runner (the pad trigger path):
        // it ends with gSendCommandByTag(264, 0x4C, 0x41), routed to the marker by the scene's
        // OnCommandByTag wrapper installed in EnableObjectives.
        scene.Entities!.OnScript!.Invoke(marker, ConftRecolourScript, 0, 0);
        Assert.Equal(1, marker.Commands.Count);
        Assert.Equal((Type35MarkerEntity.CommandColourIndex, 0x41), marker.Commands[0]);

        Frame(scene, PadButtons.None);                                   // message 6 applies the pair
        Assert.Equal(0, marker.Commands.Count);
        Assert.Equal(1, scene.RadarMarkerNodeFor(0)!.Slots[2].Flags & 0x1F);
        Assert.Equal(0x12489u, scene.RadarMarkerNodeFor(0)!.ActiveMask);
    }

    [ConftFact]
    public void CaptureInTheSceneRunsThePostCaptureScriptWithoutTouchingTheMarkerDirectly()
    {
        string path = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(path) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        // Todo 86: the frame close (gUpdateFrameCloseHud.c:45 -> func_80049260) consumes session word
        // 60, so the post-capture beep is observable as a played 63 that is cleared, not as a word
        // that survives the frame.
        var mixer = new SoundMixer(SoundBank.FromMisFile(path));
        scene.SfxMixer = mixer;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);

        Frame(scene, PadButtons.None);
        Assert.NotNull(scene.RadarMarkerNodeFor(0));
        Assert.Equal(3, scene.RadarMarkerNodeFor(0)!.Slots[2].Flags);

        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (outpost.X, outpost.Y, outpost.Z);
        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.L1);
        Assert.Equal(1, outpost.CaptureMode);
        Assert.Equal(1, outpost.Team);

        // CONFT's post-capture script (RPNS 0x63b) is the 4-byte SFX pair P[3]=63 only - the shipped
        // data recolours markers through the pad scripts (op 56, tag 264), not through this script,
        // so the capture itself leaves the marker flags alone (the colour index stays script-driven).
        Assert.Contains(mixer.RecentPlays, p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == RpnsVmState.SfxPurchaseAccepted && p.Started);
        Assert.Equal(0, scene.PurchasePads!.VmState.SessionPointerBank[RpnsVmState.PointerBankSfxSlot]);
        Assert.Equal(3, scene.RadarMarkerNodeFor(0)!.Slots[2].Flags);
    }

    [ConftFact]
    public void ClaimingAnOutpostPadRecoloursThatOutpostsMarkerThroughTheShippedScripts()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        scene.Objectives!.Score.Score[0] = 100;                          // the claim chain debits 30

        Frame(scene, PadButtons.None);
        Assert.Equal(3, scene.RadarMarkerNodeFor(0)!.Slots[2].Flags);    // neutral colour index

        // The retail outpost claim runs on the type-14 pads, not on the type-0x24 objective of
        // gTryCaptureObjective: CONFT.MIS Cact 152 is the neutral claim pad (flags 0x06, selector 1,
        // target 1) whose slot-0 script (RPNS 0x147) sends cmd 0x7A to tank pad 150 (80031004.c:65-78);
        // 150's slot-2 script (RPNS 0xB5) sends cmd 0x7A to helipad 151; 151's slot-2 script (RPNS 0xF2)
        // ends with gSendCommandByTag(264, 0x4C, 0x41) - marker slot 2 (arg >> 5) colour 1 (arg & 0x1F)
        // (80069D68.c:382-384, gStepType35Commands.c:65-71).
        var claim = scene.PurchasePads!.FindPad(152)!;
        var tank = scene.PurchasePads.FindPad(150)!;
        Assert.Equal(((byte)0x06, (byte)1, (short)1), (claim.Flags, claim.MatchSelector, claim.TargetId));
        Assert.False(tank.IsEnabled);                                    // flag 0x10 until the 0x7A

        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (claim.WorldX, claim.WorldY, claim.WorldZ);
        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.L1);                                     // pad-claim press edge
        Assert.False(tank.IsEnabled);
        Frame(scene, PadButtons.L1);                                     // contact: 152 slot 0 runs
        Assert.Equal(3, scene.RadarMarkerNodeFor(0)!.Slots[2].Flags);    // 0x7A waits for message 6
        Frame(scene, PadButtons.None);                                   // 150 message 6: 0x7A + slot 2
        Assert.True(tank.IsEnabled);
        Frame(scene, PadButtons.None);                                   // 151 message 6: 0x4C 0x41 queued
        Frame(scene, PadButtons.None);                                   // marker message 6: applied

        var node = scene.RadarMarkerNodeFor(0)!;
        Assert.Equal(1, node.Slots[2].Flags & 0x1F);                     // (3 & 0xE0) | 1
        // Only the colour index of that outpost's slot changed; the other three outposts and the
        // shipped 3-bit lanes are untouched.
        Assert.Equal(new byte[] { 1, 2, 1, 3, 3, 3, 0, 0 }, node.Slots.Select(s => s.Flags).ToArray());
        Assert.Equal(0x12489u, node.ActiveMask);
        // Shipped-data note: mask 0x12489 leaves lanes 2..5 at 2, whose low bit is clear, so
        // gDrawRadarMarkers (8005A9C4.c:130-140) never emits a triangle for an outpost lane and the
        // recolour stays invisible on the radar. That is a property of the authored mask, not a port gap.
        var drawn = RadarMarkers.DrawRadarMarkers(new RadarReference(0, 0, 0), side: 0, frameTime: 0x100, node);
        Assert.Equal(2, drawn.Triangles.Count);                          // lanes 0 and 1 only
    }

    [RetailFact]
    public void LiveHostBuildHudFeedsTheAttachedMarkerNodeIntoTheRadar()
    {
        string? fe = FrontEndPath();
        Assert.NotNull(fe);
        var flow = new MenuFlow(fe!, SceneKind.Level, TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        ToLoadout(flow);
        flow.HandleKey(36);                                              // Enter: start the zone
        Assert.NotNull(flow.Level);
        for (int i = 0; i < 3; i++) flow.Advance(0.033);                 // first frames: message 6 attaches

        var hud = flow.BuildHud();
        Assert.NotNull(hud.Radar);
        var node = hud.Player.RadarMarkers;
        Assert.NotNull(node);                                            // was always null before todo 93
        Assert.Equal(0x12489u, node.ActiveMask);
        Assert.Equal(ConftFlags, node.Slots.Select(s => s.Flags).ToArray());

        // The HUD rasterises the blips: a triangle per active lane in the marker colour.
        var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
        InGameHud.Paint(rgb, hud, new HudSession { Mode = 0 }, new HudGlobals { FrameTime = 0x100 });
        var result = RadarMarkers.DrawRadarMarkers(hud.Radar!.Value, hud.Player.ValueC1, 0x100, node);
        Assert.Equal(2, result.Triangles.Count);
        foreach (var tri in result.Triangles)
        {
            var want = (tri.R, tri.G, tri.B);
            Assert.Equal(want, HudPixel(rgb, tri.X1, tri.Y1));
            Assert.Equal(want, HudPixel(rgb, tri.X2, tri.Y2));
        }
    }

    private static (byte R, byte G, byte B) HudPixel(byte[] rgb, int x, int y)
    {
        if ((uint)x >= LevelScene.Width || (uint)y >= LevelScene.Height) return (0, 0, 0);
        int o = (y * LevelScene.Width + x) * 3;
        return (rgb[o], rgb[o + 1], rgb[o + 2]);
    }

    private static void Frame(LevelScene scene, PadButtons buttons, int steps = 1)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        uint translated = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
        scene.HeldButtons = buttons;
        scene.HeldPadWord = translated;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, steps, translated, AnalogPad.Digital);
    }

    private static string? FrontEndPath()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc == null ? null : Path.Combine(disc, "CW", "FE.MIS");
        if (path == null || !File.Exists(path)) return null;
        return path;
    }

    private static void ToLoadout(MenuFlow flow)
    {
        const uint Down = 116, Enter = 36;
        flow.HandleKey(Down); flow.HandleKey(Down);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
    }
}
