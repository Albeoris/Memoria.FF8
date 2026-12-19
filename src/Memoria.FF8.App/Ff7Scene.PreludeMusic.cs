using Memoria.FF7.Resources;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private const int PreludeMusicTrack = 0x5F;
    private PreparedPcmMusic? preludeMusic;

    private void UpdatePreludeAudio(bool play, int volume = 127)
    {
        if (!audioEnabled)
        {
            return;
        }
        if (preludeMusic is null)
        {
            if (musicDecoder?.IsPending(MusicDecodeOwner) != true)
            {
                audioNative ??= Ff7PcExecutableData.Load(installation);
                BeginMusicDecode(audioNative.MusicNames[PreludeMusicTrack], PcmMusicRepeat.WholeTrackIfUntagged, (prepared, _) => preludeMusic = prepared);
            }
            musicDecoder?.Pump();
            if (preludeMusic is null)
            {
                return;
            }

            // Decode the selected title track during the credits. Only UpdateTitleAudio
            // pumps this completion, so the two voices can never overlap.
            titleMusicSelection = dialoguePreferences?.Invoke().Ff7TitleMusic ?? TitleMusicTrack.Default;
            BeginTitleMusicDecode();
        }
        if (play)
        {
            int gain = NativeGain(volume, dialoguePreferences?.Invoke().MusicVolume ?? 100);
            musicPlayback ??= preludeMusic.Start(audioOutput, 0, false, gain, 100, audioPaused);
            musicPlayback.SetGain(gain);
        }
        audioOutput.ThrowIfFailed();
    }

    private void RestartPreludeAudio()
    {
        musicPlayback?.Dispose();
        musicPlayback = null;
    }

    private void FinishPreludeAudio()
    {
        if (preludeMusic is null)
        {
            // An early skip must cancel even a completed but unpublished Prelude.
            StopMusicAudio();
        }
        else
        {
            RestartPreludeAudio();
            preludeMusic = null;
        }
        UpdateTitleAudio();
    }
}
