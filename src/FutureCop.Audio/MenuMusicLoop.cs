namespace FutureCop.Assets;

/// <summary>
/// The front-end music transport both menu hosts mix from: the decoded <c>MenuTune1</c> loop of
/// <see cref="MenuMusic"/>, gated by the VAGM stream words of the front-end mixer. Retail plays these
/// blocks through the VAGM stream of <c>D_800A0968</c>; the port decodes them up front, so only the
/// stream's on/off state <c>D_8009F6DC</c> (<see cref="SoundMixer.VagmStreamActive"/>) and a zero volume
/// word <c>D_8009F334</c> reach this loop.
/// </summary>
/// <remarks>
/// Deviations: a nonzero volume word does not scale the music, and a restarted stream continues at the
/// sample where it stopped instead of at the start of block <c>D_8009F6E4</c>.
/// </remarks>
public sealed class MenuMusicLoop
{
    private readonly short[] _samples;
    private readonly SoundMixer? _mixer;
    private volatile bool _enabled = true;
    private int _position;

    /// <param name="samples">Interleaved stereo samples; an empty array is silence.</param>
    /// <param name="mixer">The front-end mixer that owns the stream words. Null (no sound bank) leaves
    /// <see cref="Enabled"/> as the only gate.</param>
    public MenuMusicLoop(short[] samples, SoundMixer? mixer)
    {
        ArgumentNullException.ThrowIfNull(samples);
        _samples = samples;
        _mixer = mixer;
    }

    /// <summary>The movie guard of func_80047690 (gPlayMovieClip.c:45,57) for a host without a mixer.</summary>
    public bool Enabled { get => _enabled; set => _enabled = value; }

    /// <summary>Whether the loop advances: the stream state of func_8002A58C.</summary>
    public bool Running => _enabled && _samples.Length >= 2 && _mixer?.VagmStreamActive != false;

    /// <summary>
    /// Writes the next samples over <paramref name="pcm"/>. A stopped stream is silence and keeps its
    /// position; a running stream with volume word 0 advances silently (gStoreStreamChannelMix takes the
    /// word as the channel level).
    /// </summary>
    public void Fill(short[] pcm)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        Array.Clear(pcm);
        if (!Running) return;
        bool muted = _mixer?.VagmVolumeSetting == 0;
        for (int filled = 0; filled < pcm.Length;)
        {
            int count = Math.Min(pcm.Length - filled, _samples.Length - _position);
            if (!muted) Array.Copy(_samples, _position, pcm, filled, count);
            filled += count;
            _position += count;
            if (_position >= _samples.Length) _position = 0;
        }
    }
}
