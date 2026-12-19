using Memoria.FF7.Events;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7Session
{
    private List<Action>? fieldEntryEffects;
    private IFf7GuestFieldEntry? fieldEntryGuests;
    internal Action<ushort>? ValidateFieldDestination { get; set; }

    private void ApplyFieldGuestEdit(Action edit)
    {
        if (fieldEntryGuests is null && fieldEntryEffects is { } effects)
        {
            effects.Add(edit);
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
        AdoptField(entry, variables, progress, PrepareWorldHost, CommitWorldReturn, validateOwners);

        void PrepareWorldHost(Ff7FieldHost host)
        {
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

        void CommitWorldReturn()
        {
            if (battle is not null)
            {
                FinishBattle(Progress, battle);
            }
            publishOwners?.Invoke();
            source.Dispose();
        }
    }

    private void AdoptField(FieldTransitionCommand entry, FieldVariables variables, Ff7Progress progress, Action<Ff7FieldHost>? prepareHost = null, Action? commitSource = null, Action? validateOwners = null)
    {
        long generation = checked(FieldGeneration + 1);
        var original = (Field, MapId, models, encounterTables, Host, Machine, Progress, FieldGeneration, World, Battle, GatewayDeparture, worldPartyMenuPending);
        var resources = (fieldResourceContext, fieldResources, displayedModelResources, displayedModels, selectedContext, selectedResources);
        List<Action> effects = [];
        fieldEntryEffects = effects;
        try
        {
            fieldEntryGuests = BeginGuestFieldEntry?.Invoke();
            Progress = progress;
            LoadField(entry.Map, variables, prepareHost: PrepareHost);
            World = null;
            FieldGeneration = generation;
            fieldLoadIncomplete = true;
            ValidateFieldDestination?.Invoke(entry.Map);
            Machine.Initialize();
            InitializeNativePartyPresentation();
            Host.InitializePlayerMovement(Field.Scripts.Scale);
            Host.InitializeBackgroundTriggers();
            if (original.World is not null && (entry.Triangle >= Field.Walkmesh.Count || !Host.Process.Actors.Any(actor => actor.PlayerControlled)))
            {
                throw new InvalidDataException("FFVII world departure has no valid destination triangle or controlled actor.");
            }
            Host.PlacePlayerAtEntry(entry);
            Host.Process.Validate();
            Progress.Validate();
            Machine.ValidateExecutionPosition();
            validateOwners?.Invoke();
            fieldEntryGuests?.Commit();
        }
        catch
        {
            (Field, MapId, models, encounterTables, Host, Machine, Progress, FieldGeneration, World, Battle, GatewayDeparture, worldPartyMenuPending) = original;
            (fieldResourceContext, fieldResources, displayedModelResources, displayedModels, selectedContext, selectedResources) = resources;
            throw;
        }
        finally
        {
            fieldEntryEffects = null;
            fieldEntryGuests = null;
            fieldLoadIncomplete = false;
        }
        dialogueTokens.Clear();
        Host.AudioRequested = original.Host.AudioRequested;
        Host.NativeSoundRequested = original.Host.NativeSoundRequested;
        Host.NativeSoundLoopAlreadyPlaying = original.Host.NativeSoundLoopAlreadyPlaying;
        Host.BeginBattleRequest = BeginFieldBattle;
        commitSource?.Invoke();
        foreach (Action effect in effects)
        {
            effect();
        }

        void PrepareHost(Ff7FieldHost host)
        {
            host.AudioRequested = command => effects.Add(() => original.Host.AudioRequested?.Invoke(command));
            host.NativeSoundRequested = request => effects.Add(() => original.Host.NativeSoundRequested?.Invoke(request));
            host.NativeSoundLoopAlreadyPlaying = null;
            prepareHost?.Invoke(host);
        }
    }
}
