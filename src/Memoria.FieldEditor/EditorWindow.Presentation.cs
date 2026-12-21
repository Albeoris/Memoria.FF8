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
        var current = inspected?.FieldId == selected.Field.Id ? inspected.Actors.FirstOrDefault(item => item.ObjectId == objectId) : null;
        EditorPresentationSelection selection = new(previous?.Model.FieldId ?? selected.Field.Id, previous?.Model.ModelId ?? current?.ModelId, previous?.BattleEnemyId, previous?.AnimationId ?? current?.AnimationId);
        ComboBox sourceKind = new() { Name = "PresentationSource", ItemsSource = new[] { T("Field model", "Модель поля"), T("Battle enemy model", "Модель противника из боя") }, SelectedIndex = previous?.BattleEnemyId is null ? 0 : 1 };
        ComboBox donorField = new() { Name = "PresentationField", MaxDropDownHeight = 250 };
        TextBox donorSearch = new() { Name = "PresentationFieldSearch", Watermark = T("Field name or ID", "Имя или номер поля") };
        ComboBox donorModel = new() { Name = "PresentationModel", MaxDropDownHeight = 200 };
        TextBlock donorLabel = Copy("");
        ComboBox enemy = new() { Name = "PresentationEnemy", MaxDropDownHeight = 220 };
        TextBox enemySearch = new() { Name = "PresentationEnemySearch", Watermark = T("Enemy name or ID", "Имя или номер противника") };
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
        Task loading = Task.CompletedTask;
        int revision = 0;
        bool updating = false;

        void Show<TItem>(ComboBox picker, TItem[] items, int? id, Func<TItem, int> readId) where TItem : class
        {
            updating = true;
            try
            {
                EditorSelection.ShowMatches(picker, items, id, readId);
            }
            finally
            {
                updating = false;
            }
        }

        void FilterFields()
        {
            string query = donorSearch.Text?.Trim() ?? "";
            Show(donorField, fieldCatalog.Where(item => item.Matches(query)).ToArray(), selection.FieldId, item => item.Id);
        }

        void FilterEnemies()
        {
            if (enemies is null)
            {
                return;
            }
            string query = enemySearch.Text?.Trim() ?? "";
            PresentationModel[] matches = enemies.Where(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || item.Id.ToString("D3", CultureInfo.InvariantCulture).StartsWith(query, StringComparison.Ordinal)).ToArray();
            Show(enemy, matches, selection.EnemyId, item => item.Id);
        }

        void Refresh()
        {
            error.Text = "";
            detail.Text = "";
            enemyControls.IsVisible = selection.UseEnemy;
            donorLabel.Text = selection.UseEnemy ? T("Field model slot for the converted enemy", "Слот модели поля для переноса противника") : T("Field model", "Модель поля");
            // Invalidate dependent choices before waiting for a previous resource read.
            clips.Tag = null;
            clips.ItemsSource = null;
            if (!ReferenceEquals(donorModel.Tag, donorField.SelectedItem))
            {
                donorModel.Tag = null;
                donorModel.ItemsSource = null;
            }
            loading = LoadAsync(loading, ++revision);
        }

        async Task LoadAsync(Task prior, int version)
        {
            try
            {
                await prior;
                if (version != revision)
                {
                    return;
                }
                if (donorField.SelectedItem is not FieldChoice field)
                {
                    detail.Text = T($"Select an available donor field (requested ID {selection.FieldId}).", $"Выберите доступное поле-источник (нужен номер {selection.FieldId}).");
                    return;
                }
                if (!ReferenceEquals(donorModel.Tag, field))
                {
                    if (!fieldModels.TryGetValue(field.Id, out PresentationModel[]? models))
                    {
                        models = await Task.Run(() => gameAssets.LoadField(field.Id).Models.Select((model, index) => new PresentationModel(index, model.Name, model.Animations.Select(animation => animation.Frames.Count).ToArray())).ToArray(), lifetime.Token);
                        fieldModels[field.Id] = models;
                    }
                    if (version != revision)
                    {
                        return;
                    }
                    donorModel.Tag = field;
                    Show(donorModel, models, selection.ModelId, item => item.Id);
                }
                if (selection.UseEnemy && enemy.ItemsSource is null)
                {
                    enemies ??= await Task.Run(() =>
                    {
                        using BattleAssets battle = new(installation, gameAssets.Resources);
                        return battle.EnemyModelIds.Select(id => new PresentationModel(id, ReadEnemyName(battle, id), [])).ToArray();
                    }, lifetime.Token);
                    if (version != revision)
                    {
                        return;
                    }
                    FilterEnemies();
                }
                if (donorModel.SelectedItem is null && selection.ModelId is int missingModel)
                {
                    detail.Text = T($"Model {missingModel} is unavailable. Select another model.", $"Модель {missingModel} недоступна. Выберите другую модель.");
                    return;
                }
                if ((selection.UseEnemy ? enemy : donorModel).SelectedItem is not PresentationModel actorModel)
                {
                    if (selection.UseEnemy && selection.EnemyId is int missingEnemy)
                    {
                        detail.Text = T($"Enemy {missingEnemy} is unavailable. Check the filter or select another enemy.", $"Противник {missingEnemy} недоступен. Проверьте фильтр или выберите другого противника.");
                    }
                    return;
                }
                int[] counts = actorModel.ClipFrames;
                if (selection.UseEnemy && !enemyClips.TryGetValue(actorModel.Id, out counts!))
                {
                    counts = await Task.Run(() =>
                    {
                        using BattleAssets battle = new(installation, gameAssets.Resources);
                        return battle.LoadEnemy(actorModel.Id).Animations.Select(clip => clip.Frames.Count).ToArray();
                    }, lifetime.Token);
                    enemyClips[actorModel.Id] = counts;
                }
                if (version != revision)
                {
                    return;
                }
                PresentationClip[] choices = counts.Select((frames, index) => (frames, index)).Where(item => item.frames > 0).Select(item => new PresentationClip(item.index, $"{T("Clip", "Анимация")} {item.index} · {item.frames} {T("frames", "кадр.")}")).ToArray();
                clips.Tag = actorModel;
                Show(clips, choices, selection.ClipId, item => item.Id);
                if (choices.Length == 0)
                {
                    detail.Text = T("The selected model has no usable animation clips.", "У выбранной модели нет доступных анимаций.");
                }
                else if (clips.SelectedItem is null && selection.ClipId is int missingClip)
                {
                    detail.Text = T($"Clip {missingClip} is unavailable. Select another animation.", $"Анимация {missingClip} недоступна. Выберите другую анимацию.");
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or NotSupportedException or InvalidOperationException or OverflowException)
            {
                if (version == revision)
                {
                    error.Text = exception.Message;
                }
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
            }
        }

        donorSearch.TextChanging += (_, _) =>
        {
            FilterFields();
            Refresh();
        };
        enemySearch.TextChanging += (_, _) =>
        {
            FilterEnemies();
            Refresh();
        };
        donorField.SelectionChanged += (_, _) =>
        {
            if (!updating && donorField.SelectedItem is FieldChoice field)
            {
                selection.FieldId = field.Id;
                Refresh();
            }
        };
        sourceKind.SelectionChanged += (_, _) =>
        {
            selection.UseEnemy = sourceKind.SelectedIndex == 1;
            Refresh();
        };
        donorModel.SelectionChanged += (_, _) =>
        {
            if (!updating && donorModel.SelectedItem is PresentationModel model)
            {
                selection.SelectModel(model.Id);
                Refresh();
            }
        };
        enemy.SelectionChanged += (_, _) =>
        {
            if (!updating && enemy.SelectedItem is PresentationModel model)
            {
                selection.EnemyId = model.Id;
                Refresh();
            }
        };
        clips.SelectionChanged += (_, _) =>
        {
            if (!updating && clips.SelectedItem is PresentationClip clip)
            {
                selection.SelectClip(clip.Id);
                detail.Text = "";
                error.Text = "";
            }
        };
        FilterFields();
        Refresh();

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
            revision++;
            await loading;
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
