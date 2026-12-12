using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class FieldAudioPresentation
{
    internal static void DispatchNativeMusicResume(NativeMusicPlaybackState? playback, Action<int, int, int> play, Action<uint, int>? concert = null, GameplaySaveAudioPresentation? positions = null)
    {
        if (playback is null)
        {
            throw new NotSupportedException("Music resume requires the retained native playback owner.");
        }
        NativeMusicPlaybackMode first = playback.ReadMode(0);
        NativeMusicPlaybackMode second = playback.ReadMode(1);
        GameplaySaveMusicBackend[] owners = ReadMusicBackendSelections(playback, positions);
        int? capturedOwner = null;
        if (first != NativeMusicPlaybackMode.Stopped && first == second && !owners.Any(owner => owner.Mode == first))
        {
            GameplaySaveAudioTrack[] captured = positions is { Version: 1, Music: not null } ? positions.Music.Where(track => MatchesSavedMusicTrack(track, playback, first)).ToArray() : [];
            if (captured.Length != 1)
            {
                throw new NotSupportedException("Two selected slots share one native backend; its current device selection is not retained.");
            }
            capturedOwner = captured[0].Slot;
        }
        List<(int Slot, int Id, int Gain)> selected = [];
        Prepare(0, first, playback.CurrentMusicId0, playback.Gain0);
        Prepare(1, second, playback.CurrentMusicId1, playback.Gain1);
        foreach (var selection in selected)
        {
            NativeMusicPlaybackMode mode = selection.Slot == 0 ? first : second;
            GameplaySaveMusicBackend? owner = owners.FirstOrDefault(owner => owner.Mode == mode);
            if (owner is not null && owner.SelectedSlot != selection.Slot || capturedOwner.HasValue && selection.Slot != capturedOwner)
            {
                continue;
            }
            if (selection.Slot == 0 && playback.ConcertMask is uint mask)
            {
                concert!(mask, selection.Gain);
                continue;
            }
            play(selection.Slot, selection.Id, selection.Gain);
        }

        void Prepare(int slot, NativeMusicPlaybackMode mode, int? id, int? gain)
        {
            if (mode == NativeMusicPlaybackMode.Stopped)
            {
                return;
            }
            int music = id ?? throw new NotSupportedException("Music resume requires the selected slot's native current ID.");
            int volume = gain ?? throw new NotSupportedException("Music resume requires the selected slot's native gain latch.");
            if (music == 43)
            {
                if (slot != 0 || playback.ConcertMask is null || concert is null)
                {
                    throw new NotSupportedException("Music43 resume requires its retained concert selection and output route.");
                }
            }
            if (mode != NativeMusicRouting.Mode46B530(music))
            {
                throw new InvalidDataException("Music resume mode disagrees with the native current ID's resource route.");
            }
            if (volume is < 0 or > 127 || music is < 0 or >= 117)
            {
                throw new NotSupportedException("Music resume requires an available native resource and reached device gain-table index.");
            }
            selected.Add((slot, music, volume));
        }
    }

    private static GameplaySaveMusicBackend[] ReadMusicBackendSelections(NativeMusicPlaybackState? playback, GameplaySaveAudioPresentation? positions)
    {
        if (playback is null || positions is not { Version: 1, MusicBackends: not null })
        {
            return [];
        }
        return positions.MusicBackends.Where(owner => owner is not null).GroupBy(owner => owner.Mode).Where(group => group.Count() == 1).Select(group => group.Single()).Where(owner => MatchesSavedMusicBackend(owner, playback)
            && !(positions.Music ?? []).Any(track => MatchesSavedMusicTrack(track, playback, owner.Mode) && track.Slot != owner.SelectedSlot)).ToArray();
    }

    private static bool MatchesSavedMusicBackend(GameplaySaveMusicBackend owner, NativeMusicPlaybackState playback)
    {
        if (owner.Mode is not (NativeMusicPlaybackMode.Midi or NativeMusicPlaybackMode.Wave))
        {
            return false;
        }
        if (owner.Slot0MusicId != (playback.ReadMode(0) == owner.Mode ? playback.CurrentMusicId0 : null)
            || owner.Slot1MusicId != (playback.ReadMode(1) == owner.Mode ? playback.CurrentMusicId1 : null))
        {
            return false;
        }
        return owner.SelectedSlot is null || owner.SelectedSlot is int slot && slot is 0 or 1 && playback.ReadMode(slot) == owner.Mode;
    }

    private static bool MatchesSavedMusicTrack(GameplaySaveAudioTrack? track, NativeMusicPlaybackState playback, NativeMusicPlaybackMode mode)
    {
        return track is not null && track.Slot is 0 or 1 && playback.ReadMode(track.Slot) == mode
            && track.MusicId == (track.Slot == 0 ? playback.CurrentMusicId0 : playback.CurrentMusicId1)
            && track.Positions is { Length: > 0 } && track.Positions.All(position => ValidMusicOwnerPosition(position, mode));
    }

    private static bool ValidMusicOwnerPosition(GameplaySaveAudioPosition? position, NativeMusicPlaybackMode mode)
    {
        if (position is null || position.Fingerprint is not { Length: 64 } || !position.Fingerprint.All(char.IsAsciiHexDigit)
            || position.Position < 0 || position.SampleRate <= 0 || position.Channels <= 0
            || position.LoopStart < 0 || position.LoopEnd < position.LoopStart || position.StartPoint < 0
            || !double.IsFinite(position.InitialSystemGain) || !double.IsFinite(position.FractionalFrame) || position.FractionalFrame is < 0 or >= 1)
        {
            return false;
        }
        return position.Backend switch
        {
            "sgt-dls-v1" => mode == NativeMusicPlaybackMode.Midi && position.Unit == "rendered-frames",
            "pcm16-v1" => position.Unit == "source-frames" && position.LoopEnd > position.LoopStart && position.Position <= position.LoopEnd && position.StartPoint is 0 or 1,
            "psf-pcm16-v1" => position.Unit == "source-frames",
            _ => false
        };
    }

    private void ExecuteMusicPlayback(NativeMusicPlaybackDecision? decision, int fieldId, int startPoint = 0, int finalDuration = 0, int? initialGain = null, uint? choiceMask = null, bool noIntro = false)
    {
        DispatchNativeMusicPlayback(decision, StopMusicSlot, (slot, music, gain) => PlayMusic(music, slot, gain, fieldId, startPoint, forceRestart: true, identityResolved: true, noIntro: noIntro), (slot, gain) => SetMusicGain(slot, null, gain, finalDuration), () =>
        {
            uint mask = choiceMask ?? throw new InvalidDataException("Native concert output requires its executed instrument-selection mask.");
            PlayConcert(mask, (int)midiVolume);
        }, initialGain);
    }

    private void PlayConcert(uint mask, int gain)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(gain);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(gain, 127);
        midiVolume = gain;
        midiRamp = null;
        IReadOnlyList<string> tracks = Memoria.FF8.Assets.NativeConcertSelection.Tracks(mask);
        if (tracks.Count == 0)
        {
            ResetMidiMusic();
            musicPositionCaptures.Remove(0);
            musicKinds[0] = MusicKind.Midi;
            musicIds[0] = 43;
            nativeMidiPaused = false;
            return;
        }
        if (TryPlayExternalConcert(mask))
        {
            return;
        }
        string[] paths = tracks.Select(track => gameFiles.ResolveDataFile($"music/dmusic/{track}")).ToArray();
        int previewMeasure = Memoria.FF8.Assets.NativeConcertSelection.PreviewMeasure(mask);
        QueueSegmentMusic(paths, 0, 43, gain, concert: true, previewMeasure: previewMeasure);
    }

    internal static void DispatchNativeMusicPlayback(NativeMusicPlaybackDecision? decision, Action<int> stop, Action<int, int, int> play, Action<int, int> gain, Action concert, int? initialGain = null)
    {
        if (decision is null)
        {
            throw new NotSupportedException("Native music output requires its executed playback decision; historical request fields cannot reconstruct it.");
        }
        decision.Validate();
        if (initialGain is int initial)
        {
            gain(decision.Channel, initial);
        }
        if (decision.StopRequested)
        {
            stop(decision.Channel);
        }
        if (decision.ConcertRequested)
        {
            concert();
        }
        if (decision.PlayRequested)
        {
            play(decision.Channel, decision.MusicId!.Value, decision.PlayGain!.Value);
        }
        if (decision.FinalGain is int final)
        {
            gain(decision.Channel, final);
        }
    }

    internal static void DispatchNativeMusicStop(NativeMusicStop request, Action<int> stop)
    {
        if (request.StopRequested == true)
        {
            DispatchNativeMusicChannel(request.PriorChannelId ?? throw new NotSupportedException("Native music stop requires its actual retained channel DWORD."), stop);
        }
    }

    internal static void DispatchNativeMusicVolume(NativeMusicVolume request, Action<int, int> gain)
    {
        int channel = request.ChannelId ?? throw new NotSupportedException("Native music volume requires its actual retained channel DWORD.");
        if (request.BothChannels != (unchecked((uint)channel) > 1))
        {
            throw new InvalidDataException("Native music volume routing disagrees with its retained channel DWORD.");
        }
        DispatchNativeMusicChannel(channel, slot => gain(slot, request.RequestedVolume));
    }

    internal static void DispatchNativeMusicInitialization(NativeSoundInitialization request, Action<int, int> gain)
    {
        var channels = request.MusicGainChannels ?? throw new NotSupportedException("Native SOINIT output requires its executed ordered channel calls.");
        if (channels.IsDefault)
        {
            throw new InvalidDataException("Native SOINIT output requires its populated ordered channel array.");
        }
        foreach (int channel in channels)
        {
            if (channel == -1)
            {
                throw new InvalidDataException("Native SOINIT skips channel -1 instead of broadcasting its gain.");
            }
            DispatchNativeMusicChannel(channel, slot => gain(slot, 127));
        }
    }

    private static void DispatchNativeMusicChannel(int channel, Action<int> operation)
    {
        if (unchecked((uint)channel) > 1)
        {
            operation(0);
            operation(1);
            return;
        }
        operation(channel);
    }
}
