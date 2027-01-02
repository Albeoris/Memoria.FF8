using System.Runtime.ExceptionServices;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Audio;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private static readonly object MusicDecodeOwner = new();
    private IMusicPlayback? musicPlayback;
    private readonly Ff7SoundChannels soundChannels = new();
    private readonly Dictionary<int, DecodedSound> soundCache = [];
    private Func<int, int>? soundOutputGain;
    private int soundVolumePercent;
    private Ff7PcExecutableData? audioNative;
    private AudioDecodeQueue? musicDecoder;
    private Ff7MusicCache? musicCache;
    private Ff7FieldHost? audioHost;
    private int audioTrack = -1;
    private Ff7Installation? musicResources;
    private bool audioPaused;
    private bool musicRepeats;

    private void UpdateAudio()
    {
        Ff7Session session = Session!;
        if (!ReferenceEquals(audioHost, session.Host))
        {
            if (audioHost is not null)
            {
                audioHost.AudioRequested = null;
                audioHost.NativeSoundRequested = null;
            }
            audioHost = session.Host;
            audioHost.AudioRequested = PlayAudio;
            audioHost.NativeSoundRequested = PlayNativeSound;
            audioHost.NativeSoundLoopAlreadyPlaying = soundChannels.IsLoopPlaying;
        }
        Ff7BattleSoundReceipt[] battleSounds = session.Battle?.DrainSoundRequests() ?? [];
        if (!audioEnabled)
        {
            DeliverGuestBattleSounds();
            return;
        }
        UpdateExternalSounds(session);
        ApplyNativeResidentStops();
        RefreshNativeGains();
        RefreshNativePans();
        RefreshNativeFrequencies();
        RestorePendingSounds();
        RestoreGuestSounds();
        DeliverGuestBattleSounds();
        Ff7FieldProcess state = session.Host.Process;
        foreach (Ff7BattleSoundReceipt sound in battleSounds)
        {
            PlayBattleSound(sound);
        }
        double tempo = sharedClock.EffectiveSpeed(TimingScene, session.RequiresRealTimeFieldInput, session.Battle is not null);
        soundChannels.SetTempo(tempo);
        if (guestSoundOutput is { } guest)
        {
            guest.SetSoundSpeed(tempo);
            guest.SetOutputPreferences(dialoguePreferences?.Invoke().MusicVolume ?? 100, dialoguePreferences?.Invoke().SoundVolume ?? 100);
            guest.Update();
            if (guest.Error is { } failure)
            {
                throw new InvalidOperationException(failure);
            }
        }
        int track = session.Battle?.MusicTrack ?? state.NativeMusicTrack ?? (state.Music is null || state.Music.Track < 0 ? 0 : session.Host.ResolveNativeMusicTrack(state.Music.Track));
        track = Ff7FieldHost.NormalizeNativeMusicTrack(track, session.Host.ExternalOpeningMusic);
        UpdateFieldMusic(session.CurrentResources, track);
        musicDecoder?.Pump();
        musicPlayback?.SetGain(FieldMusicGain(state));
        soundChannels.RetireFinished(audioPaused);
        audioOutput.ThrowIfFailed();
    }

    private void UpdateFieldMusic(Ff7Installation resources, int track)
    {
        Ff7Installation? previous = musicResources;
        musicResources = resources;
        if (track == audioTrack && (track == 0 || previous is null || ReferenceEquals(previous, resources) || resources.HasSameMusicSource(previous, audioNative!.MusicNames[track])))
        {
            return;
        }
        StopMusicAudio();
        audioTrack = track;
        if (track == 0)
        {
            pendingMusic = null;
            return;
        }
        audioNative ??= Ff7PcExecutableData.Load(installation);
        if ((uint)track >= audioNative.MusicNames.Count)
        {
            throw new InvalidDataException("FFVII music state exceeds the admitted native table.");
        }
        Ff7NativeMusicTimeline timeline = Session!.Host.DescribeNativeMusic(track);
        PcmMusicRepeat repeat = timeline.Loops ? PcmMusicRepeat.WholeTrackIfUntagged : PcmMusicRepeat.None;
        BeginMusicDecode(audioNative.MusicNames[track], repeat, (prepared, fingerprint) => StartFieldMusic(track, timeline, prepared, fingerprint), pendingMusic?.Track == track ? pendingMusic : null, resources);
        Console.WriteLine($"ff7-music={audioNative.MusicNames[track]} nativeTrack={track}");
    }

    private int FieldMusicGain(Ff7FieldProcess state)
    {
        return NativeGain(ApplyRelativeMusicGain(state.MusicVolume, mixedCombat?.ActiveGuest?.CurrentRelativeMusicGain), dialoguePreferences?.Invoke().MusicVolume ?? 100);
    }

    private void StartFieldMusic(int track, Ff7NativeMusicTimeline timeline, IPreparedMusic music, string fingerprint)
    {
        Ff7FieldProcess state = Session!.Host.Process;
        if (music is Ff7PsfMusic stream)
        {
            musicPlayback = stream.Start(audioOutput, FieldMusicGain(state), audioPaused);
            pendingMusic = null;
            legacyMusicPosition = false;
            musicRepeats = false;
            musicSource = new(track, fingerprint, 44100, 2, 0, 0, 0, false) { IsStreaming = true };
            return;
        }
        PreparedPcmMusic prepared = (PreparedPcmMusic)music;
        PcmAudio pcm = prepared.Pcm;
        Ff7MusicVoicePosition? savedPosition = ResumeMusicPosition(track, fingerprint, prepared);
        long resumeFrames = ResolveNativeMusicResumeFrames(savedPosition, timeline, state.MusicTicks, pcm.SampleRate, prepared.EndFrames, legacyMusicPosition, prepared.Repeats);
        if (!prepared.Repeats && savedPosition is { LoopStarted: true })
        {
            Console.Error.WriteLine("FFVII compatibility: a captured finite music loop resumes approximately from recorded native music time; recorded progress is preserved.");
        }
        musicPlayback = prepared.Start(audioOutput, resumeFrames, savedPosition?.LoopStarted ?? false, FieldMusicGain(state), 100, audioPaused);
        legacyMusicPosition = false;
        musicRepeats = prepared.Repeats;
        musicSource = new(track, fingerprint, pcm.SampleRate, pcm.Channels, 0, prepared.LoopStartFrames, prepared.EndFrames, false);
    }

    private void BeginMusicDecode(string name, PcmMusicRepeat repeat, Action<IPreparedMusic, string> start, Ff7MusicVoicePosition? saved = null, Ff7Installation? resources = null)
    {
        musicDecoder ??= new AudioDecodeQueue(ExceptionDispatchInfo.Throw);
        Ff7MusicCache cache = musicCache ??= new();
        Ff7Installation selected = resources ?? installation;
        async Task<(IPreparedMusic Music, string Fingerprint)> Prepare(CancellationToken token)
        {
            string path = Ff7MusicResources.ResolvePath(selected, name);
            if (Path.GetExtension(path).ToLowerInvariant() is ".psf" or ".minipsf")
            {
                Ff7PsfMusic stream = await Ff7PsfMusic.PrepareAsync(selected, name, path, repeat == PcmMusicRepeat.WholeTrackIfUntagged, saved, token).ConfigureAwait(false);
                return (stream, stream.Fingerprint);
            }
            return await cache.PrepareAsync(mediaToolsDirectory, selected, name, repeat, token).ConfigureAwait(false);
        }
        musicDecoder.Queue(MusicDecodeOwner, Prepare, result => start(result.Music, result.Fingerprint), discard: result => (result.Music as IDisposable)?.Dispose());
    }

    private void RefreshNativeGains()
    {
        if (Session is null)
        {
            return;
        }
        Ff7FieldProcess state = Session.Host.Process;
        soundVolumePercent = dialoguePreferences?.Invoke().SoundVolume ?? 100;
        soundOutputGain ??= volume => NativeGain(volume, soundVolumePercent);
        soundChannels.RefreshNativeGains(state.SoundChannelGainPublications, state.SoundChannelGainVersions, soundOutputGain);
        soundChannels.RefreshGains(soundOutputGain);
    }

    private void RefreshNativeFrequencies()
    {
        if (Session is null)
        {
            return;
        }
        Ff7FieldProcess state = Session.Host.Process;
        soundChannels.RefreshFrequencies(state.SoundChannelFrequencyPublications, state.SoundChannelFrequencyVersions);
    }

    private void RefreshNativePans()
    {
        if (Session is null)
        {
            return;
        }
        audioNative ??= Ff7PcExecutableData.Load(installation);
        Ff7FieldProcess state = Session.Host.Process;
        if (!installation.ModOptions.CenterExternalSfx)
        {
            soundChannels.RefreshPans(state.SoundChannelPans, state.SoundChannelPanVersions, audioNative.NativeSoundPan);
        }
    }

    private void ApplyNativeResidentStops()
    {
        if (Session is null)
        {
            return;
        }
        bool[] stopped = Session.Host.Process.SoundChannelStoppedByFade;
        for (int index = 0; index < stopped.Length; index++)
        {
            if (stopped[index])
            {
                soundChannels.StopResidentChannel(index + 1);
            }
        }
        if (pendingSounds is not null)
        {
            pendingSounds = Ff7SoundChannels.FilterStoppedResidentPositions(pendingSounds, stopped);
        }
    }

    private void PlayAudio(FieldAudioCommand command)
    {
        if (!audioEnabled)
        {
            return;
        }
        ApplyNativeResidentStops();
        RefreshNativeGains();
        RefreshNativePans();
        RefreshNativeFrequencies();
        switch (command.Operation)
        {
            case 0x10:
            case 0x14:
            case 0x18:
                return;
            case 0xF1:
                soundChannels.StopAll();
                pendingSounds = null;
                return;
            case 0xA8:
            case 0xA9:
            case 0xAA:
            case 0xAB:
            case 0xAC:
            case 0xAD:
            case 0xAE:
            case 0xAF:
                RefreshNativePans();
                return;
            case 0xB0:
            case 0xB1:
            case 0xB2:
            case 0xB3:
            case 0xB4:
            case 0xB5:
            case 0xB6:
            case 0xB7:
                RefreshNativeFrequencies();
                return;
            case 0xA0:
            case 0xA1:
            case 0xA2:
            case 0xA3:
                return;
            case 0xA4:
            case 0xA5:
            case 0xA6:
            case 0xA7:
                return;
            case 0xF0:
            case 0xC0:
            case 0xC1:
            case 0xC2:
                return;
            // The admitted PC sound dispatcher treats the CD-volume operations as no-ops.
            case 0xC8:
            case 0xC9:
            case 0xCA:
                return;
            case 0x2B when command.Parameter1 == 0:
                soundChannels.StopNativeChannel(4);
                return;
            case 0x29 when command.Parameter1 == 0:
                soundChannels.StopNativeChannel(2);
                return;
            case 0x2A when command.Parameter1 == 0:
                soundChannels.StopNativeChannel(3);
                return;
            case 0x2B:
            case 0x29:
            case 0x2A:
            case 0x28:
            case 0x20:
                if (command.Parameter1 == 0)
                {
                    // Native sound zero stops only its selected resident channel and the global SFX stream.
                    soundChannels.StopNativeChannel(1);
                    return;
                }
                int channel = command.Operation switch { 0x29 => 2, 0x2A => 3, 0x2B => 4, _ => 1 };
                PlayNativeSound(new(channel, command.Parameter1, unchecked((byte)command.Parameter0), command.Operation == 0x20));
                return;
            default:
                throw new NotSupportedException($"FFVII audio operation {command.Operation:X2} requires its native output contract.");
        }
    }

    private void PlayNativeSound(Ff7NativeSoundRequest request)
    {
        if (!audioEnabled)
        {
            return;
        }
        ApplyNativeResidentStops();
        RefreshNativeGains();
        RefreshNativePans();
        RefreshNativeFrequencies();
        if (request.Sound == 0)
        {
            soundChannels.StopNativeChannel(request.Channel);
            return;
        }
        DecodedSound decoded = DecodeSound(request.Sound);
        int pan = Session!.Host.ResolveNativeSoundPlaybackPan(request, decoded.Streamed);
        PlayChannelSound(decoded, request.Sound, request.Channel, pan, decoded.Streamed, request.StopStream);
    }

    private void PlayChannelSound(in DecodedSound decoded, int sound, int channel, int pan, bool streamed, bool stopStream)
    {
        audioNative ??= Ff7PcExecutableData.Load(installation);
        int control = streamed ? 0 : channel - 1;
        Ff7FieldProcess? state = Session?.Host.Process;
        int volume = state?.SoundChannelVolumes[control] ?? 127;
        int outputPan = installation.ModOptions.CenterExternalSfx ? 0 : audioNative.NativeSoundPan[pan];
        soundChannels.Play(audioOutput, decoded.Pcm.Bytes, decoded.Pcm.SampleRate, decoded.Pcm.Channels, streamed, outputPan, NativeGain(volume, dialoguePreferences?.Invoke().SoundVolume ?? 100), sound, decoded.Loop, decoded.LoopStart, decoded.LoopEnd, decoded.Fingerprint, channel: channel, stopStream: stopStream, nativeVolume: volume, nativeSampleRate: decoded.NativeRate, nativePitch: state?.SoundChannelPitches[control] ?? 0, nativeLoopDelaySeconds: decoded.LoopDelay, nativePanVersion: state?.SoundChannelPanVersions[control] ?? 0, nativeFrequencyVersion: state?.SoundChannelFrequencyVersions[control] ?? 0, nativeGainVersion: state?.SoundChannelGainVersions[control] ?? 0);
        soundChannels.Pause(audioPaused);
    }

    private void PlayBattleSound(Ff7BattleSoundReceipt request)
    {
        if (ReleaseCachedBattleSound(request, soundChannels))
        {
            soundCache.Remove(request.Sound - 1);
            return;
        }
        if (request.ChannelGain is not null)
        {
            Session!.Host.ApplyBattleSoundGain(request);
            RefreshNativeGains();
            return;
        }
        if (request.PlayCached)
        {
            if (request.RawPan)
            {
                throw new InvalidDataException("Cached native battle playback requires its explicit admitted pan.");
            }
            if (request.Sound != 0)
            {
                PlayCachedBattleSound(request.Sound, request.Pan);
            }
            return;
        }
        Ff7FieldHost? host = Session?.Host;
        if (request.Sound == 0)
        {
            host?.PrepareBattleSoundPlayback(request, false);
            soundChannels.StopNativeChannel(request.Channel);
            return;
        }
        if (host is null && request.RawPan)
        {
            throw new InvalidOperationException("An original raw battle pan requires its resident sound channel owner.");
        }
        DecodedSound decoded = DecodeSound(request.Sound);
        // The native stream owns the data file. An uncached direct request can only reuse a loaded buffer.
        if (!decoded.Streamed && request.Routing == Ff7BattleSoundRouting.DirectChannel && host?.Process.SoundChannelBufferPans[request.Channel - 1]?.Sample != request.Sound && !soundChannels.CanLoadResident(request.Channel, request.Sound, audioPaused))
        {
            host?.ReleaseNativeSoundBuffer(request.Channel);
            soundChannels.StopResidentChannel(request.Channel);
            return;
        }
        int pan = host?.PrepareBattleSoundPlayback(request, decoded.Streamed) ?? request.Pan;
        PlayChannelSound(decoded, request.Sound, request.Channel, pan, decoded.Streamed, request.StopStream);
        // A direct channel starts a large stream first, then duplicates its preloaded buffer.
        if (decoded.Streamed && request.Routing == Ff7BattleSoundRouting.PreloadedChannel)
        {
            int residentPan = host?.PrepareBattleSoundPlayback(request, false) ?? request.Pan;
            PlayChannelSound(decoded, request.Sound, request.Channel, residentPan, false, false);
        }
    }

    private void PlayCachedBattleSound(ushort sound, byte pan)
    {
        if (pan > 127)
        {
            throw new InvalidDataException("Cached native battle playback requires its explicit admitted pan.");
        }
        var decoded = DecodeSound(sound);
        audioNative ??= Ff7PcExecutableData.Load(installation);
        soundChannels.PlayCached(audioOutput, decoded.Pcm.Bytes, decoded.Pcm.SampleRate, decoded.Pcm.Channels, installation.ModOptions.CenterExternalSfx ? 0 : audioNative.NativeSoundPan[pan], NativeGain(127, dialoguePreferences?.Invoke().SoundVolume ?? 100), sound, decoded.Loop, decoded.LoopStart, decoded.LoopEnd, decoded.Fingerprint, nativeSampleRate: decoded.NativeRate, nativeLoopDelaySeconds: decoded.LoopDelay);
        soundChannels.Pause(audioPaused);
    }

    internal static bool ReleaseCachedBattleSound(Ff7BattleSoundReceipt request, Ff7SoundChannels channels)
    {
        if (request.ReleaseQueueBank is null)
        {
            return false;
        }
        if (request.Sound != 0)
        {
            channels.ReleaseCached(request.Sound);
        }
        return true;
    }

    internal static int ApplyRelativeMusicGain(int volume, int? relativeGain)
    {
        if (relativeGain is < 0 or > 127)
        {
            throw new NotSupportedException("The native presentation music gain exceeds its relative range0..127.");
        }
        return Math.Clamp(volume, 0, 127) * (relativeGain ?? 127) / 127;
    }

    private int NativeGain(int volume, int globalPercent)
    {
        audioNative ??= Ff7PcExecutableData.Load(installation);
        return FieldAudioPresentation.OutputGain(audioNative.NativeSoundGain(Math.Clamp(volume, 0, 127)), globalPercent);
    }

    private void SetAudioPaused(bool paused)
    {
        audioPaused = paused;
        musicPlayback?.Pause(paused);
        soundChannels.Pause(paused);
        PauseExternalSounds(paused);
        guestSoundOutput?.SetFocusPaused(paused);
    }

    private void StopMusicAudio()
    {
        musicDecoder?.Cancel(MusicDecodeOwner);
        musicPlayback?.Dispose();
        musicPlayback = null;
        (preludeMusic as IDisposable)?.Dispose();
        preludeMusic = null;
        musicSource = null;
    }

    private void StopAudio()
    {
        DeliverGuestBattleSounds(discard: true);
        if (audioHost is not null)
        {
            audioHost.AudioRequested = null;
            audioHost.NativeSoundRequested = null;
            audioHost = null;
        }
        StopMusicAudio();
        soundChannels.Dispose();
        soundCache.Clear();
        StopExternalSounds();
        guestSoundOutput?.Dispose();
        guestSoundOutput = null;
        musicDecoder?.Dispose();
        musicDecoder = null;
        musicCache = null;
        musicResources = null;
        audioTrack = -1;
        audioPaused = false;
    }
}
