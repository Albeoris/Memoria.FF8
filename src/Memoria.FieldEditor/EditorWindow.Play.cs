using Avalonia;
using Avalonia.Controls;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private const string StagingPrefix = "memoria-field-editor-draft-";
    private readonly Dictionary<int, EditorViewportCamera> fieldCameras = [];
    private TestStart? lastStart;
    private string? testBaselineRoot;
    private TestInputs? approvedInputs;
    private bool testStartedFullScreen;
    private SourceView? testSourceView;
    private bool projectionDirty;
    private Task? projecting;
    private bool showWalkmesh;
    private string? testContentLanguage;
    private float? preferredGroundHeight;
    private int? preferredGroundTriangle;
    private EditorSite? rotationSite;
    private int? rotationValue;
    private (string Package, string Name)? authoredSelection;
    private IReadOnlyList<FieldScriptActor> previewNpcs = [];
    private HashSet<int>? connectedMoveTriangles;

    private sealed record TestStart(int FieldId, EditorTestProfile? Profile, string? SnapshotPath, string? ContentLanguage);
    private sealed record TestInputs(int FieldId, EditorTestProfile? Profile, IReadOnlySet<EditorDependency> Needs);

    private Task PlayAsync() => LaunchTestAsync(repeat: false);

    private Task RepeatPlayAsync() => LaunchTestAsync(repeat: true);

    private async Task LaunchTestAsync(bool repeat)
    {
        if (document is null || gameDirectory is null)
        {
            return;
        }
        if (playing && !repeat)
        {
            return;
        }
        viewport.CancelGesture();
        SourceView? editingSource = !playing && showingCode ? ReadSourceView() : null;
        RememberSourceView();
        await ApplySourceAsync();
        if (UsesAlternateFieldResource)
        {
            SetStatus(T("Select the primary Classic script resource to test the field in this installation.", "Для теста в этой установке выберите основной ресурс скрипта Classic."));
            return;
        }
        EditorDocument selected = document;
        TestStart? previous = repeat && lastStart?.FieldId == selected.Field.Id ? lastStart : null;
        EditorTestProfile? profile = previous is null ? ActiveProfile : previous.Profile;
        IReadOnlyList<EditorDependency> dependencies = await Task.Run(() => selected.Field.ExecutionDependencies(selected.HasPayload ? selected.Compile() : null, selected.ActiveEdits.Select(edit => edit.ScriptPointer).ToHashSet()), lifetime.Token);
        while (true)
        {
            IReadOnlyList<EditorDependency> missing = EditorTestProfile.Unspecified(dependencies, profile);
            bool approved = approvedInputs is { } approval && approval.FieldId == selected.Field.Id && approval.Profile == profile && approval.Needs.IsSupersetOf(missing);
            if (approved || !missing.Any(dependency => dependency.Source is "memory" or "party"))
            {
                break;
            }
            ComboBox action = new() { ItemsSource = new[] { T("Edit test profile", "Изменить тестовый профиль"), T("Play using game values for the rest", "Играть с исходными значениями игры") }, SelectedIndex = 0 };
            IReadOnlyList<EditorDependency> unconditional = missing.Where(dependency => !dependency.Conditional).ToArray();
            IReadOnlyList<EditorDependency> conditional = missing.Where(dependency => dependency.Conditional).ToArray();
            StackPanel form = EditorDialogs.FormColumn();
            if (unconditional.Count > 0)
            {
                form.Children.Add(Copy(T("Inputs missing in this profile", "В профиле не заданы"), Accent));
                form.Children.Add(Copy(DependencyLabel(unconditional)));
            }
            if (conditional.Count > 0)
            {
                form.Children.Add(Copy(T("Conditional or dynamically selected inputs", "Условные и вычисляемые входы"), Accent));
                form.Children.Add(Copy(DependencyLabel(conditional)));
            }
            form.Children.Add(action);
            if (!await EditorDialogs.FormAsync(this, text, T("Confirm test inputs", "Подтвердите входные данные"), form, () => action.SelectedIndex >= 0))
            {
                return;
            }
            if (action.SelectedIndex == 0)
            {
                if (await EditProfileAsync(profile, dependencies: missing) is { } edited)
                {
                    RefreshProfiles(edited.Id);
                    profile = edited;
                    previous = null;
                    continue;
                }
                return;
            }
            approvedInputs = new(selected.Field.Id, profile, missing.ToHashSet());
            break;
        }
        TestStart launch = previous ?? await CaptureTestStartAsync(selected.Field.Id, profile, testContentLanguage);
        if (!playing)
        {
            testStartedFullScreen = maximizedView;
            testSourceView = editingSource;
        }
        try
        {
            await StartHostAsync(testPlay: true, launch);
        }
        catch (InvalidDataException exception) when (launch.Profile?.SnapshotPath is not null && launch.Profile.FreshEntry == false)
        {
            await ReportExactStartAsync(launch, exception);
            return;
        }
        lastStart = launch;
        viewport.Focus();
    }

    private async Task<TestStart> CaptureTestStartAsync(int field, EditorTestProfile? profile, string? contentLanguage)
    {
        if (testBaselineRoot is { } previous)
        {
            testBaselineRoot = null;
            lastStart = null;
            await Task.Run(() => RemoveStaging(previous), lifetime.Token);
        }
        if (profile?.SnapshotPath is not { } snapshot)
        {
            return new(field, profile, null, contentLanguage);
        }
        string folder = Directory.CreateTempSubdirectory(StagingPrefix).FullName;
        string copy = Path.Combine(folder, Path.GetFileName(snapshot));
        testBaselineRoot = folder;
        await Task.Run(() => File.Copy(snapshot, copy), lifetime.Token);
        return new(field, profile, copy, contentLanguage);
    }

    private async Task ReportExactStartAsync(TestStart launch, InvalidDataException failure)
    {
        string message = failure.Message + Environment.NewLine + T("You can keep this save and enter the field afresh with its progress.", "Можно сохранить этот снимок и войти в поле заново с его прогрессом.");
        if (await EditorDialogs.ConfirmAsync(this, text, T("Exact continuation", "Точное продолжение"), message, T("Enter field afresh…", "Войти в поле заново…")) && await EditProfileAsync(launch.Profile! with { FreshEntry = true }, clone: true) is { } profile)
        {
            RefreshProfiles(profile.Id);
            await ProfileChangedAsync();
        }
        else
        {
            ReportError(failure.Message);
        }
    }

    private async Task StopPlayAsync()
    {
        if (!playing)
        {
            return;
        }
        viewport.ClearInput();
        host?.SetInput(FieldEditorInput.Unfocused);
        await StartPreviewAsync();
        if (maximizedView != testStartedFullScreen)
        {
            await ToggleFullScreen();
        }
        if (showingCode)
        {
            await LoadCodeAsync();
            sourceEditor.Focus();
            if (testSourceView is { } original)
            {
                RestoreSourceView(original);
                RememberSourceView();
            }
        }
        else if (CurrentWorkspace == EditorWorkspaceMode.Field)
        {
            viewport.Focus();
        }
        testSourceView = null;
    }

    private async Task StartPreviewAsync()
    {
        if (UsesAlternateFieldResource)
        {
            await StopHostAsync();
            FrameMessage(T("This alternate script is for source authoring. Preview uses the primary Classic resource.", "Дополнительный ресурс доступен для правки сценария. Для предпросмотра выберите основной ресурс Classic."));
            return;
        }
        await StartHostAsync(testPlay: false);
    }

    private async Task StartHostAsync(bool testPlay, TestStart? launch = null)
    {
        ShowLoading(T("Closing the previous viewport…", "Закрываем предыдущий игровой кадр…"), 1);
        await StopHostAsync();
        if (document is not { } selected || gameDirectory is null)
        {
            return;
        }
        string? executable = ResolveEngine();
        if (executable is null)
        {
            FrameMessage(T("Open the editor from the Memoria launcher to connect the game viewport.", "Откройте редактор из лаунчера Memoria, чтобы подключить игровой кадр."));
            return;
        }
        frameMessage.Text = "";
        EditorTestProfile? profile = launch is not null ? launch.Profile : ActiveProfile;
        bool reportHostProgress = true;
        try
        {
            ShowLoading(T("Preparing resources for the isolated session…", "Готовим ресурсы для отдельной сессии…"), 2);
            string? modsDirectory = options.ModsDirectory;
            bool staged = (testPlay || previewMode.SelectedIndex == 0) && (mod is not null || documents.Values.Any(item => item.IsDirty || item.HasPayload));
            if (staged)
            {
                stagedRoot = await Task.Run(StageDraft, lifetime.Token);
                modsDirectory = DraftModsDirectory(stagedRoot);
            }
            else if (!testPlay && previewMode.SelectedIndex == 1)
            {
                stagedRoot = Directory.CreateTempSubdirectory(StagingPrefix).FullName;
                modsDirectory = Directory.CreateDirectory(DraftModsDirectory(stagedRoot)).FullName;
            }
            FieldEditorSaveMode mode = profile?.FreshEntry == true ? FieldEditorSaveMode.FreshFieldEntry : FieldEditorSaveMode.ExactContinuation;
            FieldEditorPlayStart start = new(executable, gameDirectory, selected.Field.Id, launch?.SnapshotPath ?? profile?.SnapshotPath, selected.Field.Language, options.ModelSourceDirectory, options.GraphicsBackend, options.MediaToolsDirectory, modsDirectory, TestState: profile?.State, SaveMode: mode, ContentLanguage: launch?.ContentLanguage)
            {
                IsAuthoringPreview = !testPlay
            };
            Progress<FieldEditorLoadStage> progress = new(stage =>
            {
                if (reportHostProgress)
                {
                    ShowHostLoadStage(stage);
                }
            });
            host = await Task.Run(() => FieldEditorPlayHost.StartAsync(start, progress, lifetime.Token), lifetime.Token);
            playing = testPlay;
            viewport.Playing = testPlay;
            lastViewport = default;
            RefreshWorkspaceVisibility();
            if (!testPlay)
            {
                await InspectAndPauseAsync();
                previewNpcs = selected.Npcs;
            }
            else
            {
                playPoll = DateTime.UtcNow;
                SetStatus(T("Playing the staged mod. The test uses an isolated game session.", "Мод запущен в отдельной тестовой сессии."));
            }
        }
        catch
        {
            await StopHostAsync();
            FrameMessage(T("The game viewport could not be started.", "Игровой кадр не открылся."));
            throw;
        }
        finally
        {
            reportHostProgress = false;
            loadingOverlay.IsVisible = false;
            RefreshInspector();
            RefreshWorkspaceVisibility();
            RefreshToolbar();
        }
    }

    private DateTime playPoll;
    private bool pollingStatus;

    private async Task InspectAndPauseAsync()
    {
        if (host is not { } current)
        {
            return;
        }
        for (int attempt = 0; attempt < 75; attempt++)
        {
            FieldEditorPlayStatus result = await current.GetStatusAsync(lifetime.Token);
            if (result.Error is { Length: > 0 } error)
            {
                throw new InvalidDataException(error);
            }
            // Some authored fields remain dark. Give the entry presentation time to finish before freezing a structurally ready field.
            if (result.ReadyForInitialPreview || attempt == 74 && result.CanInspect)
            {
                ShowLoading(T("Preparing field inspection…", "Готовим поле к редактированию…"), 11);
                current.SetPaused(true);
                inspected = await current.InspectAsync(lifetime.Token);
                RefreshDecorations();
                if (inspected is { } ready && ready.FieldId != document?.Field.Id)
                {
                    throw new InvalidOperationException(T("The profile resumes a different field. Edit the profile to enter the selected field from the save.", "Профиль продолжает другое поле. Настройте вход в выбранное поле из сохранения."));
                }
                sourceLayoutOverlay.IsVisible = result.SourceLayoutReason is not null;
                ToolTip.SetTip(sourceLayoutOverlay, result.SourceLayoutReason);
                await ProjectSiteAsync();
                await ProjectWalkmeshAsync();
                return;
            }
            await Task.Delay(80, lifetime.Token);
        }
        throw new TimeoutException(T("The game did not reach a field that can be inspected.", "Игра не дошла до поля, готового к просмотру."));
    }

    private string? ResolveEngine()
    {
        if (options.EnginePath is { Length: > 0 } requested)
        {
            return Path.GetFullPath(requested);
        }
        string executable = OperatingSystem.IsWindows() ? "Memoria.FF8.exe" : "Memoria.FF8";
        string adjacent = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", executable));
        return File.Exists(adjacent) ? adjacent : null;
    }

    private string StageDraft()
    {
        EditorDocument[] stagedDocuments = documents.Values.Select(item => mod is { } target && item.Mod is null ? item.MergeInto(target) : item).ToArray();
        foreach (EditorDocument item in stagedDocuments.Where(item => item.HasPayload))
        {
            _ = item.Compile();
        }
        string root = Directory.CreateTempSubdirectory(StagingPrefix).FullName;
        try
        {
            string id = mod?.Id ?? "editor-draft";
            string package = Path.Combine(DraftModsDirectory(root), "Memoria", id);
            Directory.CreateDirectory(package);
            if (mod is { } original)
            {
                EditorFile.CopyTree(original.Directory, package);
            }
            else
            {
                File.WriteAllBytes(Path.Combine(package, NativeModDescriptor.FileName), EditorMod.Descriptor(id, "Field editor draft"));
            }
            // Only the isolated copy's enablement is changed.
            string settings = Path.Combine(package, "mod.ini");
            string[] retained = File.Exists(settings) ? File.ReadAllLines(settings).Where(line => !line.Contains('=') || !line[..line.IndexOf('=')].Trim().Equals("enabled", StringComparison.OrdinalIgnoreCase)).ToArray() : [];
            File.WriteAllLines(settings, ["enabled = 1", .. retained]);
            var staged = new EditorMod(package, id, mod?.Name ?? "Field editor draft");
            foreach (EditorDocument item in stagedDocuments)
            {
                string path = staged.DocumentPath(item.Field.Name);
                if (item.HasPayload)
                {
                    EditorFile.Write(path, item.Payload(), overwrite: true);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }
                item.Presentation.WriteToStage(package);
            }
            return root;
        }
        catch
        {
            RemoveStaging(root);
            throw;
        }
    }

    private static string DraftModsDirectory(string root) => Path.Combine(root, "Mods");

    private static void RemoveStaging(string path)
    {
        string resolved = Path.GetFullPath(path);
        string temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(Path.GetDirectoryName(resolved), temp, comparison) && Path.GetFileName(resolved).StartsWith(StagingPrefix, StringComparison.Ordinal) && Directory.Exists(resolved))
        {
            EditorFile.RequireRegularDirectory(resolved);
            Directory.Delete(resolved, recursive: true);
        }
    }

    private async Task StopHostAsync()
    {
        FieldEditorPlayHost? previous = host;
        host = null;
        playing = false;
        viewport.Playing = false;
        inspected = null;
        sourceLayoutOverlay.IsVisible = false;
        ToolTip.SetTip(sourceLayoutOverlay, null);
        ResetMove();
        try
        {
            if (previous is not null)
            {
                await previous.DisposeAsync();
            }
        }
        finally
        {
            viewport.Clear();
            if (stagedRoot is { } staged)
            {
                stagedRoot = null;
                await Task.Run(() => RemoveStaging(staged));
            }
        }
    }

    private void StepViewport()
    {
        if (host is not { } current || !viewport.IsVisible)
        {
            return;
        }
        try
        {
            double scaling = TopLevel.GetTopLevel(viewport)?.RenderScaling ?? 1;
            (int width, int height) = (Math.Max(1, (int)Math.Round(viewport.Bounds.Width * scaling)), Math.Max(1, (int)Math.Round(viewport.Bounds.Height * scaling)));
            if (lastViewport != (width, height))
            {
                lastViewport = (width, height);
                current.SetViewport(width, height);
                projectionDirty = true;
            }
            if (playing)
            {
                current.SetInput(viewport.ReadInput());
                if (!pollingStatus && DateTime.UtcNow - playPoll >= TimeSpan.FromSeconds(1))
                {
                    _ = PollPlayAsync(current);
                }
            }
            if (current.ReadFrame(viewport.FrameSequence) is { } frame)
            {
                viewport.Show(frame);
                frameMessage.IsVisible = false;
                if (!playing && projectionDirty && frame.Width == lastViewport.Width && frame.Height == lastViewport.Height && (projecting is null || projecting.IsCompleted))
                {
                    projectionDirty = false;
                    projecting = UpdateProjectionAsync();
                }
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            ReportError(exception.Message);
        }
    }

    private async Task PollPlayAsync(FieldEditorPlayHost current)
    {
        pollingStatus = true;
        playPoll = DateTime.UtcNow;
        try
        {
            FieldEditorPlayStatus game = await current.GetStatusAsync(lifetime.Token);
            if (current == host && playing && game.Error is { Length: > 0 } error)
            {
                ReportError(error);
            }
        }
        catch (OperationCanceledException) when (closing)
        {
        }
        catch (Exception exception)
        {
            if (current == host)
            {
                ReportError(exception.Message);
            }
        }
        finally
        {
            pollingStatus = false;
        }
    }

    private void FrameMessage(string value)
    {
        frameMessage.Text = value;
        frameMessage.IsVisible = playing || CurrentWorkspace == EditorWorkspaceMode.Field;
    }

    private void ShowLoading(string message, double? stage = null)
    {
        loadingMessage.Text = message;
        loadingProgress.IsIndeterminate = stage is null;
        loadingProgress.Value = stage ?? 0;
        loadingOverlay.IsVisible = true;
    }

    private void ShowHostLoadStage(FieldEditorLoadStage stage)
    {
        (int step, string message) = stage switch
        {
            FieldEditorLoadStage.StartingHost => (3, T("Starting the game host…", "Запускаем игровой процесс…")),
            FieldEditorLoadStage.PreparingSession => (4, T("Preparing the starting game state…", "Готовим начальное состояние игры…")),
            FieldEditorLoadStage.OpeningResources => (5, T("Opening game resources and mods…", "Открываем ресурсы игры и моды…")),
            FieldEditorLoadStage.PreparingGraphics => (6, T("Preparing graphics and audio…", "Настраиваем графику и звук…")),
            FieldEditorLoadStage.LoadingField => (7, T("Loading the field geometry, textures and models…", "Загружаем геометрию, текстуры и модели поля…")),
            FieldEditorLoadStage.InitializingField => (8, T("Initializing the field scripts…", "Запускаем сценарии поля…")),
            FieldEditorLoadStage.RenderingFrame => (9, T("Rendering the field preview…", "Рисуем предпросмотр поля…")),
            FieldEditorLoadStage.OpeningLayout => (10, T("Preparing the field layout…", "Готовим компоновку поля…")),
            _ => throw new ArgumentOutOfRangeException(nameof(stage))
        };
        if (step > loadingProgress.Value)
        {
            ShowLoading(message, step);
        }
    }

    private async Task PickActorAsync(int x, int y)
    {
        if (host is not { } current || document is not { } selected || playing || inspected?.FieldId != selected.Field.Id)
        {
            return;
        }
        FieldEditorPick? pick = await current.PickAsync(x, y, lifetime.Token);
        await SelectHitAsync(selected, pick);
    }

    private async Task SelectHitAsync(EditorDocument selected, FieldEditorPick? pick)
    {
        if (pick?.ActorId is not int id)
        {
            return;
        }
        if (pick.Actors.Length > 1)
        {
            int previous = Array.IndexOf(pick.Actors, CurrentActorId ?? -1);
            id = pick.Actors[(previous + 1) % pick.Actors.Length];
        }
        await SelectPickedActorAsync(selected, id);
    }

    private async Task SelectPickedActorAsync(EditorDocument selected, int id)
    {
        SelectActor(selected, id);
        RefreshDocument();
        await ProjectSiteAsync();
    }

    private int? CurrentActorId => authoredSelection is { } selected ? inspected?.Actors.FirstOrDefault(actor => actor.Package == selected.Package && actor.Name == selected.Name)?.ObjectId : handler?.ObjectId;

    private FieldScriptActor? SelectedNpc => document is { } selected && authoredSelection is { } identity && identity.Package == (selected.Mod?.Id ?? "editor-draft") ? selected.Npcs.FirstOrDefault(item => item.Name == identity.Name) : null;

    private void SelectActor(EditorDocument selected, int id)
    {
        questionAfter = false;
        sourceNavigationPending = true;
        sourceOperation = null;
        selectedScene = null;
        browsingScenes = false;
        ClearDecorationSelection();
        if (inspected?.Actors.FirstOrDefault(actor => actor.ObjectId == id) is { Package: { } package, Name: { } name })
        {
            authoredSelection = (package, name);
            handler = null;
            site = null;
            return;
        }
        authoredSelection = null;
        FieldEditorActor? live = inspected?.Actors.FirstOrDefault(actor => actor.ObjectId == id && actor.Active);
        EditorSite? placement = live is null ? null : selected.Field.Sites.FirstOrDefault(candidate => candidate.ObjectId == id && candidate.Kind == EditorSiteKind.Place && selected.Parameter(candidate) == live.Triangle && Math.Abs(selected.Value(candidate, 0) - live.Position.X) < 3 && Math.Abs(selected.Value(candidate, 1) - live.Position.Y) < 3 && Math.Abs(selected.Value(candidate, 2) - live.Position.Z) < 3);
        handler = placement is null
            ? selected.Field.Handlers.FirstOrDefault(candidate => candidate.ObjectId == id && candidate.Slot == 1) ?? selected.Field.Handlers.FirstOrDefault(candidate => candidate.ObjectId == id)
            : selected.Field.Handlers.First(candidate => candidate.Pointer.Index == placement.ScriptPointer);
        site = placement ?? selected.Field.Sites.FirstOrDefault(candidate => candidate.ScriptPointer == handler?.Pointer.Index && candidate.Kind is EditorSiteKind.Move or EditorSiteKind.Place) ?? selected.Field.Sites.FirstOrDefault(candidate => candidate.ScriptPointer == handler?.Pointer.Index);
    }

    private async Task SelectAuthoredActorAsync(string package, string name)
    {
        ClearDecorationSelection();
        inspectorVisible = true;
        navigationSearch.Text = "";
        browsingScenes = false;
        selectedScene = null;
        questionAfter = false;
        sourceNavigationPending = true;
        sourceOperation = null;
        authoredSelection = (package, name);
        handler = null;
        site = null;
        await NavigateWorkspaceAsync(EditorWorkspaceMode.Field);
    }

    internal MenuItem ActorMenuItem(EditorDocument selected, int id)
    {
        MenuItem actor = new() { Header = inspected?.Actors.FirstOrDefault(item => item.ObjectId == id)?.DisplayName ?? selected.Field.ObjectName(id, text) };
        actor.Click += (_, _) => WhenReady(() => SelectPickedActorAsync(selected, id));
        return actor;
    }

    private async Task ShowFieldContextAsync(int x, int y, Point location)
    {
        if (host is not { } current || document is not { } selected || playing || inspected?.FieldId != selected.Field.Id)
        {
            return;
        }
        FieldEditorPick? pick = await current.PickAsync(x, y, lifetime.Token);
        if (pick is null)
        {
            return;
        }
        ContextMenu menu = new();
        foreach (int id in pick.Actors)
        {
            menu.Items.Add(ActorMenuItem(selected, id));
        }
        FieldEditorGroundHit[] levels = pick.Ground.Where(hit => inspected.Triangles.FirstOrDefault(triangle => triangle.Id == hit.Triangle) is { Locked: false }).DistinctBy(hit => Math.Round(hit.Position.Z)).ToArray();
        if (levels.Length > 1)
        {
            MenuItem floor = new() { Header = T("Editing floor", "Поверхность для правки") };
            foreach (FieldEditorGroundHit level in levels)
            {
                MenuItem choice = new() { Header = $"Z {Math.Round(level.Position.Z)} · {T("triangle", "треугольник")} {level.Triangle}" };
                choice.Click += (_, _) => WhenReady(() =>
                {
                    preferredGroundHeight = level.Position.Z;
                    preferredGroundTriangle = level.Triangle;
                    SetStatus(T("Walkmesh level selected.", "Выбрана поверхность навигации."));
                    return Task.CompletedTask;
                });
                floor.Items.Add(choice);
            }
            menu.Items.Add(floor);
        }
        pick = SelectEditableGround(pick, connected: false);
        if (pick is null)
        {
            if (menu.ItemCount > 0)
            {
                menu.Open(viewport);
            }
            return;
        }
        if (pick.Position is not null && pick.TriangleId is int triangle && inspected.Triangles.FirstOrDefault(candidate => candidate.Id == triangle) is { Locked: false })
        {
            if (site is { Kind: EditorSiteKind.Move } route)
            {
                AppendRouteContext(menu, selected, route, pick);
            }
            MenuItem create = new() { Header = T("Add NPC here…", "Добавить NPC здесь…"), IsEnabled = pendingSource is null };
            create.Click += (_, _) => WhenReady(() => CreateNpcAsync(pick));
            menu.Items.Add(create);
        }
        if (menu.ItemCount > 0)
        {
            menu.Placement = PlacementMode.Pointer;
            menu.Open(viewport);
        }
    }

    private Task PreviewChangeAsync(FieldEditorActorPreview preview)
    {
        return host is { } current && !playing && inspected?.Actors.Any(actor => actor.ObjectId == preview.ObjectId && actor.Active) == true ? current.ApplyPreviewAsync(preview, lifetime.Token) : Task.CompletedTask;
    }

    private async Task UpdateProjectionAsync()
    {
        try
        {
            await ProjectSiteAsync();
            await ProjectWalkmeshAsync();
        }
        catch (OperationCanceledException) when (closing)
        {
        }
        catch (Exception exception)
        {
            ReportError(exception.Message);
        }
    }

    private async Task ToggleWalkmeshAsync()
    {
        showWalkmesh = !showWalkmesh;
        await NavigateWorkspaceAsync(EditorWorkspaceMode.Field);
        await ProjectWalkmeshAsync();
    }

    private async Task ProjectWalkmeshAsync()
    {
        if (!showWalkmesh || playing || host is not { } current || inspected is not { } scene)
        {
            viewport.Walkmesh = [];
            viewport.InvalidateVisual();
            return;
        }
        IReadOnlyList<EditorProjectedTriangle> projected = await ProjectMeshAsync(current, scene, lifetime.Token);
        if (current == host && scene == inspected && showWalkmesh && !playing)
        {
            viewport.Walkmesh = projected;
            viewport.InvalidateVisual();
        }
    }

    private async Task ProjectSiteAsync()
    {
        viewport.Target = null;
        viewport.RoutePoints = [];
        viewport.CanDragTarget = false;
        viewport.CanRotateTarget = false;
        viewport.Facing = null;
        viewport.FacingBasis = null;
        rotationSite = null;
        if (selectedDecoration is null && host is { } current && !playing && document is { } selected && inspected?.FieldId == selected.Field.Id)
        {
            FieldEditorActor? live = inspected.Actors.FirstOrDefault(candidate => candidate.ObjectId == CurrentActorId);
            FieldScriptActor? npc = SelectedNpc;
            FieldScriptActorPlacement? npcPlacement = npc?.Placement;
            EditorSite? target = site is { Kind: EditorSiteKind.Move or EditorSiteKind.Place } movement && !selected.IsRoutePointRemoved(movement) ? movement : null;
            if (site is { Kind: EditorSiteKind.Move } route)
            {
                await ProjectRoutePointsAsync(current, selected, route);
            }
            FieldEditorPoint? position = npcPlacement is not null ? new(npcPlacement.X, npcPlacement.Y, npcPlacement.Z) : SelectedWaypoint is { } waypoint ? new(waypoint.X, waypoint.Y, waypoint.Z) : target is not null ? new(selected.Value(target, 0), selected.Value(target, 1), selected.Value(target, 2)) : live?.Position;
            if (position is { } point && (npc is null || npcPlacement is not null))
            {
                FieldEditorScreenPoint? center = await current.ProjectAsync(point, lifetime.Token);
                if (current != host)
                {
                    return;
                }
                viewport.Target = center;
                bool editable = center is not null && pendingSource is null && !questionAfter;
                viewport.CanDragTarget = editable && (target is not null || npcPlacement is not null || SelectedWaypoint is not null);
                rotationSite = site is { Kind: EditorSiteKind.Direction } direction ? direction : target is { Kind: EditorSiteKind.Place } ? selected.Field.DirectionSite(target) : null;
                int? facing = npcPlacement?.Direction ?? (rotationSite is { } bearing ? selected.Value(bearing, 0) : null);
                if (editable && facing is int nativeDirection && center is { } projection)
                {
                    FieldEditorScreenPoint? x = await current.ProjectAsync(point with { X = point.X + 96 }, lifetime.Token);
                    FieldEditorScreenPoint? y = await current.ProjectAsync(point with { Y = point.Y + 96 }, lifetime.Token);
                    if (current == host && x is { } basisX && y is { } basisY)
                    {
                        viewport.Facing = nativeDirection;
                        viewport.FacingBasis = (new(basisX.X - projection.X, basisX.Y - projection.Y), new(basisY.X - projection.X, basisY.Y - projection.Y));
                        viewport.CanRotateTarget = true;
                    }
                }
            }
        }
        viewport.InvalidateVisual();
    }

    private void BeginMove()
    {
        ResetMove();
        FieldScriptActorPlacement? placement = SelectedNpc?.Placement;
        int? from = placement?.Triangle ?? (document is { } selected && site is { Kind: EditorSiteKind.Place } point ? selected.Parameter(point) : inspected?.Actors.FirstOrDefault(item => item.ObjectId == CurrentActorId)?.Triangle);
        if (preferredGroundTriangle is int floor && (placement is not null || site is { Kind: EditorSiteKind.Place }))
        {
            from = floor;
        }
        connectedMoveTriangles = from is int index && inspected is { } scene ? ReachableTriangles(scene.Triangles, index) : null;
    }

    private FieldEditorPick? SelectEditableGround(FieldEditorPick? pick, bool connected)
    {
        if (pick is null || inspected is not { } scene)
        {
            return null;
        }
        if (pick.Ground.Length == 0)
        {
            return pick;
        }
        IEnumerable<FieldEditorGroundHit> candidates = pick.Ground.Where(hit => scene.Triangles.FirstOrDefault(triangle => triangle.Id == hit.Triangle) is { Locked: false } && (!connected || connectedMoveTriangles?.Contains(hit.Triangle) != false));
        if (preferredGroundHeight is float height)
        {
            candidates = candidates.OrderBy(hit => Math.Abs(hit.Position.Z - height));
        }
        FieldEditorGroundHit selected = candidates.FirstOrDefault(new FieldEditorGroundHit(-1, default));
        return selected.Triangle >= 0 ? pick with { TriangleId = selected.Triangle, Position = selected.Position } : null;
    }

    private static HashSet<int>? ReachableTriangles(FieldEditorTriangle[] triangles, int start)
    {
        if (!triangles.Any(triangle => triangle.Neighbors.Length > 0))
        {
            return null;
        }
        var known = triangles.Where(triangle => !triangle.Locked).ToDictionary(triangle => triangle.Id);
        if (!known.ContainsKey(start))
        {
            return null;
        }
        HashSet<int> seen = [start];
        Queue<int> frontier = new([start]);
        while (frontier.TryDequeue(out int next))
        {
            foreach (int neighbor in known[next].Neighbors.Where(known.ContainsKey))
            {
                if (seen.Add(neighbor))
                {
                    frontier.Enqueue(neighbor);
                }
            }
        }
        return seen;
    }

    private void QueueMove(int x, int y)
    {
        pendingPick = (x, y);
        if (picking is null || picking.IsCompleted)
        {
            picking = ResolveMoveAsync(dragVersion);
        }
    }

    private async Task ResolveMoveAsync(int version)
    {
        try
        {
            while (version == dragVersion && pendingPick is { } pixel && host is { } current)
            {
                pendingPick = null;
                FieldEditorPick? pick = SelectEditableGround(await current.PickAsync(pixel.X, pixel.Y, lifetime.Token), connected: true);
                if (version != dragVersion)
                {
                    return;
                }
                if (pick?.Position is not { } position || pick.TriangleId is not int triangle || inspected?.Triangles.FirstOrDefault(candidate => candidate.Id == triangle) is not { Locked: false } || connectedMoveTriangles?.Contains(triangle) == false)
                {
                    lastPick = null;
                    continue;
                }
                lastPick = pick;
                viewport.Target = await current.ProjectAsync(position, lifetime.Token);
                if (site is { Kind: EditorSiteKind.Place } placement)
                {
                    await PreviewChangeAsync(new(placement.ObjectId, position.X, position.Y, position.Z));
                }
                else if (SelectedNpc is { Placement: not null } && CurrentActorId is int actor)
                {
                    await PreviewChangeAsync(new(actor, position.X, position.Y, position.Z));
                }
                viewport.InvalidateVisual();
            }
        }
        catch (OperationCanceledException) when (closing)
        {
        }
        catch (Exception exception)
        {
            ReportError(exception.Message);
        }
    }

    private async Task CommitMoveAsync()
    {
        EnsureVisualEdit();
        if (picking is not null)
        {
            await picking;
        }
        FieldEditorPick? result = lastPick;
        ResetMove();
        if (result?.Position is { } position && SelectedWaypoint is { } waypoint && document is { } routeDocument && site is { } route)
        {
            EditorWaypoint[] edited = routeDocument.Waypoints(route).ToArray();
            edited[waypointIndex] = new(NativeCoordinate(position.X), NativeCoordinate(position.Y), NativeCoordinate(position.Z), waypoint.StopDistance);
            routeDocument.SetWaypoints(route, edited);
            await DraftChangedAsync();
            return;
        }
        if (result?.Position is not null && document is { } editable && SelectedNpc is { Placement: not null } npc)
        {
            editable.SetNpcPlacement(npc.Name, result);
            await DraftChangedAsync();
            return;
        }
        if (result?.Position is not { } point || site is not { Kind: EditorSiteKind.Move or EditorSiteKind.Place } target || document is not { } selected)
        {
            await RefreshDraftPoseAsync();
            await ProjectSiteAsync();
            return;
        }
        int[] values = target.Arguments.Select((_, index) => selected.Value(target, index)).ToArray();
        values[0] = NativeCoordinate(point.X);
        values[1] = NativeCoordinate(point.Y);
        values[2] = NativeCoordinate(point.Z);
        if (target.Kind == EditorSiteKind.Place && result.TriangleId is int triangle)
        {
            selected.SetPlacement(target, values, triangle);
            await PreviewChangeAsync(new(target.ObjectId, values[0], values[1], values[2]));
        }
        else
        {
            selected.SetValues(target, values);
        }
        await DraftChangedAsync();
    }

    private static int NativeCoordinate(float value) => (int)Math.Clamp(MathF.Round(value), short.MinValue, short.MaxValue);

    private void BeginRotate() => rotationValue = null;

    private void UpdateRotate(Point point)
    {
        rotationValue = viewport.HeadingAt(point);
        if (rotationValue is int heading)
        {
            viewport.Facing = heading;
            viewport.InvalidateVisual();
        }
    }

    private async Task CommitRotateAsync()
    {
        EnsureVisualEdit();
        if (document is { } editable && SelectedNpc is { Placement: not null } npc && rotationValue is int angle)
        {
            editable.SetNpcDirection(npc.Name, angle);
            await DraftChangedAsync();
            return;
        }
        if (document is { } selected && rotationSite is { } target && rotationValue is int heading)
        {
            selected.SetValues(target, [heading]);
            await PreviewChangeAsync(new(target.ObjectId, Direction: heading));
            await DraftChangedAsync();
        }
    }

    private async Task RefreshDraftPoseAsync()
    {
        if (document is not { } selected || previewMode.SelectedIndex != 0)
        {
            return;
        }
        if (site is { Kind: EditorSiteKind.Place } placement)
        {
            float? direction = selected.Field.DirectionSite(placement) is { } bearing ? selected.Value(bearing, 0) : null;
            await PreviewChangeAsync(new(placement.ObjectId, selected.Value(placement, 0), selected.Value(placement, 1), selected.Value(placement, 2), Direction: direction));
        }
        else if (SelectedNpc is { Placement: { } point } && CurrentActorId is int id)
        {
            await PreviewChangeAsync(new(id, point.X, point.Y, point.Z, Direction: point.Direction));
        }
        else if (site is { Kind: EditorSiteKind.Direction } facing)
        {
            await PreviewChangeAsync(new(facing.ObjectId, Direction: selected.Value(facing, 0)));
        }
    }

    private void RememberFieldCamera()
    {
        if (document is { } selected)
        {
            fieldCameras[selected.Field.Id] = viewport.Camera;
        }
    }

    private void RestoreFieldCamera() => viewport.SetCamera(document is { } selected ? fieldCameras.GetValueOrDefault(selected.Field.Id, EditorViewportCamera.Centered) : EditorViewportCamera.Centered);

    private void ResetMove()
    {
        dragVersion++;
        pendingPick = null;
        lastPick = null;
        connectedMoveTriangles = null;
    }
}
