using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Resources;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private sealed record FieldChoice(int Id, string Name)
    {
        public override string ToString() => $"{Id} · {Name}";
    }

    private sealed record NavigationChoice(string Display, EditorHandler Handler, string? SceneId = null)
    {
        public override string ToString() => Display;
    }

    private sealed record ObjectChoice(int? ObjectId, string Label)
    {
        public override string ToString() => Label;
    }

    private string? selectedScene;
    private bool browsingScenes;

    private sealed record SiteChoice(string Display, EditorSite Site)
    {
        public override string ToString() => Display;
    }

    private async Task OpenInitialAsync()
    {
        profiles = profileStore.Load();
        RefreshProfiles();
        frameTimer.Start();
        if (options.GameDirectory is { Length: > 0 } directory)
        {
            await OpenGameAsync(directory);
        }
        else
        {
            frameMessage.Text = T("Choose an installed FFVIII game folder.", "Выберите папку установленной FFVIII.");
        }
    }

    private async Task ChooseGameAsync()
    {
        string? directory = await EditorDialogs.PickFolderAsync(this, T("Choose the installed FFVIII folder", "Папка установленной FFVIII"));
        if (directory is not null && await ConfirmDiscardAsync())
        {
            await OpenGameAsync(directory);
        }
    }

    private async Task OpenGameAsync(string directory)
    {
        string path = Path.GetFullPath(directory);
        (IResourceSource selectedSource, GameAssets selectedAssets, IReadOnlyList<FieldChoice> catalog) = await Task.Run(() =>
        {
            IResourceSource resources = GameDataSourceFactory.Open(path, options.ModelSourceDirectory, options.ResourceLanguage);
            GameAssets? opened = null;
            try
            {
                if (resources.Descriptor.Edition != GameDataEdition.Classic)
                {
                    throw new NotSupportedException(T("Select a Classic FFVIII installation to author field scripts.", "Для редактирования сценариев выберите FFVIII Classic."));
                }
                opened = new(path, resources: new ResourceService(resources));
                return (resources, opened, opened.ReadFieldCatalog().Select(field => new FieldChoice(field.Id, field.Name)).ToArray());
            }
            catch
            {
                opened?.Dispose();
                resources.Dispose();
                throw;
            }
        }, lifetime.Token);
        await StopHostAsync();
        assets?.Dispose();
        source?.Dispose();
        source = selectedSource;
        assets = selectedAssets;
        gameDirectory = path;
        fieldCatalog = catalog;
        mod = null;
        ResetDocuments();
        FrameMessage(T("Choose a field by its name or number.", "Выберите поле по имени или номеру."));
        fields.PlaceholderText = T("Select a field", "Выбрать поле");
        refreshing = true;
        fields.ItemsSource = fieldCatalog;
        fields.SelectedIndex = -1;
        refreshing = false;
        SetStatus(T("Original game resources are ready.", "Ресурсы оригинальной игры загружены."));
    }

    private async Task ChooseFieldAsync()
    {
        if (fields.SelectedItem is not FieldChoice entry || assets is not { } selected || document?.Field.Id == entry.Id)
        {
            return;
        }
        if (!await ConfirmSourceBufferAsync())
        {
            refreshing = true;
            fields.SelectedItem = fieldCatalog.FirstOrDefault(field => field.Id == document?.Field.Id);
            refreshing = false;
            return;
        }
        if (!documents.TryGetValue(entry.Id, out EditorDocument? opened))
        {
            EditorMod? target = mod;
            opened = await Task.Run(() => new EditorDocument(new EditorField(selected, entry.Id), target), lifetime.Token);
            documents.Add(entry.Id, opened);
        }
        document = opened;
        questionAfter = false;
        selectedScene = null;
        browsingScenes = false;
        handler = opened.Field.Handlers.FirstOrDefault(candidate => candidate.Slot == 1 && opened.Field.Sites.Any(candidateSite => candidateSite.ScriptPointer == candidate.Pointer.Index && candidateSite.Kind == EditorSiteKind.Move)) ?? opened.Field.Handlers.FirstOrDefault();
        site = handler is null ? null : opened.Field.Sites.FirstOrDefault(candidate => candidate.ScriptPointer == handler.Pointer.Index);
        RefreshDocument();
        if (showingCode)
        {
            await LoadCodeAsync();
        }
        await StartPreviewAsync();
    }

    private void FilterFields()
    {
        string query = fieldSearch.Text?.Trim() ?? "";
        FieldChoice[] matches = fieldCatalog.Where(field => field.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || field.Id.ToString(CultureInfo.InvariantCulture).StartsWith(query, StringComparison.Ordinal)).ToArray();
        FieldChoice? current = fields.SelectedItem as FieldChoice;
        refreshing = true;
        fields.ItemsSource = matches;
        fields.SelectedItem = matches.FirstOrDefault(field => field == current);
        refreshing = false;
    }

    private async Task ChooseHandlerAsync()
    {
        if (navigation.SelectedItem is not NavigationChoice selected || document is null)
        {
            return;
        }
        handler = selected.Handler;
        selectedScene = selected.SceneId;
        questionAfter = false;
        site = document.Field.Sites.FirstOrDefault(candidate => candidate.ScriptPointer == handler.Pointer.Index && candidate.Kind == EditorSiteKind.Move) ?? document.Field.Sites.FirstOrDefault(candidate => candidate.ScriptPointer == handler.Pointer.Index);
        RefreshInspector();
        RefreshTitle();
        if (showingCode)
        {
            HighlightHandler();
        }
        await ProjectSiteAsync();
    }

    private async Task ChooseObjectAsync()
    {
        if (document is not { } selected || objectPicker.SelectedItem is not ObjectChoice chosen)
        {
            return;
        }
        browsingScenes = chosen.ObjectId is null;
        selectedScene = null;
        if (chosen.ObjectId is int id)
        {
            handler = selected.Field.Handlers.FirstOrDefault(candidate => candidate.ObjectId == id && candidate.Slot == 1) ?? selected.Field.Handlers.First(candidate => candidate.ObjectId == id);
            site = selected.Field.Sites.FirstOrDefault(candidate => candidate.ScriptPointer == handler.Pointer.Index && candidate.Kind == EditorSiteKind.Move) ?? selected.Field.Sites.FirstOrDefault(candidate => candidate.ScriptPointer == handler.Pointer.Index);
            questionAfter = false;
        }
        RefreshDocument();
        if (showingCode)
        {
            HighlightHandler();
        }
        await ProjectSiteAsync();
    }

    private async Task ChooseSiteAsync()
    {
        site = (sitePicker.SelectedItem as SiteChoice)?.Site;
        questionAfter = false;
        RefreshInspector();
        await ProjectSiteAsync();
    }

    private void RefreshDocument()
    {
        RefreshTitle();
        RefreshNavigation();
        RefreshInspector();
        RefreshChanges();
        RefreshToolbar();
    }

    private void RefreshTitle()
    {
        if (document is null)
        {
            currentTitle.Text = T("Field", "Поле");
            return;
        }
        EditorField field = document.Field;
        currentTitle.Text = handler is null ? $"{field.Name} · {field.Id}" : $"{field.Name} · {field.ObjectName(handler.ObjectId, text)}";
    }

    private void RefreshNavigation()
    {
        if (document is not { } selected)
        {
            objectPicker.ItemsSource = null;
            navigation.ItemsSource = null;
            return;
        }
        EditorField field = selected.Field;
        string query = navigationSearch.Text?.Trim() ?? "";
        bool Matches(string label) => label.Contains(query, StringComparison.CurrentCultureIgnoreCase);
        NavigationChoice[] scenes = field.Cutscenes.Where(cutscene => cutscene.Authored)
            .Select(cutscene => (cutscene, owner: field.Handlers.FirstOrDefault(candidate => candidate.Pointer.Index == cutscene.EntryScript && candidate.Script.ContainsOperation(cutscene.EntryOperation))))
            .Where(item => item.owner is not null)
            .Select(item => new NavigationChoice($"{field.ObjectName(item.owner!.ObjectId, text)} · {HandlerName(item.owner)} · {item.cutscene.Id}", item.owner, item.cutscene.Id)).ToArray();
        ObjectChoice[] actors = field.Handlers.GroupBy(item => item.ObjectId)
            .Select(group => (Group: group, Label: $"{field.ObjectName(group.Key, text)} · {group.Key}"))
            .Where(item => Matches(item.Label) || item.Group.Any(owner => Matches(HandlerName(owner))))
            .Select(item => new ObjectChoice(item.Group.Key, item.Label)).ToArray();
        string sceneLabel = T("Existing scenes", "Существующие сцены");
        ObjectChoice[] objects = scenes.Length > 0 && (Matches(sceneLabel) || scenes.Any(scene => Matches(scene.Display))) ? [new(null, sceneLabel), .. actors] : actors;
        ObjectChoice? current = objects.FirstOrDefault(item => item.ObjectId == (browsingScenes ? null : handler?.ObjectId));
        NavigationChoice[] rows = browsingScenes ? scenes.Where(scene => Matches(scene.Display) || Matches(sceneLabel)).ToArray() : field.Handlers
            .Where(item => current is { ObjectId: int actorId } && actorId == item.ObjectId && (Matches(current.Label) || Matches(HandlerName(item))))
            .Select(item => new NavigationChoice(HandlerName(item), item)).ToArray();
        refreshing = true;
        objectPicker.ItemsSource = objects;
        objectPicker.SelectedItem = current;
        navigation.ItemsSource = rows;
        navigation.SelectedItem = rows.FirstOrDefault(item => item.Handler == handler && item.SceneId == selectedScene);
        refreshing = false;
    }

    private string HandlerName(EditorHandler item)
    {
        if (item.Door || item.Area)
        {
            return item.Slot switch
            {
                0 => T("Initialize", "Инициализация"),
                1 => T("On entry", "При входе"),
                4 => T("Crossing", "Пересечение"),
                7 => T("Contact", "Контакт"),
                _ => item.Symbol?.Split("::").LastOrDefault() ?? $"{T("Handler", "Обработчик")} {item.Slot}"
            };
        }
        return item.Slot switch
        {
            0 => T("Initialize", "Инициализация"),
            1 => T("On entry", "При входе"),
            2 => T("Talk", "Разговор"),
            3 => T("Contact", "Контакт"),
            _ => item.Symbol?.Split("::").LastOrDefault() ?? $"{T("Handler", "Обработчик")} {item.Slot}"
        };
    }

    private void ResetDocuments()
    {
        documents.Clear();
        document = null;
        handler = null;
        site = null;
        pendingSource = null;
        pendingFor = null;
        RefreshDocument();
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        if (pendingSource is null && documents.Values.All(item => !item.IsDirty))
        {
            return true;
        }
        return await EditorDialogs.ConfirmAsync(this, text, T("Unsaved work", "Несохранённые правки"), T("This switch discards the unsaved draft fields and source text.", "При переключении несохранённые правки полей и текста будут потеряны."), T("Discard draft", "Сбросить черновик"));
    }

    private async Task<bool> ConfirmSourceBufferAsync()
    {
        if (pendingSource is null)
        {
            return true;
        }
        bool discard = await EditorDialogs.ConfirmAsync(this, text, T("Unapplied source", "Неприменённый исходник"), T("Apply the source to the current field or discard the text before leaving it.", "Примените исходник к текущему полю или сбросьте текст перед переходом."), T("Discard text", "Сбросить текст"));
        if (discard)
        {
            pendingSource = null;
            pendingFor = null;
        }
        return discard;
    }

    private async Task OpenModAsync()
    {
        string? directory = await EditorDialogs.PickFolderAsync(this, T("Open a package containing mod.json", "Открыть пакет с mod.json"));
        if (directory is null || !await ConfirmDiscardAsync())
        {
            return;
        }
        EditorMod target = EditorMod.Open(directory);
        mod = target;
        ResetDocuments();
        await ChooseFieldAsync();
    }

    private async Task NewModAsync()
    {
        if (mod is not null && !await ConfirmDiscardAsync())
        {
            return;
        }
        string? root = await EditorDialogs.PickFolderAsync(this, T("Choose the mods directory for the new package", "Выбрать каталог модов для нового пакета"));
        if (root is null)
        {
            return;
        }
        TextBox name = new();
        TextBox id = new();
        TextBlock error = Copy("", Accent);
        StackPanel form = EditorDialogs.FormColumn(Copy(T("Display name", "Название")), name, Copy(T("Package ID (lowercase letters, digits and hyphens)", "ID пакета (строчные буквы, цифры и дефисы)")), id, error);
        EditorMod? created = null;
        if (!await EditorDialogs.FormAsync(this, text, T("Create a field mod", "Создать мод поля"), form, () =>
        {
            try
            {
                created = EditorMod.Create(root, id.Text?.Trim() ?? "", name.Text?.Trim() ?? "");
                return true;
            }
            catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
            {
                error.Text = exception.Message;
                return false;
            }
        }) || created is null)
        {
            return;
        }
        if (mod is null)
        {
            foreach (EditorDocument item in documents.Values)
            {
                item.Attach(created);
            }
            mod = created;
        }
        else
        {
            mod = created;
            ResetDocuments();
            await ChooseFieldAsync();
        }
        RefreshToolbar();
    }

    private async Task SaveAsync()
    {
        if (document is null)
        {
            return;
        }
        if (pendingFor == document && pendingSource is not null)
        {
            throw new InvalidOperationException(T("Apply or revert the source text before saving.", "Примените или сбросьте исходник перед сохранением."));
        }
        if (mod is null)
        {
            ComboBox destination = new() { ItemsSource = new[] { T("Choose an existing package", "Выбрать существующий пакет"), T("Create a new package", "Создать новый пакет") }, SelectedIndex = 0 };
            if (!await EditorDialogs.FormAsync(this, text, T("Save field to a mod", "Сохранить поле в мод"), EditorDialogs.FormColumn(destination), () => destination.SelectedIndex >= 0))
            {
                return;
            }
            if (destination.SelectedIndex == 1)
            {
                await NewModAsync();
            }
            else if (await EditorDialogs.PickFolderAsync(this, T("Choose the target package folder", "Выбрать папку целевого пакета")) is { } folder && document is { } draft)
            {
                EditorMod target = EditorMod.Open(folder);
                EditorDocument merged = await Task.Run(() => draft.MergeInto(target), lifetime.Token);
                mod = target;
                document = merged;
                documents[merged.Field.Id] = merged;
            }
        }
        if (mod is not null && document is { } selected)
        {
            if (selected.Mod is null)
            {
                EditorMod target = mod;
                EditorDocument draft = selected;
                selected = await Task.Run(() => draft.MergeInto(target), lifetime.Token);
                document = selected;
                documents[selected.Field.Id] = selected;
            }
            bool restartPreview = stagedRoot is null && host is not null;
            if (restartPreview)
            {
                await StopHostAsync();
            }
            try
            {
                await Task.Run(selected.Save, lifetime.Token);
            }
            finally
            {
                if (restartPreview)
                {
                    await StartPreviewAsync();
                }
            }
            RefreshDocument();
            SetStatus(T("Field changes saved to the mod package.", "Правки поля сохранены в пакете мода."));
        }
    }

    private async Task CopyModAsync()
    {
        if (mod is not { } current)
        {
            SetStatus(T("Open the source mod before making an editable copy.", "Сначала откройте исходный мод."));
            return;
        }
        if (await EditorDialogs.PickFolderAsync(this, T("Choose a writable mods directory", "Выберите доступный для записи каталог модов")) is not string root)
        {
            return;
        }
        EditorMod copy = await Task.Run(() => current.CopyTo(root), lifetime.Token);
        foreach (EditorDocument item in documents.Values)
        {
            item.RedirectCopy(copy);
        }
        mod = copy;
        RefreshToolbar();
        SetStatus(T("Editable mod copy selected.", "Выбрана редактируемая копия мода."));
    }

    private async Task UndoAsync()
    {
        EnsureVisualEdit();
        document?.Undo();
        await DraftChangedAsync();
    }

    private async Task RedoAsync()
    {
        EnsureVisualEdit();
        document?.Redo();
        await DraftChangedAsync();
    }

    private void EnsureVisualEdit()
    {
        if (pendingFor == document && pendingSource is not null)
        {
            throw new InvalidOperationException(T("Apply or revert the source text before changing the visual draft.", "Примените или сбросьте исходник перед изменением сцены."));
        }
        if (playing)
        {
            throw new InvalidOperationException(T("Stop the test to author changes.", "Остановите тест, чтобы редактировать сцену."));
        }
    }

    private async Task DraftChangedAsync()
    {
        RefreshDocument();
        if (showingCode)
        {
            await LoadCodeAsync();
        }
        await ProjectSiteAsync();
    }

    private Task SetModeAsync(bool code)
    {
        showingCode = code;
        codeView.IsVisible = code;
        viewport.IsVisible = !code;
        frameMessage.IsVisible = !code && viewport.FrameSequence == 0;
        if (code)
        {
            viewport.ClearInput();
            host?.SetInput(FieldEditorInput.Unfocused);
        }
        RefreshToolbar();
        return code ? LoadCodeAsync() : Task.CompletedTask;
    }

    private async Task LoadCodeAsync()
    {
        if (document is not { } selected)
        {
            return;
        }
        bool original = sourceMode.SelectedIndex == 1;
        string? pending = !original && pendingFor == selected ? pendingSource : null;
        string code = pending ?? await Task.Run(() => selected.Source(original), lifetime.Token);
        refreshing = true;
        sourceEditor.IsReadOnly = original || playing;
        sourceEditor.Text = code;
        refreshing = false;
        if (!original && pending is null)
        {
            loadedSource = code;
            sourceBase = selected.Payload();
        }
        HighlightHandler();
    }

    private void HighlightHandler()
    {
        if (handler is null || sourceEditor.Text is not { } code || pendingSource is not null)
        {
            return;
        }
        MatchCollection declarations = Regex.Matches(code, @"(?m)^[\t ]*field\.(?:Script|RawScript)\(", RegexOptions.CultureInvariant);
        int ordinal = handler.Pointer.Index;
        int position = ordinal < declarations.Count ? declarations[ordinal].Index : -1;
        if (selectedScene is { } scene)
        {
            int scenePosition = code.IndexOf($"private static void Cutscene_{scene}(", StringComparison.Ordinal);
            position = scenePosition >= 0 ? scenePosition : position;
        }
        if (position >= 0 && questionAfter && sourceMode.SelectedIndex == 0)
        {
            int end = ordinal + 1 < declarations.Count ? declarations[ordinal + 1].Index : code.Length;
            int ask = code.IndexOf("field.Ask(", position, Math.Max(0, end - position), StringComparison.Ordinal);
            position = ask >= 0 ? ask : position;
        }
        if (position >= 0)
        {
            int line = code.LastIndexOf('\n', position) + 1;
            sourceEditor.CaretIndex = line;
            sourceEditor.SelectionStart = line;
            sourceEditor.SelectionEnd = code.IndexOf('\n', position) is int end && end >= 0 ? end : code.Length;
        }
    }

    private void SourceChanged()
    {
        if (refreshing || sourceEditor.IsReadOnly || document is null)
        {
            return;
        }
        string working = sourceEditor.Text ?? "";
        if (StringComparer.Ordinal.Equals(working, loadedSource))
        {
            pendingSource = null;
            pendingFor = null;
            RefreshToolbar();
            return;
        }
        pendingSource = working;
        pendingFor = document;
        RefreshToolbar();
    }

    private async Task ApplySourceAsync()
    {
        if (document is not { } selected || pendingFor != selected || pendingSource is not { } code)
        {
            return;
        }
        if (sourceBase is null || !sourceBase.AsSpan().SequenceEqual(selected.Payload()))
        {
            throw new InvalidOperationException(T("The draft changed since the source was opened. Reopen the working source.", "Черновик изменился после открытия кода. Откройте исходник заново."));
        }
        await Task.Run(() => selected.ReplaceCode(code), lifetime.Token);
        pendingSource = null;
        pendingFor = null;
        await DraftChangedAsync();
        SetStatus(T("Source compiled into guarded package edits.", "Исходник скомпилирован в проверяемые правки пакета."));
    }

    private async Task RestoreSourceAsync()
    {
        pendingSource = null;
        pendingFor = null;
        await LoadCodeAsync();
    }

    private void OnClosingEditor(object? sender, WindowClosingEventArgs arguments)
    {
        if (closeAllowed)
        {
            return;
        }
        arguments.Cancel = true;
        if (!closeRequested)
        {
            closeRequested = true;
            if (!operationRunning)
            {
                Dispatcher.UIThread.Post(StartRequestedClose);
            }
        }
    }

    private void StartRequestedClose()
    {
        if (closeRequested && !operationRunning && !closing)
        {
            _ = RunAsync(CloseEditorAsync);
        }
    }

    private async Task CloseEditorAsync()
    {
        try
        {
            if (!await ConfirmDiscardAsync())
            {
                return;
            }
            closing = true;
            frameTimer.Stop();
            lifetime.Cancel();
            try
            {
                await StopHostAsync();
            }
            finally
            {
                viewport.Dispose();
                assets?.Dispose();
                source?.Dispose();
                lifetime.Dispose();
                closeAllowed = true;
                Close();
            }
        }
        finally
        {
            closeRequested = false;
        }
    }
}
