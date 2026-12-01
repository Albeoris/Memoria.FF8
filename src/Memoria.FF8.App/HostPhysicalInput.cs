using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed class KeyboardShortcut<TAction>(TAction action, Keys trigger, params Keys[] modifiers) where TAction : struct, Enum
{
    public TAction Action { get; } = action;
    public Keys Trigger { get; } = trigger;
    public InputChord Chord { get; } = new([trigger, .. modifiers], []);
}

/// <summary>A per-host gate shared by gameplay, menus and auxiliary windows.</summary>
internal sealed class HostPhysicalInput(bool enabled, Func<bool> hasFocus, Func<KeyboardState> readKeyboard, Func<GamePadState> readController, Func<MouseState> readMouse)
{
    private readonly HashSet<Keys> reservedKeys = [];
    private KeyboardState previousShortcutKeys;
    private bool shortcutFocus = true;
    private KeyboardState? keyboard;
    private GamePadState? controller;
    private MouseState? mouse;
    private MouseState inactiveMouse;
    private bool suppressLeftButton;

    public bool CanRead => enabled && hasFocus();

    public void BeginFrame()
    {
        keyboard = null;
        controller = null;
        mouse = null;
        if (!CanRead)
        {
            suppressLeftButton = true;
        }
    }

    public void LoseFocus()
    {
        BeginFrame();
        previousShortcutKeys = default;
        shortcutFocus = false;
        suppressLeftButton = true;
    }

    // Sample the host shortcuts once before other input consumers read this frame.
    public TAction? RouteKeyboardShortcuts<TAction>(IReadOnlyList<KeyboardShortcut<TAction>> shortcuts, Predicate<TAction>? isEnabled = null) where TAction : struct, Enum
    {
        if (!CanRead)
        {
            shortcutFocus = false;
            return null;
        }
        KeyboardState keys = ReadKeyboard();
        reservedKeys.RemoveWhere(keys.IsKeyUp);
        KeyboardShortcut<TAction>? selected = null;
        foreach (KeyboardShortcut<TAction> shortcut in shortcuts)
        {
            if (isEnabled?.Invoke(shortcut.Action) == false || !shortcut.Chord.Matches(keys, default))
            {
                continue;
            }
            reservedKeys.Add(shortcut.Trigger);
            if (shortcutFocus && previousShortcutKeys.IsKeyUp(shortcut.Trigger) && (selected is null || selected.Trigger == shortcut.Trigger && selected.Chord.Count < shortcut.Chord.Count))
            {
                selected = shortcut;
            }
        }
        previousShortcutKeys = keys;
        shortcutFocus = true;
        if (reservedKeys.Count > 0)
        {
            keyboard = new KeyboardState(keys.GetPressedKeys().Where(key => !reservedKeys.Contains(key)).ToArray());
        }
        return selected?.Action;
    }

    public KeyboardState ReadKeyboard()
    {
        if (!CanRead)
        {
            keyboard = null;
            return default;
        }
        return keyboard ??= readKeyboard();
    }

    public GamePadState ReadController()
    {
        if (!CanRead)
        {
            controller = null;
            return default;
        }
        return controller ??= readController();
    }

    public MouseState ReadMouse()
    {
        if (!CanRead)
        {
            suppressLeftButton = true;
            mouse = null;
            return inactiveMouse;
        }
        if (mouse is { } sample)
        {
            return sample;
        }
        MouseState current = readMouse();
        // Keep the last position and cumulative wheel count without carrying any held buttons.
        inactiveMouse = new MouseState(current.X, current.Y, current.ScrollWheelValue, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
        suppressLeftButton &= current.LeftButton == ButtonState.Pressed;
        sample = suppressLeftButton ? new MouseState(current.X, current.Y, current.ScrollWheelValue, ButtonState.Released, current.MiddleButton, current.RightButton, current.XButton1, current.XButton2) : current;
        mouse = sample;
        return sample;
    }
}
