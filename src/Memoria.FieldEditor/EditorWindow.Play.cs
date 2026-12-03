using Avalonia;
using Avalonia.Controls;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private const string StagingPrefix = "memoria-field-editor-draft-";

    private async Task PlayAsync()
    {
        if (document is null || gameDirectory is null)
        {
            return;
        }
        EnsureVisualEdit();
        EditorDocument selected = document;
        IReadOnlyList<EditorDependency> dependencies = await Task.Run(() => selected.Field.ExecutionDependencies(selected.HasPayload ? selected.Compile() : null, selected.ActiveEdits.Select(edit => edit.ScriptPointer).ToHashSet()), lifetime.Token);
        IReadOnlyList<EditorDependency> missing = EditorTestProfile.Unspecified(dependencies, ActiveProfile);
        if (missing.Any(dependency => dependency.Source is "memory" or "party"))
        {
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
                if (await EditProfileAsync(ActiveProfile, dependencies: missing) is { } profile)
                {
                    RefreshProfiles(profile.Id);
                    await ProfileChangedAsync();
                }
                return;
            }
        }
        await SetModeAsync(false);
        await StartHostAsync(testPlay: true);
        viewport.Focus();
    }

    private Task StopPlayAsync() => StartPreviewAsync();

    private Task StartPreviewAsync() => StartHostAsync(testPlay: false);

    private async Task StartHostAsync(bool testPlay)
    {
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
        FrameMessage(T("Opening selected field…", "Открывается выбранное поле…"));
        EditorTestProfile? profile = ActiveProfile;
        try
        {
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
            FieldEditorPlayStart start = new(executable, gameDirectory, selected.Field.Id, profile?.SnapshotPath, selected.Field.Language, options.ModelSourceDirectory, options.GraphicsBackend, options.MediaToolsDirectory, modsDirectory, TestState: profile?.State, SaveMode: mode)
            {
                IsAuthoringPreview = !testPlay
            };
            host = await FieldEditorPlayHost.StartAsync(start, lifetime.Token);
            playing = testPlay;
            viewport.Playing = testPlay;
            lastViewport = default;
            if (!testPlay)
            {
                await InspectAndPauseAsync();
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
            RefreshInspector();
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
                current.SetPaused(true);
                inspected = await current.InspectAsync(lifetime.Token);
                if (inspected is { } ready && ready.FieldId != document?.Field.Id)
                {
                    throw new InvalidOperationException(T("The profile resumes a different field. Edit the profile to enter the selected field from the save.", "Профиль продолжает другое поле. Настройте вход в выбранное поле из сохранения."));
                }
                await ProjectSiteAsync();
                SetStatus(T("Field ready. Play tests the staged mod from this profile.", "Поле готово. Кнопка «Играть» запускает тест правок с этим профилем."));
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
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            SetStatus(exception.Message);
        }
    }

    private async Task PollPlayAsync(FieldEditorPlayHost current)
    {
        pollingStatus = true;
        playPoll = DateTime.UtcNow;
        try
        {
            FieldEditorPlayStatus game = await current.GetStatusAsync(lifetime.Token);
            if (current == host && playing)
            {
                SetStatus(game.Error ?? $"{T("Test play", "Тестовая игра")} · {game.FieldName ?? game.Scene} · {T("frame", "кадр")} {game.Frame}");
            }
        }
        catch (OperationCanceledException) when (closing)
        {
        }
        catch (Exception exception)
        {
            if (current == host)
            {
                SetStatus(exception.Message);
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
        frameMessage.IsVisible = !showingCode;
    }

    private async Task PickActorAsync(int x, int y)
    {
        if (host is not { } current || document is not { } selected || playing || inspected?.FieldId != selected.Field.Id)
        {
            return;
        }
        FieldEditorPick? pick = await current.PickAsync(x, y, lifetime.Token);
        if (pick?.ActorId is not int id)
        {
            return;
        }
        EditorHandler? owner = selected.Field.Handlers.FirstOrDefault(candidate => candidate.ObjectId == id && candidate.Slot == 1) ?? selected.Field.Handlers.FirstOrDefault(candidate => candidate.ObjectId == id);
        if (owner is not null)
        {
            EditorSite? action = selected.Field.Sites.FirstOrDefault(candidate => candidate.ScriptPointer == owner.Pointer.Index && candidate.Kind == EditorSiteKind.Move) ?? selected.Field.Sites.FirstOrDefault(candidate => candidate.ScriptPointer == owner.Pointer.Index);
            await SelectChangeAsync(owner, action);
        }
    }

    private Task PreviewChangeAsync(FieldEditorActorPreview preview)
    {
        return host is { } current && !playing && inspected?.Actors.Any(actor => actor.ObjectId == preview.ObjectId && actor.Active) == true ? current.ApplyPreviewAsync(preview, lifetime.Token) : Task.CompletedTask;
    }

    private async Task ProjectSiteAsync()
    {
        viewport.Target = null;
        viewport.CanDragTarget = false;
        if (host is { } current && !playing && document is { } selected && inspected?.FieldId == selected.Field.Id && site is { Kind: EditorSiteKind.Move or EditorSiteKind.Place } target)
        {
            viewport.Target = await current.ProjectAsync(new(selected.Value(target, 0), selected.Value(target, 1), selected.Value(target, 2)), lifetime.Token);
            viewport.CanDragTarget = viewport.Target is not null && pendingSource is null && !questionAfter;
        }
        viewport.InvalidateVisual();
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
                FieldEditorPick? pick = await current.PickAsync(pixel.X, pixel.Y, lifetime.Token);
                if (pick?.Position is not { } position || pick.TriangleId is not int triangle || inspected?.Triangles.FirstOrDefault(candidate => candidate.Id == triangle) is not { Locked: false } || version != dragVersion)
                {
                    continue;
                }
                lastPick = pick;
                viewport.Target = await current.ProjectAsync(position, lifetime.Token);
                viewport.InvalidateVisual();
            }
        }
        catch (OperationCanceledException) when (closing)
        {
        }
        catch (Exception exception)
        {
            SetStatus(exception.Message);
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
        if (result?.Position is not { } point || site is not { Kind: EditorSiteKind.Move or EditorSiteKind.Place } target || document is not { } selected)
        {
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

    private void ResetMove()
    {
        dragVersion++;
        pendingPick = null;
        lastPick = null;
    }
}
