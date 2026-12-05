using System.ComponentModel;
using System.Text.Json;
using Avalonia.Controls;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private sealed record SaveBankChoice(string Label, SaveChoice[] Saves)
    {
        public override string ToString() => Label;
    }

    private sealed record SaveChoice(FieldEditorSaveEntry Entry, string Label)
    {
        public override string ToString() => Label;
    }

    internal async Task<FieldEditorSaveEntry?> PickStartingSaveAsync(Window owner, string? selectedPath, Func<CancellationToken, Task<FieldEditorSaveBank[]>> readCatalog)
    {
        ComboBox banks = new() { MinWidth = 390, MaxWidth = 620, IsEnabled = false };
        ListBox entries = new() { MinHeight = 120, MaxHeight = 360, MaxWidth = 620 };
        TextBlock note = Copy(T("Loading save banks…", "Загружаются банки сохранений…"));
        note.MaxWidth = 620;
        ProgressBar progress = new() { IsIndeterminate = true };
        using CancellationTokenSource loading = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        banks.SelectionChanged += (_, _) =>
        {
            SaveChoice[] available = (banks.SelectedItem as SaveBankChoice)?.Saves ?? [];
            entries.ItemsSource = available;
            entries.SelectedItem = available.FirstOrDefault(save => IsSelectedPath(save.Entry.Path));
            note.Text = available.Length == 0 ? T("There are no starting saves in this bank.", "В этом банке нет начальных сохранений.") : "";
            note.IsVisible = available.Length == 0;
        };

        Task read = ReadBanksAsync();
        try
        {
            if (await EditorDialogs.FormAsync(owner, text, T("Save bank", "Банк сохранений"), EditorDialogs.FormColumn(banks, entries, note, progress), () => entries.SelectedItem is SaveChoice))
            {
                return ((SaveChoice)entries.SelectedItem!).Entry;
            }
            return null;
        }
        finally
        {
            loading.Cancel();
            await read;
        }

        async Task ReadBanksAsync()
        {
            try
            {
                FieldEditorSaveBank[] catalog = await readCatalog(loading.Token);
                bool showProfiles = catalog.Count(bank => bank.Number == 1) > 1;
                SaveBankChoice[] available = catalog.Select(bank =>
                {
                    string label = bank.Number switch
                    {
                        1 => T("Original FFVIII I", "Оригинал FFVIII I"),
                        2 => T("Original FFVIII II", "Оригинал FFVIII II"),
                        _ => "Memoria"
                    };
                    if (showProfiles && bank.OriginalDirectory is { } folder)
                    {
                        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                        label += " · " + (string.IsNullOrEmpty(documents) ? folder : Path.GetRelativePath(documents, folder));
                    }
                    return new SaveBankChoice(label, bank.Entries.Select(entry => new SaveChoice(entry, DescribeSave(entry))).ToArray());
                }).ToArray();
                banks.ItemsSource = available;
                banks.SelectedItem = available.FirstOrDefault(bank => bank.Saves.Any(save => IsSelectedPath(save.Entry.Path))) ?? available.FirstOrDefault(bank => bank.Saves.Length > 0) ?? available.FirstOrDefault();
                banks.IsEnabled = available.Length > 0;
            }
            catch (OperationCanceledException) when (loading.IsCancellationRequested)
            {
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or Win32Exception or TimeoutException or JsonException)
            {
                note.Text = exception.Message;
                note.IsVisible = true;
            }
            finally
            {
                progress.IsVisible = false;
            }
        }

        bool IsSelectedPath(string path) => path.Equals(selectedPath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private Task<FieldEditorSaveBank[]> ReadStartingSaveBanksAsync(CancellationToken token)
    {
        if (ResolveEngine() is not { } executable || gameDirectory is not { } installation)
        {
            throw new InvalidOperationException(T("Open the editor from the Memoria launcher with an FFVIII installation to read its save banks.", "Откройте редактор через лаунчер Memoria с выбранной установкой FFVIII, чтобы прочитать её банки сохранений."));
        }
        return FieldEditorSaveBanks.ReadAsync(executable, installation, options.GraphicsBackend, token);
    }

    private string DescribeSave(FieldEditorSaveEntry save)
    {
        string slot = save.Kind switch
        {
            FieldEditorSaveKind.Quick => T("Quick save", "Быстрое сохранение"),
            FieldEditorSaveKind.LocationAutosave => T("Location autosave", "Автосохранение при смене места"),
            FieldEditorSaveKind.IntervalAutosave => T("Interval autosave", "Периодическое автосохранение"),
            _ => $"{T("Slot", "Слот")} {save.Number:00}"
        };
        string field = save.FieldId is { } id
            ? fieldCatalog.FirstOrDefault(field => field.Id == id)?.Label ?? (string.IsNullOrEmpty(save.FieldName) ? $"{T("Field", "Поле")} {id}" : save.FieldName)
            : T("World map", "Карта мира");
        List<string> facts = [slot, field];
        if (save.SavedAt is { } savedAt)
        {
            facts.Add(savedAt.ToString("g"));
        }
        if (save.PlayTime is { } playTime)
        {
            facts.Add($"{(long)playTime.TotalHours:00}:{playTime.Minutes:00}:{playTime.Seconds:00}");
        }
        return string.Join(" · ", facts);
    }

    internal static bool RequiresFreshEntry(FieldEditorSaveEntry entry, int? targetField) => entry.FieldId is null || targetField is not null && entry.FieldId != targetField;
}
