using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Memoria.FieldEditor;

internal static class EditorDialogs
{
    public static Window MessageWindow(string title, string message)
    {
        TextBlock copy = new() { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 640 };
        Button close = new() { Content = "OK", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        Window window = Create(title, copy, close);
        close.Click += (_, _) => window.Close();
        return window;
    }

    public static async Task<bool> ConfirmAsync(Window owner, EditorText text, string title, string message, string action)
    {
        Button confirm = new() { Content = action, IsDefault = true };
        Button cancel = new() { Content = text.Get("Cancel", "Отмена"), IsCancel = true };
        Window window = Create(title, new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 640 }, confirm, cancel);
        confirm.Click += (_, _) => window.Close(true);
        cancel.Click += (_, _) => window.Close(false);
        return await window.ShowDialog<bool>(owner);
    }

    public static Task<bool?> PendingSourceAsync(Window owner, EditorText text)
    {
        Button apply = new() { Content = text.Get("Apply and continue", "Применить и перейти"), IsDefault = true };
        Button discard = new() { Content = text.Get("Discard text", "Сбросить текст") };
        Button cancel = new() { Content = text.Get("Cancel", "Отмена"), IsCancel = true };
        TextBlock message = new() { Text = text.Get("Apply the edited source to this field before switching?", "Применить правки кода к текущему полю перед переходом?"), TextWrapping = TextWrapping.Wrap, MaxWidth = 480 };
        Window window = Create(text.Get("Unapplied source", "Неприменённый исходник"), message, apply, discard, cancel);
        apply.Click += (_, _) => window.Close(true);
        discard.Click += (_, _) => window.Close(false);
        cancel.Click += (_, _) => window.Close();
        return window.ShowDialog<bool?>(owner);
    }

    public static async Task<bool?> SaveChangesAsync(Window owner, EditorText text, string fields)
    {
        Button save = new() { Content = text.Get("Save all", "Сохранить всё"), IsDefault = true };
        Button discard = new() { Content = text.Get("Don't save", "Не сохранять") };
        Button cancel = new() { Content = text.Get("Cancel", "Отмена"), IsCancel = true };
        Window window = Create(text.Get("Unsaved work", "Несохранённые правки"), new TextBlock { Text = fields, TextWrapping = TextWrapping.Wrap, MaxWidth = 640 }, save, discard, cancel);
        save.Click += (_, _) => window.Close(true);
        discard.Click += (_, _) => window.Close(false);
        cancel.Click += (_, _) => window.Close();
        return await window.ShowDialog<bool?>(owner);
    }

    public static async Task<bool> FormAsync(Window owner, EditorText text, string title, Control fields, Func<bool> validate, string? action = null)
    {
        Button confirm = new() { Content = action ?? text.Get("OK", "OK"), IsDefault = true };
        Button cancel = new() { Content = text.Get("Cancel", "Отмена"), IsCancel = true };
        Window window = Create(title, fields, confirm, cancel);
        confirm.Click += (_, _) =>
        {
            if (validate())
            {
                window.Close(true);
            }
        };
        cancel.Click += (_, _) => window.Close(false);
        return await window.ShowDialog<bool>(owner);
    }

    public static async Task<string?> PickFolderAsync(Window owner, string title)
    {
        IReadOnlyList<IStorageFolder> selected = await owner.StorageProvider.OpenFolderPickerAsync(new() { Title = title });
        return selected.FirstOrDefault()?.TryGetLocalPath();
    }

    public static StackPanel FormColumn(params Control[] controls)
    {
        StackPanel result = new() { Spacing = 8, MinWidth = 390 };
        foreach (Control control in controls)
        {
            result.Children.Add(control);
        }
        return result;
    }

    private static Window Create(string title, Control content, params Button[] buttons)
    {
        StackPanel actions = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (Button button in buttons)
        {
            actions.Children.Add(button);
        }
        DockPanel panel = new() { Margin = new Thickness(18) };
        actions.Margin = new Thickness(0, 14, 0, 0);
        DockPanel.SetDock(actions, Dock.Bottom);
        panel.Children.Add(actions);
        panel.Children.Add(new ScrollViewer { Content = content, MaxHeight = 600 });
        return new Window { Title = title, Content = panel, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false };
    }
}
