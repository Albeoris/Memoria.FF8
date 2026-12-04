using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal bool IsCatalogSearchEditing => IsOpen && (ScreenId == "mods-catalog-search" || ScreenId == "mods-catalog" && catalogSearchEditing);
    internal bool IsModSearchEditing => IsCatalogSearchEditing || IsOpen && (ScreenId == "mods-search" || ScreenId == "mods" && installedSearchEditing);
    internal bool IsModManager => IsOpen && (IsModDestination(ScreenId) || IsModDiagnosticsScreen || IsCatalogOverlayScreen || ScreenId is "mods-preview" or "mod-settings");

    private bool NavigateModManager(MenuInput input)
    {
        if (input is MenuInput.PageLeft or MenuInput.PageRight && ChangeModSearchAlphabet(input == MenuInput.PageLeft ? -1 : 1))
        {
            return true;
        }
        if (NavigateCatalogOverlay(input) || NavigateWorkshopCommand(input))
        {
            return true;
        }
        if (ScreenId == "mod-settings")
        {
            return NavigateModSettings(input);
        }
        if (ScreenId == "mods-preview")
        {
            return NavigateModPreview(input);
        }
        if (ScreenId == "mods-library-details")
        {
            if (input == MenuInput.Cancel)
            {
                Back();
            }
            else
            {
                BuildView();
                float amount = input switch
                {
                    MenuInput.Up => -36 * TextScale,
                    MenuInput.Down => 36 * TextScale,
                    MenuInput.PageUp => -catalogDetailsScroll!.Bounds.Height * 0.85f,
                    MenuInput.PageDown => catalogDetailsScroll!.Bounds.Height * 0.85f,
                    _ => 0
                };
                catalogDetailsScroll!.ScrollBy(amount);
            }
            return true;
        }
        if (ScreenId == "mods-catalog" && catalogSearchEditing || ScreenId == "mods" && installedSearchEditing)
        {
            if (input is MenuInput.Cancel or MenuInput.Confirm or MenuInput.Tab or MenuInput.ReverseTab)
            {
                catalogSearchEditing = false;
                installedSearchEditing = false;
                modFocusedControlId = input == MenuInput.Tab ? ScreenId == "mods" ? "mod-filter" : "library-filters" : "commands";
                _view = null;
            }
            return true;
        }
        if (IsModSearchEditing && (input == MenuInput.Cancel || input == MenuInput.Confirm && CurrentControlDevice == ControlDevice.Keyboard))
        {
            Back();
            return true;
        }
        if (!IsModManager)
        {
            return false;
        }
        if (ScreenId == "mods" && input == MenuInput.Cancel && modInspectorOpen)
        {
            modInspectorOpen = false;
            modFocusedControlId = "commands";
            _view = null;
            return true;
        }
        if (IsLibraryScreen && input == MenuInput.Cancel && catalogNarrow && catalogInspectorOpen)
        {
            CancelPendingCatalogComparison();
            catalogInspectorOpen = false;
            modFocusedControlId = "commands";
            _view = null;
            return true;
        }
        if (input is MenuInput.PageLeft or MenuInput.PageRight)
        {
            SwitchModTab(input == MenuInput.PageLeft ? -1 : 1);
            return true;
        }
        if (input is MenuInput.Actions or MenuInput.Alternate)
        {
            if (IsLibraryScreen)
            {
                OpenCatalogActions();
            }
            else if (!IsModDiagnosticsScreen)
            {
                OpenInstalledActions();
            }
            return true;
        }
        UiView view = BuildView();
        if (NavigateInstalledRowToggle(view.FocusedElement, input))
        {
            return true;
        }
        if (input is MenuInput.FocusLeft or MenuInput.FocusRight)
        {
            bool showInspector = input == MenuInput.FocusRight;
            string target = showInspector ? IsModDiagnosticsScreen ? ModDiagnosticMessage : "mod-inspector" : "commands";
            if (ScreenId == "mods" && modInspectorOpen != showInspector)
            {
                modInspectorOpen = showInspector;
                _view = null;
                view = BuildView();
            }
            if (ScreenId == "mods" && showInspector)
            {
                target = "installed-mod-description";
            }
            if (!showInspector)
            {
                CancelPendingCatalogComparison();
            }
            if (IsLibraryScreen)
            {
                catalogInspectorOpen = showInspector;
                target = showInspector ? "library-description" : "commands";
                modFocusedControlId = target;
                _view = null;
                view = BuildView();
            }
            UiElement? control = FocusableDescendants(view.Root).FirstOrDefault(element => element.Id == target && element.Visible && element.Enabled);
            if (control is not null)
            {
                view.Focus(control);
            }
            return true;
        }
        if (input == MenuInput.ReverseTab)
        {
            UiElement[] controls = FocusableDescendants(view.Root).Where(element => element.Visible && element.Enabled && !element.Bounds.IsEmpty).ToArray();
            if (controls.Length > 0)
            {
                int index = Array.IndexOf(controls, view.FocusedElement);
                view.Focus(controls[(index + controls.Length - 1) % controls.Length]);
            }
            return true;
        }
        if (view.FocusedElement?.Id is "installed-tab" or "catalog-tab" or "downloads-tab" or "create-tab" or "diagnostics-tab" or "mods-installed-tab" or "mods-create-tab" or "mods-catalog-tab" or "mods-downloads-tab" or "mods-diagnostics-tab" && input is MenuInput.Left or MenuInput.Right)
        {
            SwitchModTab(input == MenuInput.Left ? -1 : 1);
            return true;
        }
        if (view.FocusedElement is UiScrollPanel { Id: ModDiagnosticMessage } message && input is MenuInput.Up or MenuInput.Down)
        {
            message.ScrollBy(input == MenuInput.Up ? -36 * TextScale : 36 * TextScale);
            return true;
        }
        UiKey? key = input switch
        {
            MenuInput.Up => UiKey.Up,
            MenuInput.Down => UiKey.Down,
            MenuInput.Left => UiKey.Left,
            MenuInput.Right => UiKey.Right,
            MenuInput.PageUp => UiKey.PageUp,
            MenuInput.PageDown => UiKey.PageDown,
            MenuInput.Confirm => UiKey.Confirm,
            MenuInput.Tab => UiKey.Tab,
            _ => null
        };
        if (key is { } command)
        {
            view.Key(command);
            return true;
        }
        return false;
    }

    private void SwitchModTab() => SwitchModTab(1);

    private void SwitchModTab(int direction)
    {
        string[] destinations = ModDestinations().Select(destination => destination.Screen).ToArray();
        string current = IsModDiagnosticsScreen ? ModDiagnosticsScreen : ScreenId;
        int index = Math.Max(0, Array.IndexOf(destinations, current));
        string destination = destinations[(index + direction + destinations.Length) % destinations.Length];
        OpenModDestination(destination);
    }
}
