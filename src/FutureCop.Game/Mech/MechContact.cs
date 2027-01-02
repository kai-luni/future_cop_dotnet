using FutureCop.Assets;

namespace FutureCop.Game.Mech;

/// <summary>
/// The player contact of func_8005220C gCheckPlayerContactHits (the actor candidates of D_800A8DC0 at
/// :123-133 and the rival branch at :135-140), func_80052098 gResolvePlayerContactHit, func_80058378
/// gApplyPlayerHitDamage and func_80051EB8 gApplyPlayerModelCollisionPush with its part pusher
/// func_80051CC4.
/// </summary>
/// <remarks>
/// <para>
/// func_8005220C copies the entity's 13-word model-instance head into the player info block at
/// info + 0x25C and then, with two players, tests <c>gPlayerEntities[1 - playerIndex]</c> against
/// that copy. Both sides of the rival pair are therefore the <em>info</em> coord, and both bind the proxy
/// model func_800516A0 builds at state + 0x2A8: flags 0x08010000, one part, stride 0x10, and a part
/// record (state + 0x2EC) that func_80051AF8 never writes.
/// </para>
/// <para>
/// gTestPartPairHit (func_80061CAC) then takes mode 3 (both models carry collision parts) and
/// func_800619C0 needs two overlapping part boxes; with the zero record a fresh block holds, the
/// strict tests <c>p[0]-p[3] &lt; xmax &amp;&amp; xmin &lt; p[0]+p[3]</c> can never hold, so the narrow
/// phase reports no pair and the rival contact resolves nothing. tests/host/mech/regen_contact_vectors.sh
/// emits that from the unchanged C for both forms; a record whose words are non-zero (the value the raw
/// block may hold) does produce a hit, and those vectors carry the damage and the push.
/// </para>
/// <para>
/// An actor candidate brings its own instance coord. A model without bit 27 selects mode 1: the zero
/// proxy box against the actor's radius sphere, whose mask carries marker bit 0 and takes the 2D
/// branch of func_80051EB8. No shipped model lacks the bit (PlayerContactCandidateCensusTests), so the
/// disc never selects mode 1. A model with collision parts selects mode 3, where the zero box is a point
/// that hits every part box containing it, and the part branch pushes the player out of those boxes.
/// </para>
/// </remarks>
public static class MechContact
{
    /// <summary>Proxy model flag word of state + 0x2A8: bit 27 (part test) and bit 16, count low word 1.</summary>
    private const uint ProxyFlags = 0x08010000u | 1u;

    /// <summary>
    /// func_8005220C: with one player and an empty candidate list the function returns before it
    /// writes anything; otherwise it refreshes the info coord, resolves up to eight candidates whose
    /// id still matches and, with two players, the rival pair. Returns the summed hit count.
    /// </summary>
    public static int CheckPlayerContactHits(MechBody self, MechWorld world)
    {
        var list = world.Candidates[self.Port];
        if (list.Count == 0 && world.Players == 1) return 0;               // :103-105
        var coord = InfoCoord(self);
        self.ContactCoord = coord;                                         // :107-121
        int result = 0;
        int remaining = Math.Min((int)list.Count, PlayerCollisionCandidates.Capacity); // :125-127
        for (int i = 0; i < remaining; i++)
        {
            var entry = list.Entries[i];
            if (entry.Target is null || world.ContactTarget?.Invoke(entry.Target) is not { } target) continue;
            if (entry.Id != target.Words.Id) continue;                     // :130
            result += ResolvePlayerContactHit(self, world, coord, target.Coord, target.Words);
        }
        if (world.Players != 2) return result;                             // :135
        if (world.Rival?.Invoke(self) is not { } other) return result;
        if (world.EntityWords?.Invoke(other) is not { } words) return result;
        if ((words.Flags & 4) != 0) return result;                         // :137
        // The record of a player that has not ticked yet is the one func_80051AF8 left behind.
        var rival = other.ContactCoord ?? InfoCoord(other);
        return result + ResolvePlayerContactHit(self, world, coord, rival, words);
    }

    /// <summary>
    /// func_80052098: the octagonal ground distance and the vertical slab of the two coord records,
    /// then func_80061CAC for the part pair, then func_80058378 for the damage and func_80051EB8 for
    /// the collision push. Returns 1 when damage and push ran, 0 otherwise.
    /// </summary>
    public static int ResolvePlayerContactHit(MechBody self, MechWorld world, CollisionCoord a,
        CollisionCoord b, MechEntityWords other)
    {
        unchecked
        {
            int dz = a.Z - b.Z;
            int dy = a.Y - b.Y;
            int dx = a.X - b.X;
            if (dz < 0) dz = -dz;
            int ax = dx < 0 ? -dx : dx;
            if (dz < ax) (dz, ax) = (ax, dz);
            int sum = dz + ax;
            if ((dz >> 1) < ax)
            {
                sum = (sum << 6) + (sum << 3) + (sum << 1) + dz + (ax << 5);
                ax = dz - ax;
                dz = sum >> 7;
            }
            if (dz + (ax >> 2) - (ax >> 6) - ((a.Width + b.Width) << 4) >= 0) return 0;
            if (AbsRetail(dy) - ((a.Height + b.Height) << 4) >= 0) return 0;

            uint mask = ModelPartCollision.HitMask(a, b);                  // func_80061CAC
            if (mask == 0) return 0;

            world.PlayerHit?.Invoke(self, other.Word1A, other.Id);         // func_80058378
            ApplyPlayerModelCollisionPush(self, world, b, mask, other.Flags); // func_80051EB8
            return 1;
        }
    }

    /// <summary>
    /// func_80051EB8. Mask bit 0 selects the 2D branch (:113-132): the ground distance to the
    /// partner's centre less both instance radii, clamped to +-0x1000 and scaled by twice the frame
    /// delta, is added to the pending impulse along the line between the two, so an overlap pushes the
    /// owner away. Otherwise the part mask walks the partner's part records and each set bit pushes the
    /// owner out of that box through func_80051CC4 (:133-167). Both paths end with
    /// <c>owner + 0xB8 |= 0x10</c> (:169), the byte the next substep consumes: gTickOnFootPhysics.c
    /// :445-455 and gTickHoverPhysics.c:281-295.
    /// </summary>
    private static void ApplyPlayerModelCollisionPush(MechBody self, MechWorld world, CollisionCoord other,
        uint mask, int flags)
    {
        if ((mask & 1) != 0) PushFromCentre(self, world, other);
        else PushFromParts(self, other, mask, flags);
        self.Wall |= ContactMark;
    }

    /// <summary>The bit func_80051EB8:169 raises in owner + 0xB8; func_80052E28 masks it off (&amp; 7).</summary>
    public const byte ContactMark = 0x10;

    private static void PushFromCentre(MechBody self, MechWorld world, CollisionCoord other)
    {
        unchecked
        {
            var v = new[] { other.X - self.X, other.Z - self.Z };          // :118-119
            int diff = MechMath.Length2(v) - (other.Radius + InstanceRadius(self)); // :120-121
            int scale = diff < -0x1000 ? -0x1000 : diff <= 0x1000 ? diff : 0x1000;  // :122-128
            MechMath.Scale2((scale * world.FrameDelta) << 1, v);           // :129-130
            self.ImpulseX += v[0];                                         // :131
            self.ImpulseZ += v[1];                                         // :132
        }
    }

    /// <summary>
    /// obj + 0x68 of the player: the radius word 6 of the displayed 3DBB record, shifted left by four
    /// (gSetModelFrame.c:74).
    /// </summary>
    private static int InstanceRadius(MechBody body) =>
        body.FrameBounds is { } bounds && (uint)body.InstanceFrame < (uint)bounds.Count
            && bounds[body.InstanceFrame] is { Length: > 6 } record ? record[6] << 4 : 0;

    private static void PushFromParts(MechBody self, CollisionCoord other, uint mask, int flags)
    {
        unchecked
        {
            if (other.PartPose is not { } pose) return;
            var model = pose.Model;
            int stride = model.CollisionPartStride;
            if (stride <= 0) return;
            int perPart = stride >> 4;
            var transposed = new Gte.Mat(Transpose(pose.Matrix.W), 0, 0, 0);
            for (int part = 0; part < model.CollisionPartCount; part++)
            {
                if ((mask & (0x8000u >> part)) == 0) continue;
                int index = part * perPart + pose.Frame;
                if ((uint)index >= (uint)model.FrameBounds.Count) continue;
                var box = model.FrameBounds[index];
                if (box.Length < 6) continue;
                PushFromPartBox(self, pose.Matrix, transposed, box, flags);
            }
        }
    }

    /// <summary>
    /// func_80051CC4 gPushFromPartBox: the owner's contact centre relative to the part, rotated into
    /// the part basis, gives a +-0x2400 step (+-0x4000 with flag 0x400) away from the box centre on
    /// each axis; inside the box vertically the vertical step is dropped and the horizontal axis
    /// inside the half extent is halved (both, when inside on x and z) or zeroed. The step is rotated
    /// back and added to the owner's pending impulse x/z (info + 0x150 / + 0x158).
    /// </summary>
    private static void PushFromPartBox(MechBody self, Gte.Mat matrix, Gte.Mat transposed,
        short[] box, int flags)
    {
        unchecked
        {
            short lx = (short)((self.ContactX - matrix.Tx) >> 4);
            short ly = (short)((self.ContactY - matrix.Ty) >> 4);
            short lz = (short)((self.ContactZ - matrix.Tz) >> 4);
            var rotated = Gte.Mvmva(Gte.Load(transposed), lx, ly, lz);
            int rx = rotated.X, ry = rotated.Y, rz = rotated.Z;
            int speed = (flags & 0x400) != 0 ? 0x4000 : 0x2400;
            int x = rx - box[0], y = ry - box[1], z = rz - box[2];
            int sx = x < 0 ? -speed : speed;
            int sy = y < 0 ? -speed : speed;
            int sz = z < 0 ? -speed : speed;
            if (AbsRetail(y) < box[4])
            {
                int ax = AbsRetail(x), az = AbsRetail(z);
                sy = 0;
                bool insideX = ax < box[3], insideZ = az < box[5];
                if (insideZ)
                {
                    if (insideX)
                    {
                        sz /= 2;
                        sx /= 2;
                        Push();
                        return;
                    }
                }
                else if (insideX)
                {
                    sx = 0;
                    Push();
                    return;
                }
                if (insideZ) sz = 0;
            }
            Push();

            void Push()
            {
                var back = Gte.Mvmva(Gte.Load(matrix), (short)sx, (short)sy, (short)sz);
                self.ImpulseX += back.X << 4;
                self.ImpulseZ += back.Z << 4;
            }
        }
    }

    /// <summary>
    /// The info coord of a body: the 15 words func_8005220C copies into info + 0x25C (matrix and
    /// matrix translation from entity + 0x2C/+0x50, contact centre from entity + 0x5C) with the
    /// radius words func_800518A8 leaves at info + 0x29C/+0x2A0/+0x2A2 and the proxy model at frame
    /// 0 (func_80013AF0 never refreshes that frame).
    /// </summary>
    public static CollisionCoord InfoCoord(MechBody body) => new(
        body.ContactX, body.ContactY, body.ContactZ,
        body.ContactRadius, body.ContactHeight, body.ContactWidth)
    {
        PartPose = new ModelPartPose(ProxyModel(body), 0,
            new Gte.Mat(body.Basis, body.X, body.Y, body.Z)),
    };

    /// <summary>
    /// func_800588D4:286: gGteLoadMatrix(entity + 0x2C) and gGteTransformVerticesWide of the 3DBB
    /// record of the displayed frame into entity + 0x5C. Retail refreshes it after the locomotion
    /// tick, so the contact test of the next substep reads the previous frame's centre.
    /// </summary>
    public static void RefreshCentre(MechBody body)
    {
        if (body.FrameBounds is not { } bounds) return;
        if ((uint)body.InstanceFrame >= (uint)bounds.Count) return;
        var record = bounds[body.InstanceFrame];
        if (record.Length < 3) return;
        var centre = MechWalker.TransformCorner(body, record[0], record[1], record[2]);
        body.ContactX = centre.X;
        body.ContactY = centre.Y;
        body.ContactZ = centre.Z;
    }

    /// <summary>
    /// The one-part proxy model of state + 0x2A8 (func_800516A0:73-77 binds it with func_80013BD8):
    /// flag word 0x08010001, one collision part, stride 0x10, part record from
    /// <see cref="MechBody.ContactPart"/>. Cached on the body because the part test runs per substep.
    /// </summary>
    private static Model ProxyModel(MechBody body)
    {
        if (body.ContactProxy is { } cached) return cached;
        var model = new Model { Header = new[] { ProxyFlags }, CollisionPartCount = 1 };
        model.FrameBounds.Add((short[])body.ContactPart.Clone());
        body.ContactProxy = model;
        return model;
    }

    private static int[] Transpose(int[] w) =>
        new[] { w[0], w[3], w[6], w[1], w[4], w[7], w[2], w[5], w[8] };

    private static int AbsRetail(int v) => unchecked(((v >> 31) + v) ^ (v >> 31));
}
