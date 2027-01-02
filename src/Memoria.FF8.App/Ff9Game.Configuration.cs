using Memoria.FF8.GameUi;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff9Game
{
    private void ReturnToTitle(Ff9Session previous)
    {
        if (fieldAudio != null)
        {
            previous.Sound -= fieldAudio.Dispatch;
            fieldAudio.Dispose();
            fieldAudio = null;
        }
        scene.Dispose();
        appearance?.Dispose();
        appearance = null;
        guests = null;
        session = null;
        start.ReturnToTitle();
        scene = CreateScene(start.Resources);
        titleSeconds = 0;
        paused = false;
        feedback?.Stop();
        keyboard.SuppressHeldUiInput();
        controls.Clear();
        simulation.Reset();
        ResetElapsedTime();
        if (options.AudioEnabled)
        {
            fieldAudio = CreateAudio();
            start.PlayTitleMusic(fieldAudio);
        }
    }

    private void AttachConfiguration(Ff9Session session)
    {
        session.Configuration.Settings = Ff9Configuration.Read(preferences, keyboard.Profile);
        session.Configuration.Save = SaveConfiguration;
        session.Configuration.OpenControls = controller =>
        {
            debugRoom.OpenControls(keyboard, controller, start.Resources.Language, preferences, physicalInput.ReadMouse());
            controls.Clear();
            feedback?.Stop();
        };
    }

    private bool SaveConfiguration(PartySettings next)
    {
        GlobalSettingsPaths paths = new(isolatedDirectory: options.SettingsDirectory);
        try
        {
            (UiPreferences updated, ControlsProfile profile) = Ff9Configuration.Save(paths, preferences, keyboard.Profile, next);
            preferences = updated;
            scene.ApplyPreferences(preferences);
            if (!ReferenceEquals(profile, keyboard.Profile))
            {
                keyboard.Profile = profile;
            }
            clock.Configure(preferences.FastForwardMultiplier, preferences.BattleSpeedPercent);
            ApplyConfigurationAudio();
            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            scene.Notice(failure.Message);
            return false;
        }
    }

    private void ApplyConfigurationAudio()
    {
        if (options.AudioEnabled)
        {
            Ff9Configuration.ApplyAudio(preferences, audioOutput, fieldAudio);
        }
    }
}

internal static class Ff9Configuration
{
    internal static PartySettings Read(UiPreferences preferences, ControlsProfile profile)
    {
        return new PartySettings(!preferences.Ff9MuteMusic && preferences.MusicVolume > 0, !preferences.Ff9MuteEffects && preferences.SoundVolume > 0, preferences.CursorMemory, preferences.Ff9RunByDefault, preferences.BattleSpeedPercent, profile.Controller.VibrationEnabled, Math.Clamp(preferences.Ff9FieldMessageSpeed, 0, DialogPage.MaximumMessageSpeed))
        {
            ActiveTime = preferences.Ff9ActiveTime,
            FixedCamera = preferences.Ff9FixedCamera,
            SkipBattleCamera = preferences.Ff9SkipBattleCamera,
            HideHereIcon = preferences.Ff9HideHereIcon,
            BlueWindows = preferences.Ff9BlueWindows
        };
    }

    internal static void ApplyAudio(UiPreferences preferences, PcmAudioOutput audio, Ff9FieldAudio? field = null)
    {
        audio.Music.Gain = preferences.Ff9MuteMusic ? 0 : preferences.MusicVolume / 100d;
        audio.Effects.Gain = preferences.Ff9MuteEffects ? 0 : preferences.SoundVolume / 100d;
        if (field == null)
        {
            audio.Movie.Gain = audio.Effects.Gain;
        }
        else
        {
            field.SetMovieGain(audio.Effects.Gain);
        }
    }

    internal static (UiPreferences, ControlsProfile) Save(GlobalSettingsPaths paths, UiPreferences preferences, ControlsProfile profile, PartySettings next)
    {
        ControllerSettings controller = profile.Controller;
        if (controller.VibrationEnabled != next.Vibration)
        {
            ControlsProfile updated = profile.WithControllerSettings(controller.LeftStickDeadZone, controller.RightStickDeadZone, controller.WalkRunThreshold, vibrationEnabled: next.Vibration);
            updated.Save(paths.ControlsPreferencesPath);
            return (preferences, updated);
        }

        UiPreferences changed = preferences with
        {
            Ff9MuteMusic = !next.Music,
            Ff9MuteEffects = !next.Effects,
            MusicVolume = next.Music && preferences.MusicVolume == 0 ? 100 : preferences.MusicVolume,
            SoundVolume = next.Effects && preferences.SoundVolume == 0 ? 100 : preferences.SoundVolume,
            CursorMemory = next.CursorMemory,
            Ff9RunByDefault = next.Run,
            Ff9ActiveTime = next.ActiveTime,
            Ff9FixedCamera = next.FixedCamera,
            Ff9SkipBattleCamera = next.SkipBattleCamera,
            Ff9HideHereIcon = next.HideHereIcon,
            Ff9BlueWindows = next.BlueWindows,
            Ff9FieldMessageSpeed = next.FieldMessageSpeed,
            BattleSpeedPercent = next.BattleSpeedPercent
        };
        changed.Save(paths.UiPreferencesPath);
        return (changed, profile);
    }
}
