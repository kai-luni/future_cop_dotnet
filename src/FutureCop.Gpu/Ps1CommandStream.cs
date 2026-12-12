namespace FutureCop.Gpu;

/// <summary>
/// One draw area of the frame: the screen rectangle a region pass owns, in PS1 screen pixels and
/// exclusive at <see cref="X1"/> / <see cref="Y1"/>. The PS1 GPU clips every primitive of the pass
/// to it (<c>gBuildDrawAreaPacket</c> of <c>gSubmitRenderFrame.c:251-264</c> builds the 0xE3/0xE4
/// pair: sub-screen 0 is <c>[0, 0xA0)</c>, sub-screen 1 <c>[0xA0, 0x140)</c>, height 0xF0).
/// </summary>
public readonly record struct Ps1DrawArea(int X0, int Y0, int X1, int Y1);

/// <summary>
/// One draw-area command of a <see cref="Ps1CommandStream"/>: it takes effect at primitive
/// <paramref name="First"/> and holds until the next command.
/// </summary>
public readonly record struct Ps1DrawAreaCommand(int First, Ps1DrawArea Area);

/// <summary>
/// Reusable ordered list of primitives for one frame. Add/Clear reuse the backing array, so a
/// steady-state frame does not allocate once <see cref="Capacity"/> is large enough.
/// </summary>
/// <remarks>
/// The stream preserves insertion order exactly; <see cref="Ps1Primitive.SortKey"/> is advisory
/// only. Painter's order is the caller's job (LevelScene orders far-to-near before emitting).
/// Draw-area commands are kept next to the primitives, not inside them: a pass boundary never
/// becomes a primitive, so the primitive counts the scene reports stay the numbers of the retail
/// packets.
/// </remarks>
public sealed class Ps1CommandStream
{
    private const int InitialCapacity = 256;

    private Ps1Primitive[] _items;
    private readonly List<Ps1DrawAreaCommand> _drawAreas = new();

    public Ps1CommandStream()
        : this(InitialCapacity)
    {
    }

    public Ps1CommandStream(int capacity)
    {
        if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _items = new Ps1Primitive[capacity];
    }

    public int Count { get; private set; }

    public int Capacity => _items.Length;

    /// <summary>The queued primitives in insertion order.</summary>
    public ReadOnlySpan<Ps1Primitive> Primitives => _items.AsSpan(0, Count);

    public Ps1Primitive this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
            return _items[index];
        }
    }

    public void Add(in Ps1Primitive primitive)
    {
        if (Count == _items.Length) Grow(Count + 1);
        _items[Count++] = primitive;
    }

    /// <summary>Convenience form: builds and appends the primitive in one call.</summary>
    public void Add(TextureKey key, bool semiTransparent, in Ps1Vertex v0, in Ps1Vertex v1,
        in Ps1Vertex v2, int sortKey = 0)
    {
        Add(new Ps1Primitive(key, semiTransparent, in v0, in v1, in v2, sortKey));
    }

    public void AddRange(ReadOnlySpan<Ps1Primitive> primitives)
    {
        if (primitives.Length == 0) return;
        EnsureCapacity(Count + primitives.Length);
        primitives.CopyTo(_items.AsSpan(Count));
        Count += primitives.Length;
    }

    /// <summary>
    /// Draw-area commands of the frame in insertion order; empty for a frame the scene drew without
    /// a region pass boundary (the solo view).
    /// </summary>
    public IReadOnlyList<Ps1DrawAreaCommand> DrawAreas => _drawAreas;

    /// <summary>Clips every primitive added from now on to <paramref name="area"/>.</summary>
    public void AddDrawArea(Ps1DrawArea area) => _drawAreas.Add(new Ps1DrawAreaCommand(Count, area));

    public void Clear()
    {
        Count = 0;
        _drawAreas.Clear();
    }

    /// <summary>Grows the backing array so <paramref name="capacity"/> items fit without reallocating.</summary>
    public void EnsureCapacity(int capacity)
    {
        if (capacity > _items.Length) Grow(capacity);
    }

    private void Grow(int required)
    {
        int size = _items.Length == 0 ? InitialCapacity : _items.Length * 2;
        if (size < required) size = required;
        Array.Resize(ref _items, size);
    }
}
