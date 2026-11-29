namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    public void CommitPreparedScriptedFieldEntry(GameState expectedDeparture, WorldState finalWorld, FieldTransition transition, FieldResourceIdentity destination, NativeWorldSalaryState salary, Action<GameState> validatePrepared)
    {
        GameState departure = RequirePreparedWorldFieldDeparture(expectedDeparture, finalWorld, transition, destination, salary, validatePrepared);
        if (departure.WorldArrival is not WorldTransition arrival || finalWorld.NativeScriptedRuntime is not NativeScriptedWorldRuntimeState scripted || arrival != scripted.Path.Packet)
        {
            throw new NotSupportedException("Native scripted-to-field entry requires its unchanged original scripted departure.");
        }
        scripted.Validate();
        NativeSavedWorldScriptedReturn receipt = scripted.Return ?? throw new NotSupportedException("Scripted departure has no executed endpoint save receipt.");
        if (!scripted.Path.FieldTransitionReady || receipt.SourceWorldFrame + 16 != finalWorld.Frame || receipt.LastFieldId != departure.FieldId || receipt.StoryWord != departure.Variables.GetValueOrDefault(256) || transition != receipt.FieldEntry)
        {
            throw new InvalidOperationException("Prepared scripted field entry differs from its endpoint save and completed native fade.");
        }
        NativeSavedWorldState saved = PrepareScriptedWorldSave(departure, finalWorld)!;
        CommitPreparedWorldFieldArrival(departure, finalWorld, transition, destination, saved, salary, validatePrepared, scriptedReturn: true);
    }

    private static NativeSavedWorldState? PrepareScriptedWorldSave(GameState departure, WorldState finalWorld)
    {
        if (finalWorld.NativeScriptedRuntime?.Return is not NativeSavedWorldScriptedReturn receipt)
        {
            return departure.SavedWorld;
        }
        NativeSavedWorldState saved = departure.SavedWorld ?? throw new NotSupportedException("Native scripted endpoint save has no original saved-world allocation.");
        if (receipt.LastFieldId != departure.FieldId || receipt.StoryWord != departure.Variables.GetValueOrDefault(256))
        {
            throw new InvalidDataException("Native scripted save metadata differs from its unchanged issuing field and story.");
        }
        if (saved.ScriptedReturn is not null)
        {
            if (saved.ScriptedReturn == receipt)
            {
                return saved;
            }
            if (departure.World?.NativeScriptedRuntime?.Return is not null || departure.DepartingWorldState?.NativeScriptedRuntime?.Return != saved.ScriptedReturn || !departure.DepartingWorldState.NativeScriptedRuntime.Path.FieldTransitionReady)
            {
                throw new InvalidDataException("Scripted departure changed its executed endpoint receipt without a completed preceding journey.");
            }
        }
        return saved.WithScriptedReturn(receipt);
    }

    private static NativeWorldConfiguration? PrepareScriptedWorldConfiguration(GameState departure, WorldState finalWorld)
    {
        return finalWorld.NativeScriptedRuntime?.Return is null ? departure.WorldConfiguration : NativeWorldConfiguration.FromWorldReturn(finalWorld, departure.FieldId);
    }
}
