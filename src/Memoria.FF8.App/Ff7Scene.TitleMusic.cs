using Memoria.FF7.Resources;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private string titleMusicSelection = TitleMusicTrack.Default;
    private TitleMusicTrack[]? titleMusicTracks;

    private IReadOnlyList<TitleMusicTrack> ReadTitleMusicTracks()
    {
        audioNative ??= Ff7PcExecutableData.Load(installation);
        return titleMusicTracks ??= TitleMusicTrack.ReadFf7(installation, audioNative.MusicNames);
    }

    private void UpdateTitleAudio()
    {
        if (!audioEnabled)
        {
            return;
        }
        var preferences = dialoguePreferences?.Invoke();
        string selection = preferences?.Ff7TitleMusic ?? TitleMusicTrack.Default;
        if (titleMusicSelection != selection)
        {
            StopMusicAudio();
            titleMusicSelection = selection;
        }
        if (musicPlayback is null && musicDecoder?.IsPending(MusicDecodeOwner) != true)
        {
            BeginTitleMusicDecode();
        }
        musicDecoder?.Pump();
        int volume = preferences?.MusicVolume ?? 100;
        musicPlayback?.SetGain(FieldAudioPresentation.OutputGain(0, volume));
        audioOutput.ThrowIfFailed();
    }

    private void BeginTitleMusicDecode()
    {
        if (titleMusicSelection == TitleMusicTrack.Off)
        {
            return;
        }
        audioNative ??= Ff7PcExecutableData.Load(installation);
        string track = titleMusicSelection == TitleMusicTrack.Default && Ff7MusicResources.HasMainMenuTrack(installation)
            ? "main_menu"
            : TitleMusicTrack.ResolveFf7(titleMusicSelection, titleMusicSelection == TitleMusicTrack.Default ? [] : ReadTitleMusicTracks(), audioNative.MusicNames);
        BeginMusicDecode(track, PcmMusicRepeat.WholeTrackIfUntagged, (prepared, _) =>
        {
            if (prepared is PreparedPcmMusic pcm)
            {
                StartTitleMusic(pcm);
                Console.WriteLine($"ff7-title-music=Playing track={track} loopStart={pcm.Loop.StartByte} loopEnd={pcm.Loop.EndByte}");
                return;
            }
            int volume = dialoguePreferences?.Invoke().MusicVolume ?? 100;
            musicPlayback = prepared.Start(audioOutput, FieldAudioPresentation.OutputGain(0, volume), audioPaused);
            Console.WriteLine($"ff7-title-music=Playing track={track} format=PSF");
        });
    }

    private void StartTitleMusic(PreparedPcmMusic prepared)
    {
        int volume = dialoguePreferences?.Invoke().MusicVolume ?? 100;
        musicPlayback = CreateTitleMusicPlayback(audioOutput, prepared, volume, audioPaused);
    }

    internal static int ResolveTitleMusicTrack(IReadOnlyList<string> names)
    {
        for (int track = 1; track < names.Count; track++)
        {
            if (string.Equals(names[track], "kurai", StringComparison.OrdinalIgnoreCase))
            {
                return track;
            }
        }
        throw new NotSupportedException("The selected FFVII music catalog has no Anxious Heart track (kurai).");
    }

    internal static PcmMusicPlayback CreateTitleMusicPlayback(PcmAudioOutput output, PreparedPcmMusic music, int volume, bool paused)
    {
        return music.Start(output, 0, false, FieldAudioPresentation.OutputGain(0, volume), 100, paused);
    }
}
