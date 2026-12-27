using System.Security.Cryptography;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private Ff7SoundVoicePosition[]? pendingSounds;
    private Ff7MusicVoicePosition? pendingMusic;
    private Ff7MusicVoicePosition? musicSource;
    private bool legacyMusicPosition;

    private readonly record struct DecodedSound(PcmAudio Pcm, bool Streamed, bool Loop, int LoopStart, int LoopEnd, string Fingerprint, int NativeRate, double? LoopDelay);

    private DecodedSound DecodeSound(int soundId, Ff7SoundVoicePosition? saved = null)
    {
        if (installation.ModOptions.ExternalSfx && SelectExternalSound(soundId, saved) is { } external)
        {
            Ff7SoundDescription source = Ff7SoundResources.Describe(installation, soundId - 1);
            (PcmAudio audio, string fingerprint) = samples.Read(mediaToolsDirectory, external);
            bool streamed = Ff7NativeBattleSound.SelectChannel(source.CompressedByteLength, source.Loop) == 0;
            return new(audio, streamed, source.Loop, 0, source.Loop ? audio.Bytes.Length : 0, fingerprint, source.NativeSampleRate, null);
        }
        if (!soundCache.TryGetValue(soundId - 1, out var decoded))
        {
            Ff7SoundSample sample = Ff7SoundResources.Read(installation, soundId - 1);
            PcmAudio pcm = PcmAudioDecoder.ReadWave(sample.WaveBytes);
            (int start, int end) = sample.Loop ? Ff7SoundChannels.ConvertLoopBounds(sample, pcm.SampleRate, pcm.Channels) : default;
            decoded = new(pcm, Ff7NativeBattleSound.SelectChannel(sample.CompressedByteLength, sample.Loop) == 0, sample.Loop, start, end, Convert.ToHexString(SHA256.HashData(sample.WaveBytes)), sample.NativeSampleRate, sample.Loop && sample.LoopStartPcmByte != 0 ? Ff7NativeSoundFrequency.LoopDelayMilliseconds(sample.LoopStartPcmByte, sample.NativeSampleRate) / 1000d : null);
            soundCache.Add(soundId - 1, decoded);
        }
        return decoded;
    }

    private Ff7AudioPresentationState CaptureAudioPresentation()
    {
        if (Session?.Battle is null)
        {
            ApplyNativeResidentStops();
            RefreshNativeGains();
            RefreshNativePans();
            RefreshNativeFrequencies();
        }
        Ff7AudioPresentationState Capture(int queued)
        {
            Ff7MusicVoicePosition? music = pendingMusic;
            if (musicPlayback is not null && musicSource is Ff7MusicVoicePosition source)
            {
                (double positionFrames, bool repeating) = musicPlayback.CaptureFramePosition(queued);
                long frames = (long)positionFrames;
                if (!source.IsStreaming && frames >= source.LoopEndFrames)
                {
                    if (musicRepeats)
                    {
                        frames = source.LoopStartFrames + (frames - source.LoopStartFrames) % (source.LoopEndFrames - source.LoopStartFrames);
                        repeating = true;
                    }
                    else
                    {
                        frames = source.LoopEndFrames - 1;
                        repeating = false;
                    }
                }
                music = source with { PositionFrames = frames, LoopStarted = repeating };
            }
            return new() { Sounds = pendingSounds ?? samples.Capture(soundChannels.Capture(queued)), Music = music, GuestSoundPayload = CaptureGuestSounds(queued) };
        }
        return audioOutput.CapturePlaybackPosition(Capture);
    }

    private void RestoreAudioPresentation(Ff7AudioPresentationState? saved, bool restoring)
    {
        pendingSounds = null;
        pendingGuestSounds = null;
        pendingMusic = null;
        legacyMusicPosition = restoring && saved is null;
        if (saved is null)
        {
            if (restoring)
            {
                Console.Error.WriteLine("FFVII compatibility: this save has no captured audio presentation; SFX reset and music resumes approximately from recorded music time.");
            }
            return;
        }
        if (saved.Version != 1)
        {
            Console.Error.WriteLine("FFVII compatibility: unsupported optional audio presentation was reset; recorded progress is preserved.");
            return;
        }
        saved.Validate();
        pendingSounds = saved.Sounds;
        pendingGuestSounds = saved.GuestSoundPayload?.ToArray();
        pendingMusic = saved.Music;
    }

    private void RestorePendingSounds()
    {
        if (pendingSounds is not Ff7SoundVoicePosition[] saved || !audioEnabled)
        {
            return;
        }
        pendingSounds = null;
        foreach (Ff7SoundVoicePosition position in saved.OrderByDescending(voice => voice.Channel))
        {
            try
            {
                var decoded = DecodeSound(position.SoundId, position);
                bool streamed = decoded.Streamed && position.Channel == 0;
                if (!soundChannels.RestoreVoice(audioOutput, decoded.Pcm.Bytes, decoded.Pcm.SampleRate, decoded.Pcm.Channels, position.SoundId, streamed, decoded.Loop, decoded.LoopStart, decoded.LoopEnd, decoded.Fingerprint, position, decoded.NativeRate, decoded.LoopDelay))
                {
                    Console.Error.WriteLine("FFVII compatibility: a saved SFX resource/format no longer matches the selected installation; that presentation voice was reset.");
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentOutOfRangeException)
            {
                Console.Error.WriteLine("FFVII compatibility: a saved SFX resource is unavailable; that presentation voice was reset.");
            }
        }
        soundChannels.Pause(audioPaused);
    }

    internal static long ResolveNativeMusicResumeFrames(Ff7MusicVoicePosition? saved, Ff7NativeMusicTimeline timeline, long musicTicks, int sampleRate, int frameCount, bool legacyPosition, bool? presentationRepeats = null)
    {
        if (saved is { LoopStarted: true } && !(presentationRepeats ?? timeline.Loops))
        {
            return timeline.IsPlaying(musicTicks) ? Math.Min(frameCount, checked((long)((Int128)musicTicks * sampleRate / 30))) : frameCount;
        }
        return saved?.PositionFrames ?? (legacyPosition ? checked((long)((Int128)musicTicks * sampleRate / 30)) : 0);
    }

    private Ff7MusicVoicePosition? ResumeMusicPosition(int track, string fingerprint, PreparedPcmMusic prepared)
    {
        Ff7MusicVoicePosition? saved = pendingMusic;
        pendingMusic = null;
        if (saved is null)
        {
            return null;
        }
        PcmAudio pcm = prepared.Pcm;
        if (saved.Track == track && saved.Fingerprint.Equals(fingerprint, StringComparison.OrdinalIgnoreCase) && saved.SampleRate == pcm.SampleRate && saved.Channels == pcm.Channels && saved.LoopStartFrames == prepared.LoopStartFrames && saved.LoopEndFrames == prepared.EndFrames)
        {
            return saved;
        }
        Console.Error.WriteLine("FFVII compatibility: saved music resource/format no longer matches the selected track; its presentation restarts.");
        return null;
    }
}
