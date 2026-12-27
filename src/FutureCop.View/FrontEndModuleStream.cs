using System.Buffers.Binary;
using FutureCop.Assets;

namespace FutureCop.View;

/// <summary>
/// The <c>D_800A0B70</c> reader words of the front-end module that <c>gStartVagmAudioStream</c>
/// (<c>func_8002A16C</c>) reads and writes. The three stream words come from the archive's <c>CTRL</c>
/// chunk (<c>gParseStreamedModuleChunks.c:126-131</c>): CW/FE.MIS carries <c>0x144000</c>, 0 and the base
/// <c>0x96000</c>, where its <c>MenuTune1</c> stream header lies.
/// </summary>
/// <remarks>
/// The repositioned read itself is not ported. No <c>VAGM</c> block is queued into the mixer's ring, so
/// the call gate stays at the 3 a start writes and never reaches the 1 of
/// <c>gParseStreamedModuleChunks.c:149</c>; <c>func_8002A58C</c> only tests it against 0. The audible
/// side is <see cref="MenuMusicLoop"/>, which follows that gate.
/// </remarks>
public sealed class FrontEndModuleStream
{
    private readonly bool _armed;
    private readonly int _vagmBase;
    private readonly int _streamBase;

    /// <param name="archive">The front-end archive; an empty or foreign file leaves the stream unarmed.</param>
    public FrontEndModuleStream(byte[] archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        _streamBase = CanmPortraitBank.ModuleStreamBase(archive);
        if (archive.Length < 0x18 || BinaryPrimitives.ReadUInt32LittleEndian(archive) != CanmPortraitBank.CtrlTag) return;
        _armed = BinaryPrimitives.ReadInt32LittleEndian(archive.AsSpan(0x0C)) != 0;
        _vagmBase = BinaryPrimitives.ReadInt32LittleEndian(archive.AsSpan(0x10));
    }

    /// <summary><c>unk20</c>, the stop byte of the module read.</summary>
    public bool ReadStopped { get; private set; }

    /// <summary><c>unk08</c>, the module read position.</summary>
    public int ReadPosition { get; private set; }

    /// <summary>
    /// The state after the front-end module loaded: the read callback stops the read at the stream base
    /// (<c>gCompleteModuleBufferRead.c:88-91</c>). Shutting the stream down sets the stop byte again
    /// (<c>gResetVagmStreamState.c:37-39</c>); the front end never raises load bit <c>0x40</c>.
    /// </summary>
    public void ModuleLoaded(SoundMixer mixer)
    {
        ReadPosition = _streamBase;
        ReadStopped = true;
        mixer.MarkVagmReaderStopped = () => ReadStopped = true;
    }

    /// <summary><c>func_8002A16C</c> <c>gStartVagmAudioStream</c> with this module's reader words.</summary>
    public bool Start(SoundMixer mixer, int arg0)
    {
        if (!mixer.StartVagmAudioStream(arg0, _armed, ReadStopped, loadBitSet: false, _streamBase, _vagmBase))
            return false;
        ReadStopped = mixer.VagmStartReadStopped;      // gStartVagmAudioStream.c:68
        ReadPosition = mixer.VagmStartReadPosition;    // :69
        return true;
    }
}
