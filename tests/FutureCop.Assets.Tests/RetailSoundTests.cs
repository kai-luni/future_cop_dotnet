using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

public class RetailSoundTests
{
    [Fact]
    public void AudioPipeKeepsAtMostOnePageOfPreMixedAudio()
    {
        // Both desktop writers must bound their pipe backlog to keep input sounds responsive.
        if (!OperatingSystem.IsLinux()) return;
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("sleep", "5")
        {
            RedirectStandardInput = true,
            UseShellExecute = false
        })!;
        try
        {
            Assert.True(LinuxAudioPipe.TryLimit(process.StandardInput.BaseStream));
            int fd = checked((int)((System.IO.Pipes.PipeStream)process.StandardInput.BaseStream).SafePipeHandle.DangerousGetHandle());
            Assert.InRange(GetPipeSize(fd, 1032), 1, 4096);
        }
        finally { process.Kill(); process.WaitForExit(); }
    }

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    private static extern int GetPipeSize(int fd, int cmd);

    [RetailFact]
    public void RetailSamplesPreservePerChannelVolume()
    {
        // gComputeStereoVoiceLevels uses Cvkh sub-entry bytes 1 and 2 (800223B0.c:46-48).
        string root = LevelTerrainTests.FindDisc()!;
        var frontEnd = SoundBank.FromMisFile(Path.Combine(root, "CW", "FE.MIS"));
        var level = SoundBank.FromMisFile(Path.Combine(root, "PA", "CONFT.MIS"));
        var menu = Assert.Single(frontEnd.LookupHigh(0x47)!.Samples);
        var weapon = Assert.Single(level.LookupEffect(0x2F)!.Samples);
        Assert.Equal((115, 115), (menu.LeftVolume, menu.RightVolume));
        Assert.Equal((90, 90), (weapon.LeftVolume, weapon.RightVolume));
    }

    [RetailFact]
    public void MixerAppliesRetailChannelVolumeAndPan()
    {
        // gComputeStereoVoiceLevels uses centered pan 64 and Cvkh channel gains (800223B0.c:40-48)
        // at the D_8009F330 word 0x40 of gInitSoundState (80044F8C.c:48).
        string path = Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "FE.MIS");
        var bank = SoundBank.FromMisFile(path);
        var sample = Assert.Single(bank.LookupHigh(0x47)!.Samples);
        var mixer = new SoundMixer(bank, (int)sample.SampleRateHz);
        Assert.Equal(0x40, mixer.MusicVolume);
        Assert.True(mixer.PlayHigh(0x47));
        Assert.Equal(0x40, mixer.LastPlay!.Value.Volume);
        short[] actual = new short[64];
        mixer.MixInto(actual);
        int gain = (0x40 * sample.LeftVolume) >> 7;
        for (int i = 0; i < actual.Length / 2; i++)
        {
            short expected = (short)Math.Clamp((int)MathF.Round(sample.Pcm[i] * (gain / 127f * 0.7f)), short.MinValue, short.MaxValue);
            Assert.Equal(expected, actual[i * 2]);
            Assert.Equal(expected, actual[i * 2 + 1]);
        }
    }

    [RetailFact]
    public void FrontEndBankResolvesRetailMenuSample()
    {
        // FE.MIS Cshd maps sound 0x46 to Cvkh/Cvkb group 0 sample 0.
        string path = Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "FE.MIS");
        var type = typeof(MenuMusic).Assembly.GetType("FutureCop.Assets.SoundBank");
        Assert.NotNull(type);
        var bank = type!.GetMethod("FromMisFile")!.Invoke(null, new object[] { path })!;
        var entry = type.GetMethod("LookupHigh")!.Invoke(bank, new object[] { (byte)0x46 });
        Assert.NotNull(entry);
    }

    [RetailFact]
    public void FrontEndMenuSampleIsTheFirstSampleOfCvkhResourceOne()
    {
        // FE.MIS Cshd entry for sound 0x46 names Cvkh/Cvkb resource id 1, sub-entry 0, single sample.
        string path = Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "FE.MIS");
        var entry = SoundBank.FromMisFile(path).LookupHigh(0x46);
        Assert.NotNull(entry);
        var sample = Assert.Single(entry!.Samples);
        Assert.Equal(1, sample.GroupId);
        Assert.Equal(0, sample.SampleIndex);
    }

    [Fact]
    public void UploadCvkSpuDataRoundsTo64BytesAndResetsTheCursorOnModeOne()
    {
        // gUploadCvkSpuDataAndWait (func_80023CA4, gUploadCvkSpuDataAndWait.c:37-59): the SPU base is
        // required (:42), mode 1 resets the cursor (:43), the payload rounds up to 64 bytes (:44) and the
        // cursor advances by the rounded count on success (:54).
        var mixer = new SoundMixer();
        const int chunkSize = 0x4618; // CW/M2C.MIS stream 39's single VAGB block at 0x342024
        // The VAGB arm's accounting formula ((size + 0x27) >> 6) << 6 on the full chunk size
        // (gParseStreamedModuleChunks.c:161) is the same number the upload returns for size - 0x18.
        Assert.Equal(((chunkSize + 0x27) >> 6) << 6, mixer.UploadCvkSpuData(chunkSize - 0x18, 1));
        Assert.Equal(0x4600, mixer.SpuUploadCursor);
        Assert.Equal(0x40, mixer.UploadCvkSpuData(1, 2)); // one byte rounds up to 64
        Assert.Equal(0x4640, mixer.SpuUploadCursor);
        Assert.Equal(0x1240, mixer.UploadCvkSpuData(0x1234, 1)); // mode 1 resets the cursor first
        Assert.Equal(0x1240, mixer.SpuUploadCursor);
        mixer.SpuBasePresent = false;
        Assert.Equal(0, mixer.UploadCvkSpuData(0x1000, 1)); // :42 requires gSpuBufferPtr
        Assert.Equal(0x1240, mixer.SpuUploadCursor);        // a failed upload advances nothing
    }

    [Fact]
    public void TrackedVoiceStartsOnAcquireAndEndsOnItsOwnDeadline()
    {
        var mixer = new SoundMixer();
        int marks = 0;
        mixer.TrackedVoiceStopped = () => marks++; // the gMarkPortraitVoiceStopped tail, :68
        // gAcquireTrackedSoundVoice (func_80024064): gAllocPrioritySoundVoice(0x7F, 0xA, 0, 0xFF).
        Assert.Equal(1, mixer.AcquireTrackedSoundVoice(39, 0x4600));
        Assert.Equal(0x4600 / 21, mixer.TrackedVoiceDelay); // 853, gAcquireTrackedSoundVoice.c:78
        Assert.False(mixer.TrackedVoicePlaying);
        Assert.True(mixer.StartTrackedSoundVoice(100));     // func_80023F08
        Assert.True(mixer.TrackedVoicePlaying);
        Assert.Equal(100 + 853, mixer.TrackedVoiceDeadline); // :75 time = gFrameTickCounter + delay
        Assert.True(mixer.HalfVolumeLimit);                   // func_80045050 set D_8009F738
        Assert.Equal(0, marks);
        mixer.UpdateTrackedSoundVoice(100 + 853); // deadline == tick is not yet past (:34 strict <)
        Assert.True(mixer.TrackedVoicePlaying);
        Assert.Equal(0, marks);
        mixer.UpdateTrackedSoundVoice(100 + 854); // deadline < tick: the voice ends on its own
        Assert.False(mixer.TrackedVoicePlaying);
        Assert.Equal(1, marks);
        Assert.False(mixer.HalfVolumeLimit); // func_80045370 cleared D_8009F738 (flag18 clear)
        Assert.Equal(0, mixer.TrackedVoiceDeadline);
        mixer.UpdateTrackedSoundVoice(100 + 900); // no deadline and no state: no-op
        Assert.Equal(1, marks);
    }

    [Fact]
    public void TrackedVoiceGuardsMatchTheOriginal()
    {
        var mixer = new SoundMixer();
        int marks = 0;
        mixer.TrackedVoiceStopped = () => marks++;

        // No CVK enable: the acquire does nothing (gAcquireTrackedSoundVoice.c:61).
        mixer.CvkSystemActive = false;
        Assert.Equal(0, mixer.AcquireTrackedSoundVoice(39, 0x4600));
        Assert.False(mixer.TrackedVoicePlaying);
        mixer.CvkSystemActive = true;

        // The delay cap: a quotient of 0xBB9 or more becomes 0x834 (gAcquireTrackedSoundVoice.c:79-80).
        Assert.Equal(1, mixer.AcquireTrackedSoundVoice(39, 0xBB9 * 21));
        Assert.Equal(0x834, mixer.TrackedVoiceDelay);

        // No SPU base: the start stops and marks (gStartTrackedSoundVoice.c:52 -> func_80023E84).
        mixer.SpuBasePresent = false;
        Assert.False(mixer.StartTrackedSoundVoice(50));
        Assert.False(mixer.TrackedVoicePlaying);
        Assert.Equal(1, marks);
        mixer.SpuBasePresent = true;

        // Re-acquiring while playing stops the old voice first (:62-63) and marks it.
        Assert.Equal(1, mixer.AcquireTrackedSoundVoice(39, 0x4600));
        Assert.True(mixer.StartTrackedSoundVoice(100));
        Assert.Equal(1, marks);
        Assert.Equal(1, mixer.AcquireTrackedSoundVoice(39, 0x4600));
        Assert.Equal(2, marks);
        Assert.False(mixer.TrackedVoicePlaying);

        // ReleaseTrackedVoiceHandle is the same stop without the mark tail: the request ring's
        // guarded stop performs gMarkPortraitVoiceStopped itself (gStopPortraitStreamAndVoice.c:41-45).
        Assert.True(mixer.StartTrackedSoundVoice(200));
        mixer.ReleaseTrackedVoiceHandle();
        Assert.Equal(2, marks);
        Assert.False(mixer.TrackedVoicePlaying);

        // gSoundHaltAllVoices calls func_80023E84 too (gStopTrackedSoundVoice.c callers).
        Assert.Equal(1, mixer.AcquireTrackedSoundVoice(39, 0x4600));
        Assert.True(mixer.StartTrackedSoundVoice(300));
        mixer.StopAll();
        Assert.Equal(3, marks);
        Assert.False(mixer.TrackedVoicePlaying);
    }

    [Fact]
    public void VagmStartGuardsPrimeAndInitializeMatchTheOriginal()
    {
        var mixer = new SoundMixer();
        // gStartVagmAudioStream.c:58-59: every guard must pass for the start to arm.
        Assert.False(mixer.StartVagmAudioStream(1, streamArmed: false, readStopped: true, loadBitSet: false));
        Assert.False(mixer.StartVagmAudioStream(1, streamArmed: true, readStopped: false, loadBitSet: false));
        Assert.False(mixer.StartVagmAudioStream(1, streamArmed: true, readStopped: true, loadBitSet: true));
        Assert.Equal(0, mixer.VagmCallGate);
        Assert.True(mixer.StartVagmAudioStream(1, streamArmed: true, readStopped: true, loadBitSet: false));
        Assert.Equal(3, mixer.VagmCallGate); // from 0, with the prime count reset (:60-62)
        Assert.Equal(0, mixer.VagmPrimeBlockCount);
        Assert.True(mixer.StartVagmAudioStream(1, true, true, false));
        Assert.Equal(4, mixer.VagmCallGate); // a set gate moves to 4 (:64)
        mixer.SetVagmVolumeSetting(0);
        Assert.False(mixer.StartVagmAudioStream(1, true, true, false)); // the volume guard (:50-59)
        mixer.SetVagmVolumeSetting(0x40);

        // The parser VAGM arm's sound side (gParseStreamedModuleChunks.c:134-157): with the gate at 4
        // a queued block moves it to 1; priming needs the gate at 3 and two blocks before the
        // initialize (func_800244A4) runs and returns the gate to 1.
        var priming = new SoundMixer();
        Assert.True(priming.StartVagmAudioStream(1, true, true, false));
        Assert.Equal(3, priming.VagmCallGate);
        Assert.True(priming.QueueVagmBlock());
        Assert.Equal(1, priming.VagmPrimeBlockCount);
        Assert.Equal(3, priming.VagmCallGate);
        Assert.False(priming.VagmStreamStarted);
        Assert.True(priming.QueueVagmBlock());
        Assert.Equal(2, priming.VagmPrimeBlockCount);
        Assert.Equal(1, priming.VagmCallGate);
        Assert.True(priming.VagmStreamConfigured);
        Assert.True(priming.VagmStreamStarted);
        Assert.Equal(0x37B4, priming.VagmStreamRate);     // gInitializeVagmAudioStream.c:67
        Assert.Equal(0x2FC0, priming.VagmStreamBlockBytes);
        Assert.Equal(1, priming.VagmCommandState);        // :64
        Assert.Equal(0x1C2, priming.VagmDeficitScale);     // :65
        Assert.Equal((0x40, 0), priming.VagmChannelMix0);   // stereo mode on from gInitSoundState (:77-79)
        Assert.Equal((0x40, 0x7F), priming.VagmChannelMix1);
        // The initialize took the first block (gReplaceVagmAudioStreamBuffer.c:47), so three of the
        // four slots are free again; the ring then refuses a block whose write slot is still occupied.
        Assert.True(priming.QueueVagmBlock());
        Assert.True(priming.QueueVagmBlock());
        Assert.True(priming.QueueVagmBlock());
        Assert.False(priming.QueueVagmBlock());
        // Mono mode centers both channel pans (:81-82).
        var mono = new SoundMixer();
        mono.SetStereoSoundMode(0);
        Assert.True(mono.StartVagmAudioStream(1, true, true, false));
        Assert.True(mono.QueueVagmBlock());
        Assert.True(mono.QueueVagmBlock());
        Assert.True(mono.VagmStreamStarted);
        Assert.Equal((0x40, 0x40), mono.VagmChannelMix0);
        Assert.Equal((0x40, 0x40), mono.VagmChannelMix1);
        // No CVK enable: the initialize returns 0 (gInitializeVagmAudioStream.c:56).
        mono.CvkSystemActive = false;
        Assert.Equal(0, mono.InitializeVagmAudioStream());
    }

    [Fact]
    public void VagmVolumeSetterRefreshesLiveChannelMixes()
    {
        // Todo 371: gSetVagmVolumeSetting (func_80045238) forwards the stored value to
        // gSetVagmAudioStreamVolume (func_80024730), which refreshes both channel mixes on the
        // same mixer while the command state is nonzero. One mixer throughout; the stream is
        // primed only through the production start/queue path, never by writing state by hand.
        var mixer = new SoundMixer();

        // Command state zero: the setter changes the clamped setting only
        // (gSetVagmAudioStreamVolume.c:32 skips the mode query and both mixes).
        Assert.Equal(0, mixer.VagmCommandState);
        mixer.SetVagmVolumeSetting(0x80);
        Assert.Equal(0x7F, mixer.VagmVolumeSetting);   // gSetVagmVolumeSetting.c:42-54 clamp
        Assert.Equal((0, 0), mixer.VagmChannelMix0);
        Assert.Equal((0, 0), mixer.VagmChannelMix1);

        // Prime at volume 0x40: the start plus two queued blocks run the initialize
        // (gParseStreamedModuleChunks.c:134-157 -> gInitializeVagmAudioStream, func_800244A4).
        mixer.SetVagmVolumeSetting(0x40);
        Assert.True(mixer.StartVagmAudioStream(1, true, true, false));
        Assert.True(mixer.QueueVagmBlock());
        Assert.True(mixer.QueueVagmBlock());
        Assert.Equal(1, mixer.VagmCommandState);       // gInitializeVagmAudioStream.c:64
        Assert.True(mixer.VagmStreamStarted);
        Assert.Equal((0x40, 0), mixer.VagmChannelMix0);    // stereo priming pans (:77-79)
        Assert.Equal((0x40, 0x7F), mixer.VagmChannelMix1);

        // Live refresh in stereo: channel 0 pan 0, channel 1 pan 0x7F
        // (gSetVagmAudioStreamVolume.c:34-35), level/pan stored via gStoreStreamChannelMix
        // (func_800227BC, independent 0..0x7F clamps). Inputs mirror leaf_flow_harness.c
        // test_vagm_volume (-1, 0x40, 0x80, 0x7F).
        mixer.SetVagmVolumeSetting(-1);
        Assert.Equal(0, mixer.VagmVolumeSetting);
        Assert.Equal((0, 0), mixer.VagmChannelMix0);
        Assert.Equal((0, 0x7F), mixer.VagmChannelMix1);

        mixer.SetVagmVolumeSetting(0x40);
        Assert.Equal(0x40, mixer.VagmVolumeSetting);
        Assert.Equal((0x40, 0), mixer.VagmChannelMix0);
        Assert.Equal((0x40, 0x7F), mixer.VagmChannelMix1);

        mixer.SetVagmVolumeSetting(0x80);
        Assert.Equal(0x7F, mixer.VagmVolumeSetting);
        Assert.Equal((0x7F, 0), mixer.VagmChannelMix0);
        Assert.Equal((0x7F, 0x7F), mixer.VagmChannelMix1);

        // Switch to mono between the last two requests: 0x80 and 0x7F both clamp to 0x7F,
        // but the second request must still refresh the pans to 0x40/0x40
        // (gSetVagmAudioStreamVolume.c:38-39 reads the selector on every call).
        mixer.SetStereoSoundMode(0);
        mixer.SetVagmVolumeSetting(0x7F);
        Assert.Equal(0x7F, mixer.VagmVolumeSetting);
        Assert.Equal((0x7F, 0x40), mixer.VagmChannelMix0);
        Assert.Equal((0x7F, 0x40), mixer.VagmChannelMix1);

        // The refresh never resets the ring, the call gate or the running stream.
        Assert.Equal(1, mixer.VagmCommandState);
        Assert.Equal(1, mixer.VagmCallGate);
        Assert.Equal(2, mixer.VagmPrimeBlockCount);
        Assert.True(mixer.VagmStreamConfigured);
        Assert.True(mixer.VagmStreamStarted);
        // Ring occupancy is untouched: the initialize took one of the two primed blocks, so
        // three more fit before the write slot is occupied again (same walk as the priming test).
        Assert.True(mixer.QueueVagmBlock());
        Assert.True(mixer.QueueVagmBlock());
        Assert.True(mixer.QueueVagmBlock());
        Assert.False(mixer.QueueVagmBlock());
        Assert.Equal(2, mixer.VagmPrimeBlockCount);    // gate 1 queues never re-prime
    }
}
