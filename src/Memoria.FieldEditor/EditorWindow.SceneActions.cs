using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private static readonly string[] SceneLanguages = ["en", "de", "fr", "es", "it", "ja", "ru"];

    private async Task ComposeEpisodeAsync(EditorDocument selected, EditorHandler owner, EditorSceneStep? seed, FieldScriptEdit? previous = null)
    {
        EnsureVisualEdit();
        TextBox title = new() { Name = "SceneTitle", Text = previous?.Title ?? "" };
        IReadOnlyList<EditorSceneStep> steps = selected.Field.ReadSceneSteps(owner, owner.Script.Start + 1);
        EditorSceneStep[] anchors = steps.Where(step => selected.Field.IsAuthoringSpan(owner, step.Start, 0)).ToArray();
        TextBox operation = IntegerBox(previous?.Operation ?? seed?.Start ?? anchors.FirstOrDefault()?.Start ?? owner.Script.Start + 1);
        TextBox span = IntegerBox(previous?.Expect.Count ?? 0);
        operation.Name = "SceneAnchor";
        span.Name = "SceneSpan";
        ComboBox anchor = new() { ItemsSource = anchors.Select(SceneStepTitle).ToArray() };
        anchor.SelectionChanged += (_, _) =>
        {
            if (anchor.SelectedIndex >= 0)
            {
                operation.Text = anchors[anchor.SelectedIndex].Start.ToString(CultureInfo.InvariantCulture);
            }
        };
        TextBox body = ActionTextEditor(previous is null ? "" : EditorSceneActions.Format(previous.Actions, previous.AuthoringSource));
        body.Name = "SceneActions";
        TextBlock failure = Copy("");
        int committedAnchor = 0;
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Scene name", "Название сцены"), title), Labeled(T("Native anchor", "Действие-привязка"), anchor), Row(Labeled(T("Original operation", "Исходная операция"), operation), Labeled(T("Replace words (0 inserts)", "Заменить слов (0 — вставить)"), span)), BuildActionPalette(selected, body), body, failure);
        if (seed is not null)
        {
            form.Children.Insert(3, Row(Action(T("Before this action", "Перед действием"), () => SelectSpanAsync(seed.Start, 0)), Action(T("Replace this action", "Заменить действие"), () => SelectSpanAsync(seed.Start, seed.Operation - seed.Start + 1)), Action(T("After this action", "После действия"), () => SelectSpanAsync(seed.Operation + 1, 0))));
        }
        form.Children.Add(new Expander { Header = T("Scene command reference", "Справочник команд сцены"), Content = Copy(EditorSceneActions.Reference) });
        if (await EditorDialogs.FormAsync(this, text, previous is null ? T("Compose a scene", "Собрать сцену") : T("Edit a scene contribution", "Изменить вклад сцены"), form, Commit))
        {
            await DraftChangedAsync();
            if (CurrentWorkspace == EditorWorkspaceMode.Cutscene)
            {
                lastScene[selected.Field.Id] = AuthoredSceneKey(owner.Pointer.Index, committedAnchor);
                if (!string.IsNullOrEmpty(sceneSearch.Text))
                {
                    sceneSearch.Text = "";
                }
                else
                {
                    FillSceneEntries();
                }
            }
        }

        Task SelectSpanAsync(int pc, int count)
        {
            operation.Text = pc.ToString(CultureInfo.InvariantCulture);
            span.Text = count.ToString(CultureInfo.InvariantCulture);
            return Task.CompletedTask;
        }

        bool Commit()
        {
            try
            {
                string source = body.Text ?? "";
                committedAnchor = RequiredInt(operation.Text, 0, ushort.MaxValue);
                selected.SetEpisode(owner, committedAnchor, RequiredInt(span.Text, 0, 4096), title.Text ?? "", EditorSceneActions.Parse(source), previous, source);
                return true;
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException or OverflowException)
            {
                failure.Text = exception.Message;
                return false;
            }
        }
    }

    private Control BuildActionPalette(EditorDocument selected, TextBox body)
    {
        return Row(Action(T("Insert action…", "Добавить действие…"), () => AppendSceneActionAsync(selected, body)), Action(T("New dialogue key…", "Новый ключ реплики…"), () => ShowDialogueBankAsync(selected, null, (Window?)TopLevel.GetTopLevel(body) ?? this)));
    }

    private async Task AppendSceneActionAsync(EditorDocument selected, TextBox body)
    {
        string[] labels = [T("Say", "Сказать"), T("Ask a question", "Задать вопрос"), T("Move actor", "Переместить"), T("Turn to player", "Повернуться к игроку"), T("Wait", "Ждать"), T("Start battle", "Начать бой"), T("Give card", "Выдать карту"), T("Transfer to field", "Перейти на поле"), T("Change named variable", "Задать переменную"), T("Return player control", "Вернуть управление"), T("Request handler", "Вызвать обработчик")];
        ComboBox action = new() { ItemsSource = labels, SelectedIndex = 0 };
        StackPanel inputs = new() { Spacing = 6 };
        TextBlock failure = Copy("");
        List<TextBox> values = [];
        ComboBox? selection = null;
        string[] chosenKeys = [];
        action.SelectionChanged += (_, _) => Refresh();
        Refresh();
        Window owner = (Window?)TopLevel.GetTopLevel(body) ?? this;
        await EditorDialogs.FormAsync(owner, text, T("Scene action", "Действие сцены"), EditorDialogs.FormColumn(action, inputs, failure), Insert);

        void Refresh()
        {
            inputs.Children.Clear();
            values.Clear();
            selection = null;
            chosenKeys = [];
            switch (action.SelectedIndex)
            {
                case 0:
                case 1:
                    chosenKeys = selected.Patch.Dialogue.Keys.Order(StringComparer.Ordinal).ToArray();
                    Selection(T("Text key", "Ключ реплики"), chosenKeys);
                    if (action.SelectedIndex == 1)
                    {
                        Number(T("First answer line", "Первая строка ответа"), 1);
                        Number(T("Last answer line", "Последняя строка ответа"), 2);
                        Number(T("Initial cursor line", "Строка начального выбора"), 1);
                        Number(T("Cancel answer line", "Строка отмены"), 2);
                    }
                    break;
                case 2:
                    Number("X", 0);
                    Number("Y", 0);
                    Number("Z", 0);
                    Number(T("Stop distance", "Расстояние остановки"), 0);
                    break;
                case 3:
                case 4:
                    Number(T("Frames", "Кадры"), 12);
                    break;
                case 5:
                    Number(T("Formation number", "Номер формации"), 0);
                    Number(T("Native flags", "Нативные флаги"), 0);
                    break;
                case 6:
                    IReadOnlyList<string> cards = SourceCardNames();
                    if (cards.Count > 0)
                    {
                        Selection(T("Card", "Карта"), cards.Select((name, id) => $"{id} · {name}").ToArray());
                    }
                    else
                    {
                        Number(T("Card number", "Номер карты"), 0);
                    }
                    break;
                case 7:
                    Number(T("Destination field", "Поле назначения"), 0);
                    Number(T("Triangle", "Треугольник"), 0);
                    Number("X", 0);
                    Number("Y", 0);
                    Number("Z", 0);
                    Number(T("Direction (0–255)", "Направление (0–255)"), 0);
                    break;
                case 8:
                    chosenKeys = selected.Patch.Variables.Select(variable => $"{(variable.Scope == Memoria.FF8.Runtime.FieldScriptVariableScope.Global ? "global" : "field")} {variable.Name}").ToArray();
                    Selection(T("Variable", "Переменная"), selected.Patch.Variables.Select(VariableName).ToArray());
                    Number(T("Value", "Значение"), 1);
                    break;
                case 10:
                    EditorHandler[] destinations = selected.Field.Handlers.ToArray();
                    chosenKeys = destinations.Select(candidate => $"{candidate.ObjectId} {candidate.Slot}").ToArray();
                    Selection(T("Actor and handler", "Актёр и обработчик"), destinations.Select(candidate => $"{candidate.ObjectName} · {TriggerName(candidate)} · {candidate.Pointer.Index}").ToArray());
                    Number(T("Priority", "Приоритет"), 4);
                    ComboBox waiting = new() { Name = "SceneRequestWait", ItemsSource = new[] { T("Continue", "Продолжить"), T("Wait for the start", "Дождаться запуска"), T("Wait for return", "Дождаться возврата") }, SelectedIndex = 0 };
                    inputs.Children.Add(Labeled(T("Wait", "Ожидание"), waiting));
                    break;
            }
        }

        bool Insert()
        {
            try
            {
                string arguments = string.Join(' ', values.Select(value => RequiredInt(value.Text, -0x800000, 0x7FFFFF).ToString(CultureInfo.InvariantCulture)));
                string Picked() => selection is { SelectedIndex: >= 0 } ? chosenKeys[selection.SelectedIndex] : throw new InvalidDataException("Choose a declared text, variable or target before inserting the action.");
                string line = action.SelectedIndex switch
                {
                    0 => $"say {Picked()}",
                    1 => $"ask {Picked()} {arguments}",
                    2 => $"move {arguments}",
                    3 => $"face-player {arguments}",
                    4 => $"wait {arguments}",
                    5 => $"battle {arguments}",
                    6 => $"give-card {selection?.SelectedIndex.ToString(CultureInfo.InvariantCulture) ?? arguments}",
                    7 => $"transfer {arguments}",
                    8 => $"set {Picked()} {arguments}",
                    9 => "restore-input",
                    10 => $"request {RequestModeName()} {Picked()} {arguments}",
                    _ => throw new InvalidDataException("Choose an action.")
                };
                int cursor = body.CaretIndex;
                string before = body.Text ?? "";
                int newline = cursor < before.Length ? before.IndexOf('\n', cursor) : -1;
                int at = newline < 0 ? before.Length : newline + 1;
                string entry = (at > 0 && before[at - 1] != '\n' ? Environment.NewLine : "") + line + Environment.NewLine;
                body.Text = before.Insert(at, entry);
                body.CaretIndex = at + entry.Length;
                return true;
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException)
            {
                failure.Text = exception.Message;
                return false;
            }
        }

        string RequestModeName()
        {
            int kind = ((inputs.Children[^1] as Panel)?.Children[^1] as ComboBox)?.SelectedIndex ?? 0;
            return kind switch { 1 => "started", 2 => "returned", _ => "try" };
        }

        void Number(string label, int value)
        {
            TextBox input = IntegerBox(value);
            values.Add(input);
            inputs.Children.Add(Labeled(label, input));
        }

        void Selection(string name, string[] items)
        {
            selection = new ComboBox { ItemsSource = items, SelectedIndex = 0 };
            inputs.Children.Add(Labeled(name, selection));
        }
    }

    private async Task OpenDialogueBankAsync(EditorDocument selected)
    {
        string[] keys = selected.Patch.Dialogue.Keys.Order(StringComparer.Ordinal).ToArray();
        if (keys.Length == 0)
        {
            await ShowDialogueBankAsync(selected, null, this);
            await DraftChangedAsync();
            return;
        }
        ComboBox picker = new() { ItemsSource = keys.Prepend(T("New key", "Новый ключ")).ToArray(), SelectedIndex = 0 };
        if (await EditorDialogs.FormAsync(this, text, T("Mod dialogue", "Реплики мода"), EditorDialogs.FormColumn(picker), () => picker.SelectedIndex >= 0))
        {
            await ShowDialogueBankAsync(selected, picker.SelectedIndex == 0 ? null : keys[picker.SelectedIndex - 1], this);
            await DraftChangedAsync();
        }
    }

    private async Task ShowDialogueBankAsync(EditorDocument selected, string? key, Window owner)
    {
        EnsureVisualEdit();
        TextBox name = new() { Name = "DialogueKey", Text = key ?? "", IsReadOnly = key is not null };
        Dictionary<string, string>? previous = key is null ? null : selected.Patch.Dialogue.GetValueOrDefault(key);
        Dictionary<string, TextBox> editors = SceneLanguages.ToDictionary(language => language, language => new TextBox { Name = $"Dialogue_{language}", AcceptsReturn = true, MinHeight = 62, TextWrapping = TextWrapping.Wrap, Text = previous?.GetValueOrDefault(language)?.Replace("{Line}", "\n", StringComparison.Ordinal).Replace("{End}", "", StringComparison.Ordinal) ?? "" });
        TextBlock failure = Copy("");
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Stable text key", "Постоянный ключ текста"), name), Copy(T("Use one line per option for a question. The question command links an explicit range of answer lines.", "Для вопроса пишите каждый ответ на отдельной строке. Команда вопроса связывает выбранные строки ответов.")));
        foreach (var (language, editor) in editors)
        {
            form.Children.Add(Labeled(language.ToUpperInvariant(), editor));
        }
        form.Children.Add(failure);
        await EditorDialogs.FormAsync(owner, text, T("Dialogue translations", "Переводы реплики"), form, () =>
        {
            try
            {
                string id = name.Text?.Trim() ?? "";
                if (previous is null && selected.Patch.Dialogue.ContainsKey(id))
                {
                    throw new InvalidDataException($"A text key '{id}' already exists.");
                }
                Dictionary<string, string> entries = previous is null ? new(StringComparer.OrdinalIgnoreCase) : new(previous, StringComparer.OrdinalIgnoreCase);
                foreach (var (language, editor) in editors)
                {
                    entries[language] = editor.Text ?? "";
                }
                selected.SetDialogueBank(id, entries);
                return true;
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException)
            {
                failure.Text = exception.Message;
                return false;
            }
        });
    }

    private Task OpenSceneVariablesAsync(EditorDocument selected) => EditVariableAsync(null);

    private IReadOnlyList<string> SourceCardNames()
    {
        try
        {
            return assets is null ? [] : TripleTriadCatalog.Load(NativeMenuTables.Read(assets.Resources)).Names;
        }
        catch (Exception exception) when (exception is FileNotFoundException or NotSupportedException or InvalidDataException)
        {
            return [];
        }
    }

    private static TextBox ActionTextEditor(string source)
    {
        return new() { Text = source, AcceptsReturn = true, AcceptsTab = true, MinWidth = 570, MinHeight = 170, MaxHeight = 320, FontFamily = new FontFamily("Consolas, Menlo, monospace"), TextWrapping = TextWrapping.NoWrap };
    }
}
