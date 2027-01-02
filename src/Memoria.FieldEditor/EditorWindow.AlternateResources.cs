using Avalonia.Controls;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private IReadOnlySet<EditorDocument> alternateFields => Project.AlternateFields;
    private string? alternateResourceDirectory;

    private bool UsesAlternateFieldResource => Project.UsesAlternateResource;

    private async Task ChooseAlternateResourcesAsync()
    {
        EnsureVisualEdit();
        if (document is not { } previous || assets is not { } primary)
        {
            return;
        }
        string[] languageIds = ["", "en", "de", "fr", "es", "it", "ja"];
        ComboBox language = new() { Name = "ResourceVariantLanguage", ItemsSource = languageIds.Select(item => item.Length == 0 ? T("Primary Classic resource", "Основной ресурс Classic") : item.ToUpperInvariant()).ToArray(), SelectedIndex = 0 };
        TextBox directory = new() { Name = "ResourceVariantDirectory", Text = alternateResourceDirectory ?? "" };
        CheckBox reanchor = new() { Name = "ResourceVariantCarry", Content = T("Carry the current variant by verified anchors", "Перенести текущий вариант по проверенным привязкам"), IsChecked = true };
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Field-script resource", "Ресурс скрипта поля"), language), Labeled(T("Optional Remastered folder containing main.zzz", "Папка Remastered с main.zzz"), directory), reanchor,
            Copy(T("The editor keeps the Classic game for Play. Alternate resources have their own original script and fingerprints.", "Тест использует Classic. У каждого дополнительного ресурса свой исходный скрипт и отпечаток.")));
        if (!await EditorDialogs.FormAsync(this, text, T("Author a resource variant", "Редактировать вариант ресурса"), form, () => language.SelectedIndex == 0 || !string.IsNullOrWhiteSpace(directory.Text) && File.Exists(Path.Combine(directory.Text.Trim(), "main.zzz"))))
        {
            return;
        }
        if (previous.IsDirty)
        {
            await SaveCurrentAsync();
            if (document is not { IsDirty: false } saved)
            {
                return;
            }
            previous = saved;
        }
        string resource = languageIds[language.SelectedIndex];
        EditorField target;
        if (resource.Length == 0)
        {
            target = await Task.Run(() => new EditorField(primary, previous.Field.Id), lifetime.Token);
        }
        else
        {
            string path = Path.GetFullPath(directory.Text!.Trim());
            target = await Task.Run(() =>
            {
                using IResourceSource source = GameDataSourceFactory.Open(path, null, resource);
                using GameAssets resources = new(path, resources: new ResourceService(source));
                return new EditorField(resources, previous.Field.Id);
            }, lifetime.Token);
            alternateResourceDirectory = path;
        }
        EditorDocument next = new(target, previous.Mod);
        if (reanchor.IsChecked == true && previous.ActiveEdits.Count > 0 && !next.HasCurrentVariant)
        {
            try
            {
                IReadOnlyList<FieldScriptEdit> transferred = next.PrepareVariant(previous);
                string placements = string.Join(Environment.NewLine, previous.ActiveEdits.Zip(transferred).Select(pair => $"{pair.First.Title ?? $"{pair.First.ScriptPointer}:{pair.First.Operation}"} → {pair.Second.ScriptPointer}:{pair.Second.Operation}"));
                if (await EditorDialogs.ConfirmAsync(this, text, T("Verified locations in the target resource", "Проверенные привязки нового ресурса"), placements, T("Create variant", "Создать вариант")))
                {
                    next.SetVariant(transferred);
                }
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException or NotSupportedException)
            {
                await EditorDialogs.MessageWindow(T("Select the new anchor explicitly", "Выберите новую привязку вручную"), exception.Message).ShowDialog(this);
            }
        }
        await testSession.ResetAsync();
        await StopHostAsync();
        ReplaceDocument(previous, next, resource.Length != 0);
        await NavigateWorkspaceAsync(EditorWorkspaceMode.Cutscene, handler);
        await StartPreviewAsync();
    }

    private void ReplaceDocument(EditorDocument previous, EditorDocument next, bool alternate)
    {
        Project.Replace(previous, next, alternate);
        EditorField target = next.Field;
        sourceViews.Remove((previous, false));
        sourceViews.Remove((previous, true));
        lastScene.Remove(target.Id);
        foreach (var key in sceneBranches.Keys.Where(item => item.Field == target.Id).ToArray())
        {
            sceneBranches.Remove(key);
        }
        foreach (var key in selectedSceneSteps.Keys.Where(item => item.Field == target.Id).ToArray())
        {
            selectedSceneSteps.Remove(key);
        }
        foreach (var key in selectedQuestionLines.Keys.Where(item => item.Field == target.Id).ToArray())
        {
            selectedQuestionLines.Remove(key);
        }
        if (next != document)
        {
            return;
        }
        ClearError();
        ClearDecorationSelection();
        shownSource = null;
        sourceMap = null;
        sourceNavigationPending = true;
        sourceOperation = null;
        selectedScene = null;
        waypointOperation = -1;
        questionAfter = false;
        EditorHandler? previousHandler = handler;
        handler = (previousHandler is null ? null : target.Handlers.FirstOrDefault(candidate => candidate.ObjectName == previousHandler.ObjectName && candidate.Slot == previousHandler.Slot)) ?? target.Handlers.FirstOrDefault();
        site = null;
        authoredSelection = null;
    }
}
