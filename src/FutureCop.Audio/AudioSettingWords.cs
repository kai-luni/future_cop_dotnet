namespace FutureCop.Assets;

/// <summary>
/// The sound option words retail keeps as globals: the stereo flag <c>D_8009F730</c> and the volumes
/// <c>D_8009F330</c>, <c>D_8009F334</c> and <c>D_8009F338</c>. <c>gInitSoundState</c> writes them once at
/// boot (gInitSoundState.c:45-50) and no module load resets them. The port builds one
/// <see cref="SoundMixer"/> per module, so the words have to be handed to each new mixer.
/// </summary>
public readonly record struct AudioSettingWords(bool Stereo, int SfxVolume, int VagmVolume, int VoiceVolume)
{
    /// <summary>Writes the words in the setter order of gApplySavedAudioSettings.c:42-45.</summary>
    public void ApplyTo(SoundMixer mixer)
    {
        ArgumentNullException.ThrowIfNull(mixer);
        mixer.SetStereoSoundMode(Stereo ? 1 : 0);
        mixer.SetSfxVolume(SfxVolume);
        mixer.SetVagmVolumeSetting(VagmVolume);
        mixer.SetVoiceVolume(VoiceVolume);
    }
}
