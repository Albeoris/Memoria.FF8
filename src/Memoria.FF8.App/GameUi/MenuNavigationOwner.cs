using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

/// <summary>Identifies the retained menu recipient without treating ordinary row movement as an ownership change.</summary>
internal readonly record struct MenuNavigationOwner(MenuController Menu, string Screen, int SessionVersion, bool Open, bool SelectingCharacter, int ModalVersion, bool GuardianSearch, bool ModSearch, bool TypingName, bool CapturingControls)
{
    internal static MenuNavigationOwner Begin(MenuController menu, KeyboardInput keyboard, ref InputFrame input)
    {
        MenuNavigationOwner current = Capture(menu);
        if (keyboard.RetainedMenuOwner is { } previous && previous != current)
        {
            input = keyboard.SuppressInheritedMenuNavigation(input);
        }
        keyboard.RetainedMenuOwner = current;
        return current;
    }

    internal static MenuNavigationOwner Capture(MenuController menu)
    {
        return new(menu, menu.ScreenId, menu.SessionVersion, menu.IsOpen, menu.IsSelectingCharacter, menu.SettingsModalVersion, menu.IsGuardianSearchEditing, menu.IsModSearchEditing, menu.IsTypingName, menu.IsCapturingControls);
    }

    internal bool OwnsInput(MenuController menu)
    {
        return this == Capture(menu);
    }

    internal void SuppressHeldNavigationOnChange(MenuController menu, KeyboardInput keyboard)
    {
        if (!OwnsInput(menu))
        {
            keyboard.SuppressHeldMenuNavigation();
            keyboard.RetainedMenuOwner = Capture(menu);
        }
    }
}
