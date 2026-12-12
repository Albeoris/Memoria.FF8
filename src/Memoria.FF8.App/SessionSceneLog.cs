using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class SessionSceneLog(Action<string> write)
{
    private object? session;
    private (SceneKind Scene, int Field, string Name, int Movie)? previous;

    internal void Write(object owner, GameState state)
    {
        var current = (state.Scene, state.FieldId, state.FieldName, state.MovieIndex);
        if (ReferenceEquals(session, owner) && previous == current)
        {
            return;
        }
        write($"scene={state.Scene} field={state.FieldId}:{state.FieldName} movie={state.MovieIndex}");
        session = owner;
        previous = current;
    }
}
