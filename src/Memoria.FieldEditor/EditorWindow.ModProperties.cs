using Avalonia.Controls;
using Avalonia.Media;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private async Task EditModPropertiesAsync()
    {
        if (mod is not { } package)
        {
            return;
        }
        var properties = new EditorModDescriptions(package);
        string[] labels = ["English", "Deutsch", "Français", "Español", "Italiano", "日本語", "Русский"];
        var entries = EditorModDescriptions.Languages.Select((language, index) => (Language: language, Label: labels[index], Input: new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 75,
            Text = properties.Value(language)
        })).ToArray();
        TabControl translations = new();
        foreach (var entry in entries)
        {
            translations.Items.Add(new TabItem { Header = entry.Language.ToUpperInvariant(), Content = Labeled(entry.Label, entry.Input) });
        }
        translations.SelectedIndex = 0;
        TextBlock error = Copy("", Accent);
        byte[]? content = null;
        bool confirmed = await EditorDialogs.FormAsync(this, text, T("Mod properties", "Свойства мода"), EditorDialogs.FormColumn(Heading(package.Name), Copy(T("Description in the launcher", "Описание в лаунчере")), translations, error), () =>
        {
            try
            {
                if (string.IsNullOrWhiteSpace(entries[0].Input.Text))
                {
                    translations.SelectedIndex = 0;
                    error.Text = T("Enter an English description.", "Введите английское описание.");
                    return false;
                }
                content = properties.Prepare(entries.ToDictionary(entry => entry.Language, entry => entry.Input.Text ?? "", StringComparer.Ordinal));
                return true;
            }
            catch (InvalidDataException exception)
            {
                error.Text = exception.Message;
                return false;
            }
        });
        if (confirmed && content is not null)
        {
            await Task.Run(() => properties.Save(content), lifetime.Token);
            SetStatus(T("Launcher descriptions saved.", "Описания для лаунчера сохранены."));
        }
    }
}
