using FutureCop.Assets;

namespace FutureCop.Game.Mech;

/// <summary>
/// The player-versus-player contact of func_8005220C gCheckPlayerContactHits (the rival branch at
/// :135-140), func_80052098 gResolvePlayerContactHit, func_80058378 gApplyPlayerHitDamage and
/// func_80051EB8 gApplyPlayerModelCollisionPush with its part pusher func_80051CC4.
/// </summary>
/// <remarks>
/// <para>
/// func_8005220C copies the entity's 13-word model-instance head into the player info block at
/// info + 0x25C and then, with two players, tests <c>gPlayerEntities[1 - playerIndex]</c> against
/// that copy. Both sides of the pair are therefore the <em>info</em> coord, and both bind the proxy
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
/// </remarks>
public static class MechContact
{
    /// <summary>Proxy model flag word of state + 0x2A8: bit 27 (part test) and bit 16, count low word 1.</summary>
    private const uint ProxyFlags = 0x08010000u | 1u;

    /// <summary>
    /// func_8005220C: with one player and an empty candidate list the function returns before it
    /// writes anything; with two players it refreshes the info coord and resolves the rival pair.
    /// The actor candidate list D_800A8DC0 has no port (no actor contact path feeds it), so its
    /// count is 0 and only the rival branch can report a hit. Returns the summed hit count.
    /// </summary>
    public static int CheckPlayerContactHits(MechBody self, MechWorld world)
    {
        if (world.Players == 1) return 0;
        self.ContactCoord = InfoCoord(self);
        if (world.Players != 2) return 0;
        if (world.Rival?.Invoke(self) is not { } other) return 0;
        if (world.EntityWords?.Invoke(other) is not { } words) return 0;
        if ((words.Flags & 4) != 0) return 0;                              // :138
        var rival = other.ContactCoord ?? InfoCoord(other);
        // The record of a player that has not ticked yet is the one func_80051AF8 left behind.
        return ResolvePlayerContactHit(self, world, self.ContactCoord.Value, rival, words);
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
            ApplyPlayerModelCollisionPush(self, b, mask, other.Flags);     // func_80051EB8
            return 1;
        }
    }

    /// <summary>
    /// func_80051EB8's part branch: the part mask of the pair walks the rival's part records and
    /// each set bit pushes the owner out of that box through func_80051CC4. The 2D branch
    /// (mask bit 0) is not coded because the player info coords always take mode 3 of func_80061CAC
    /// (both proxy models carry part bit 27), so no mask reaching this point has bit 0 set.
    /// The trailing <c>owner + 0xB8 |= 0x10</c> is the renderer's "instance moved" mark and has no
    /// port counterpart here.
    /// </summary>
    private static void ApplyPlayerModelCollisionPush(MechBody self, CollisionCoord other,
        uint mask, int flags)
    {
        unchecked
        {
            if ((mask & 1) != 0) return;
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
