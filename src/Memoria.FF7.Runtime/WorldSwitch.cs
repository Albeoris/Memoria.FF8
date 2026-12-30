namespace Memoria.FF7.Runtime;

public sealed record WorldSwitchAvailability(bool Allowed, string? Reason = null);

/// <summary>Preparing a destination must succeed before the active session changes.</summary>
public sealed class WorldSwitch
{
    public WorldSwitch(CombinedSessionSave state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Validate();
        State = state;
    }

    public CombinedSessionSave State { get; private set; }

    public static CombinedSessionSave Prepare(CombinedSessionSave captured, SessionGame destination, Action<CombinedSessionSave>? validateDestination = null)
    {
        ArgumentNullException.ThrowIfNull(captured);
        CombinedSessionSave candidate = captured with { ActiveGame = destination };
        if (destination == SessionGame.Ff7 && captured.ActiveGame == SessionGame.Ff8 && captured.HasWorld(SessionGame.Ff8))
        {
            candidate = candidate with { EnemyIntegration = (candidate.EnemyIntegration ?? new()) with { EnteredFromFf8 = true } };
        }
        candidate.Validate();
        validateDestination?.Invoke(candidate);
        return candidate;
    }

    public void ToFf7(WorldSwitchAvailability availability, byte[] outgoingFf8, string codec, Func<Ff7SessionSave> createNewGame, Action<Ff7SessionSave> prepareDestination)
    {
        RequireAvailable(availability, SessionGame.Ff8);
        ArgumentNullException.ThrowIfNull(outgoingFf8);
        ArgumentNullException.ThrowIfNull(createNewGame);
        ArgumentNullException.ThrowIfNull(prepareDestination);
        Ff7SessionSave target = State.Ff7 ?? createNewGame();
        CombinedSessionSave captured = State with { Ff8Payload = (byte[])outgoingFf8.Clone(), Ff8PayloadFormat = codec, Ff7 = target };
        State = Prepare(captured, SessionGame.Ff7, _ => prepareDestination(target));
    }

    public void ToFf8(WorldSwitchAvailability availability, Ff7SessionSave outgoingFf7, Action<byte[], string> prepareDestination)
    {
        RequireAvailable(availability, SessionGame.Ff7);
        ArgumentNullException.ThrowIfNull(outgoingFf7);
        ArgumentNullException.ThrowIfNull(prepareDestination);
        if (State.Ff8Payload is not { Length: > 0 } payload || State.Ff8PayloadFormat is not string codec)
        {
            throw new InvalidOperationException("There is no suspended FFVIII session to resume.");
        }
        State = Prepare(State with { Ff7 = outgoingFf7 }, SessionGame.Ff8, _ => prepareDestination((byte[])payload.Clone(), codec));
    }

    private void RequireAvailable(WorldSwitchAvailability availability, SessionGame expected)
    {
        ArgumentNullException.ThrowIfNull(availability);
        if (State.ActiveGame != expected)
        {
            throw new InvalidOperationException("The requested switch does not leave the active game.");
        }
        if (!availability.Allowed)
        {
            throw new InvalidOperationException(availability.Reason ?? "World switching is available only where saving is allowed.");
        }
    }
}
