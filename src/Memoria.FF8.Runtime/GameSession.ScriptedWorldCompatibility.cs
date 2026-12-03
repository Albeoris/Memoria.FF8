namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    public bool HasDormantScriptedWorldEndpoint => State.PendingScriptedWorldEndpoint is not null || State.DepartingWorldState?.NativeScriptedRuntime?.Path.FieldTransitionReady == true;

    public void RestoreDormantScriptedWorldEndpoint(Func<WorldTransition, NativeWorldScriptedPathDefinition> readPath)
    {
        ArgumentNullException.ThrowIfNull(readPath);
        if (State.PendingScriptedWorldEndpoint is { } pending)
        {
            GameState restored = pending.Hydrate(State, readPath);
            Validate(restored);
            State = restored;
        }
        else if (State.DepartingWorldState is { NativeScriptedRuntime: { Path: { FieldTransitionReady: true } path } scripted } previous)
        {
            path.Validate(readPath(path.Packet));
            if (previous != scripted.ToWorldState(previous))
            {
                throw new InvalidDataException("Saved rail endpoint disagrees with the retained world globals.");
            }
        }
    }
}
