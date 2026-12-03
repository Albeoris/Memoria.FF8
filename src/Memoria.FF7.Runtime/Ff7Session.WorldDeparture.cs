using Memoria.FF7.Events;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7Session
{
    private List<Action>? fieldEntryEffects;
    private List<Action>? fieldEntryGuestEdits;
    internal Action<ushort>? ValidateWorldFieldDestination { get; set; }

    private void ApplyFieldGuestEdit(Action edit)
    {
        if (fieldEntryGuestEdits is { } edits)
        {
            edits.Add(edit);
        }
        else
        {
            edit();
        }
    }

    private void PublishFieldEntryEffect(Action effect)
    {
        if (fieldEntryEffects is { } pending)
        {
            pending.Add(effect);
        }
        else
        {
            effect();
        }
    }

    private void CompleteWorldDeparture(Ff7WorldRuntime source, Ff7WorldFieldDeparture request)
    {
        if (request.Operation == WorldOperation.FieldTransitionSelector)
        {
            CompleteWorldReload(source, request);
            return;
        }

        (FieldTransitionCommand entry, byte[] persistent) = source.PrepareFieldDeparture(request);
        AdoptWorldField(source, entry, new FieldVariables(persistent, new byte[256]), Progress);
        WorldFieldDeparting?.Invoke(request, unchecked((short)(persistent[0] | persistent[1] << 8)));
    }

    private void AdoptWorldField(Ff7WorldRuntime source, FieldTransitionCommand entry, FieldVariables variables, Ff7Progress progress, int? battleResult = null, Ff7BattleSession? battle = null, Action? publishOwners = null, Action? validateOwners = null)
    {
        if (entry.Map <= 64)
        {
            throw new NotSupportedException("FFVII world departure requires a field destination.");
        }
        long generation = checked(FieldGeneration + 1);
        var original = (Field, MapId, models, encounterTables, Host, Machine, Progress, GatewayDeparture, worldPartyMenuPending);
        List<Action> effects = [];
        List<Action> guestEdits = [];
        fieldEntryEffects = effects;
        fieldEntryGuestEdits = guestEdits;
        try
        {
            Progress = progress;
            LoadField(entry.Map, variables, prepareHost: PrepareHost);
            World = null;
            fieldLoadIncomplete = true;
            ValidateWorldFieldDestination?.Invoke(entry.Map);
            Machine.Initialize();
            InitializeNativePartyPresentation();
            Host.InitializePlayerMovement(Field.Scripts.Scale);
            Host.InitializeBackgroundTriggers();
            if (entry.Triangle >= Field.Walkmesh.Count || !Host.Process.Actors.Any(actor => actor.PlayerControlled))
            {
                throw new InvalidDataException("FFVII world departure has no valid destination triangle or controlled actor.");
            }
            Host.PlacePlayerAtEntry(entry);
            Host.Process.Validate();
            Progress.Validate();
            _ = Machine.Capture();
            validateOwners?.Invoke();
        }
        catch
        {
            (Field, MapId, models, encounterTables, Host, Machine, Progress, GatewayDeparture, worldPartyMenuPending) = original;
            World = source;
            throw;
        }
        finally
        {
            fieldEntryEffects = null;
            fieldEntryGuestEdits = null;
            fieldLoadIncomplete = false;
        }

        if (battle is not null)
        {
            FinishBattle(Progress, battle);
        }
        FieldGeneration = generation;
        dialogueTokens.Clear();
        Host.AudioRequested = original.Host.AudioRequested;
        Host.NativeSoundRequested = original.Host.NativeSoundRequested;
        Host.NativeSoundLoopAlreadyPlaying = original.Host.NativeSoundLoopAlreadyPlaying;
        Host.BeginBattleRequest = BeginFieldBattle;
        publishOwners?.Invoke();
        source.Dispose();
        foreach (Action edit in guestEdits)
        {
            edit();
        }
        foreach (Action effect in effects)
        {
            effect();
        }

        void PrepareHost(Ff7FieldHost host)
        {
            host.AudioRequested = command => effects.Add(() => original.Host.AudioRequested?.Invoke(command));
            host.NativeSoundRequested = request => effects.Add(() => original.Host.NativeSoundRequested?.Invoke(request));
            host.NativeSoundLoopAlreadyPlaying = null;
            if (battleResult is int result)
            {
                host.SetEntryBattleResult(result);
                if (battle is not null)
                {
                    host.BeginBattleReturnFade();
                }
            }
            host.BeginBattleRequest = _ => throw new NotSupportedException("FFVII world departure cannot prepare a field initializer that starts a battle.");
            host.SubmitNativeAudio(new(0xF1));
            host.ResetNativeSoundPitches();
        }
    }
}
