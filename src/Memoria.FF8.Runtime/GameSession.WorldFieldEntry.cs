namespace Memoria.FF8.Runtime;

public readonly record struct FieldResourceIdentity(int Id, string Name);

public sealed partial class GameSession
{
    private GameState RequirePreparedWorldFieldDeparture(GameState expectedDeparture, WorldState finalWorld, FieldTransition transition, FieldResourceIdentity destination, NativeWorldSalaryState salary, Action<GameState> validatePrepared)
    {
        ArgumentNullException.ThrowIfNull(expectedDeparture);
        ArgumentNullException.ThrowIfNull(finalWorld);
        ArgumentNullException.ThrowIfNull(transition);
        ArgumentNullException.ThrowIfNull(salary);
        ArgumentNullException.ThrowIfNull(validatePrepared);
        GameState departure = State;
        if (!ReferenceEquals(departure, expectedDeparture) || !ReferenceEquals(departure, salary.Departure))
        {
            throw new InvalidOperationException("The prepared field entry no longer matches the current world session.");
        }
        if (departure.Scene != SceneKind.WorldMap || departure.World is null || departure.WorldArrival is null || departure.SavedWorld is null || departure.WorldControls is null)
        {
            throw new NotSupportedException("Native world-to-field entry requires the active original world scene and saved/control provenance.");
        }
        if (transition.FieldId is < 0 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(transition), "Native world-to-field destination must fit its unsigned WORD.");
        }
        if (destination.Id != transition.FieldId || string.IsNullOrWhiteSpace(destination.Name))
        {
            throw new InvalidOperationException("The selected destination resource does not match the native field arrival.");
        }
        return departure;
    }

    private void CommitPreparedWorldFieldArrival(GameState departure, WorldState finalWorld, FieldTransition transition, FieldResourceIdentity destination, NativeSavedWorldState saved, NativeWorldSalaryState salary, Action<GameState> validatePrepared, bool scriptedReturn = false)
    {
        NativeWorldProcess worldProcess = PrepareWorldProcess(departure, finalWorld);
        GameState endpoint = scriptedReturn
            ? departure with { World = finalWorld, SavedWorld = saved }
            : departure with { World = finalWorld, WorldProcess = worldProcess };
        Validate(endpoint);
        GameState candidate = salary.ApplyTo(departure with
        {
            Scene = SceneKind.Field,
            FieldId = destination.Id,
            FieldLoadContext = NativeFieldLoadContext.FromWorldReturn(destination.Id),
            PreviousFieldId = departure.FieldId,
            FieldName = destination.Name,
            EntryPoint = 0,
            X = transition.X,
            Y = transition.Y,
            EventState = null,
            DepartingFieldState = departure.DepartingFieldState ?? departure.EventState,
            DialogueDraft = null,
            FieldArrival = transition,
            FieldRequestPacket = (departure.FieldRequestPacket ?? new()).WithWorldReturn(transition),
            WorldArrival = null,
            World = null,
            DepartingWorldState = finalWorld,
            DebugView = null,
            SavedWorld = saved,
            WorldControls = departure.WorldControls!.WithNormalFieldLoad(),
            WorldConfiguration = NativeWorldConfiguration.FromWorldReturn(finalWorld, departure.FieldId),
            ExamTimer = AdvanceWorldTimer(departure, finalWorld),
            WorldProcess = worldProcess
        }, finalWorld);
        if (!scriptedReturn)
        {
            candidate = candidate with { SavedWorld = candidate.SavedWorld!.WithOrdinaryWorldFieldEntry() };
        }
        candidate = StageOriginalAchievementNativeMutations(candidate, salary.Payments > 0);
        candidate = AdvanceNativePlaytime(candidate);
        Validate(candidate);
        validatePrepared(candidate);
        if (!ReferenceEquals(State, departure))
        {
            throw new InvalidOperationException("The world session changed during prepared field-entry validation.");
        }
        Validate(candidate);
        Dialog = null;
        PublishValidatedState(candidate);
    }
}
