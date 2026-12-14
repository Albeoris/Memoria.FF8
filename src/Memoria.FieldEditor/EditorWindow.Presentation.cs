using System.Globalization;
using Avalonia.Controls;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private sealed record PresentationModel(int Id, string Name, int[] ClipFrames)
    {
        public override string ToString() => $"{Id} · {Name}";
    }

    private sealed record PresentationClip(int Id, string Label)
    {
        public override string ToString() => Label;
    }

    private Control? CreatePresentationEditor()
    {
        if (document is not { } selected || handler is not { Door: false, Area: false } actor)
        {
            return null;
        }
        FieldActorPatch? patch = selected.Presentation.Actor(actor.ObjectId);
        StackPanel controls = new() { Spacing = 6 };
        controls.Children.Add(Heading(T("Actor presentation", "Представление персонажа")));
        if (patch is not null)
        {
            controls.Children.Add(Copy(PresentationSummary(patch)));
        }
        controls.Children.Add(Action(patch is null ? T("Choose presentation model", "Выбрать модель персонажа") : T("Edit presentation model", "Изменить модель персонажа"), () => EditPresentationAsync(selected, actor.ObjectId)));
        if (patch is not null)
        {
            controls.Children.Add(Action(T("Preview staged presentation", "Предпросмотр модели из черновика"), PreviewPresentationAsync));
        }
        return controls;
    }

    private void AppendPresentationChanges(EditorDocument selected)
    {
        foreach (FieldActorPatch patch in selected.Presentation.Actors)
        {
            string actor = selected.Field.ObjectName(patch.ObjectId, text);
            StackPanel row = new() { Spacing = 3 };
            row.Children.Add(Copy($"{actor} · {PresentationSummary(patch)}"));
            row.Children.Add(Row(Action(T("Edit model", "Изменить модель"), () => EditPresentationAsync(selected, patch.ObjectId)), Action(T("Remove", "Удалить"), () => RemovePresentationAsync(selected, patch.ObjectId))));
            changesBody.Children.Add(row);
        }
    }

    private string PresentationSummary(FieldActorPatch patch)
    {
        string? donor = fieldCatalog.FirstOrDefault(field => field.Id == patch.Model.FieldId)?.Name;
        string result = patch.BattleEnemyId is int enemy ? $"{T("Enemy", "Противник")} {enemy:000}" : $"{donor ?? patch.Model.FieldId.ToString(CultureInfo.InvariantCulture)} · {T("Model", "Модель")} {patch.Model.ModelId}";
        result += $" · {T("Clip", "Анимация")} {patch.AnimationId} · ×{patch.Scale.ToString("0.###", CultureInfo.InvariantCulture)}";
        if (patch.WhenVariable is { } variable)
        {
            result += $" · {variable.Name} = {variable.EqualsValue}";
        }
        return result;
    }

    private async Task RemovePresentationAsync(EditorDocument selected, int objectId)
    {
        EnsureVisualEdit();
        selected.SetPresentation(objectId, null);
        await DraftChangedAsync();
    }

    private async Task PreviewPresentationAsync()
    {
        EnsureVisualEdit();
        previewMode.SelectedIndex = 0;
        await StartPreviewAsync();
    }

    private async Task EditPresentationAsync(EditorDocument selected, int objectId)
    {
        EnsureVisualEdit();
        if (assets is not { } gameAssets || gameDirectory is not { } installation)
        {
            return;
        }
        FieldActorPatch? previous = selected.Presentation.Actor(objectId);
        int fieldId = previous?.Model.FieldId ?? selected.Field.Id;
        int modelId = previous?.Model.ModelId ?? inspected?.Actors.FirstOrDefault(item => item.ObjectId == objectId)?.ModelId ?? 0;
        ComboBox sourceKind = new() { Name = "PresentationSource", ItemsSource = new[] { T("Field model", "Модель поля"), T("Battle enemy model", "Модель противника из боя") }, SelectedIndex = previous?.BattleEnemyId is null ? 0 : 1 };
        ComboBox donorField = new() { Name = "PresentationField", ItemsSource = fieldCatalog, SelectedItem = fieldCatalog.FirstOrDefault(field => field.Id == fieldId), MaxDropDownHeight = 250 };
        TextBox donorSearch = new() { Watermark = T("Field name or ID", "Имя или номер поля") };
        ComboBox donorModel = new() { Name = "PresentationModel", MaxDropDownHeight = 200 };
        TextBlock donorLabel = Copy("");
        ComboBox enemy = new() { Name = "PresentationEnemy", MaxDropDownHeight = 220 };
        TextBox enemySearch = new() { Watermark = T("Enemy name or ID", "Имя или номер противника") };
        StackPanel enemyControls = new() { Spacing = 3, Children = { Copy(T("Enemy", "Противник")), enemySearch, enemy } };
        ComboBox clips = new() { Name = "PresentationClip", MaxDropDownHeight = 200 };
        TextBox scale = new() { Text = (previous?.Scale ?? 1).ToString("G", CultureInfo.InvariantCulture) };
        string[] declared = selected.Patch.Variables.Where(item => item.Scope == FieldScriptVariableScope.Global).Select(item => item.Name)
            .Concat(inspected?.NamedVariables?.Where(item => !item.FieldLocal && item.Package == (selected.Mod?.Id ?? "editor-draft")).Select(item => item.Name) ?? [])
            .Concat(previous?.WhenVariable is { } before ? [before.Name] : []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string unconditional = T("Always", "Всегда");
        ComboBox condition = new() { Name = "PresentationCondition", ItemsSource = new[] { unconditional }.Concat(declared).ToArray(), SelectedItem = previous?.WhenVariable?.Name ?? unconditional };
        TextBox value = IntegerBox(previous?.WhenVariable?.EqualsValue ?? 0);
        value.Name = "PresentationConditionValue";
        StackPanel equals = Labeled(T("When equal to", "Когда равно"), StatePicker(condition, () => selected.Patch.Variables.FirstOrDefault(entry => entry.Scope == FieldScriptVariableScope.Global && entry.Name == condition.SelectedItem as string), value));
        equals.IsVisible = condition.SelectedIndex > 0;
        condition.SelectionChanged += (_, _) => equals.IsVisible = condition.SelectedIndex > 0;
        TextBlock detail = Copy("");
        TextBlock error = Copy("", Accent);
        FieldActorPatch? replacement = null;
        Dictionary<int, PresentationModel[]> fieldModels = [];
        Dictionary<int, int[]> enemyClips = [];
        PresentationModel[]? enemies = null;
        Task fieldTask = Task.CompletedTask;
        Task enemyTask = Task.CompletedTask;
        Task clipTask = Task.CompletedTask;
        bool closed = false;
        int wantedAnimation = previous?.AnimationId ?? 0;

        async Task PopulateModelsAsync()
        {
            FieldChoice? selectedField = donorField.SelectedItem as FieldChoice;
            if (!ReferenceEquals(donorModel.Tag, selectedField))
            {
                donorModel.Tag = null;
                donorModel.ItemsSource = null;
            }
            if (selectedField is null)
            {
                return;
            }
            if (!fieldModels.TryGetValue(selectedField.Id, out PresentationModel[]? models))
            {
                models = await Task.Run(() => gameAssets.LoadField(selectedField.Id).Models.Select((model, index) => new PresentationModel(index, model.Name, model.Animations.Select(animation => animation.Frames.Count).ToArray())).ToArray(), lifetime.Token);
                fieldModels[selectedField.Id] = models;
            }
            if (!closed && ReferenceEquals(donorField.SelectedItem, selectedField))
            {
                int wantedModel = selectedField.Id == fieldId ? modelId : 0;
                donorModel.Tag = selectedField;
                donorModel.ItemsSource = models;
                donorModel.SelectedItem = models.FirstOrDefault(item => item.Id == wantedModel) ?? models.FirstOrDefault();
            }
        }

        async Task PopulateEnemiesAsync()
        {
            bool enabled = sourceKind.SelectedIndex == 1;
            enemyControls.IsVisible = enabled;
            donorLabel.Text = enabled ? T("Field model slot for the converted enemy", "Слот модели поля для переноса противника") : T("Field model", "Модель поля");
            if (enabled && enemies is null)
            {
                enemies = await Task.Run(() =>
                {
                    using BattleAssets battle = new(installation, gameAssets.Resources);
                    return battle.EnemyModelIds.Select(id => new PresentationModel(id, ReadEnemyName(battle, id), [])).ToArray();
                }, lifetime.Token);
                if (!closed)
                {
                    FilterEnemies(previous?.BattleEnemyId);
                }
            }
            clipTask = RefreshAsync(clipTask, PopulateClipsAsync);
        }

        void FilterEnemies(int? wantedEnemy)
        {
            string query = enemySearch.Text?.Trim() ?? "";
            PresentationModel[] matches = enemies?.Where(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || item.Id.ToString("D3", CultureInfo.InvariantCulture).StartsWith(query, StringComparison.Ordinal)).ToArray() ?? [];
            enemy.ItemsSource = matches;
            enemy.SelectedItem = matches.FirstOrDefault(item => item.Id == wantedEnemy) ?? matches.FirstOrDefault();
        }

        async Task PopulateClipsAsync()
        {
            bool useEnemy = sourceKind.SelectedIndex == 1;
            PresentationModel? actorModel = (useEnemy ? enemy : donorModel).SelectedItem as PresentationModel;
            if (clips.SelectedItem is PresentationClip old)
            {
                wantedAnimation = old.Id;
            }
            clips.Tag = null;
            clips.ItemsSource = null;
            if (actorModel is null)
            {
                return;
            }
            int[] counts = actorModel.ClipFrames;
            if (useEnemy && !enemyClips.TryGetValue(actorModel.Id, out counts!))
            {
                counts = await Task.Run(() =>
                {
                    using BattleAssets battle = new(installation, gameAssets.Resources);
                    return battle.LoadEnemy(actorModel.Id).Animations.Select(clip => clip.Frames.Count).ToArray();
                }, lifetime.Token);
                enemyClips[actorModel.Id] = counts;
            }
            if (!closed && (sourceKind.SelectedIndex == 1) == useEnemy && ReferenceEquals((useEnemy ? enemy : donorModel).SelectedItem, actorModel))
            {
                PresentationClip[] choices = counts.Select((frames, index) => (frames, index)).Where(item => item.frames > 0).Select(item => new PresentationClip(item.index, $"{T("Clip", "Анимация")} {item.index} · {item.frames} {T("frames", "кадр.")}")).ToArray();
                clips.Tag = actorModel;
                clips.ItemsSource = choices;
                clips.SelectedItem = choices.FirstOrDefault(item => item.Id == wantedAnimation) ?? choices.FirstOrDefault();
                detail.Text = choices.Length == 0 ? T("The selected model has no usable animation clips.", "У выбранной модели нет доступных анимаций.") : "";
            }
        }

        async Task RefreshAsync(Task previousTask, Func<Task> load)
        {
            try
            {
                await previousTask;
                if (!closed)
                {
                    await load();
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or NotSupportedException or InvalidOperationException)
            {
                if (!closed)
                {
                    error.Text = exception.Message;
                }
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
            }
        }

        donorSearch.TextChanged += (_, _) =>
        {
            string query = donorSearch.Text?.Trim() ?? "";
            FieldChoice? current = donorField.SelectedItem as FieldChoice;
            FieldChoice[] matches = fieldCatalog.Where(item => item.Matches(query)).ToArray();
            donorField.ItemsSource = matches;
            donorField.SelectedItem = current is not null && matches.Contains(current) ? current : matches.FirstOrDefault();
        };
        enemySearch.TextChanged += (_, _) => FilterEnemies((enemy.SelectedItem as PresentationModel)?.Id);
        donorField.SelectionChanged += (_, _) => fieldTask = RefreshAsync(fieldTask, PopulateModelsAsync);
        sourceKind.SelectionChanged += (_, _) => enemyTask = RefreshAsync(enemyTask, PopulateEnemiesAsync);
        donorModel.SelectionChanged += (_, _) => clipTask = RefreshAsync(clipTask, PopulateClipsAsync);
        enemy.SelectionChanged += (_, _) => clipTask = RefreshAsync(clipTask, PopulateClipsAsync);
        fieldTask = RefreshAsync(fieldTask, PopulateModelsAsync);
        enemyTask = RefreshAsync(enemyTask, PopulateEnemiesAsync);

        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Source", "Источник"), sourceKind), Labeled(T("Donor field", "Поле-источник"), donorSearch), donorField, donorLabel, donorModel, enemyControls, Labeled(T("Animation", "Анимация"), clips), Labeled(T("Scale", "Масштаб"), scale), Labeled(T("Package global condition", "Условие по переменной мира мода"), condition), equals, detail, error);
        bool accepted;
        try
        {
            accepted = await EditorDialogs.FormAsync(this, text, $"{T("Presentation", "Представление")} · {selected.Field.ObjectName(objectId, text)}", form, () =>
            {
                try
                {
                    bool useEnemy = sourceKind.SelectedIndex == 1;
                    PresentationModel? enemyModel = enemy.SelectedItem as PresentationModel;
                    if (donorField.SelectedItem is not FieldChoice choice || donorModel.SelectedItem is not PresentationModel model || !ReferenceEquals(donorModel.Tag, choice) || useEnemy && enemyModel is null || clips.SelectedItem is not PresentationClip clip || !ReferenceEquals(clips.Tag, useEnemy ? enemyModel : model))
                    {
                        throw new InvalidDataException(T("Select a donor slot and an available animation.", "Выберите слот модели и доступную анимацию."));
                    }
                    if (!float.TryParse(scale.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float size) || !float.IsFinite(size) || size is <= 0 or > 256)
                    {
                        throw new InvalidDataException(T("Enter a scale greater than 0 and at most 256, for example 0.75.", "Введите масштаб больше 0 и не выше 256, например 0.75."));
                    }
                    FieldActorVariableCondition? when = condition.SelectedIndex > 0 && condition.SelectedItem is string name ? new() { Name = name, EqualsValue = RequiredInt(value.Text, int.MinValue, int.MaxValue) } : null;
                    replacement = new() { ObjectId = objectId, Model = new() { FieldId = choice.Id, ModelId = model.Id }, BattleEnemyId = useEnemy ? enemyModel!.Id : null, AnimationId = clip.Id, Scale = size, Direction = previous?.Direction, When = previous?.When, WhenVariable = when };
                    return true;
                }
                catch (Exception exception) when (exception is InvalidDataException or ArgumentException)
                {
                    error.Text = exception.Message;
                    return false;
                }
            });
        }
        finally
        {
            closed = true;
            await Task.WhenAll(fieldTask, enemyTask, clipTask);
        }
        if (accepted && replacement is not null)
        {
            selected.SetPresentation(objectId, replacement);
            await DraftChangedAsync();
        }
    }

    private static string ReadEnemyName(BattleAssets battle, int id)
    {
        try
        {
            return battle.ReadEnemyName(id);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException)
        {
            return $"c0m{id:000}";
        }
    }
}
