namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    public void CommitPreparedRagnarokFieldEntry(GameState expectedDeparture, WorldState finalWorld, FieldTransition transition, FieldResourceIdentity destination, NativeSavedWorldRagnarokReturn receipt, NativeWorldSalaryState salary, Action<GameState> validatePrepared)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        GameState departure = RequirePreparedWorldFieldDeparture(expectedDeparture, finalWorld, transition, destination, salary, validatePrepared);
        if (departure.World?.NativeRagnarokRuntime is null || departure.WorldEntryMemory is null)
        {
            throw new NotSupportedException("Ragnarok field entry requires the unchanged actual world allocation and saved/control owners.");
        }
        receipt.Validate();
        NativeSavedWorldRagnarokReturn actual = NativeSavedWorldRagnarokReturn.Create(finalWorld, checked((ushort)departure.FieldId), departure.WorldEntryMemory.StoryWord, receipt.MapLocationId);
        if (receipt != actual)
        {
            throw new InvalidOperationException("Prepared Ragnarok save differs from the actual physical action endpoint.");
        }
        CommitPreparedWorldFieldArrival(departure, finalWorld, transition, destination, departure.SavedWorld!.WithRagnarokReturn(receipt), salary, validatePrepared);
    }
}
