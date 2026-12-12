using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private readonly AutoSaveScheduler autoSave = new();
    private readonly FieldLocationAutosave fieldLocationAutosave = new();

    private static AutoSaveLocation? ReadAutoSaveLocation(GameState state)
    {
        return state.Scene switch
        {
            SceneKind.Field => new(state.FieldId, FieldLoad: state.FieldLoadContext),
            SceneKind.WorldMap => new(-1),
            _ => null
        };
    }

    private void UpdateAutoSaveRequest(TimeSpan elapsed)
    {
        if (session.State.Scene == SceneKind.Title)
        {
            autoSave.Reset();
            fieldLocationAutosave.Reset();
            return;
        }

        if (!uiPreferences.AutoSaveEnabled || !uiPreferences.AutoSaveOnLocationEntry)
        {
            fieldLocationAutosave.Reset();
        }
        autoSave.Update(uiPreferences, ReadAutoSaveLocation(session.State), gameMenus?.IsOpen == true || saveMenu.IsOpen ? TimeSpan.Zero : elapsed);
    }

    private void TryAutoSave()
    {
        if (autoSave.Pending is not null && !PlayerSaveFaulted && world?.CanCaptureGameplaySave == true)
        {
            autoSave.TrySave(WriteAutoSave);
        }
    }

    private void WriteAutoSave(AutoSaveKind kind)
    {
        PreparePlayerSlotSave();
        if (kind == AutoSaveKind.Location)
        {
            if (crossover is null && session.State.Scene == SceneKind.Field && world is { } current && resourceHost is { } host &&
                ReferenceEquals(current.ValidationAssets.Resources, host.Resources) && host.HasStableGameplayDifficulty(session.State.GameplayPreferences.Difficulty))
            {
                GameplaySaveComponentDocument document = current.CaptureGameplaySave();
                GameplaySaveAudioPresentation? audio = fieldAudio?.CapturePlaybackPositions() ?? CopySavedAudio(document.AudioPresentation);
                GameAssets.PreparedField? field = current.ValidationAssets.CaptureCachedField(document.Resume.FieldId);
                host.QueueFieldLocationAutosave(fieldLocationAutosave, playerSaves, uiPreferences.AutoSaveCount, document with { AudioPresentation = audio }, field);
                return;
            }
            fieldLocationAutosave.Reset();
        }

        // The gameplay writer already restores and validates this document with the selected field resources and scene mods.
        playerSaves.SaveAuto(kind, uiPreferences.AutoSaveCount, session, crossover is null ? null : ValidatePlayerState, WritePlayerGameplaySave);
    }

    internal static GameplaySaveAudioPresentation? CopySavedAudio(GameplaySaveAudioPresentation? saved)
    {
        if (saved is null)
        {
            return null;
        }
        GameplaySaveAudioTrack[]? music = saved.Music?.Select(track => track is null ? null! : track with { Positions = track.Positions?.ToArray()! }).ToArray();
        return saved with { Music = music!, Ambient = saved.Ambient?.ToArray()!, MusicBackends = saved.MusicBackends?.ToArray() };
    }
}
