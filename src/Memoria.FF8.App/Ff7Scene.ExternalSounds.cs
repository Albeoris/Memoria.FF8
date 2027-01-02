using System.Diagnostics;
using System.Globalization;
using System.Runtime.ExceptionServices;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Audio;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private sealed record Ambience(PcmAudioOutput.Buffer Buffer, double FadeIn, double FadeOut, long Started);

    private readonly Ff7ExternalSampleCache samples = new();
    private readonly object ambientOwner = new();
    private readonly object stepOwner = new();
    private Ff7SoundMap? soundMap;
    private Ff7SoundMap? ambientMap;
    private string? ambientKey;
    private Ambience? ambience;
    private Ambience? previousAmbience;
    private long fadeStarted;
    private PcmAudioOutput.Buffer? stepVoice;
    private (int X, int Y, int Owner)? stepPosition;
    private long lastStep;

    private Ff7ExternalSound? SelectExternalSound(int id, Ff7SoundVoicePosition? saved)
    {
        if (saved is not null)
        {
            return saved.ExternalSample is { } sample && installation.ExternalSoundPath(sample, false) is { } path ? new(sample, path) : null;
        }
        soundMap ??= Ff7SoundMap.Load(installation, false);
        string fallback = id.ToString(CultureInfo.InvariantCulture);
        if (Session is not { } session || IsPlayerMenuOpen)
        {
            return soundMap.Select(installation, $"menu_{id}") ?? soundMap.Select(installation, fallback);
        }
        if (session.Battle is { } battle)
        {
            if (battle.Action?.Command.ActorSlot is int slot && battle.Actors.FirstOrDefault(actor => actor.Actor.Slot == slot) is { } source)
            {
                string key = slot < 3 ? $"battle_char_{source.Identity:X2}_{id}" : $"battle_enemy_{source.Identity:X4}_{id}";
                return soundMap.Select(installation, key) ?? soundMap.Select(installation, fallback);
            }
            return soundMap.Select(installation, fallback);
        }
        if (session.World is not null)
        {
            return soundMap.Select(installation, $"world_{id}") ?? soundMap.Select(installation, fallback);
        }
        int triangle = session.Host.Process.Actors.FirstOrDefault(actor => actor.PlayerControlled)?.Triangle ?? -1;
        return soundMap.SelectFieldSound(installation, session.Field.Name, triangle, id);
    }

    private void UpdateExternalSounds(Ff7Session session)
    {
        if (!installation.ModOptions.ExternalSfx)
        {
            return;
        }
        string? key = session.Battle is { } battle ? $"bat_{battle.Formation.FormationId}" : session.World is null ? $"field_{session.MapId}" : null;
        if (ambientKey != key)
        {
            ambientKey = key;
            musicDecoder?.Cancel(ambientOwner);
            musicDecoder?.Cancel(stepOwner);
            previousAmbience?.Buffer.Dispose();
            previousAmbience = ambience;
            ambience = null;
            fadeStarted = Stopwatch.GetTimestamp();
            stepPosition = null;
            ambientMap ??= Ff7SoundMap.Load(installation, true);
            if (key is not null && ambientMap.Select(installation, key) is { } sound)
            {
                musicDecoder ??= new AudioDecodeQueue(ExceptionDispatchInfo.Throw);
                musicDecoder.Queue(ambientOwner, token => PcmAudioDecoder.ReadFileAsync(mediaToolsDirectory, sound.Path, token), pcm =>
                {
                    PcmAudioOutput.Buffer buffer = audioOutput.Create(pcm.Bytes, pcm.SampleRate, pcm.Channels, audioOutput.Effects);
                    buffer.Volume(sound.FadeIn == 0 ? AmbientGain(1) : -10000);
                    buffer.Play(true, startPaused: audioPaused);
                    ambience = new(buffer, sound.FadeIn, sound.FadeOut, Stopwatch.GetTimestamp());
                });
            }
        }
        if (ambience is { } current)
        {
            current.Buffer.Volume(AmbientGain(Fade(current.Started, current.FadeIn)));
        }
        if (previousAmbience is { } outgoing)
        {
            double gain = 1 - Fade(fadeStarted, outgoing.FadeOut);
            if (gain <= 0)
            {
                outgoing.Buffer.Dispose();
                previousAmbience = null;
            }
            else
            {
                outgoing.Buffer.Volume(AmbientGain(gain));
            }
        }
        if (installation.ModOptions.Footsteps && !audioPaused && session.Battle is null && !IsPlayerMenuOpen)
        {
            UpdateFootsteps(session);
        }

        static double Fade(long start, double seconds) => seconds <= 0 ? 1 : Math.Min(1, Stopwatch.GetElapsedTime(start).TotalSeconds / seconds);
    }

    private int AmbientGain(double level) => NativeGain((int)Math.Round(127 * level), dialoguePreferences?.Invoke().SoundVolume ?? 100);

    private void UpdateFootsteps(Ff7Session session)
    {
        Ff7WorldEntity? world = session.World?.ControlledEntity;
        Ff7FieldProcess field = session.Host.Process;
        Ff7Actor? actor = field.Actors.FirstOrDefault(model => model.PlayerControlled);
        (int X, int Y, int Owner) position;
        bool running;
        if (world is not null && session.World!.MovementEnabled)
        {
            position = (world.X, world.Z, ~world.Model);
            running = world.Model is not (4 or 19);
        }
        else if (session.World is null && actor is not null && !field.PlayerLocked && actor.Jump is null && actor.Ladder is null && (actor.Animation == field.NativeWalkAnimation || actor.Animation == field.NativeRunAnimation))
        {
            position = (actor.X4096, actor.Y4096, actor.Slot);
            running = actor.Animation == field.NativeRunAnimation;
        }
        else
        {
            stepPosition = null;
            return;
        }
        var previous = stepPosition;
        stepPosition = position;
        if (previous is null || previous.Value.Owner != position.Owner || previous.Value == position || Stopwatch.GetElapsedTime(lastStep).TotalSeconds < (running ? 0.30 : 0.50))
        {
            return;
        }
        lastStep = Stopwatch.GetTimestamp();
        soundMap ??= Ff7SoundMap.Load(installation, false);
        Ff7ExternalSound? selected = world is null
            ? soundMap.SelectFieldSound(installation, session.Field.Name, actor!.Triangle, 159)
            : soundMap.SelectWorldStep(installation, world.Model, world.Terrain & 31);
        if (selected is null)
        {
            return;
        }
        musicDecoder ??= new AudioDecodeQueue(ExceptionDispatchInfo.Throw);
        samples.ReadStep(musicDecoder, stepOwner, mediaToolsDirectory, selected, pcm =>
        {
            if (audioPaused || IsPlayerMenuOpen || stepPosition is null)
            {
                return;
            }
            stepVoice?.Dispose();
            stepVoice = audioOutput.Create(pcm.Bytes, pcm.SampleRate, pcm.Channels, audioOutput.Effects);
            stepVoice.Volume(AmbientGain(1));
            stepVoice.Play(false);
        });
    }

    private void PauseExternalSounds(bool paused)
    {
        SetPaused(ambience?.Buffer);
        SetPaused(previousAmbience?.Buffer);
        SetPaused(stepVoice);

        void SetPaused(PcmAudioOutput.Buffer? buffer)
        {
            if (paused)
            {
                buffer?.Pause();
            }
            else
            {
                buffer?.Resume();
            }
        }
    }

    private void StopExternalSounds()
    {
        musicDecoder?.Cancel(ambientOwner);
        musicDecoder?.Cancel(stepOwner);
        ambience?.Buffer.Dispose();
        previousAmbience?.Buffer.Dispose();
        stepVoice?.Dispose();
        ambience = previousAmbience = null;
        ambientKey = null;
        stepVoice = null;
        stepPosition = null;
        ambientMap = soundMap = null;
        samples.Clear();
    }
}
