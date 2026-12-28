using Memoria.FF8.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed class Ff9MovieSkip
{
    private MovieState? current;

    public MovieSkipGesture Gesture { get; } = new();

    public bool Update(MovieState? movie, bool enabled, KeyboardInput keyboard, InputFrame input, TimeSpan elapsed)
    {
        if (!enabled)
        {
            Reset();
            return false;
        }
        // The opening script accepts input before it prepares its first movie.
        if (current != null && !ReferenceEquals(current, movie))
        {
            Gesture.Reset();
        }
        current = movie;
        return Gesture.Update(elapsed, keyboard.CancelHeld, requestHint: input.Confirm || input.Cancel || keyboard.PauseRequested);
    }

    public void Reset()
    {
        current = null;
        Gesture.Reset();
    }
}
