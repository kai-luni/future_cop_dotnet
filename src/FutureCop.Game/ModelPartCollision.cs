using FutureCop.Assets;

namespace FutureCop.Game;

internal static class ModelPartCollision
{
    private readonly record struct Point(int X, int Y, int Z)
    {
        public static Point operator +(Point a, Point b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    }

    private readonly record struct Box(Point Center, Point Extent)
    {
        public static Box Read(short[] words) =>
            new(new(words[0], words[1], words[2]), new(words[3], words[4], words[5]));
    }

    private readonly record struct Shape(ModelPartPose Pose)
    {
        public int Count => Pose.Model.CollisionPartCount;
        public int FirstPart => Count > 1 ? 1 : 0;
        private int FramesPerPart => Pose.Model.CollisionPartStride >> 4;

        public bool HasFrame => Count is > 0 and <= 16 && (uint)Pose.Frame < (uint)FramesPerPart
            && (Count - 1) * FramesPerPart + Pose.Frame < Pose.Model.FrameBounds.Count;

        public Box Part(int index) => Box.Read(Pose.Model.FrameBounds[index * FramesPerPart + Pose.Frame]);
    }

    public static uint HitMask(CollisionCoord a, CollisionCoord b)
    {
        var shapeA = a.PartPose is { Model.UsesCollisionParts: true } poseA ? new Shape(poseA) : (Shape?)null;
        var shapeB = b.PartPose is { Model.UsesCollisionParts: true } poseB ? new Shape(poseB) : (Shape?)null;
        if (shapeA is { } left)
        {
            if (!left.HasFrame) return 0;
            if (shapeB is not { } right) return SingleSide(left, b, 31, 1);
            // The two-sided retail path has an eight-row scratch table.
            if (!right.HasFrame || left.Count > 8 || right.Count > 8) return 0;
            return BothSides(left, right);
        }
        if (shapeB is { } onlyB) return onlyB.HasFrame ? SingleSide(onlyB, a, 15, 0x10000) : 0;
        return 0x10001;
    }

    private static uint SingleSide(Shape shape, CollisionCoord other, int highBit, uint marker)
    {
        var inverse = Inverse(shape.Pose.Matrix);
        var center = RotateQ16(inverse.W, new Point(other.X, other.Y, other.Z)) + Origin(inverse);
        for (int i = shape.FirstPart; i < shape.Count; i++)
        {
            var part = shape.Part(i);
            if (Inside(center.X, part.Center.X, part.Extent.X, other.Radius)
                && Inside(center.Y, part.Center.Y, part.Extent.Y, other.Radius)
                && Inside(center.Z, part.Center.Z, part.Extent.Z, other.Radius))
                return (1u << (highBit - i)) | marker;
        }
        return 0;
    }

    private static bool Inside(int center, int boxCenter, int extent, int radius) =>
        Math.Abs((long)center - (boxCenter << 4)) < (extent << 4) + radius;

    private static uint BothSides(Shape a, Shape b)
    {
        var relative = Relative(a.Pose.Matrix, b.Pose.Matrix);
        var forward = LoadRotation(relative.W);
        var reverse = Inverse(relative);
        var backward = LoadRotation(reverse.W);
        Span<uint> overlaps = stackalloc uint[8];
        uint candidates = 0;
        for (int i = a.FirstPart; i < a.Count; i++)
        {
            overlaps[i] = OverlapMask(a.Part(i), forward, Origin(relative), b);
            candidates |= overlaps[i];
        }
        if (candidates == 0) return 0;

        uint result = 0;
        for (int j = b.FirstPart; j < b.Count; j++)
        {
            uint bitB = 1u << (31 - j);
            if ((candidates & bitB) == 0) continue;
            uint opposite = OverlapMask(b.Part(j), backward, Origin(reverse), a);
            for (int i = a.FirstPart; i < a.Count; i++)
            {
                uint bitA = 1u << (31 - i);
                if ((opposite & bitA) != 0 && (overlaps[i] & bitB) != 0)
                    result |= bitA | (bitB >> 16);
            }
        }
        return result;
    }

    // 800619C0 projects the box and its three half-axis vectors independently, then
    // bounds the resulting AABB in model units. Face contact is not overlap.
    private static uint OverlapMask(Box source, Gte.Loaded basis, Point origin, Shape targets)
    {
        var center = TransformWords(basis, Scale(source.Center)) + origin;
        Point x = TransformWords(basis, new Point(source.Extent.X << 4, 0, 0));
        Point y = TransformWords(basis, new Point(0, source.Extent.Y << 4, 0));
        Point z = TransformWords(basis, new Point(0, 0, source.Extent.Z << 4));
        var extent = new Point(
            Math.Abs(x.X) + Math.Abs(y.X) + Math.Abs(z.X),
            Math.Abs(x.Y) + Math.Abs(y.Y) + Math.Abs(z.Y),
            Math.Abs(x.Z) + Math.Abs(y.Z) + Math.Abs(z.Z));
        var min = Unscale(center - extent);
        var max = Unscale(center + extent);

        uint hits = 0;
        for (int i = targets.FirstPart; i < targets.Count; i++)
        {
            var box = targets.Part(i);
            var low = box.Center - box.Extent;
            var high = box.Center + box.Extent;
            if (low.X < max.X && min.X < high.X && low.Y < max.Y && min.Y < high.Y && low.Z < max.Z && min.Z < high.Z)
                hits |= 1u << (31 - i);
        }
        return hits;
    }

    private static Gte.Mat Relative(Gte.Mat source, Gte.Mat destination)
    {
        var inverseBasis = LoadRotation(Transpose(destination.W));
        var basis = new int[9];
        for (int i = 0; i < basis.Length; i += 3)
        {
            var row = TransformWords(inverseBasis, new Point(source.W[i], source.W[i + 1], source.W[i + 2]));
            basis[i] = row.X;
            basis[i + 1] = row.Y;
            basis[i + 2] = row.Z;
        }
        var origin = TransformWords(inverseBasis, Origin(source) - Origin(destination));
        return new Gte.Mat(basis, origin.X, origin.Y, origin.Z);
    }

    private static Gte.Mat Inverse(Gte.Mat pose)
    {
        var basis = Transpose(pose.W);
        var origin = RotateQ16(basis, Origin(pose));
        return new Gte.Mat(basis, -origin.X, -origin.Y, -origin.Z);
    }

    private static int[] Transpose(int[] w) => new[] { w[0], w[3], w[6], w[1], w[4], w[7], w[2], w[5], w[8] };
    private static Point Origin(Gte.Mat pose) => new(pose.Tx, pose.Ty, pose.Tz);
    private static Point Unscale(Point p) => new(p.X >> 4, p.Y >> 4, p.Z >> 4);
    private static Point Scale(Point p) => new(p.X << 4, p.Y << 4, p.Z << 4);

    private static Point RotateQ16(int[] basis, Point p) => new(
        MulQ16(basis[0], p.X) + MulQ16(basis[3], p.Y) + MulQ16(basis[6], p.Z),
        MulQ16(basis[1], p.X) + MulQ16(basis[4], p.Y) + MulQ16(basis[7], p.Z),
        MulQ16(basis[2], p.X) + MulQ16(basis[5], p.Y) + MulQ16(basis[8], p.Z));

    private static int MulQ16(int a, int b) => unchecked((int)(((long)a * b) >> 16));

    // 80010820 loads only the basis; 8001006C narrows each input word after >>4
    // and stores unsaturated MACs. TransformWorld uses the same MACs and sign convention.
    private static Gte.Loaded LoadRotation(int[] words) => Gte.Load(new Gte.Mat(words, 0, 0, 0));

    private static Point TransformWords(Gte.Loaded basis, Point p)
    {
        var (x, y, z) = Gte.TransformWorld(basis, (short)(p.X >> 4), (short)(p.Y >> 4), (short)(p.Z >> 4));
        return new Point(x, y, z);
    }
}
