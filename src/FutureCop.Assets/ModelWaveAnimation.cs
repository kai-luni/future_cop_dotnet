namespace FutureCop.Assets;

/// <summary>3DAL count and entry bytes, before the loader replaces the chunk header pointers.</summary>
public sealed record ModelWaveAnimation(int Count, byte[] Entries);

/// <summary>Bound model-wave nodes, stepped like func_800135C0 before the texture animations.</summary>
public sealed class ModelWaveAnimationSet
{
    private readonly Model[] _models;

    public ModelWaveAnimationSet(IEnumerable<Model> models) =>
        _models = models.Where(m => m.WaveAnimation is not null).Reverse().ToArray();

    public void Advance(int frameTime)
    {
        foreach (var model in _models)
        {
            var wave = model.WaveAnimation!;
            if (wave.Count <= 0 || wave.Entries.Length < 8) continue;
            var entry = wave.Entries;
            int index = entry[0];
            if (index >= model.Polygons.Count) continue;
            int phase = unchecked(frameTime * entry[1]) & 0xFFF;
            if (phase >= 0x800) phase = 0xFFF - phase;
            byte Channel(int start, int end) => unchecked((byte)(start + ((end - (start - 1)) * phase) / 2048));
            var polygon = model.Polygons[index];
            // The retail loop repeats the same entry for count > 1; repeating this idempotent write
            // produces the same final record without accidentally advancing the entry pointer.
            model.Polygons[index] = polygon with
            {
                V1 = Channel(entry[2], entry[5]),
                V2 = Channel(entry[3], entry[6]),
                V3 = Channel(entry[4], entry[7]),
            };
        }
    }
}
