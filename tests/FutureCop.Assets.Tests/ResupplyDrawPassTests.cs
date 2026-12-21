using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Resupply 0x80000 invulnerability binding: message 3 of the type-32 resupply pad (<c>gHandleResupplyEntity.c:87-96</c>, func_80030960).
/// The fallback of <c>:100</c> submits the pad's own <c>obj+0x28</c> model in every state through
/// <c>gSubmitModelWithUvOffset(object, 1)</c> (<c>asm/us/main.s:32267-32272</c>); only states 2 and 5
/// also submit the second instance at <c>obj+0xD4</c> (<c>:88</c>), with the spin matrix of
/// <c>:205</c> at <c>obj+0xD8</c>, the frame <c>:198</c> commits from <c>obj+0x12C</c> and the part-0
/// point of <c>gInitTerrainEntity.c:178</c> at <c>obj+0xFC</c>; <c>obj+0x24</c> bit <c>0x20</c> answers
/// the message without either submission (<c>:89</c>).
/// </summary>
/// <remarks>
/// The pad is a shipped <c>Cact</c> type-32 record of LAX1, spawned at its own archive placement by
/// the production loader (<see cref="ResupplyActorLoader.SpawnRecord"/>) with the mission's model
/// registry, and paid by the level's own frame: the mech stands on the pad, the frame's pair sweep
/// offers it as the message-10 contact (gHandleResupplyEntity.c:80-86) and the pad's track, spin and
/// payload run its own states. The expected face count is measured with the pass's own
/// <see cref="LevelScene.QueueModel"/>, so the assertion is the arm's arithmetic, not a golden.
/// </remarks>
public sealed class ResupplyDrawPassTests
{
    private const string Mission = "CW/LAX1.MIS";

    private sealed record Pad(LevelScene Scene, EntityRecord Record, ResupplyActorEntity Entity);

    /// <summary>
    /// The first shipped type-32 record of the mission, spawned into the live level at its own
    /// archive placement with the mech standing on it.
    /// </summary>
    private static Pad StartPad()
    {
        string path = RetailMissions.Find(Mission)!;
        var scene = new LevelScene(path);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var record = MissionEntities.Load(new MisFile(path))
            .First(r => r.Container == EntityContainer.Cact && r.Type == ResupplyActorEntity.EntityType);
        // The record's own aRSL Cobj list: func_800302E8:151-158 binds the main model and the list's
        // third entry as the second instance, and every shipped type-32 record carries both.
        Assert.NotEqual(0, record.Model());
        Assert.Equal("Cobj", record.Resources[2].Type);
        // gLoadActorChunk already spawned this record in the archive walk; do not spawn a second
        // copy at the same coordinates, whose message-3 submissions would double the draw counts.
        var pad = Assert.Single(scene.Entities!.Units.OfType<ResupplyActorEntity>()
            .Where(p => p.Record.Container == EntityContainer.Cact && p.RecordId == record.Id));
        Assert.Equal(record.X, pad.X);
        Assert.Equal(record.Z, pad.Z);
        scene.AttachWalker(new MechBody { X = pad.X, Y = pad.Y, Z = pad.Z, Form = 0 });
        scene.DrawMech = false;
        return new Pad(scene, record, pad);
    }

    /// <summary>One solo frame with the retail tick budget, pressing nothing but <paramref name="buttons"/>.</summary>
    private static void Frame(LevelScene scene, PadButtons buttons)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        uint translated = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
        scene.HeldButtons = buttons;
        scene.HeldPadWord = translated;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, translated, AnalogPad.Digital);
    }

    /// <summary>
    /// The two submissions of message 3 as the pass makes them: the obj+0x28 model at the obj+0x2C
    /// basis in every state, and the second instance at the obj+0xFC point with the obj+0xD8 matrix in
    /// states 2 and 5, both with the part mask 1 of <c>gSubmitModelWithUvOffset(object, 1)</c>.
    /// </summary>
    private static (int Main, int Second, int AllGroups) Measure(LevelScene scene, ResupplyActorEntity pad,
        Gte.Mat view)
    {
        int order = 0;
        int main = 0, second = 0, allGroups = 0;
        int frame = Math.Max(0, (int)pad.Animation.Frame);
        if (pad.Model.Vertices.TryGetValue(pad.Model.IsScripted ? 1 : frame + 1, out var verts)
            && verts.Count > 0)
            main = scene.QueueModel(pad.Model, verts, frame,
                scene.PlacedMatrix(pad.X, pad.Y, pad.Z, view, pad.Basis), 1, ref order, pad.ModelUvOffset);
        if (pad.SecondModel is not { } model || pad.SecondPosition is not { } point) return (main, 0, 0);
        int secondFrame = Math.Max(0, (int)pad.SecondFrame);
        if (!model.Vertices.TryGetValue(model.IsScripted ? 1 : secondFrame + 1, out var secondVerts)
            || secondVerts.Count == 0)
            return (main, 0, 0);
        var matrix = scene.PlacedMatrix(point.X, point.Y, point.Z, view, pad.Matrix);
        second = scene.QueueModel(model, secondVerts, secondFrame, matrix, 1, ref order);
        allGroups = scene.QueueModel(model, secondVerts, secondFrame, matrix, 0xFF, ref order);
        return (main, second, allGroups);
    }

    /// <summary>The Gte.Mat record compares its <c>W</c> array by reference, so compare the words.</summary>
    private static void AssertSameMatrix(Gte.Mat expected, Gte.Mat actual)
    {
        Assert.Equal(expected.W, actual.W);
        Assert.Equal((expected.Tx, expected.Ty, expected.Tz), (actual.Tx, actual.Ty, actual.Tz));
    }

    [RetailFact]
    public void MainModelIsSubmittedInEveryStateAndTheSecondInstanceOnlyInTheAnimationStates()
    {
        var pad = StartPad();
        var level = pad.Scene;
        var entity = pad.Entity;
        Assert.Equal(0, entity.State);
        Assert.NotNull(entity.SecondModel);
        Assert.NotNull(entity.SecondPosition);

        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        level.Render(camera);
        var view = level.LastView!.Value;
        var (main, second, _) = Measure(level, entity, view);
        Assert.True(main > 0, "the pad's own model queued no geometry");
        // The instance would draw its own faces, so the count below is a gate, not an empty model.
        Assert.True(second > 0, "the second instance would queue nothing in any state");
        // :100: every state but 2 and 5 submits the obj+0x28 model alone.
        Assert.Equal(main, level.ResupplyPadPrimitives);
        var submission = Assert.Single(level.DrawnResupplyModels.Where(s => s.RecordId == pad.Record.Id));
        Assert.False(submission.Second);
        Assert.Equal(pad.Record.Id, submission.RecordId);
        Assert.Equal(pad.Record.Model(), submission.Model.Id);
        Assert.Equal((int)entity.Animation.Frame, submission.Frame);
        AssertSameMatrix(level.PlacedMatrix(entity.X, entity.Y, entity.Z, view, entity.Basis),
            submission.Matrix);

        // Frame A: the state-0 contact starts clip 1 and latches state 1 (func_80030498:145-146).
        Frame(level, PadButtons.L1);
        Assert.Equal(1, entity.State);
        level.Render(camera);
        view = level.LastView!.Value;
        (main, second, _) = Measure(level, entity, view);
        Assert.True(main > 0);
        Assert.True(second > 0);
        Assert.Equal(main, level.ResupplyPadPrimitives);                   // :88 - state 1 submits no instance

        // The shipped clip 1 is type 1 with duration 30 and its event word fires at frame 19
        // (:224-226 reads the event as the next state), and the state-2 contact needs a control
        // block off the L1 press edge (8002F8B8.c:110-126), so the frames alternate the press until
        // the payout latches. The tick of that frame runs in state 5, so :205 writes the spin matrix.
        for (int i = 0; i < 260 && entity.State != 5; i++)
            Frame(level, i % 2 == 0 ? PadButtons.None : PadButtons.L1);
        Assert.Equal(5, entity.State);
        // The contact of a frame runs after that frame's tick, so the first state-5 tick is the next
        // frame's: it pays out (:167-169) and writes the spin matrix of :205.
        Frame(level, PadButtons.None);
        Assert.Equal(1, entity.Payouts);
        Assert.NotEqual(0, entity.Matrix[4]);
        level.Render(camera);
        view = level.LastView!.Value;
        (main, second, _) = Measure(level, entity, view);
        Assert.True(second > 0, "the second instance queued no geometry in state 5");
        Assert.Equal(main + second, level.ResupplyPadPrimitives);
        // The instance is the obj+0xD4 model at the spell-written obj+0xD8 matrix, the obj+0x12C
        // frame and the obj+0xFC point, in the C's order after the base submission (:90-96).
        var submissions = level.DrawnResupplyModels.Where(s => s.RecordId == pad.Record.Id).ToArray();
        Assert.Equal(2, submissions.Length);
        var instance = submissions[1];
        Assert.True(instance.Second);
        Assert.Equal(entity.SecondModel!.Id, instance.Model.Id);
        Assert.Equal(entity.SecondFrame, instance.Frame);
        var point = entity.SecondPosition!.Value;
        AssertSameMatrix(level.PlacedMatrix(point.X, point.Y, point.Z, view, entity.Matrix),
            instance.Matrix);
        // The spin matrix, not the pad's own yaw basis of func_800302E8:167.
        Assert.NotEqual(
            level.PlacedMatrix(point.X, point.Y, point.Z, view, entity.Basis).W[6],
            instance.Matrix.W[6]);

        // The spin of :200-204 turned while the pad was in the animation states, i.e. the matrix the
        // submission above was measured with is the one the tick wrote, not the zeroed spawn block.
        Assert.NotEqual(0, entity.Spin & 0xFFF);
    }

    /// <summary>
    /// The value 1 of <c>gSubmitModelWithUvOffset(object, 1)</c> reaches <c>gDrawModelInstanceParts</c>
    /// as its part mask, so a submission draws the parts whose <c>(flags &gt;&gt; 12) &amp; 7</c> bit 0 is
    /// set (<c>gDrawModelInstanceParts.c:124-137</c>) - not every part.
    /// </summary>
    [RetailFact]
    public void BothSubmissionsDrawPartGroupZeroOnly()
    {
        var pad = StartPad();
        var level = pad.Scene;
        var entity = pad.Entity;
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        level.Render(camera);
        var view = level.LastView!.Value;

        int order = 0;
        int frame = Math.Max(0, (int)entity.Animation.Frame);
        Assert.True(entity.Model.Vertices.TryGetValue(entity.Model.IsScripted ? 1 : frame + 1, out var verts));
        int groupZero = level.QueueModel(entity.Model, verts!, frame,
            level.PlacedMatrix(entity.X, entity.Y, entity.Z, view, entity.Basis), 1, ref order,
            entity.ModelUvOffset);
        int allGroups = level.QueueModel(entity.Model, verts!, frame,
            level.PlacedMatrix(entity.X, entity.Y, entity.Z, view, entity.Basis), 0xFF, ref order,
            entity.ModelUvOffset);
        Assert.Equal(groupZero, level.ResupplyPadPrimitives);
        Assert.True(allGroups >= groupZero);
    }

    /// <summary>
    /// <c>gHandleResupplyEntity.c:89</c> answers message 3 with 0 before either submission while
    /// <c>obj+0x24</c> carries <c>0x20</c> (8002AD58.c:83-87 for the base handler): the pad queues no
    /// geometry and the frame keeps the pixels it had with the pad.
    /// </summary>
    [RetailFact]
    public void FlagTwentyAnswersMessageThreeWithoutSubmitting()
    {
        var pad = StartPad();
        var level = pad.Scene;
        Frame(level, PadButtons.L1);
        Assert.Equal(1, pad.Entity.State);
        for (int i = 0; i < 260 && pad.Entity.State != 5; i++)
            Frame(level, i % 2 == 0 ? PadButtons.None : PadButtons.L1);
        Assert.Equal(5, pad.Entity.State);
        Frame(level, PadButtons.None);
        Assert.Equal(1, pad.Entity.Payouts);

        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        level.Render(camera);
        int submitted = level.ResupplyPadPrimitives;
        Assert.True(submitted > 0);

        pad.Entity.Flags |= 0x20;
        level.Render(camera);
        Assert.Equal(0, level.ResupplyPadPrimitives);

        pad.Entity.Flags &= ~0x20u;
        level.Render(camera);
        Assert.Equal(submitted, level.ResupplyPadPrimitives);
    }

    /// <summary>
    /// The placement inputs of the second instance are the record's own: func_800302E8:167 builds the
    /// main instance's yaw basis from the sub-block's <c>+0x30</c> word, and gInitTerrainEntity.c:178
    /// stores part 0 of that instance at <c>obj+0xFC</c>, the position word of the second instance's
    /// coordinate block (obj+0xD4 + 0x28).
    /// </summary>
    [RetailFact]
    public void BasisAndSecondInstancePointComeFromTheSpawnInitializer()
    {
        var pad = StartPad();
        var entity = pad.Entity;

        var expected = new int[9];
        MechWalker.RotationMatrix(unchecked((short)pad.Record.U16(0x30)), 0, 0, expected);
        Assert.Equal(expected, entity.Basis);

        var instance = new Gte.Mat(entity.Basis, entity.X, entity.Y, entity.Z);
        Assert.Equal(PlayerAssembly.Point(entity.Model, 0, 0, instance), entity.SecondPosition);
        // The point is part 0 of the pad's own model, so it lies within the model's reach of the pad.
        var point = entity.SecondPosition!.Value;
        Assert.InRange(Math.Abs(point.X - entity.X), 0, 0x40000);
        Assert.InRange(Math.Abs(point.Z - entity.Z), 0, 0x40000);
    }
}
