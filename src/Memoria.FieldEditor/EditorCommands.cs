using Avalonia.Controls;
using Avalonia.Input;

namespace Memoria.FieldEditor;

internal sealed class EditorCommands
{
    private sealed record Rule(Func<bool>? Available, bool DuringPlay);
    private readonly Dictionary<Func<Task>, Rule> rules = [];
    private readonly Dictionary<(Key, KeyModifiers), Func<Task>> shortcuts = [];
    private readonly List<(Control Control, Func<Task> Action)> bindings = [];

    public void Register(Func<Task> action, Func<bool>? available, bool duringPlay, KeyGesture? gesture)
    {
        rules.Add(action, new(available, duringPlay));
        if (gesture is not null)
        {
            shortcuts.Add((gesture.Key, gesture.KeyModifiers), action);
        }
    }

    public void Bind(Control control, Func<Task> action)
    {
        bindings.Add((control, action));
    }

    public Func<Task>? Shortcut(Key key, KeyModifiers modifiers)
    {
        if (key == Key.Z && modifiers == (KeyModifiers.Control | KeyModifiers.Shift))
        {
            return shortcuts.GetValueOrDefault((Key.Y, KeyModifiers.Control));
        }
        return shortcuts.GetValueOrDefault((key, modifiers));
    }

    public bool CanExecute(Func<Task> action, bool ready, bool playing)
    {
        if (!ready)
        {
            return false;
        }
        if (!rules.TryGetValue(action, out Rule? rule))
        {
            return !playing;
        }
        return (!playing || rule.DuringPlay) && (rule.Available?.Invoke() ?? true);
    }

    public void Refresh(bool ready, bool playing)
    {
        foreach ((Control control, Func<Task> action) in bindings)
        {
            control.IsEnabled = CanExecute(action, ready, playing);
        }
    }
}
