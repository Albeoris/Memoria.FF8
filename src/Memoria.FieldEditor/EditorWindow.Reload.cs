namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private async Task ReloadCleanFieldsAsync()
    {
        if (mod is not { } package || playing)
        {
            return;
        }
        EditorDocument[] clean = documents.Values.Except(UnsavedDocuments()).ToArray();
        var replacements = await Task.Run(() => EditorPackageSnapshot.ReloadChanged(package, clean), lifetime.Token);
        if (replacements.Count == 0)
        {
            SetStatus(T("No clean fields have changed on disk.", "Неизменённые поля совпадают с файлами на диске."));
            return;
        }
        string names = string.Join(", ", replacements.Select(pair => pair.Previous.Field.Name));
        if (replacements.Any(pair => pair.Previous.HasHistory(true) || pair.Previous.HasHistory(false)))
        {
            string warning = T($"Reloading {names} clears its undo history and related steps in other fields. Unsaved fields keep their changes.", $"При обновлении полей {names} будет очищена их история изменений и связанные шаги в других полях. Несохранённые правки останутся.");
            if (!await EditorDialogs.ConfirmAsync(this, text, T("Reload clean fields", "Перечитать неизменённые поля"), warning, T("Reload", "Перечитать")))
            {
                return;
            }
        }
        await StopHostAsync();
        bool reloadCode = showingCode && replacements.Any(pair => pair.Previous == document);
        foreach ((EditorDocument previous, EditorDocument next) in replacements)
        {
            ReplaceDocument(previous, next, alternateFields.Contains(previous));
        }
        ClearError();
        RefreshDocument();
        if (reloadCode)
        {
            await LoadCodeAsync();
        }
        await StartPreviewAsync();
        SetStatus(T($"Reloaded fields from disk: {names}.", $"Перечитаны поля с диска: {names}."));
    }
}
