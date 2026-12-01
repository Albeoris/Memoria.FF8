using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed class WindowHotkeys
{
    private KeyboardState previous;
    private bool previousActive = true;
    private bool consumeEnter;
    private bool consumeF4;

    public (bool Close, bool ToggleMode) Read(KeyboardState keys, bool active, bool allowModeToggle = true)
    {
        bool enter = keys.IsKeyDown(Keys.Enter);
        bool f4 = keys.IsKeyDown(Keys.F4);
        bool alt = keys.IsKeyDown(Keys.LeftAlt) || keys.IsKeyDown(Keys.RightAlt);
        bool canTrigger = active && previousActive && alt;
        bool close = canTrigger && f4 && previous.IsKeyUp(Keys.F4);
        bool toggle = canTrigger && allowModeToggle && enter && previous.IsKeyUp(Keys.Enter) && !close;
        consumeEnter = enter && (consumeEnter || alt && allowModeToggle);
        consumeF4 = f4 && (consumeF4 || alt);
        previous = keys;
        previousActive = active;
        return (close, toggle);
    }

    public KeyboardState Filter(KeyboardState keys)
    {
        if (!consumeEnter && !consumeF4)
        {
            return keys;
        }
        return new KeyboardState(keys.GetPressedKeys().Where(key => !(consumeEnter && key == Keys.Enter) && !(consumeF4 && key == Keys.F4)).ToArray());
    }
}
