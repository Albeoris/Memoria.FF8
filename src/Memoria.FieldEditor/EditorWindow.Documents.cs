using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Resources;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private sealed record FieldChoice(int Id, string Name, string? EnglishDisplayName)
    {
        public string Label => EnglishDisplayName is null ? Name : $"{Name} · {EnglishDisplayName}";

        public bool Matches(string query)
        {
            return Name.Contains(query, StringComparison.OrdinalIgnoreCase) || EnglishDisplayName?.Contains(query, StringComparison.OrdinalIgnoreCase) == true || Id.ToString(CultureInfo.InvariantCulture).StartsWith(query, StringComparison.Ordinal);
        }

        public override string ToString() => $"{Id} · {Label}";
    }

    private sealed record NavigationChoice(string Display, EditorHandler Handler, string? SceneId = null)
    {
        public override string ToString() => Display;
    }

    private sealed record ObjectChoice(int? ObjectId, string Label, string? Package = null, string? Name = null)
    {
        public override string ToString() => Label;
    }

    private string? selectedScene;
    private bool browsingScenes;
    private readonly Dictionary<(EditorDocument Document, bool Original), SourceView> sourceViews = [];
    private (EditorDocument Document, bool Original)? shownSource;

    private sealed record SourceView(int Caret, int Start, int End, Vector Scroll);

    private sealed record SiteChoice(string Display, EditorSite Site)
    {
        public override string ToString() => Display;
    }

    private async Task OpenInitialAsync()
    {
        LoadProfiles();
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
        ShowLoading(T("Reading the field catalog…", "Читаем каталог полей…"));
        string path = Path.GetFullPath(directory);
        Progress<(int Read, int Total)> progress = new(count =>
        {
            if (loadingOverlay.IsVisible && count.Total > 0)
            {
                ShowLoading(T($"Reading the field catalog… {count.Read} / {count.Total}", $"Читаем каталог полей… {count.Read} / {count.Total}"), loadingProgress.Maximum * count.Read / count.Total);
            }
        });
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
                return (resources, opened, opened.ReadEditableFieldCatalog(progress, lifetime.Token).Select(field => new FieldChoice(field.Id, field.Name, field.EnglishDisplayName)).ToArray());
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
        await ChangePackageAsync(null, keepDrafts: false);
        FrameMessage(T("Choose a field by its name or number.", "Выберите поле по имени или номеру."));
        refreshing = true;
        fields.ItemsSource = fieldCatalog;
        fields.SelectedIndex = -1;
        refreshing = false;
        SetStatus(T("Original game resources are ready.", "Ресурсы оригинальной игры загружены."));
    }

    private Task ChooseFieldAsync() => OpenSelectedFieldAsync(null);

    private Task SwitchFieldAsync(int fieldId, Guid? profileId = null)
    {
        FieldChoice next = fieldCatalog.FirstOrDefault(field => field.Id == fieldId)
            ?? throw new InvalidOperationException(T($"Field {fieldId} is unavailable in this installation.", $"В этой установке нет поля {fieldId}."));
        SetFieldSelection(next);
        return OpenSelectedFieldAsync(profileId);
    }

    private void SetFieldSelection(FieldChoice? choice)
    {
        refreshing = true;
        fields.ItemsSource = fieldCatalog;
        fields.SelectedItem = choice;
        refreshing = false;
    }

    private async Task OpenSelectedFieldAsync(Guid? profileId)
    {
        if (fields.SelectedItem is not FieldChoice entry || assets is not { } selected || document?.Field.Id == entry.Id)
        {
            return;
        }
        EditorDocument? opened = null;
        try
        {
            if (!await ConfirmSourceBufferAsync())
            {
                return;
            }
            if (!documents.TryGetValue(entry.Id, out opened))
            {
                ShowLoading(T("Reading the field scripts…", "Читаем сценарии поля…"), 0);
                EditorMod? target = mod;
                opened = await Task.Run(() => new EditorDocument(new EditorField(selected, entry.Id), target), lifetime.Token);
            }
        }
        finally
        {
            if (opened is null)
            {
                SetFieldSelection(fieldCatalog.FirstOrDefault(field => field.Id == document?.Field.Id));
            }
        }
        RememberSourceView();
        RememberFieldCamera();
        Project.Select(opened);
        if (profileId is Guid id)
        {
            RefreshProfiles(id);
        }
        if (gameDirectory is { } installation)
        {
            try
            {
                profileStore.RecentFields.Record(installation, entry.Id);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                SetStatus(T("The recent field list could not be saved.", "Не удалось сохранить список недавних полей."));
            }
        }
        ClearDecorationSelection();
        authoredSelection = null;
        waypointOperation = -1;
        preferredGroundHeight = null;
        preferredGroundTriangle = null;
        RestoreFieldCamera();
        sourceNavigationPending = true;
        sourceOperation = null;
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
        IReadOnlyList<int> recent = query.Length == 0 && gameDirectory is { } installation ? profileStore.RecentFields.Load(installation) : [];
        FieldChoice[] recentChoices = recent.Select(id => fieldCatalog.FirstOrDefault(field => field.Id == id)).OfType<FieldChoice>().ToArray();
        FieldChoice[] matches = query.Length == 0
            ? [.. recentChoices, .. fieldCatalog.Except(recentChoices)]
            : fieldCatalog.Where(field => field.Matches(query)).ToArray();
        recentFieldHeading.IsVisible = recentChoices.Length > 0;
        FieldChoice? current = fields.SelectedItem as FieldChoice;
        refreshing = true;
        fields.ItemsSource = matches;
        fields.SelectedItem = matches.FirstOrDefault(field => field == current) ?? (query.Length > 0 ? matches.FirstOrDefault() : null);
        refreshing = false;
    }

    private async Task ChooseHandlerAsync()
    {
        if (navigation.SelectedItem is not NavigationChoice selected || document is null)
        {
            return;
        }
        handler = selected.Handler;
        handlersMenu.Hide();
        authoredSelection = null;
        sourceNavigationPending = true;
        sourceOperation = null;
        selectedScene = selected.SceneId;
        questionAfter = false;
        site = document.Field.Sites.FirstOrDefault(candidate => candidate.ScriptPointer == handler.Pointer.Index && candidate.Kind == EditorSiteKind.Move) ?? document.Field.Sites.FirstOrDefault(candidate => candidate.ScriptPointer == handler.Pointer.Index);
        RefreshInspector();
        RefreshRouteInspector();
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
        if (chosen is { Package: { } package, Name: { } name })
        {
            await SelectAuthoredActorAsync(package, name);
            return;
        }
        browsingScenes = chosen.ObjectId is null;
        selectedScene = null;
        if (chosen.ObjectId is int id)
        {
            SelectActor(selected, id);
        }
        sourceNavigationPending = true;
        sourceOperation = null;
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
        sourceNavigationPending = true;
        sourceOperation = null;
        RefreshInspector();
        RefreshRouteInspector();
        await ProjectSiteAsync();
    }

    private void RefreshDocument()
    {
        RefreshTitle();
        RefreshNavigation();
        RefreshInspector();
        RefreshRouteInspector();
        if (changesMenu.IsOpen)
        {
            RefreshChanges();
        }
        RefreshDecorations();
        if (CurrentWorkspace == EditorWorkspaceMode.Cutscene)
        {
            RefreshCutsceneWorkspace();
        }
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
        string label = fieldCatalog.FirstOrDefault(entry => entry.Id == field.Id)?.Label ?? field.Name;
        currentTitle.Text = $"{label} · {field.Id}";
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
        string package = selected.Mod?.Id ?? "editor-draft";
        ObjectChoice[] added = selected.Npcs.Select(npc => new ObjectChoice(null, $"{npc.DisplayName ?? npc.Name} · {npc.Name}", package, npc.Name)).Where(item => Matches(item.Label)).ToArray();
        ObjectChoice[] objects = [.. actors, .. added];
        ObjectChoice? current = authoredSelection is { } authored ? objects.FirstOrDefault(item => item.Name == authored.Name && item.Package == authored.Package) : objects.FirstOrDefault(item => item.ObjectId == handler?.ObjectId && item.Name is null);
        NavigationChoice[] rows = browsingScenes ? scenes.Where(scene => Matches(scene.Display)).ToArray() : field.Handlers
            .Where(item => current is { ObjectId: int actorId } && actorId == item.ObjectId && (Matches(current.Label) || Matches(HandlerName(item))))
            .Select(item => new NavigationChoice(HandlerName(item), item)).Concat(scenes.Where(scene => scene.Handler.ObjectId == handler?.ObjectId && Matches(scene.Display))).ToArray();
        refreshing = true;
        objectPicker.ItemsSource = objects;
        objectPicker.SelectedItem = current ?? (query.Length > 0 ? objects.FirstOrDefault() : null);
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

    private async Task ChangePackageAsync(EditorMod? target, bool keepDrafts)
    {
        // Copies and newly attached drafts keep the editing context, never the previous test.
        bool restartPreview = keepDrafts && session is not null;
        if (session is not null)
        {
            await StopHostAsync();
        }
        testSourceView = null;
        if (keepDrafts)
        {
            Project.Attach(target ?? throw new InvalidOperationException("Choose a package for these drafts."));
        }
        else
        {
            Project.Open(target);
            ResetDocuments();
        }
        try
        {
            await testSession.ResetAsync();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The start is already invalidated. Keep the new package usable and retry cleanup on the next launch.
            ReportError(T("Could not remove the previous test copy. ", "Не удалось удалить копию предыдущего теста. ") + exception.Message);
        }
        if (restartPreview)
        {
            await StartPreviewAsync();
        }
    }

    private void ResetDocuments()
    {
        testContentLanguage = null;
        ClearError();
        RefreshProfiles();
        fieldCameras.Clear();
        lastScene.Clear();
        sceneBranches.Clear();
        selectedQuestionLines.Clear();
        selectedSceneSteps.Clear();
        pendingNpcReply = null;
        selectedScene = null;
        pendingPick = null;
        lastPick = null;
        previewNpcs = [];
        sourceMap = null;
        ClearDecorationSelection();
        sourceViews.Clear();
        shownSource = null;
        authoredSelection = null;
        handler = null;
        site = null;
        pendingSource = null;
        pendingFor = null;
        sourceBase = null;
        loadedSource = "";
        sourceEditor.Text = "";
        codeSearch.Text = "";
        searchBar.IsVisible = false;
        RefreshDocument();
    }

    private async Task OpenPackageAsync(EditorMod target)
    {
        int? field = document?.Field.Id;
        await ChangePackageAsync(target, keepDrafts: false);
        if (field.HasValue)
        {
            await SwitchFieldAsync(field.Value);
        }
    }

    private EditorDocument[] UnsavedDocuments()
    {
        return Project.Unsaved(pendingSource is null ? null : pendingFor, HasPendingNpcReply);
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        EditorDocument[] dirty = UnsavedDocuments();
        if (dirty.Length == 0)
        {
            return true;
        }
        string list = string.Join(Environment.NewLine, dirty.Select(item => $"{item.Field.Name} · {item.Field.Id}"));
        bool? save = await EditorDialogs.SaveChangesAsync(this, text, T("Save changes to these fields?", "Сохранить изменения этих полей?") + Environment.NewLine + list);
        if (save == true)
        {
            if (playing)
            {
                await StopPlayAsync();
            }
            await SaveAllAsync();
            return UnsavedDocuments().Length == 0;
        }
        return save == false;
    }

    private async Task<bool> ConfirmSourceBufferAsync()
    {
        if (pendingSource is null)
        {
            return true;
        }
        bool? apply = await EditorDialogs.PendingSourceAsync(this, text);
        if (apply == true)
        {
            await ApplySourceAsync();
        }
        else if (apply == false)
        {
            await RestoreSourceAsync();
        }
        return apply.HasValue;
    }

    private async Task OpenModAsync()
    {
        string? directory = await EditorDialogs.PickFolderAsync(this, T("Open a package containing mod.json", "Открыть пакет с mod.json"));
        if (directory is null || !await ConfirmDiscardAsync())
        {
            return;
        }
        EditorMod target = EditorMod.Open(directory);
        await OpenPackageAsync(target);
    }

    private async Task NewModAsync()
    {
        if (mod is not null && !await ConfirmDiscardAsync())
        {
            return;
        }
        string? root = options.ModsDirectory ?? await EditorDialogs.PickFolderAsync(this, T("Choose the mods directory for the new package", "Выбрать каталог модов для нового пакета"));
        if (root is null)
        {
            return;
        }
        TextBox name = new() { Name = "NewModName" };
        TextBox id = new() { Name = "NewModId" };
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
            await ChangePackageAsync(created, keepDrafts: true);
            await DraftPackageChangedAsync();
        }
        else
        {
            await OpenPackageAsync(created);
        }
        RefreshToolbar();
    }

    private Task SaveAllAsync() => SaveAsync(all: true);

    private async Task SaveAsync(bool all)
    {
        if (document is null)
        {
            return;
        }
        await ApplySourceAsync();
        if (all && UnsavedDocuments().Length == 0)
        {
            return;
        }
        if (mod is null)
        {
            ComboBox destination = new() { ItemsSource = new[] { T("Choose an existing package", "Выбрать существующий пакет"), T("Create a new package", "Создать новый пакет") }, SelectedIndex = 0 };
            if (!await EditorDialogs.FormAsync(this, text, T("Save to a mod", "Сохранить в мод"), EditorDialogs.FormColumn(destination), () => destination.SelectedIndex >= 0))
            {
                return;
            }
            if (destination.SelectedIndex == 1)
            {
                await NewModAsync();
            }
            else if (await EditorDialogs.PickFolderAsync(this, T("Choose the target package folder", "Выберите папку целевого пакета")) is { } folder && document is not null)
            {
                EditorMod target = EditorMod.Open(folder);
                EditorDocument[] merged = await Task.Run(() => documents.Values.Select(item => item.MergeInto(target)).ToArray(), lifetime.Token);
                Project.Adopt(target, merged);
                sourceViews.Clear();
                shownSource = null;
                await ChangePackageAsync(target, keepDrafts: true);
                await DraftPackageChangedAsync();
                if (showingCode)
                {
                    await LoadCodeAsync();
                }
            }
        }
        if (mod is null || document is not { } selected)
        {
            return;
        }
        EditorDocument[] fieldsToWrite = all ? UnsavedDocuments() : EditorDocument.FieldsToSave(selected, documents.Values);
        bool restartPreview = session is { IsStaged: false };
        if (restartPreview)
        {
            await StopHostAsync();
        }
        try
        {
            await Task.Run(() => EditorDocument.SaveAll(fieldsToWrite), lifetime.Token);
        }
        finally
        {
            if (restartPreview)
            {
                await StartPreviewAsync();
            }
        }
        RefreshDocument();
        SetStatus(all || fieldsToWrite.Length > 1 ? T($"Saved fields: {fieldsToWrite.Length}.", $"Сохранено полей: {fieldsToWrite.Length}.") : T("Field changes saved to the mod package.", "Правки поля сохранены в пакете мода."));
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
        await CopyModToAsync(current, root);
    }

    private Task UndoAsync() => MoveHistoryAsync(backwards: true);

    private Task RedoAsync() => MoveHistoryAsync(backwards: false);

    private async Task MoveHistoryAsync(bool backwards)
    {
        EnsureVisualEdit();
        if (document is not { } selected || !selected.HasHistory(backwards))
        {
            return;
        }
        EditorDocument[] blockers = selected.BlockingFields(backwards);
        if (blockers.Length > 0)
        {
            string explanation = backwards
                ? T("Undo newer edits on these fields before undoing the shared change.", "Сначала отмените более поздние правки на этих полях. Затем можно отменить общее изменение.")
                : T("Redo earlier edits on these fields before redoing the shared change.", "Сначала повторите предыдущие правки на этих полях. Затем можно повторить общее изменение.");
            ComboBox blocked = new() { Name = "HistoryFields", ItemsSource = blockers.Select(item => $"{item.Field.Name} · {item.Field.Id}").ToArray(), SelectedIndex = 0 };
            StackPanel form = EditorDialogs.FormColumn(Copy(explanation), blocked);
            form.MaxWidth = 440;
            if (await EditorDialogs.FormAsync(this, text, T("Shared change", "Общее изменение"), form, () => blocked.SelectedIndex >= 0, T("Open field", "Открыть поле")))
            {
                await SwitchFieldAsync(blockers[blocked.SelectedIndex].Field.Id);
            }
            return;
        }
        if (backwards)
        {
            selected.Undo();
        }
        else
        {
            selected.Redo();
        }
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
        await RefreshNpcPreviewAsync();
        await RefreshDraftPoseAsync();
        await ProjectSiteAsync();
    }

    private Task SaveCurrentAsync() => SaveAsync(all: false);

    private async Task LoadCodeAsync()
    {
        if (document is not { } selected)
        {
            return;
        }
        bool original = sourceMode.SelectedIndex == 1;
        string? pending = !original && pendingFor == selected ? pendingSource : null;
        string code;
        if (pending is null)
        {
            (sourceMap, code) = await Task.Run(() =>
            {
                EditorSourceMap map = EditorSourceMap.Read(selected, original, out string exported);
                return (map, exported);
            }, lifetime.Token);
        }
        else
        {
            code = pending;
            sourceMap = null;
        }
        RememberSourceView();
        var key = (selected, original);
        refreshing = true;
        sourceEditor.IsReadOnly = operationRunning || original || playing;
        if (!StringComparer.Ordinal.Equals(sourceEditor.Text, code))
        {
            sourceEditor.Text = code;
        }
        refreshing = false;
        shownSource = key;
        if (!original && pending is null)
        {
            loadedSource = code;
            sourceBase = selected.Payload();
        }
        if (sourceNavigationPending || !sourceViews.TryGetValue(key, out SourceView? position))
        {
            HighlightHandler();
        }
        else
        {
            RestoreSourceView(position);
        }
    }

    private void HighlightHandler()
    {
        if (document is not { } selected || sourceEditor.Text is not { } code || sourceMap is null)
        {
            return;
        }
        int? operation = sourceOperation ?? site?.Operation ?? handler?.Script.Start;
        if (questionAfter && site is { } anchor)
        {
            operation = anchor.Operation + 1;
        }
        if (selectedScene is { } scene && selected.Field.ReadScenes().FirstOrDefault(candidate => candidate.Key == scene) is { } target && sourceOperation is null)
        {
            operation = target.Start;
        }
        int? offset = operation is int op ? sourceMap.Offset(op, questionAfter || authoredCodeLine.HasValue, authoredCodeLine) : null;
        if (SelectedNpc is { } npc)
        {
            offset = sourceMap.ActorOffset(npc.Name);
        }
        if (offset is int position)
        {
            int line = code.AsSpan(0, position).LastIndexOf('\n') + 1;
            SelectSourceRange(line, code.IndexOf('\n', position) is int end && end >= 0 ? end : code.Length);
        }
        else if (operation.HasValue || SelectedNpc is not null)
        {
            SetStatus(T("This selection has no command in this source version.", "В этой версии кода нет команды для выбранного объекта."));
        }
        sourceNavigationPending = false;
        sourceOperation = null;
    }

    private void SelectSourceRange(int start, int end)
    {
        sourceEditor.CaretIndex = start;
        sourceEditor.SelectionStart = start;
        sourceEditor.SelectionEnd = end;
        int line = sourceEditor.Text.AsSpan(0, start).Count('\n');
        Dispatcher.UIThread.Post(() =>
        {
            if (sourceEditor.SelectionStart == start && sourceEditor.SelectionEnd == end && sourceEditor.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } scroll)
            {
                double top = Math.Max(0, (line - 3) * sourceEditor.LineHeight);
                scroll.Offset = new Vector(scroll.Offset.X, Math.Min(top, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
            }
        }, DispatcherPriority.Loaded);
    }

    private void RememberSourceView()
    {
        if (shownSource is { } key && sourceEditor.IsEffectivelyVisible)
        {
            sourceViews[key] = ReadSourceView();
        }
    }

    private SourceView ReadSourceView()
    {
        Vector scroll = sourceEditor.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault()?.Offset ?? default;
        return new(sourceEditor.CaretIndex, sourceEditor.SelectionStart, sourceEditor.SelectionEnd, scroll);
    }

    private void RestoreSourceView(SourceView view)
    {
        int length = sourceEditor.Text?.Length ?? 0;
        sourceEditor.CaretIndex = Math.Min(view.Caret, length);
        sourceEditor.SelectionStart = Math.Min(view.Start, length);
        sourceEditor.SelectionEnd = Math.Min(view.End, length);
        Dispatcher.UIThread.Post(() =>
        {
            if (sourceEditor.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } scroll)
            {
                scroll.Offset = view.Scroll;
            }
        }, DispatcherPriority.Loaded);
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
        bool newlyPending = pendingSource is null || pendingFor != document;
        pendingSource = working;
        pendingFor = document;
        if (newlyPending)
        {
            RefreshToolbar();
        }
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
        try
        {
            await Task.Run(() => selected.ReplaceCode(code), lifetime.Token);
        }
        catch (Exception exception) when (exception is InvalidDataException or ArgumentException or FormatException)
        {
            sourceMode.SelectedIndex = 0;
            await NavigateWorkspaceAsync(EditorWorkspaceMode.Code);
            if (SourceErrorLine(exception.Message) is int line)
            {
                SelectSourceLine(line);
            }
            sourceEditor.Focus();
            throw;
        }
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

    internal async Task DisposeSessionsAsync()
    {
        try
        {
            await StopHostAsync();
        }
        finally
        {
            await testSession.ResetAsync();
        }
    }

    private async Task CloseEditorAsync()
    {
        try
        {
            if (!await FlushNpcReplyAsync() || !await ConfirmDiscardAsync())
            {
                return;
            }
            closing = true;
            frameTimer.Stop();
            statusTimer.Stop();
            lifetime.Cancel();
            try
            {
                await DisposeSessionsAsync();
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
