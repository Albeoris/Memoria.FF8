using System.Globalization;
using System.Text.RegularExpressions;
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
        mod = null;
        ResetDocuments();
        FrameMessage(T("Choose a field by its name or number.", "Выберите поле по имени или номеру."));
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
            ShowLoading(T("Reading the field scripts…", "Читаем сценарии поля…"), 0);
            EditorMod? target = mod;
            opened = await Task.Run(() => new EditorDocument(new EditorField(selected, entry.Id), target), lifetime.Token);
            documents.Add(entry.Id, opened);
        }
        RememberSourceView();
        RememberFieldCamera();
        document = opened;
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
            questionAfter = false;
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

    private void ResetDocuments()
    {
        documents.Clear();
        ClearDecorationSelection();
        sourceViews.Clear();
        shownSource = null;
        authoredSelection = null;
        document = null;
        handler = null;
        site = null;
        pendingSource = null;
        pendingFor = null;
        RefreshDocument();
    }

    private EditorDocument[] UnsavedDocuments()
    {
        return documents.Values.Where(item => item.IsDirty || pendingSource is not null && pendingFor == item).OrderBy(item => item.Field.Id).ToArray();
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
            mod = created;
            await DraftPackageChangedAsync();
        }
        else
        {
            mod = created;
            ResetDocuments();
            await ChooseFieldAsync();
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
            else if (await EditorDialogs.PickFolderAsync(this, T("Choose the target package folder", "Выберите папку целевого пакета")) is { } folder && document is { } draft)
            {
                EditorMod target = EditorMod.Open(folder);
                EditorDocument[] merged = await Task.Run(() => documents.Values.Select(item => item.MergeInto(target)).ToArray(), lifetime.Token);
                mod = target;
                foreach (EditorDocument item in merged)
                {
                    if (alternateFields.Remove(documents[item.Field.Id]))
                    {
                        alternateFields.Add(item);
                    }
                    documents[item.Field.Id] = item;
                }
                document = documents[draft.Field.Id];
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
        EditorDocument[] fieldsToWrite = all ? UnsavedDocuments() : [selected];
        bool restartPreview = stagedRoot is null && host is not null;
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
        SetStatus(all ? T($"Saved fields: {fieldsToWrite.Length}.", $"Сохранено полей: {fieldsToWrite.Length}.") : T("Field changes saved to the mod package.", "Правки поля сохранены в пакете мода."));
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
        string code = pending ?? await Task.Run(() => selected.Source(original), lifetime.Token);
        RememberSourceView();
        var key = (selected, original);
        refreshing = true;
        sourceEditor.IsReadOnly = original || playing;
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
        if (handler is null || sourceEditor.Text is not { } code || pendingSource is not null)
        {
            return;
        }
        MatchCollection declarations = Regex.Matches(code, @"(?m)^[\t ]*field\.(?:Script|RawScript)\(", RegexOptions.CultureInvariant);
        int ordinal = handler.Pointer.Index;
        int position = ordinal < declarations.Count ? declarations[ordinal].Index : -1;
        int bodyEnd = ordinal + 1 < declarations.Count ? declarations[ordinal + 1].Index : code.IndexOf("    private static void Cutscene_", Math.Max(0, position), StringComparison.Ordinal);
        bodyEnd = bodyEnd < 0 ? code.Length : bodyEnd;
        if (selectedScene is { } scene)
        {
            int scenePosition = code.IndexOf($"private static void Cutscene_{scene}(", StringComparison.Ordinal);
            position = scenePosition >= 0 ? scenePosition : position;
        }
        else if (position >= 0)
        {
            Match role = Regex.Match(code[position..bodyEnd], @"field\.CutsceneRole\(""(?<id>[^""]+)"", \(\) => (?<method>\w+)\(", RegexOptions.CultureInvariant);
            if (role.Success && code.IndexOf($"private static void {role.Groups["method"].Value}(", bodyEnd, StringComparison.Ordinal) is int rolePosition && rolePosition >= 0)
            {
                position = rolePosition;
                int next = code.IndexOf("    private static void ", rolePosition + 1, StringComparison.Ordinal);
                bodyEnd = next < 0 ? code.Length : next;
            }
        }
        if (position >= 0 && bodyEnd > position)
        {
            if (sourceOperation is int operation && (sourceMode.SelectedIndex == 1 || document?.HasPayload != true) && FindSourceOperation(code[position..bodyEnd], ordinal, operation) is int anchor)
            {
                position += anchor;
            }
            else if (questionAfter && sourceMode.SelectedIndex == 0 && code.IndexOf("field.Ask(", position, bodyEnd - position, StringComparison.Ordinal) is int ask && ask >= 0)
            {
                position = ask;
            }
            else if (site is { } selected && FindSourceSite(code[position..bodyEnd], selected) is int relative)
            {
                position += relative;
            }
        }
        if (position >= 0)
        {
            int line = code.LastIndexOf('\n', position) + 1;
            SelectSourceRange(line, code.IndexOf('\n', position) is int end && end >= 0 ? end : code.Length);
        }
        sourceNavigationPending = false;
        sourceOperation = null;
    }

    private static int? FindSourceOperation(string body, int script, int operation)
    {
        int position = body.IndexOf($"field.Label(\"L{operation}\")", StringComparison.Ordinal);
        if (position < 0)
        {
            position = body.IndexOf($"field.Cutscene(\"Control_{script}_{operation}\"", StringComparison.Ordinal);
        }
        return position >= 0 ? position : null;
    }

    private int? FindSourceSite(string body, EditorSite selected)
    {
        string? command = selected.Kind switch
        {
            EditorSiteKind.Place => "SetPosition",
            EditorSiteKind.Move => "MoveTo|RunTo|FieldMoveTo",
            EditorSiteKind.Direction => "SetDirection",
            EditorSiteKind.Dialogue => "ShowMessage",
            EditorSiteKind.Model => "SetModel",
            EditorSiteKind.Animation => "PlayAnimation",
            EditorSiteKind.Turn => "TurnToPlayer|TurnLeft|TurnRight",
            _ => null
        };
        if (command is null || document is not { } selectedDocument)
        {
            return null;
        }
        MatchCollection lines = Regex.Matches(body, $@"\bfield\.(?:{command})\(", RegexOptions.CultureInvariant);
        EditorSite[] peers = selectedDocument.Field.Sites.Where(item => item.ScriptPointer == selected.ScriptPointer && item.Kind == selected.Kind).OrderBy(item => item.Operation).ToArray();
        int index = Array.IndexOf(peers, selected);
        return index >= 0 && lines.Count == peers.Length ? lines[index].Index : null;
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
        try
        {
            await Task.Run(() => selected.ReplaceCode(code), lifetime.Token);
        }
        catch (Exception exception) when (exception is InvalidDataException or ArgumentException or FormatException)
        {
            sourceMode.SelectedIndex = 0;
            await NavigateWorkspaceAsync(EditorWorkspaceMode.Code);
            Match lineNumber = Regex.Match(exception.Message, @"(?:\((?<line>\d+),\d+\)|\bline (?<line>\d+)\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (lineNumber.Success && int.TryParse(lineNumber.Groups["line"].Value, CultureInfo.InvariantCulture, out int line) && line > 0)
            {
                int index = 0;
                for (int current = 1; current < line && index >= 0; current++)
                {
                    int newline = code.IndexOf('\n', index);
                    index = newline < 0 ? -1 : newline + 1;
                }
                if (index >= 0)
                {
                    int end = code.IndexOf('\n', index);
                    SelectSourceRange(index, end < 0 ? code.Length : end);
                }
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
            statusTimer.Stop();
            lifetime.Cancel();
            try
            {
                await StopHostAsync();
                if (testBaselineRoot is { } baseline)
                {
                    testBaselineRoot = null;
                    await Task.Run(() => RemoveStaging(baseline));
                }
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
