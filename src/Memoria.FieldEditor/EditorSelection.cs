using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Memoria.FieldEditor;

internal static class EditorSelection
{
    public static void ShowMatches<T>(SelectingItemsControl picker, T[] matches, int? selectedId, Func<T, int> id) where T : class
    {
        picker.ItemsSource = matches;
        picker.SelectedItem = matches.FirstOrDefault(item => id(item) == selectedId);
        if (picker is ListBox list && list.SelectedItem is { } selection)
        {
            list.ScrollIntoView(selection);
        }
    }
}
