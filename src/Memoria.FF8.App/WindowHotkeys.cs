using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal enum WindowShortcut
{
    Close,
    ToggleMode
}

internal static class WindowHotkeys
{
    private static readonly KeyboardShortcut<WindowShortcut>[] Bindings =
    [
        new(WindowShortcut.Close, Keys.F4, Keys.LeftAlt),
        new(WindowShortcut.Close, Keys.F4, Keys.RightAlt),
        new(WindowShortcut.ToggleMode, Keys.Enter, Keys.LeftAlt),
        new(WindowShortcut.ToggleMode, Keys.Enter, Keys.RightAlt)
    ];

    public static WindowShortcut? Read(HostPhysicalInput input, bool allowModeToggle = true)
    {
        return input.RouteKeyboardShortcuts(Bindings, allowModeToggle ? null : static action => action == WindowShortcut.Close);
    }
}
