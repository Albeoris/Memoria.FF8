using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public sealed partial class EventEngine
{
    public GameplaySaveSceneFacts CaptureGameplaySaveFieldFacts()
    {
        if (services is not GameSession session || session.State.Scene != SceneKind.Field || session.State.FieldId != FieldId)
        {
            throw new InvalidOperationException("Gameplay field facts require their current field process.");
        }
        Dictionary<int, string> names = session.State.OriginalSave?.Names.ToDictionary() ?? [];
        foreach ((int subject, string name) in session.State.GameplaySceneFacts?.Names ?? [])
        {
            names[subject] = name;
        }
        foreach ((int subject, string name) in Scene.Names)
        {
            names[subject] = name;
        }
        GameplaySaveSceneMusic music = new(Scene.LoadedMusic, Scene.MusicPlaying, Scene.MusicVolume, Scene.NativeBattleMusic203, Scene.SoundMusicVolume197, Scene.SoundMusicVolume198, ReadChannel(Scene.MusicChannel108), ReadChannel(Scene.MusicChannel112), Scene.WorldMusicSelection?.Music);
        NativeBattleFlagWrite? battleMode = Scene.NativeBattleFlagWrites?.LastOrDefault();
        return new(GameplaySaveSceneFactsOrigin.Field, FieldId, names, Scene.UnlockedTutorials.ToArray(), Scene.Party.Select(character => checked((byte)character)).ToArray(), Scene.PartyPower, Scene.MenuEnabled, Scene.RunEnabled, Scene.MapJumpDisabled, Scene.PlaceId, Scene.NativeSalaryMovementUnits, music, null)
        {
            DrawPointIndex242 = Scene.DrawPointIndex,
            RequestedMusic213 = Scene.MusicProcess?.Requested213,
            CompletedMusic214 = Scene.MusicProcess?.Complete214,
            PersistentBattleMode = battleMode?.PersistentFlags,
            ActiveBattleMode = battleMode?.ActiveFlags
        };

        static GameplaySaveMusicChannel? ReadChannel(NativeMusicChannelState? channel)
        {
            return channel is null ? null : new(channel.ChannelId, channel.MusicId, channel.ChoiceMask);
        }
    }

    public GameplaySaveFieldContinuation CaptureGameplaySaveFieldContinuation()
    {
        if (services is not GameSession session || session.State.Scene != SceneKind.Field || session.State.FieldId != FieldId || session.State.Battle is not null || session.State.PendingBattleEncounter is not null || NativeRuntimeProfile is not { IsVerified: true })
        {
            throw new NotSupportedException("Gameplay field continuation requires a current supported field without an active or pending battle.");
        }
        PreparingCheckpoint?.Invoke();
        GameplaySaveFieldScripts scripts = CaptureGameplaySaveScripts();
        GameplaySaveFieldScene scene = CaptureGameplaySaveFieldScene();
        GameplaySaveFieldActors logicalActors = CaptureGameplaySaveFieldActors();
        GameplaySaveFieldContinuation result = new(1, scripts, scene, logicalActors) { ScriptMenu = CaptureGameplayScriptMenu(), PartyMovement = CaptureGameplayPartyMovement() };
        // The capture methods copy mutable collections from the live VM.
        result.Validate();
        return result;
    }

    public void RestoreGameplaySaveFieldContinuation(GameplaySaveFieldContinuation continuation, GameplaySaveSceneFacts facts)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        ArgumentNullException.ThrowIfNull(facts);
        continuation.Validate();
        facts.Validate();
        if (program is null || NativeRuntimeProfile is not { IsVerified: true } || continuation.Scripts.ProgramSha256 != programHash || continuation.Scripts.FieldId != FieldId || facts.FieldId != FieldId || facts.Origin != GameplaySaveSceneFactsOrigin.Field || defaultsStarted || Frame != 0 || services is not GameSession { State.FieldLoadContext.Origin: NativeFieldLoadOrigin.GameplayContinuation })
        {
            throw new InvalidOperationException("Gameplay continuation requires its matching current program and a fresh explicit continuation allocation.");
        }
        GameplaySaveFieldContinuation saved = continuation.Detach();
        RestoreGameplaySaveFieldScene(saved.Scene, saved.Scripts, facts);
        if (saved.ScriptMenu is null)
        {
            RestoreGameplayPresentationFade(saved.Scene.FadeEndpoint);
        }
        RestoreGameplaySaveFieldActors(saved.Actors, saved.ScriptMenu?.PendingPartyRefresh == true);
        RestoreGameplayPartyMovement(saved.PartyMovement);
        RestoreGameplaySaveActorScroll(saved.Scene.ActorScroll);
        // Renderer admission consumes the restored actor layout and camera owner.
        if (Scene.BackgroundScrollPositions.Values.Any(value => value.Mode == 4) && CanRestoreLinearBackgroundScroll?.Invoke(Scene) == false)
        {
            throw new InvalidDataException("Gameplay layer scroll is unsupported by the selected current renderer.");
        }
        RestoreGameplaySaveParticles(saved.Scene);
        RestoreGameplaySaveScripts(saved.Scripts, saved.ScriptMenu is not null);
        RestoreGameplayScriptMenu(saved.ScriptMenu);
        ValidateGameplayPendingContacts();
        ValidateSceneMemoryOwners(EventMemory, Scene);
    }
}
