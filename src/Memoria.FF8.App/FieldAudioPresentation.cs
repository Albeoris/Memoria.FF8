using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Device output is transient. Executed VM audio receipts keep their deterministic headless contract.</summary>
internal sealed partial class FieldAudioPresentation(string gameDirectory, string toolsDirectory, Func<ModCatalogSnapshot>? modCatalog = null) : IDisposable
{
    private readonly GameFileResources gameFiles = new(gameDirectory);
    private readonly Dictionary<int, SoundSample> samples = [];
    private readonly Dictionary<int, Voice> voices = [];
    private NativeMusicCatalog? catalog;
    private PcmAudioOutput? sound;
    private EventEngine? engine;
    private readonly int[] musicIds = [-1, -1];
    private readonly MusicKind[] musicKinds = [MusicKind.None, MusicKind.None];
    private Ramp? midiRamp;
    private Ramp? streamRamp;
    private float midiVolume = 127;
    private float streamVolume = 127;
    private int musicPreference = 100;
    private int soundPreference = 100;
    private double soundSpeed = 1;
    internal TimeProvider SoundTimeProvider { get; init; } = TimeProvider.System;
    internal Func<string, ResourceContent?>? FindVorbisMusic { get; init; }

    public void SetSoundSpeed(double speed)
    {
        if (!double.IsFinite(speed) || speed is < 0.5 or > 30)
        {
            throw new ArgumentOutOfRangeException(nameof(speed));
        }
        if (soundSpeed == speed)
        {
            return;
        }
        soundSpeed = speed;
        foreach (Voice voice in voices.Values)
        {
            TryOutput(() =>
            {
                if (!voice.IsAmbient)
                {
                    voice.Primary.Tempo(speed);
                    voice.Loop?.Tempo(speed);
                    voice.Clock.SetSpeed(speed);
                }
                // Scripted gain and pan transitions follow gameplay, including on ambient loops.
                voice.VolumeRamp?.SetSpeed(speed);
                voice.PanRamp?.SetSpeed(speed);
            });
        }
    }

    private Ramp SoundRamp(float initial, float target, int duration)
    {
        Ramp ramp = new(initial, target, duration, SoundTimeProvider);
        ramp.SetSpeed(soundSpeed);
        return ramp;
    }

    internal static int OutputGain(int nativeGain, int percentage)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(percentage);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percentage, 100);
        return percentage == 0 ? -10000 : Math.Clamp(nativeGain + (int)Math.Round(2000 * Math.Log10(percentage / 100d)), -10000, 0);
    }

    public void SetOutputPreferences(int musicVolume, int soundVolume, int voiceVolume = 100)
    {
        OutputGain(0, musicVolume);
        OutputGain(0, soundVolume);
        OutputGain(0, voiceVolume);
        voicePreference = voiceVolume;
        musicPreference = musicVolume;
        soundPreference = soundVolume;
        TryOutput(() =>
        {
            foreach (PcmAudioOutput.Buffer buffer in dialogueVoices.Values)
            {
                buffer.Volume(OutputGain(0, voicePreference));
            }
            foreach (Voice voice in voices.Values)
            {
                int gain = OutputGain(Catalog.SoundVolume(Math.Clamp((int)voice.Volume, 0, 127)), soundPreference);
                voice.Primary.Volume(gain);
                voice.Loop?.Volume(gain);
            }
            UpdateExternalGain(MusicKind.Midi, Math.Clamp((int)midiVolume, 0, 127));
            UpdateExternalGain(MusicKind.Stream, Math.Clamp((int)streamVolume, 0, 127));
            if (music is not null)
            {
                music.Volume(OutputGain(Catalog.MusicVolume(Math.Clamp((int)midiVolume, 0, 127)), musicPreference));
            }
        });
    }

    public string? Error { get; private set; }
    internal bool IsMidiPlaying => music?.IsPlaying == true;
    internal int PrimaryMusicId => musicIds[0];
    internal int SoundVoiceCount => voices.Count;
    internal float PrimaryMusicVolume => musicKinds[0] == MusicKind.Midi ? midiVolume : streamVolume;
    private NativeMusicCatalog Catalog => catalog ??= new NativeMusicCatalog(gameFiles.Resources);
    private PcmAudioOutput Sound => sound ??= OutputFactory?.Invoke() ?? new PcmAudioOutput();

    public void Attach(EventEngine next)
    {
        if (ReferenceEquals(engine, next))
        {
            return;
        }
        if (engine is not null)
        {
            engine.AudioCommandExecuted -= Execute;
        }
        StopAll();
        engine = next;
        next.AudioCommandExecuted += Execute;
    }

    public void ResumeMusic(NativeMusicPlaybackState? playback)
    {
        TryOutput(() =>
        {
            GameplaySaveMusicBackend[] owners = ReadMusicBackendSelections(playback, playbackResumePositions);
            DispatchNativeMusicResume(playback, (slot, id, gain) =>
            {
                PlayMusic(id, slot, gain, -1, forceRestart: true, identityResolved: true);
            }, (mask, gain) =>
            {
                StopMusicSlot(0);
                midiVolume = gain;
                PlayConcert(mask, gain);
            }, playbackResumePositions);
            for (int slot = 0; slot < musicIds.Length; slot++)
            {
                NativeMusicPlaybackMode mode = playback!.ReadMode(slot);
                musicKinds[slot] = mode == NativeMusicPlaybackMode.Stopped ? MusicKind.None : mode == NativeMusicPlaybackMode.Midi ? MusicKind.Midi : MusicKind.Stream;
                musicIds[slot] = mode == NativeMusicPlaybackMode.Stopped ? -1 : (slot == 0 ? playback.CurrentMusicId0 : playback.CurrentMusicId1)!.Value;
            }
            foreach (GameplaySaveMusicBackend owner in owners)
            {
                musicBackendOwners[owner.Mode == NativeMusicPlaybackMode.Midi ? MusicKind.Midi : MusicKind.Stream] = owner.SelectedSlot;
            }
            if (playbackResumePositions is { } saved)
            {
                playbackResumePositions = saved with { MusicBackends = null };
            }
        });
    }

    internal void Execute(object command)
    {
        TryOutput(() =>
        {
            switch (command)
            {
                case GameplayLoopSoundPlayback ambient:
                    PlaySoundSample(ReadSoundSample(ambient.Resource.SampleIndex), ambient.Sound.Voice, ambient.Sound.Volume, ambient.Sound.Pan, ambient.Resource.LoopPolicy, isAmbient: true);
                    break;
                case NativeBattleMusicEntryReceipt entry:
                    ExecuteBattleMusicEntry(entry);
                    break;
                case NativeBattleMusicReturnReceipt returned:
                    ExecuteBattleMusicReturn(returned);
                    break;
                case NativeBattleMusicCommandReceipt battleMusic:
                    PlayBattleMusicCommand(battleMusic);
                    break;
                case NativeWorldMusicLoad world:
                    bool worldPlay = world.Operation == NativeWorldMusicOperation.Play && (!world.ChocoboDismount || world.Playback?.PlayRequested == true);
                    ExecuteMusicPlayback(world.Playback, world.SourceFieldId, world.StartPoint, world.ChocoboDismount && !worldPlay ? 0 : world.DurationMilliseconds, worldPlay ? world.InitialVolume : null);
                    break;
                case GlobalSoundRequest request when request.Resource.BackendStatus != GlobalSoundBackendStatus.Failed:
                    PlaySound(request);
                    break;
                case NativeFootstepSound footstep:
                    PlayFootstepSound(footstep);
                    break;
                case NativeSoundStop stop:
                    foreach (int voice in stop.Voices)
                    {
                        StopVoice(voice);
                    }
                    break;
                case NativeFieldSoundDeparture departure:
                    foreach (int voice in departure.Voices)
                    {
                        StopVoice(voice);
                    }
                    break;
                case NativeSoundInitialization initialization:
                    foreach (int voice in voices.Keys.ToArray())
                    {
                        StopVoice(voice);
                    }
                    DispatchNativeMusicInitialization(initialization, (slot, gain) => SetMusicGain(slot, null, gain, 0));
                    break;
                case NativeSoundVolume volume:
                    SetVoiceVolume(volume.Voice, volume.Volume, volume.DurationMilliseconds);
                    break;
                case NativeSoundVolumeTransition volume:
                    SetVoiceVolume(volume.Voice, volume.Volume, volume.DurationMilliseconds);
                    break;
                case NativeAllSoundPosition position:
                    for (int voice = 1; voice < 30; voice++)
                    {
                        SetVoicePan(voice, position.Pan, position.DurationMilliseconds);
                    }
                    break;
                case NativeSoundPosition position:
                    SetVoicePan(position.Voice, position.Pan, position.DurationMilliseconds);
                    break;
                case NativeAllSoundVolume volume:
                    SetAllVoiceVolumes(volume.FirstVoice, volume.VoiceCount, volume.Volume, volume.DurationMilliseconds);
                    break;
                case NativeAllSoundVolumeTransition volume:
                    SetAllVoiceVolumes(volume.FirstVoice, volume.VoiceCount, volume.Volume, volume.DurationMilliseconds);
                    break;
                case NativeMusicPlayRequest { ConsumedPending: true } play:
                    ExecuteMusicPlayback(play.Playback, play.FieldId, play.SkipPosition ?? 0, choiceMask: play.ChoiceMask, noIntro: play.SkipPosition is not null);
                    break;
                case NativeMusicReplayRequest replay:
                    ExecuteMusicPlayback(replay.Playback, replay.FieldId);
                    break;
                case NativeMusicStop { StopRequested: true } stop:
                    DispatchNativeMusicStop(stop, StopMusicSlot);
                    break;
                case NativeMusicVolume volume when volume.BothChannels is not null:
                    SetMusicVolume(volume);
                    break;
            }
        });
    }

    private void PlaySound(GlobalSoundRequest request)
    {
        GlobalSoundLoopPolicy policy = request.Resource.LoopPolicy;
        PlaySoundSample(ReadSoundSample(request.Resource.SampleIndex), request.Voice, request.Volume, request.EffectivePan, policy, isAmbient: policy.IsLooping());
    }

    internal static (int SampleIndex, int Voice, uint Volume, uint EffectivePan) ResolveFootstepPlayback(NativeFootstepSound footstep)
    {
        _ = footstep.RequireSpatialization();
        if (footstep.Flags is not (0x400000 or 0x800000) || footstep.Pan > 255 || footstep.Volume > 127)
        {
            throw new NotSupportedException("Footstep output requires the original520260 channel mask, unsigned pan and volume.");
        }
        // Both520260 masks select explicit voices, so46B0F0 requires no automatic allocation state.
        NativeGlobalSoundProcess.FromBufferlessColdProcess().SelectVoice(footstep.Flags, out NativeGlobalSoundAllocation allocation);
        return (EventEngine.MapGlobalSoundSample(footstep.EffectId), allocation.Voice, footstep.Volume, footstep.Pan >> 1);
    }

    private void PlayFootstepSound(NativeFootstepSound footstep)
    {
        (int index, int voice, uint volume, uint pan) = ResolveFootstepPlayback(footstep);
        SoundSample sample = ReadSoundSample(index);
        GlobalSoundResource resource = sample.Resource ?? throw new NotSupportedException($"Footstep sound {footstep.EffectId} requires an unsupported audio format.");
        // Native footsteps replace device voices23/24, sharing script stop/volume controls.
        // The transient callback creates no persisted VM request or allocator mutation.
        PlaySoundSample(sample, voice, volume, pan, resource.LoopPolicy);
    }

    private void PlaySoundSample(SoundSample sample, int voiceId, uint volume, uint effectivePan, GlobalSoundLoopPolicy policy, GameplaySaveAudioPosition? presentationPosition = null, bool isAmbient = false)
    {
        int index = sample.Descriptor.SampleIndex;
        if (sample.Pcm is not { } pcm)
        {
            pcm = PcmAudioDecoder.ReadSample(gameFiles.Resources, sample.Descriptor);
            sample.Pcm = pcm;
            samples.Add(index, sample);
        }
        PcmAudioOutput.Buffer primary = Sound.Create(pcm.Bytes, pcm.SampleRate, pcm.Channels, incrementalHistory: true);
        PcmAudioOutput.Buffer? loop = null;
        try
        {
            if (policy.LoopStartPcmByte != 0)
            {
                int start = checked((int)policy.LoopStartPcmByte);
                int length = checked((int)(policy.LoopEndPcmByte - policy.LoopStartPcmByte));
                loop = Sound.Create(pcm.Bytes.AsSpan(start, length).ToArray(), pcm.SampleRate, pcm.Channels, incrementalHistory: true);
            }
            int gain = OutputGain(Catalog.SoundVolume((int)volume), soundPreference);
            int pan = Catalog.SoundPan((int)effectivePan);
            double tempo = isAmbient ? 1 : soundSpeed;
            primary.Tempo(tempo);
            loop?.Tempo(tempo);
            primary.Volume(gain);
            primary.Pan(pan);
            loop?.Volume(gain);
            loop?.Pan(pan);
            StopVoice(voiceId);
            var voice = new Voice(index, primary, loop, volume, effectivePan, policy.LoopTransitionDelayMilliseconds, SoundTimeProvider, isAmbient);
            voice.Clock.SetSpeed(tempo);
            voices.Add(voiceId, voice);
            int loopStart = checked((int)policy.LoopStartPcmByte);
            int loopEnd = loop is null ? pcm.Bytes.Length : checked((int)policy.LoopEndPcmByte);
            string fingerprint = sample.Fingerprint(pcm, loopStart, loopEnd);
            GameplaySaveAudioPosition? saved = CompatiblePosition(presentationPosition, "pcm16-v1", fingerprint) ? presentationPosition : ResumeAmbientPosition(voiceId, fingerprint);
            if (presentationPosition is not null && saved is null)
            {
                Console.Error.WriteLine("Audio compatibility: the selected sound resource changed; its saved presentation restarts.");
            }
            if (ValidPcmPosition(saved, pcm, loopStart, loopEnd))
            {
                voice.Clock.SetPosition(TimeSpan.FromSeconds(saved!.Position / (double)pcm.SampleRate));
                if (saved!.StartPoint == 1 && loop is not null)
                {
                    loop.PositionFrames(saved.Position + saved.FractionalFrame - loopStart / (pcm.Channels * 2));
                    loop.Play(true);
                    voice.LoopStarted = true;
                }
                else
                {
                    primary.PositionFrames(saved.Position + saved.FractionalFrame);
                }
            }
            if (!voice.LoopStarted)
            {
                primary.Play(loop is null && (policy.PlaybackFlags & 1) != 0);
            }
            if (focusPaused)
            {
                voice.Clock.Stop();
                primary.Pause();
                loop?.Pause();
            }
            DiscardAmbientResumePosition(voiceId);
            voice.PlaybackPosition = queued => CapturePcmPosition(primary, loop, voice.LoopStarted, pcm, fingerprint, loopStart, loopEnd, queued);
        }
        catch
        {
            primary.Dispose();
            loop?.Dispose();
            voices.Remove(voiceId);
            throw;
        }
    }

    public void PlayStartupMusic()
    {
        TryOutput(() => PlayMusic(NativeStartupCredits.MusicId, 0, 127, -1));
    }

    public void PlayTitleMusic(int? track)
    {
        TryOutput(() =>
        {
            if (track is int id)
            {
                PlayMusic(id, 0, 127, -1, identityResolved: true, repeatUntaggedStream: true);
            }
            else if (musicKinds[0] != MusicKind.None)
            {
                StopMusicSlot(0);
            }
        });
    }

    public void PlayUiSound(GameUi.MenuSound cue)
    {
        TryOutput(() =>
        {
            if (!Enum.IsDefined(cue))
            {
                throw new ArgumentOutOfRangeException(nameof(cue));
            }
            // Native4C0A30/4C0A80 use menu1 for cursor motion;4AD8D0 uses2/3 for confirm/cancel.
            PlayPresentationSound(Catalog.MenuSound((int)cue), -2);
        });
    }

    internal void SetBattleExperienceCountSound(bool playing)
    {
        const byte voice = 29;
        const uint effect = 35;
        if (playing)
        {
            TryOutput(() => PlayPresentationSound(effect, voice));
        }
        else
        {
            StopBattleSoundVoice(voice);
        }
    }

    public void PlayBattleModuleSound(NativeBattleModuleSound sound)
    {
        TryOutput(() => PlayBattleModuleSoundStrict(sound));
    }

    internal void PlayBattleModuleSoundStrict(NativeBattleModuleSound sound)
    {
        uint pan = ResolveNativeModuleSoundPan(sound);
        int voice = ResolveNativeModuleSoundVoice(sound);
        if (!sound.SelectedOgg.IsDefault && sound.Volume <= 127 && pan <= 127)
        {
            SoundSample sample = ReadSelectedBattleSound(sound);
            PlaySoundSample(sample, voice, sound.Volume, pan, sample.Resource!.LoopPolicy);
            return;
        }
        PlayPresentationSound(sound.Sound, voice, pan, sound.Volume, playbackSampleIndex: sound.PlaybackSampleIndex);
    }

    internal static uint ResolveNativeModuleSoundPan(NativeBattleModuleSound sound)
    {
        uint nativePan = sound.RawPan ?? (uint?)sound.Pan ?? throw new NotSupportedException("Native501740/5017A0 sound requires its actual pan operand or5011B0 projected pan BYTE.");
        //46B2A0 passes its unsigned pan argument shifted right once to4699A0.
        return nativePan >> 1;
    }

    internal static int ResolveNativeModuleSoundVoice(NativeBattleModuleSound sound)
    {
        return sound.ReadCommittedVoice();
    }

    private void PlayPresentationSound(uint effect, int voice, uint pan = 64, uint volume = 127, bool isAmbient = false, int? playbackSampleIndex = null)
    {
        //4699A0 rejects these unsigned operands; the original request remains recorded even when output is rejected.
        if (volume > 127 || pan > 127)
        {
            return;
        }
        SoundSample sample = ReadSoundSample(playbackSampleIndex ?? EventEngine.MapGlobalSoundSample(effect));
        GlobalSoundResource resource = sample.Resource ?? throw new NotSupportedException($"Presentation sound {effect} requires an unsupported audio format.");
        PlaySoundSample(sample, voice, volume, pan, resource.LoopPolicy, isAmbient: isAmbient);
    }

    private SoundSample ReadSoundSample(int index)
    {
        // Publish metadata together with the successfully decoded original sample.
        if (samples.TryGetValue(index, out SoundSample? sample))
        {
            return sample;
        }
        if (preparedBattleSamples.Remove(index, out sample))
        {
            samples.Add(index, sample);
            return sample;
        }
        return new SoundSample(GlobalAudioFormat.Read(gameFiles.Resources, index));
    }

    internal void PlayMusic(int track, int slot, int? volume, int fieldId, int startPoint = 0, bool forceRestart = false, bool identityResolved = false, bool noIntro = false, bool repeatUntaggedStream = false)
    {
        if (volume is not (>= 0 and <= 127))
        {
            throw new NotSupportedException("Music output requires the executed native volume.");
        }
        if (!identityResolved)
        {
            track = NativeMusicCatalog.ResolveMusicId(track, fieldId);
        }
        if (!forceRestart && musicIds[slot] == track)
        {
            return;
        }
        StopMusicSlot(slot);
        string selectedFilename = Catalog.MusicFileResolved(track);
        if (PlayExternalMusic(selectedFilename, slot, track, volume.Value, noIntro || startPoint != 0))
        {
            return;
        }
        string relative = GameFileResources.DataPath(selectedFilename);
        if (FindVorbisMusic?.Invoke(relative) is { } mounted)
        {
            QueueStreamMusic(mounted.Key.Path, slot, track, volume.Value, repeatUntaggedStream, mounted);
            return;
        }
        string path = gameFiles.ResolveDataFile(relative);
        if (Path.GetExtension(path).Equals(".sgt", StringComparison.OrdinalIgnoreCase))
        {
            QueueSegmentMusic([path], slot, track, volume.Value, startPoint: startPoint);
        }
        else
        {
            QueueStreamMusic(path, slot, track, volume.Value, repeatUntaggedStream);
        }
    }

    private void SetMusicVolume(NativeMusicVolume request)
    {
        DispatchNativeMusicVolume(request, (slot, gain) => SetMusicGain(slot, request.FadeInitialVolumeOperand, gain, request.EffectiveDuration));
    }

    internal void SetMusicGain(int slot, int? initialVolume, int requestedVolume, int duration)
    {
        if (requestedVolume is < 0 or > 127 || initialVolume is < 0 or > 127 || duration < 0)
        {
            throw new NotSupportedException("Native music device output requires reached gain-table indices and a nonnegative effective duration.");
        }
        bool midi = musicKinds[slot] == MusicKind.Midi;
        bool stream = musicKinds[slot] == MusicKind.Stream;
        if (initialVolume is int initial)
        {
            SetImmediate(initial);
        }
        if (duration == 0)
        {
            SetImmediate(requestedVolume);
            return;
        }
        if (midi)
        {
            midiRamp = new Ramp(midiVolume, requestedVolume, duration);
            if (focusPaused)
            {
                midiRamp.Pause();
            }
        }
        if (stream)
        {
            streamRamp = new Ramp(streamVolume, requestedVolume, duration);
            if (focusPaused)
            {
                streamRamp.Pause();
            }
        }

        void SetImmediate(int value)
        {
            if (midi)
            {
                UpdateExternalGain(MusicKind.Midi, value);
                midiVolume = value;
                midiRamp = null;
                music?.Volume(OutputGain(Catalog.MusicVolume(value), musicPreference));
            }
            if (stream)
            {
                UpdateExternalGain(MusicKind.Stream, value);
                streamVolume = value;
                streamRamp = null;
            }
        }
    }

    private void SetVoiceVolume(int voice, int volume, int duration)
    {
        if (voices.TryGetValue(voice, out Voice? active))
        {
            active.VolumeRamp = SoundRamp(active.Volume, volume, duration);
        }
    }

    private void SetAllVoiceVolumes(int first, int count, int volume, int duration)
    {
        foreach (int voice in voices.Keys.Where(voice => voice >= first && voice < first + count))
        {
            SetVoiceVolume(voice, volume, duration);
        }
    }

    private void SetVoicePan(int voice, int pan, int duration)
    {
        if (voices.TryGetValue(voice, out Voice? active))
        {
            active.PanRamp = SoundRamp(active.Pan, pan, duration);
        }
    }

    public void Update()
    {
        PumpPendingSegmentMusic();
        TryOutput(() => decodeQueue?.Pump());
        if (focusPaused)
        {
            return;
        }
        TryOutput(() =>
        {
            sound?.ThrowIfFailed();
            foreach (IExternalMusicOutput? output in externalMusic)
            {
                output?.Update();
            }
            foreach (Voice voice in voices.Values)
            {
                if (!voice.LoopStarted && voice.Loop is not null && voice.Clock.Elapsed.TotalMilliseconds >= voice.LoopDelay)
                {
                    // Native46AEB0 starts the secondary loop and stops the primary buffer.
                    voice.Loop.Play(true);
                    voice.Primary.Stop();
                    voice.LoopStarted = true;
                }
                if (voice.VolumeRamp is Ramp ramp)
                {
                    voice.Volume = ramp.Value;
                    int gain = OutputGain(Catalog.SoundVolume(Math.Clamp((int)voice.Volume, 0, 127)), soundPreference);
                    voice.Primary.Volume(gain);
                    voice.Loop?.Volume(gain);
                    if (ramp.Finished)
                    {
                        voice.VolumeRamp = null;
                    }
                }
                if (voice.PanRamp is Ramp panRamp)
                {
                    voice.Pan = panRamp.Value;
                    int pan = Catalog.SoundPan(Math.Clamp((int)voice.Pan, 0, 127));
                    voice.Primary.Pan(pan);
                    voice.Loop?.Pan(pan);
                    if (panRamp.Finished)
                    {
                        voice.PanRamp = null;
                    }
                }
            }
            if (midiRamp is Ramp transition)
            {
                midiVolume = transition.Value;
                UpdateExternalGain(MusicKind.Midi, Math.Clamp((int)midiVolume, 0, 127));
                music?.Volume(OutputGain(Catalog.MusicVolume(Math.Clamp((int)midiVolume, 0, 127)), musicPreference));
                if (transition.Finished)
                {
                    midiRamp = null;
                }
            }
            if (streamRamp is Ramp streamTransition)
            {
                streamVolume = streamTransition.Value;
                UpdateExternalGain(MusicKind.Stream, Math.Clamp((int)streamVolume, 0, 127));
                if (streamTransition.Finished)
                {
                    streamRamp = null;
                }
            }
        });
    }

    private void TryOutput(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or ArgumentException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException or System.Runtime.InteropServices.COMException or System.ComponentModel.Win32Exception)
        {
            ReportOutputFailure(exception);
        }
    }

    private void ReportOutputFailure(Exception exception)
    {
        if (Error == exception.Message)
        {
            return;
        }
        Error = exception.Message;
        Console.Error.WriteLine($"field-audio=Failed {Error}");
    }

    private void StopVoice(int voice)
    {
        if (voices.Remove(voice, out Voice? active))
        {
            try
            {
                active.Primary.Dispose();
            }
            finally
            {
                active.Loop?.Dispose();
            }
        }
    }

    private void StopMusicSlot(int slot)
    {
        musicPositionCaptures.Remove(slot);
        MusicKind kind = musicKinds[slot];
        try
        {
            // Native46C060 chooses the process-wide MIDI or WAV backend by this slot's type.
            ResetMusicBackend(kind, owner: null);
        }
        finally
        {
            musicKinds[slot] = MusicKind.None;
            musicIds[slot] = -1;
            if (kind == MusicKind.Midi)
            {
                nativeMidiPaused = false;
                midiRamp = null;
            }
            else if (kind == MusicKind.Stream)
            {
                streamRamp = null;
            }
        }
    }

    public void StopBattleSoundVoice(byte voice)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(voice, 32);
        TryOutput(() => StopVoice(voice));
    }

    public void StopSounds()
    {
        foreach (int voice in voices.Keys.ToArray())
        {
            TryOutput(() => StopVoice(voice));
        }
    }

    public void StopAll()
    {
        segmentDecodeQueue?.CancelAll();
        decodeQueue?.CancelAll();
        pendingDialogueDecodes.Clear();
        StopSounds();
        TryOutput(StopDialogueVoices);
        TryOutput(() => StopMusicSlot(0));
        TryOutput(() => StopMusicSlot(1));
    }

    public void Dispose()
    {
        if (audioDisposed)
        {
            return;
        }
        audioDisposed = true;
        segmentDecodeQueue?.Dispose();
        segmentDecodeQueue = null;
        decodeQueue?.Dispose();
        decodeQueue = null;
        if (engine is not null)
        {
            engine.AudioCommandExecuted -= Execute;
        }
        StopAll();
        if (OwnsSoundOutput)
        {
            sound?.Dispose();
        }
        gameFiles.Dispose();
    }

    private sealed class Voice(int sampleIndex, PcmAudioOutput.Buffer primary, PcmAudioOutput.Buffer? loop, float volume, float pan, int? loopDelay, TimeProvider timeProvider, bool isAmbient)
    {
        public int SampleIndex { get; } = sampleIndex;
        public bool IsAmbient { get; } = isAmbient;
        public Func<int, GameplaySaveAudioPosition>? PlaybackPosition { get; set; }
        public PcmAudioOutput.Buffer Primary { get; } = primary;
        public PcmAudioOutput.Buffer? Loop { get; } = loop;
        public SoundClock Clock { get; } = new(timeProvider);
        public int LoopDelay { get; } = loopDelay ?? 0;
        public bool LoopStarted { get; set; }
        public float Volume { get; set; } = volume;
        public Ramp? VolumeRamp { get; set; }
        public float Pan { get; set; } = pan;
        public Ramp? PanRamp { get; set; }
    }

    internal sealed class Ramp(float initial, float target, int milliseconds, TimeProvider? timeProvider = null)
    {
        private readonly SoundClock clock = new(timeProvider);
        public void Retarget(float value, float next, int duration)
        {
            initial = value;
            target = next;
            milliseconds = duration;
            clock.SetPosition(TimeSpan.Zero);
        }
        public void SetSpeed(double speed)
        {
            clock.SetSpeed(speed);
        }
        private double ElapsedMilliseconds => clock.Elapsed.TotalMilliseconds;
        public bool Finished => milliseconds <= 0 || ElapsedMilliseconds >= milliseconds;
        public float Value => Finished ? target : initial + (target - initial) * (float)(ElapsedMilliseconds / milliseconds);
        public void Pause()
        {
            clock.Stop();
        }
        public void Resume()
        {
            clock.Start();
        }
    }

    internal sealed class SoundClock(TimeProvider? timeProvider = null)
    {
        private readonly TimeProvider time = timeProvider ?? TimeProvider.System;
        private long started = (timeProvider ?? TimeProvider.System).GetTimestamp();
        private TimeSpan elapsed;
        private bool paused;
        private double speed = 1;
        public TimeSpan Elapsed => elapsed + (paused ? TimeSpan.Zero : time.GetElapsedTime(started) * speed);

        public void SetPosition(TimeSpan value)
        {
            elapsed = value;
            started = time.GetTimestamp();
        }

        public void SetSpeed(double value)
        {
            elapsed = Elapsed;
            started = time.GetTimestamp();
            speed = value;
        }

        public void Stop()
        {
            if (!paused)
            {
                elapsed = Elapsed;
                paused = true;
            }
        }

        public void Start()
        {
            if (paused)
            {
                started = time.GetTimestamp();
                paused = false;
            }
        }
    }

    private enum MusicKind
    {
        None,
        Midi,
        Stream
    }
}
