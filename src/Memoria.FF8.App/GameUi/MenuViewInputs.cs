using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

/// <summary>One view build's lazily materialized menu entries, shared with its focus restoration.</summary>
internal sealed class MenuViewInputs(MenuController controller)
{
    private IReadOnlyList<MenuEntry>? entries;

    internal IReadOnlyList<MenuEntry> Entries => entries ??= controller.Entries;
    internal MenuEntry? SelectedEntry
    {
        get
        {
            IReadOnlyList<MenuEntry> current = Entries;
            return current.Count == 0 ? null : current[Math.Clamp(controller.SelectedIndex, 0, current.Count - 1)];
        }
    }
}

internal interface IMenuViewComposition
{
    UiElement Compose(MenuController controller, MenuViewInputs inputs);
}
