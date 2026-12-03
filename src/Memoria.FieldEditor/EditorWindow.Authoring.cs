using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private void RefreshInspector()
    {
        inspectorBody.Children.Clear();
        if (CreateDecorationInspector() is { } decoration)
        {
            inspectorBody.Children.Add(decoration);
            inspectorBody.IsEnabled = !playing;
            return;
        }
        if (document is { } authored && authoredSelection is { } selection && authored.Mod?.Id == selection.Package && authored.Npcs.FirstOrDefault(actor => actor.Name == selection.Name) is { } npc)
        {
            inspectorBody.Children.Add(BuildNpcInspector(npc));
            inspectorBody.IsEnabled = !playing;
            return;
        }
        if (document is not { } selected || handler is not { } owner)
        {
            inspectorBody.Children.Add(Copy(T("Choose an actor or a field event.", "Выберите объект поля или событие.")));
            return;
        }
        inspectorBody.Children.Add(Heading(selected.Field.ObjectName(owner.ObjectId, text)));
        inspectorBody.Children.Add(Copy(HandlerName(owner)));
        SiteChoice[] choices = selected.Field.Sites.Where(candidate => candidate.ScriptPointer == owner.Pointer.Index).GroupBy(candidate => candidate.Kind).SelectMany(group => group.Select((candidate, index) => new SiteChoice(group.Count() == 1 ? SiteName(candidate.Kind) : $"{SiteName(candidate.Kind)} {index + 1}", candidate))).ToArray();
        if (choices.Length != 0)
        {
            refreshing = true;
            sitePicker.ItemsSource = choices;
            sitePicker.SelectedItem = choices.FirstOrDefault(choice => choice.Site == site);
            refreshing = false;
            inspectorBody.Children.Add(sitePicker);
        }
        if (site is { } target)
        {
            inspectorBody.Children.Add(questionAfter ? BuildDialogueEditor(selected, target, after: true) : BuildSiteInspector(selected, target));
        }
        else
        {
            inspectorBody.Children.Add(Copy(T("Open Code to work with this handler's original expressions.", "Откройте код, чтобы работать с выражениями обработчика.")));
        }
        if (inspected?.Actors.FirstOrDefault(actor => actor.ObjectId == owner.ObjectId && actor.Active) is { } active)
        {
            inspectorBody.Children.Add(BuildActorPreview(active));
        }
        if (CreatePresentationEditor() is { } presentation)
        {
            inspectorBody.Children.Add(presentation);
        }
        inspectorBody.Children.Add(Action(T("Test inputs", "Входные данные теста"), InspectDependenciesAsync));
        inspectorBody.IsEnabled = !playing;
    }

    private Control BuildSiteInspector(EditorDocument selected, EditorSite target)
    {
        return target.Kind switch
        {
            EditorSiteKind.Move or EditorSiteKind.Place => BuildPositionEditor(selected, target),
            EditorSiteKind.Follow => EditorDialogs.FormColumn(Copy(selected.Value(target, 0) == 0 ? T("Target: party leader", "Цель: лидер отряда") : $"{T("Target party slot", "Цель: слот отряда")} {selected.Value(target, 0)}"), BuildNumberEditor(T("Stopping distance", "Дистанция остановки"), selected.Value(target, 1), 0, short.MaxValue, async number =>
            {
                EnsureVisualEdit();
                selected.SetValues(target, [selected.Value(target, 0), number]);
                await DraftChangedAsync();
            })),
            EditorSiteKind.Turn => BuildTurnEditor(selected, target),
            EditorSiteKind.Direction => BuildNumberEditor(T("Direction (0–255)", "Направление (0–255)"), selected.Value(target, 0), 0, byte.MaxValue, async number =>
            {
                EnsureVisualEdit();
                selected.SetValues(target, [number]);
                await PreviewChangeAsync(new(target.ObjectId, Direction: number));
                await DraftChangedAsync();
            }),
            EditorSiteKind.Model => BuildModelEditor(selected, target),
            EditorSiteKind.Animation => BuildAnimationEditor(selected, target),
            EditorSiteKind.Dialogue => BuildDialogueEditor(selected, target),
            _ => Copy(T("Use Code for this command.", "Для этой команды откройте код."))
        };
    }

    private Control BuildPositionEditor(EditorDocument selected, EditorSite target)
    {
        StackPanel content = new() { Spacing = 7 };
        string[] labels = ["X", "Y", "Z", T("Stopping distance", "Дистанция остановки")];
        TextBox[] coordinates = target.Arguments.Select((_, index) => IntegerBox(selected.Value(target, index))).ToArray();
        Grid axis = new() { ColumnDefinitions = new("*,*,*") };
        for (int index = 0; index < coordinates.Length; index++)
        {
            int component = index;
            Button reset = Action("↶", async () =>
            {
                EnsureVisualEdit();
                selected.ResetSiteProperty(target, component);
                if (target.Kind == EditorSiteKind.Place)
                {
                    await PreviewChangeAsync(new(target.ObjectId, selected.Value(target, 0), selected.Value(target, 1), selected.Value(target, 2)));
                }
                await DraftChangedAsync();
            });
            reset.IsVisible = selected.Value(target, component) != target.Arguments[component].Value;
            reset.Padding = new Thickness(3, 0);
            reset.MinWidth = 0;
            reset.MinHeight = 19;
            ToolTip.SetTip(reset, $"{T("Reset", "Сбросить")} {labels[component]}");
            StackPanel heading = Row(Copy(labels[index]), reset);
            heading.MinHeight = 22;
            coordinates[index].MinWidth = 0;
            Panel property = new StackPanel { Margin = new Thickness(0, 0, index < 2 ? 4 : 0, 0), Children = { heading, coordinates[index] } };
            if (index < 3)
            {
                Grid.SetColumn(property, index);
                axis.Children.Add(property);
            }
            else
            {
                content.Children.Add(property);
            }
        }
        content.Children.Insert(0, axis);
        TextBox? triangle = target.Kind == EditorSiteKind.Place ? IntegerBox(selected.Parameter(target)) : null;
        if (triangle is not null)
        {
            content.Children.Add(Labeled(T("Triangle", "Треугольник"), triangle));
        }
        content.Children.Add(Action(T("Apply point", "Применить точку"), async () =>
        {
            EnsureVisualEdit();
            int[] values = coordinates.Select((box, index) => RequiredInt(box.Text, index == 3 ? 0 : short.MinValue, short.MaxValue)).ToArray();
            if (triangle is not null)
            {
                int id = RequiredInt(triangle.Text, 0, ushort.MaxValue);
                selected.SetPlacement(target, values, id);
                await PreviewChangeAsync(new(target.ObjectId, values[0], values[1], values[2]));
            }
            else
            {
                selected.SetValues(target, values);
            }
            await DraftChangedAsync();
        }));
        if (target.Kind == EditorSiteKind.Move)
        {
            content.Children.Add(Copy(T("Drag the target onto the walkmesh in the viewport.", "Перетащите цель на навигационную сетку в кадре.")));
        }
        else if (selected.Field.DirectionSite(target) is { } facing)
        {
            TextBox direction = IntegerBox(selected.Value(facing, 0));
            Button resetDirection = Action("↶", async () =>
            {
                EnsureVisualEdit();
                selected.ResetSiteProperty(facing, 0);
                await PreviewChangeAsync(new(facing.ObjectId, Direction: selected.Value(facing, 0)));
                await DraftChangedAsync();
            });
            resetDirection.IsEnabled = selected.Value(facing, 0) != facing.Arguments[0].Value;
            ToolTip.SetTip(resetDirection, T("Reset direction", "Сбросить направление"));
            content.Children.Add(Labeled(T("Direction (0–255)", "Направление (0–255)"), Row(direction, resetDirection, Action(T("Apply", "Применить"), async () =>
            {
                EnsureVisualEdit();
                int angle = RequiredInt(direction.Text, 0, byte.MaxValue);
                selected.SetValues(facing, [angle]);
                await PreviewChangeAsync(new(facing.ObjectId, Direction: angle));
                await DraftChangedAsync();
            }))));
        }
        return content;
    }

    private Control BuildTurnEditor(EditorDocument selected, EditorSite target)
    {
        TextBox frames = IntegerBox(selected.TurnFrames(target));
        TextBox direction = IntegerBox(selected.Value(target, 0));
        StackPanel content = new() { Spacing = 7 };
        content.Children.Add(Labeled(T("Duration (frames)", "Длительность (кадры)"), frames));
        if (!selected.IsTurnToPlayer(target) && !selected.Field.IsFacingPlayer(target))
        {
            content.Children.Add(Labeled(T("Direction (0–255)", "Направление (0–255)"), direction));
            content.Children.Add(Action(T("Apply direction", "Применить направление"), async () =>
            {
                EnsureVisualEdit();
                int value = RequiredInt(direction.Text, 0, byte.MaxValue);
                selected.SetValues(target, [value, RequiredInt(frames.Text, 1, byte.MaxValue)]);
                await PreviewChangeAsync(new(target.ObjectId, Direction: value));
                await DraftChangedAsync();
            }));
        }
        content.Children.Add(Action(T("Face the player", "Повернуться к игроку"), async () =>
        {
            EnsureVisualEdit();
            selected.TurnToPlayer(target, RequiredInt(frames.Text, 1, byte.MaxValue));
            await DraftChangedAsync();
        }));
        return content;
    }

    private Control BuildModelEditor(EditorDocument selected, EditorSite target)
    {
        if (inspected is not { Models.Length: > 0 } scene)
        {
            return BuildNumberEditor(T("Model ID", "ID модели"), selected.Parameter(target), 0, byte.MaxValue, ApplyModel);
        }
        ComboBox models = new() { ItemsSource = scene.Models.Select(model => new ModelChoice(model)).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch };
        models.SelectedItem = ((IEnumerable<ModelChoice>)models.ItemsSource).FirstOrDefault(model => model.Model.Id == selected.Parameter(target));
        StackPanel content = new() { Spacing = 7 };
        content.Children.Add(Labeled(T("Model from this field", "Модель этого поля"), models));
        content.Children.Add(Action(T("Use model", "Использовать модель"), () => models.SelectedItem is ModelChoice model ? ApplyModel(model.Model.Id) : Task.CompletedTask));
        return content;

        async Task ApplyModel(int number)
        {
            EnsureVisualEdit();
            selected.SetParameter(target, number);
            await PreviewChangeAsync(new(target.ObjectId, ModelId: number));
            await DraftChangedAsync();
        }
    }

    private Control BuildAnimationEditor(EditorDocument selected, EditorSite target)
    {
        int? modelId = inspected?.Actors.FirstOrDefault(actor => actor.ObjectId == target.ObjectId)?.ModelId;
        int count = inspected?.Models.FirstOrDefault(model => model.Id == modelId)?.AnimationFrames.Length ?? 0;
        return BuildNumberEditor(T("Animation ID", "ID анимации"), selected.Parameter(target), 0, count > 0 ? count - 1 : byte.MaxValue, async number =>
        {
            EnsureVisualEdit();
            selected.SetParameter(target, number);
            await PreviewChangeAsync(new(target.ObjectId, AnimationId: number, Frame: 0, Playing: true));
            await DraftChangedAsync();
        });
    }

    private Control BuildActorPreview(FieldEditorActor actor)
    {
        StackPanel preview = new() { Spacing = 7 };
        preview.Children.Add(Heading(T("Preview pose", "Предпросмотр позы")));
        if (inspected is not { } scene)
        {
            return preview;
        }
        ComboBox modelPicker = new() { ItemsSource = scene.Models.Select(model => new ModelChoice(model)).ToArray(), HorizontalAlignment = HorizontalAlignment.Stretch };
        modelPicker.SelectedItem = ((IEnumerable<ModelChoice>)modelPicker.ItemsSource).FirstOrDefault(choice => choice.Model.Id == actor.ModelId);
        ComboBox clips = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        void SetClips()
        {
            clips.ItemsSource = modelPicker.SelectedItem is ModelChoice choice ? choice.Model.AnimationFrames.Select((frames, index) => new ClipChoice(index, frames)).ToArray() : [];
            clips.SelectedItem = (clips.ItemsSource as ClipChoice[])?.FirstOrDefault(clip => clip.Id == actor.AnimationId);
            if (clips.SelectedIndex < 0 && clips.ItemCount > 0)
            {
                clips.SelectedIndex = 0;
            }
        }
        SetClips();
        modelPicker.SelectionChanged += (_, _) => SetClips();
        TextBox facing = IntegerBox(actor.Direction);
        preview.Children.Add(Labeled(T("Model", "Модель"), modelPicker));
        preview.Children.Add(Labeled(T("Clip", "Клип"), clips));
        preview.Children.Add(Labeled(T("Direction (0–255)", "Направление (0–255)"), facing));
        preview.Children.Add(Row(Action(T("Preview", "Показать"), async () =>
        {
            if (modelPicker.SelectedItem is ModelChoice model && clips.SelectedItem is ClipChoice clip)
            {
                await PreviewChangeAsync(new(actor.ObjectId, Direction: RequiredInt(facing.Text, 0, byte.MaxValue), ModelId: model.Model.Id, AnimationId: clip.Id, Frame: 0, Playing: true));
            }
        }), Action(T("Reset pose", "Сбросить позу"), async () =>
        {
            if (host is { } current)
            {
                await current.ClearPreviewAsync(lifetime.Token);
            }
        })));
        return preview;
    }

    private sealed record ModelChoice(FieldEditorModel Model)
    {
        public override string ToString() => $"{Model.Name} · {Model.Id}";
    }

    private sealed record ClipChoice(int Id, int Frames)
    {
        public override string ToString() => $"{Id} · {Frames}";
    }

    private Control BuildDialogueEditor(EditorDocument selected, EditorSite target, bool after = false)
    {
        StackPanel content = new() { Spacing = 7 };
        string[] attached = selected.ReadChanges(target.ScriptPointer).Where(change => change.Site == target).SelectMany(change => change.Edits).SelectMany(edit => edit.Actions).Select(action => action.Text).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        foreach (string key in attached)
        {
            content.Children.Add(Action(key, () => EditAuthoredDialogueAsync(key)));
        }
        EditorQuestion? question = selected.Question(target, selected.Field.Language, after);
        if (question is null)
        {
            if (!after)
            {
                content.Children.Add(Copy(selected.Line(target, selected.Field.Language)));
                content.Children.Add(Action(T("Edit dialogue", "Редактировать реплику"), () => EditDialogueAsync(target)));
            }
        }
        else
        {
            content.Children.Add(Heading(T("Question with two answers", "Вопрос с двумя ответами")));
            content.Children.Add(Copy(question.Prompt));
            content.Children.Add(Copy($"1. {question.First}\n{question.FirstReply.Replace("{Line}", "\n", StringComparison.Ordinal)}"));
            content.Children.Add(Copy($"2. {question.Second}\n{question.SecondReply.Replace("{Line}", "\n", StringComparison.Ordinal)}"));
        }
        content.Children.Add(Action(question is null ? T("Ask a question", "Задать вопрос") : T("Edit question and replies", "Изменить вопрос и ответы"), () => EditQuestionAsync(target, after)));
        return content;
    }

    private Task EditAuthoredDialogueAsync() => EditAuthoredDialogueAsync(null);

    private async Task EditAuthoredDialogueAsync(string? key)
    {
        EnsureVisualEdit();
        if (document is not { } selected || selected.Patch.Dialogue.Count == 0)
        {
            SetStatus(T("This field has no authored dialogue keys yet.", "В этом поле ещё нет авторских реплик."));
            return;
        }
        string[] keys = selected.Patch.Dialogue.Keys.Order(StringComparer.Ordinal).ToArray();
        ComboBox keyPicker = new() { ItemsSource = keys, SelectedIndex = key is null ? 0 : Array.IndexOf(keys, key), HorizontalAlignment = HorizontalAlignment.Stretch };
        TextBox language = new() { Text = selected.Field.Language };
        TextBox value = new() { AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MinHeight = 100 };
        void ReadCurrent()
        {
            if (keyPicker.SelectedItem is string chosen)
            {
                Dictionary<string, string> translations = selected.Patch.Dialogue[chosen];
                value.Text = translations.GetValueOrDefault(language.Text?.Trim() ?? "") ?? "";
            }
        }
        keyPicker.SelectionChanged += (_, _) => ReadCurrent();
        language.LostFocus += (_, _) => ReadCurrent();
        ReadCurrent();
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Dialogue key", "Ключ реплики"), keyPicker), Labeled(T("Language", "Язык"), language), Labeled(T("Text and native controls", "Текст и управляющие теги"), value));
        if (await EditorDialogs.FormAsync(this, text, T("Mod dialogue", "Реплики мода"), form, () => keyPicker.SelectedItem is string && !string.IsNullOrWhiteSpace(value.Text) && !string.IsNullOrWhiteSpace(language.Text)))
        {
            selected.SetAuthoredText((string)keyPicker.SelectedItem!, language.Text!.Trim(), value.Text!.Trim().ReplaceLineEndings("{Line}"));
            await DraftChangedAsync();
        }
    }

    private async Task EditDialogueAsync(EditorSite target)
    {
        EnsureVisualEdit();
        EditorDocument selected = document!;
        TextBox language = new() { Text = selected.Field.Language };
        TextBox value = new() { AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MinHeight = 75, Text = selected.Line(target, selected.Field.Language) };
        language.LostFocus += (_, _) => value.Text = selected.Line(target, language.Text?.Trim() ?? selected.Field.Language);
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Language", "Язык"), language), Labeled(T("Dialogue", "Реплика"), value));
        if (await EditorDialogs.FormAsync(this, text, T("Edit dialogue", "Редактировать реплику"), form, () => !string.IsNullOrWhiteSpace(value.Text) && !string.IsNullOrWhiteSpace(language.Text)))
        {
            selected.SetLine(target, language.Text!.Trim(), value.Text!.Trim().ReplaceLineEndings("{Line}"));
            await DraftChangedAsync();
        }
    }

    private async Task EditQuestionAsync(EditorSite target, bool after = false)
    {
        EnsureVisualEdit();
        EditorDocument selected = document!;
        TextBox language = new() { Text = selected.Field.Language };
        TextBox prompt = new();
        TextBox option1 = new();
        TextBox option2 = new();
        TextBox reply1 = new() { AcceptsReturn = true, MinHeight = 48 };
        TextBox reply2 = new() { AcceptsReturn = true, MinHeight = 48 };
        TextBox[] controls = [prompt, option1, option2, reply1, reply2];
        void Load()
        {
            string locale = language.Text?.Trim() ?? selected.Field.Language;
            EditorQuestion? existing = selected.Question(target, locale, after);
            if (existing is not null)
            {
                prompt.Text = existing.Prompt;
                option1.Text = existing.First;
                option2.Text = existing.Second;
                reply1.Text = existing.FirstReply.Replace("{Line}", "\n", StringComparison.Ordinal);
                reply2.Text = existing.SecondReply.Replace("{Line}", "\n", StringComparison.Ordinal);
            }
        }
        Load();
        language.LostFocus += (_, _) => Load();
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Language", "Язык"), language), Labeled(T("Question", "Вопрос"), prompt), Labeled(T("First option", "Первый вариант"), option1), Labeled(T("First reply", "Первый ответ"), reply1), Labeled(T("Second option", "Второй вариант"), option2), Labeled(T("Second reply", "Второй ответ"), reply2));
        if (await EditorDialogs.FormAsync(this, text, T("Question with two answers", "Вопрос с двумя ответами"), form, () => controls.All(control => !string.IsNullOrWhiteSpace(control.Text)) && !string.IsNullOrWhiteSpace(language.Text)))
        {
            selected.SetQuestion(target, language.Text!.Trim(), new(prompt.Text!.Trim(), option1.Text!.Trim(), option2.Text!.Trim(), reply1.Text!.Trim().ReplaceLineEndings("{Line}"), reply2.Text!.Trim().ReplaceLineEndings("{Line}")), after);
            questionAfter = after;
            await DraftChangedAsync();
        }
    }

    private void RefreshChanges()
    {
        changesBody.Children.Clear();
        if (document is not { } selected)
        {
            return;
        }
        IReadOnlyList<EditorChange> changes = selected.ReadChanges();
        foreach (EditorChange change in changes)
        {
            EditorHandler? owner = selected.Field.Handlers.FirstOrDefault(candidate => candidate.Pointer.Index == change.ScriptPointer);
            string label = ChangeName(change);
            if (owner is not null)
            {
                label += $" · {selected.Field.ObjectName(owner.ObjectId, text)}";
            }
            bool after = change.Edits.Any(edit => edit.Expect.Count == 0 && edit.Actions.Any(action => action.Opcode == "AASK"));
            Button choose = Action(label, () => SelectChangeAsync(owner, change.Site, after));
            choose.Content = new TextBlock { Text = label, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            choose.HorizontalContentAlignment = HorizontalAlignment.Left;
            choose.HorizontalAlignment = HorizontalAlignment.Stretch;
            if (site is not null && site == change.Site && questionAfter == after)
            {
                choose.Foreground = Accent;
            }
            Button remove = Action(T("Remove", "Убрать"), async () =>
            {
                EnsureVisualEdit();
                selected.Remove(change);
                if (site == change.Site && after)
                {
                    questionAfter = false;
                }
                await DraftChangedAsync();
            });
            Grid row = new() { ColumnDefinitions = new ColumnDefinitions("*,8,Auto") };
            AddToGrid(row, choose, 0, 0);
            AddToGrid(row, remove, 2, 0);
            changesBody.Children.Add(row);
        }
        foreach (FieldScriptVariableDeclaration variable in selected.Patch.Variables)
        {
            changesBody.Children.Add(Row(Action($"{VariableName(variable)} = {variable.Initial}", () => EditVariableAsync(variable)), Action(T("Remove", "Убрать"), async () =>
            {
                EnsureVisualEdit();
                selected.RemoveVariable(variable);
                await DraftChangedAsync();
            })));
        }
        AppendPresentationChanges(selected);
        AppendDecorationChanges(selected);
        if (changesBody.Children.Count == 0)
        {
            changesBody.Children.Add(Copy(T("Change an action's properties or add an edit.", "Измените свойства действия или добавьте правку.")));
        }
    }

    private string ChangeName(EditorChange change)
    {
        HashSet<string> opcodes = change.Edits.SelectMany(edit => edit.Actions).Select(action => action.Opcode).OfType<string>().ToHashSet(StringComparer.Ordinal);
        List<string> semantics = [];
        if (opcodes.Contains("AASK"))
        {
            semantics.Add(T("Ask a question", "Задать вопрос"));
        }
        if (opcodes.Contains("BATTLE"))
        {
            semantics.Add(T("Start a battle", "Запустить бой"));
        }
        if (opcodes.Contains("GETCARD"))
        {
            semantics.Add(T("Give a card", "Выдать карту"));
        }
        if (opcodes.Overlaps(["MAPJUMP", "MAPJUMP3", "MAPJUMP2"]))
        {
            semantics.Add(T("Transfer to another field", "Перейти в другое поле"));
        }
        if (opcodes.Overlaps(["HIDE", "UNUSE"]))
        {
            semantics.Add(T("Hide actor", "Скрыть объект"));
        }
        if (opcodes.Overlaps(["MOVE", "RMOVE", "FMOVE", "RFMOVE"]))
        {
            semantics.Add(T("Move actor", "Переместить объект"));
        }
        if (opcodes.Contains("SET3"))
        {
            semantics.Add(T("Place actor", "Разместить объект"));
        }
        if (opcodes.Contains("PCTURN"))
        {
            semantics.Add(T("Face the player", "Повернуться к игроку"));
        }
        if (semantics.Count > 0)
        {
            return string.Join(" · ", semantics);
        }
        if (change.Edits.Any(edit => edit.Actions.Any(action => action.Write is not null)))
        {
            return T("Set a variable", "Задать переменную");
        }
        if (change.Edits.Any(edit => edit.Actions.Any(action => action.Read is not null)))
        {
            return T("Apply a condition", "Применить условие");
        }
        if (change.Site is { Kind: EditorSiteKind.Move })
        {
            return T("Move the stopping point", "Перенести точку остановки");
        }
        return change.Site is { } target ? SiteName(target.Kind) : T("Source change", "Правка исходника");
    }

    private async Task SelectChangeAsync(EditorHandler? owner, EditorSite? target, bool after = false)
    {
        handler = owner;
        site = target;
        questionAfter = target is not null && after;
        selectedScene = null;
        browsingScenes = false;
        RefreshDocument();
        if (showingCode)
        {
            HighlightHandler();
        }
        await ProjectSiteAsync();
    }

    private string SiteName(EditorSiteKind kind) => kind switch
    {
        EditorSiteKind.Move => T("Route destination", "Цель маршрута"),
        EditorSiteKind.Follow => T("Move to party member", "Подойти к участнику отряда"),
        EditorSiteKind.Place => T("Actor placement", "Размещение объекта"),
        EditorSiteKind.Direction => T("Direction", "Направление"),
        EditorSiteKind.Turn => T("Turn", "Поворот"),
        EditorSiteKind.Model => T("Model", "Модель"),
        EditorSiteKind.Animation => T("Animation", "Анимация"),
        EditorSiteKind.Dialogue => T("Dialogue", "Реплика"),
        _ => T("Action", "Действие")
    };

    private async Task AddChangeAsync()
    {
        EnsureVisualEdit();
        if (document is not { } selected || handler is not { } owner)
        {
            return;
        }
        List<(string Title, Func<Task> Activate)> choices = [(T("Declare a variable", "Объявить переменную"), () => EditVariableAsync(null)), (T("Set a variable on entry", "Задать переменную при запуске"), () => ApplyVariableAsync(false))];
        if (site is not null)
        {
            choices.Add((T("Run this action conditionally", "Выполнять действие по условию"), () => ApplyVariableAsync(true)));
        }
        if (selected.Field.Sites.FirstOrDefault(candidate => candidate.ScriptPointer == owner.Pointer.Index && candidate.Kind == EditorSiteKind.Turn) is { } turn)
        {
            choices.Add((T("Face the player", "Повернуться к игроку"), async () =>
            {
                selected.TurnToPlayer(turn, Math.Clamp(selected.TurnFrames(turn), 1, byte.MaxValue));
                site = turn;
                questionAfter = false;
                await DraftChangedAsync();
            }));
        }
        if (site is { Kind: EditorSiteKind.Dialogue } dialogue)
        {
            choices.Add((T("Ask a question", "Задать вопрос"), () => EditQuestionAsync(dialogue)));
        }
        if (site is { } target && selected.Field.CanInsertAfter(target))
        {
            choices.Insert(0, (T("Ask a question after this action", "Задать вопрос после действия"), () => EditQuestionAsync(target, after: true)));
        }
        foreach (EditorSite candidate in selected.Field.Sites.Where(candidate => candidate.ScriptPointer == owner.Pointer.Index && candidate.Kind is EditorSiteKind.Move or EditorSiteKind.Place or EditorSiteKind.Model or EditorSiteKind.Animation).GroupBy(candidate => candidate.Kind).Select(group => group.First()))
        {
            choices.Add((SiteName(candidate.Kind), () => SelectChangeAsync(owner, candidate)));
        }
        ComboBox picker = new() { ItemsSource = choices.Select(choice => choice.Title).ToArray(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        if (await EditorDialogs.FormAsync(this, text, T("Add a mod change", "Добавить правку мода"), EditorDialogs.FormColumn(picker), () => picker.SelectedIndex >= 0))
        {
            await choices[picker.SelectedIndex].Activate();
        }
    }

    private string VariableName(FieldScriptVariableDeclaration variable) => $"{(variable.Scope == FieldScriptVariableScope.Global ? T("World", "Мир") : T("Field", "Поле"))} · {variable.Name}";

    private async Task EditVariableAsync(FieldScriptVariableDeclaration? existing)
    {
        EnsureVisualEdit();
        EditorDocument selected = document!;
        TextBox name = new() { Name = "VariableName", Text = existing?.Name ?? "", IsReadOnly = existing is not null };
        ComboBox scope = new() { Name = "VariableScope", ItemsSource = new[] { T("Field instance", "Экземпляр поля"), T("World", "Мир") }, SelectedIndex = existing?.Scope == FieldScriptVariableScope.Global ? 1 : 0, IsEnabled = existing is null };
        TextBox initial = IntegerBox(existing?.Initial ?? 0);
        initial.Name = "VariableInitial";
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Name", "Имя"), name), Labeled(T("Scope", "Область"), scope), Labeled(T("Initial value", "Начальное значение"), initial));
        if (await EditorDialogs.FormAsync(this, text, T("Named variable", "Именованная переменная"), form, () => !string.IsNullOrWhiteSpace(name.Text)))
        {
            string key = name.Text!.Trim();
            if (!FieldScriptVariableState.ValidName(key))
            {
                throw new ArgumentException(T("Start with a letter and use ASCII letters, digits or underscores for the variable name.", "Начните имя переменной с латинской буквы. Допускаются латинские буквы, цифры и подчёркивания."));
            }
            selected.Declare(new(key, scope.SelectedIndex == 1 ? FieldScriptVariableScope.Global : FieldScriptVariableScope.Field, RequiredInt(initial.Text, int.MinValue, int.MaxValue)));
            await DraftChangedAsync();
        }
    }

    private async Task ApplyVariableAsync(bool guard)
    {
        EnsureVisualEdit();
        EditorDocument selected = document!;
        if (selected.Patch.Variables.Count == 0)
        {
            await EditVariableAsync(null);
        }
        FieldScriptVariableDeclaration[] declarations = selected.Patch.Variables.ToArray();
        if (declarations.Length == 0)
        {
            return;
        }
        ComboBox variable = new() { ItemsSource = declarations.Select(VariableName).ToArray(), SelectedIndex = 0 };
        TextBox value = IntegerBox(0);
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Variable", "Переменная"), variable), Labeled(guard ? T("Runs when equal to", "Выполнять при значении") : T("Assigned value", "Присвоить значение"), value));
        if (await EditorDialogs.FormAsync(this, text, guard ? T("Action condition", "Условие действия") : T("Variable assignment", "Присваивание переменной"), form, () => variable.SelectedIndex >= 0))
        {
            FieldScriptVariableDeclaration declaration = declarations[variable.SelectedIndex];
            FieldScriptVariableRef reference = new(declaration.Scope, declaration.Name);
            int operand = RequiredInt(value.Text, -0x800000, 0x7FFFFF);
            if (guard && site is { } target)
            {
                selected.Guard(target, reference, operand);
            }
            else if (!guard && handler is { } owner)
            {
                selected.Assign(owner, reference, operand);
            }
            await DraftChangedAsync();
        }
    }

    private async Task InspectDependenciesAsync()
    {
        if (document is not { } selected || handler is not { } owner)
        {
            return;
        }
        IReadOnlyList<EditorDependency> dependencies = await Task.Run(() => selected.Field.Dependencies(owner), lifetime.Token);
        string description = dependencies.Count == 0 ? T("No external inputs were found in this handler's statically reachable code.", "В статически достижимом коде этого обработчика внешние данные не найдены.") : DependencyLabel(dependencies);
        if (await EditorDialogs.ConfirmAsync(this, text, T("Test inputs", "Входные данные теста"), description, T("Configure a test profile", "Настроить профиль теста")) && await EditProfileAsync(ActiveProfile, dependencies: dependencies) is { } profile)
        {
            RefreshProfiles(profile.Id);
            await ProfileChangedAsync();
        }
    }

    private Control BuildNumberEditor(string label, int current, int min, int max, Func<int, Task> apply)
    {
        TextBox value = IntegerBox(current);
        StackPanel column = new() { Spacing = 7 };
        column.Children.Add(Labeled(label, value));
        column.Children.Add(Action(T("Apply", "Применить"), () => apply(RequiredInt(value.Text, min, max))));
        return column;
    }

    private static TextBox IntegerBox(int value) => new() { Text = value.ToString(CultureInfo.InvariantCulture), MinWidth = 58 };
    private static StackPanel Labeled(string label, Control control) => new() { Spacing = 3, Children = { Copy(label), control } };
    private static int RequiredInt(string? text, int min, int max) => OptionalInt(text, min, max) ?? throw new ArgumentException("Supply a value.");
}
