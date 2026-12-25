using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// State-0 height-fold equality of the type-32 resupply pad: gCheckResupplyPadProximity
/// (func_80030498, gCheckResupplyPadProximity.c:106-146) tests the octagonal X/Z distance against
/// the state-0 reach and then folds |dy| into a second octagonal pass that must again fall strictly
/// below the same limit (:142) - an inclusive comparison on that final fold would start the opening
/// animation one unit too early.
/// </summary>
/// <remarks>
/// Both tests drive the real message-10 path, ResupplyActorEntity.HandleMessage(10, world, contact)
/// (gHandleResupplyEntity.c:80-86), with a fresh <c>Cact</c> type-32 record whose source +0x2A reach
/// word is 0x20 and whose selector/value pair is 1/1, and a real <see cref="ResupplyContact"/>: a
/// type-1 <see cref="PlayerResupplyState"/>, its matching <see cref="PlayerTarget"/> and the
/// D_8009FA58 slot list. The contact position is measured from <see cref="ResupplyActorEntity.ModelCoord"/>,
/// the coordinate func_80030498 subtracts, not from an assumed terrain origin. With target radius
/// 0x30 the state-0 limit is (0x20 &lt;&lt; 4) + 0x30 + 0x4000 = 16944 (:115); an X offset of 11000
/// and a Z offset of 0 fold to 11000 horizontally, so both contacts reach the final fold, which
/// gives 16943 at a Y offset of 12693 (one unit inside) and 16944 at 12694 (exactly on the limit).
/// Scratch QEMU replay of the original function observed (state, clip calls) of (1, 1) and (0, 0)
/// respectively. No shipped Precinct Assault map carries a type-32 record, which is why the record
/// is supplied here - the record is retail-shaped data, the code path is the level's own. This
/// concerns neither invulnerability nor the camera lock during payout.
/// </remarks>
public sealed class ResupplyPadProximityTests
{
    private const int PadRecordId = 9101;
    private const int BoundaryPadRecordId = 9102;

    /// <summary>Target radius <c>b-&gt;unk40</c> of the contact (other->coord +0x40).</summary>
    private const int TargetRadius = 0x30;

    /// <summary>Source +0x2A, the state-0 reach word <c>obj+0xC6</c> reads (:31, :115).</summary>
    private const int ReachWord = 0x20;

    /// <summary><c>(ReachWord &lt;&lt; 4) + TargetRadius + 0x4000</c>, the state-0 limit of :115.</summary>
    private const int StateZeroLimit = (ReachWord << 4) + TargetRadius + 0x4000;   // 16944

    /// <summary>X offset of the contact from the pad; with Z offset 0 the horizontal fold gives 11000.</summary>
    private const int XOffset = 11000;

    /// <summary>Y offset whose final fold gives 16943, one unit inside the limit.</summary>
    private const int InsideYOffset = 12693;

    /// <summary>Y offset whose final fold gives exactly 16944, the limit itself.</summary>
    private const int BoundaryYOffset = 12694;

    /// <summary>
    /// The pad's model: a 3DBB record for the collision radius and four AnmD clips, because
    /// func_800302E8:125 starts clip 0 and the state-0 hit selects clip 1 (func_80030498:145).
    /// </summary>
    private static Model PadModel()
    {
        var model = new Model { Id = 0x5C };
        // func_80013AF0 reads radius from word 6, height from word 4 and width from word 7.
        model.FrameBounds.Add(new short[] { 0, 0, 0, 0, 0x100, 0, 0x2000, 0x200, 0 });
        model.AnimationClips.Add(new AnimationClip(0, 0, 0, 0, 10, 10, 0, 0, 0, 0x10000));
        model.AnimationClips.Add(new AnimationClip(0, 1, 0, 0, 10, 10, 0, 0, (1 << 10) | 10, 0x10000));
        model.AnimationClips.Add(new AnimationClip(0, 0, 0, 0, 10, 10, 0, 0, 0, 0x10000));
        model.AnimationClips.Add(new AnimationClip(0, 0, 0, 0, 10, 10, 0, 0, 0, 0x10000));
        return model;
    }

    /// <summary>
    /// One <c>Cact</c> type-32 record whose spawn sub-block is tACT + 8, exactly the block
    /// func_800302E8 reads: +0x24 terrain rank, +0x25 match selector, +0x26 match value, +0x28 lift,
    /// +0x2A state-0 reach, +0x2C payload word, +0x32 state-4 delay and +0x34 instant amount. The
    /// reach word is 0x20 here instead of the shipped 0x333 so the state-0 limit lands on the
    /// paired height threshold; selector 1 / value 1 and delay -1 / amount -1 are the shipped shape.
    /// </summary>
    private static EntityRecord PadRecord(int id, int x, int z)
    {
        var src = new byte[0x40];
        BinaryPrimitives.WriteUInt16LittleEndian(src.AsSpan(0x00), (ushort)id);
        src[0x04] = ResupplyActorEntity.EntityType;
        BinaryPrimitives.WriteInt32LittleEndian(src.AsSpan(0x08), x);
        BinaryPrimitives.WriteInt32LittleEndian(src.AsSpan(0x0C), 0);
        BinaryPrimitives.WriteInt32LittleEndian(src.AsSpan(0x10), z);
        BinaryPrimitives.WriteUInt32LittleEndian(src.AsSpan(0x14), 0x0F);
        BinaryPrimitives.WriteUInt16LittleEndian(src.AsSpan(0x18), 1);
        src[0x1C] = 0;
        src[0x24] = 0;                                                        // terrain rank 0 -> -1
        src[0x25] = 1;                                                        // selector: the kind
        BinaryPrimitives.WriteUInt16LittleEndian(src.AsSpan(0x26), 1);        // the player's kind
        BinaryPrimitives.WriteInt16LittleEndian(src.AsSpan(0x28), 0);         // lift
        BinaryPrimitives.WriteUInt16LittleEndian(src.AsSpan(0x2A), ReachWord);// state-0 reach
        BinaryPrimitives.WriteUInt32LittleEndian(src.AsSpan(0x2C), 0x20);     // payload word
        BinaryPrimitives.WriteInt16LittleEndian(src.AsSpan(0x30), 0);         // yaw
        BinaryPrimitives.WriteUInt16LittleEndian(src.AsSpan(0x32), 0xFFFF);   // delay: -1
        BinaryPrimitives.WriteUInt16LittleEndian(src.AsSpan(0x34), 0xFFFF);   // instant amount: -1
        return new EntityRecord(id, ResupplyActorEntity.EntityType, x, 0, z, 0x0F, 1, 0,
            EntityContainer.Cact, 0, 0, src, new[] { 0, 0, 0 },
            Array.Empty<ResourceReference>());
    }

    private static ResupplyActorEntity SpawnPad(EntityWorld world, int id, int x, int y, int z)
    {
        var pad = ResupplyActorLoader.SpawnRecord(PadRecord(id, x, z), world,
            _ => PadModel(), (_, _, _) => y, () => 0x1234, null);
        Assert.NotNull(pad);
        return pad;
    }

    /// <summary>
    /// The message-10 contact at the given Y offset: func_80030498 subtracts the pad's model
    /// coordinate (obj+0x28), so the offsets are measured from <see cref="ResupplyActorEntity.ModelCoord"/>,
    /// not from the record position or an assumed terrain origin. The target carries radius 0x30
    /// (<c>b-&gt;unk40</c>), the player block is type 1 and the slot list holds the matching target,
    /// the D_8009FA58 shape <see cref="ResupplyContact"/> documents.
    /// </summary>
    private static ResupplyContact ContactAt(ResupplyActorEntity pad, int yOffset)
    {
        var coord = pad.ModelCoord;
        var target = new PlayerTarget(12, coord.X + XOffset, coord.Y + yOffset, coord.Z, TargetRadius);
        var player = new PlayerResupplyState { EntityType = 1 };
        return new ResupplyContact(target, player, new ICsacNodeId?[] { target });
    }

    /// <summary>
    /// gCheckResupplyPadProximity.c:142-146: with the contact one unit inside the final fold
    /// (16943 &lt; 16944) the state-0 arm selects clip 1 and latches state 1. The horizontal fold is
    /// identical to the boundary case below (X offset 11000, Z offset 0 -> 11000 &lt; 16944), so the
    /// pair isolates the Y fold.
    /// </summary>
    [Fact]
    public void HeightFoldOneUnitInsideTheLimitStartsClipOneAndLatchesStateOne()
    {
        var world = new EntityWorld();
        var pad = SpawnPad(world, PadRecordId, 0x12000, 0x3400, -0x7000);
        Assert.Equal(ReachWord, pad.LimitC6);               // source +0x2A -> obj+0xC6
        Assert.Equal(StateZeroLimit, 16944);
        Assert.Equal(0, pad.State);
        Assert.Equal(0, pad.Animation.Track.Index);          // func_800302E8:125 starts clip 0
        Assert.Equal(0, pad.Countdown);
        Assert.Null(pad.Target);
        Assert.Equal(0, pad.Payouts);

        Assert.Equal(1, pad.HandleMessage(10, world, ContactAt(pad, InsideYOffset)));

        Assert.Equal(1, pad.State);                          // :146
        Assert.Equal(1, pad.Animation.Track.Index);          // :145 clip 1
        Assert.Equal(0, pad.Payouts);                        // message 10 alone never pays out
        Assert.Null(pad.Target);                             // :149-155 latch only in state 2
        Assert.Equal(0, pad.Countdown);                      // unchanged
    }

    /// <summary>
    /// gCheckResupplyPadProximity.c:142: with the contact exactly on the final fold (16944, the
    /// limit itself) the strict rejection keeps the pad idle - an inclusive comparison would start
    /// clip 1 here, one unit too early. The scratch QEMU replay of the original function observed
    /// (state, clip calls) of (0, 0) for this input.
    /// </summary>
    [Fact]
    public void HeightFoldExactlyOnTheLimitLeavesThePadIdle()
    {
        var world = new EntityWorld();
        var pad = SpawnPad(world, BoundaryPadRecordId, 0x12000, 0x3400, -0x7000);
        Assert.Equal(0, pad.State);
        Assert.Equal(0, pad.Animation.Track.Index);
        Assert.Equal(0, pad.Countdown);
        Assert.Null(pad.Target);
        Assert.Equal(0, pad.Payouts);

        Assert.Equal(1, pad.HandleMessage(10, world, ContactAt(pad, BoundaryYOffset)));

        Assert.Equal(0, pad.State);                          // :142 rejects the equality
        Assert.Equal(0, pad.Animation.Track.Index);          // the initial clip is unchanged
        Assert.Equal(0, pad.Payouts);
        Assert.Null(pad.Target);
        Assert.Equal(0, pad.Countdown);                      // unchanged
    }
}
