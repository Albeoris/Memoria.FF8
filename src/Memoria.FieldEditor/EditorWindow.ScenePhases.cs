using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private IReadOnlyList<EditorSceneStep> DrawSceneRoles(EditorDocument selected, EditorScene scene, IReadOnlyList<EditorSceneStep> entry, IReadOnlyList<EditorSceneStep> visible, HashSet<EditorHandler> roles, EditorSceneStep? question)
    {
        int answerEnd = question?.Operation ?? int.MaxValue;
        if (question?.Choice is { Count: 4 } range && range[0] <= range[1] && range[1] - range[0] < 8)
        {
            IReadOnlySet<int>[] paths = Enumerable.Range(range[0], range[1] - range[0] + 1).Select(value => selected.Field.ReadChoiceOutcome(scene, question, value)).OfType<IReadOnlySet<int>>().ToArray();
            if (paths.Length > 1)
            {
                answerEnd = entry.Where(step => paths.Any(path => path.Contains(step.Operation)) && !paths.All(path => path.Contains(step.Operation)))
                    .Select(step => step.Operation).DefaultIfEmpty(answerEnd).Max();
            }
        }

        int end = entry.FirstOrDefault(step => step.Kind is EditorSceneStepKind.RestoreInput or EditorSceneStepKind.Transfer)?.Operation ?? int.MaxValue;
        int Phase(EditorSceneStep step)
        {
            if (step.Operation >= end || question is not null && step.Operation > answerEnd)
            {
                return 2;
            }
            return question is not null && step.Operation > question.Operation ? 1 : 0;
        }

        var scripts = new Dictionary<EditorHandler, IReadOnlyList<EditorSceneStep>> { [scene.Entry] = visible.ToArray() };
        var phases = new Dictionary<EditorHandler, int>();
        Queue<(EditorSceneStep Step, int Phase)> calls = new(visible.Select(step => (step, Phase(step))));
        while (calls.TryDequeue(out var item))
        {
            if (item.Step.Recipient is not { } target || !scene.Participants.Contains(target) || scripts.ContainsKey(target))
            {
                continue;
            }
            roles.Add(target);
            phases.Add(target, item.Phase);
            scripts.Add(target, selected.Field.ReadSceneSteps(scene, target));
            foreach (EditorSceneStep step in scripts[target])
            {
                calls.Enqueue((step, item.Phase));
            }
        }
        foreach (EditorHandler role in roles.Where(role => !scripts.ContainsKey(role)))
        {
            phases[role] = question is null ? 0 : 1;
            scripts[role] = selected.Field.ReadSceneSteps(scene, role);
        }

        Grid matrix = PhaseGrid(question is null ? T("Scene actions", "Действия") : T("Conversation", "Разговор"), T("After the answer", "После ответа"), T("Exit and completion", "Выход и завершение"));
        var actors = scripts.GroupBy(script => script.Key.ObjectId);
        foreach (var actor in actors)
        {
            EditorHandler[] handlers = actor.Select(script => script.Key).ToArray();
            int row = AddActorRow(matrix, handlers[0].ObjectName);
            var groups = actor.SelectMany(script => script.Value.Select(step => (Step: step, Phase: script.Key == scene.Entry ? Phase(step) : phases[script.Key]))).ToLookup(item => item.Phase, item => item.Step);
            var authored = selected.ActiveEdits.Where(edit => edit.Title is not null && handlers.Any(owner => owner.Pointer.Index == edit.ScriptPointer && (owner != scene.Entry
                || edit.Operation >= scene.Start && (scene.Exits.Count == 0 || edit.Operation <= scene.Exits.Max())))).ToLookup(edit => edit.ScriptPointer != scene.Entry.Pointer.Index ? phases[handlers.First(owner => owner.Pointer.Index == edit.ScriptPointer)]
                    : Phase(visible.FirstOrDefault(step => step.Operation >= edit.Operation) ?? new(scene.Entry, edit.Operation, edit.Operation, EditorSceneStepKind.Native)));
            for (int phase = 0; phase < 3; phase++)
            {
                EditorSceneStep[] steps = groups[phase].ToArray();
                FieldScriptEdit[] edits = authored[phase].ToArray();
                if (steps.Length == 0 && edits.Length == 0)
                {
                    continue;
                }
                string summary = SummarizePhase(selected, steps, edits);
                AddCell(matrix, PhaseButton(summary, () =>
                {
                    sceneInspector.Children.Clear();
                    sceneInspector.Children.Add(Heading(handlers[0].ObjectName));
                    foreach (FieldScriptEdit edit in edits)
                    {
                        EditorHandler owner = selected.Field.Handlers[edit.ScriptPointer];
                        sceneInspector.Children.Add(Action(edit.Title!, () => ComposeEpisodeAsync(selected, owner, null, edit)));
                    }
                    if (steps.Length > 0)
                    {
                        sceneInspector.Children.Add(SceneStepDetails(selected, steps));
                    }
                    return Task.CompletedTask;
                }), row, phase + 1);
            }
        }
        sceneBody.Children.Add(matrix);
        return scripts.Values.SelectMany(steps => steps).ToArray();
    }

    private string SummarizePhase(EditorDocument selected, EditorSceneStep[] steps, FieldScriptEdit[] edits)
    {
        if (edits.Length > 0)
        {
            return string.Join("\n", edits.Select(edit => edit.Title).Take(2));
        }
        string[] important = steps.Where(step => step.Kind is EditorSceneStepKind.Choice or EditorSceneStepKind.Request or EditorSceneStepKind.RestoreInput or EditorSceneStepKind.Transfer or EditorSceneStepKind.Battle or EditorSceneStepKind.Card)
            .Select(step => step.Kind == EditorSceneStepKind.Choice && steps.Any(item => item.Kind == EditorSceneStepKind.Dialogue) ? T("Conversation and choice", "Разговор и выбор") : SceneStepTitle(step)).ToArray();
        if (important.Length > 0)
        {
            return string.Join("\n", important.Take(3));
        }
        string[] descriptions = steps.Where(step => step.Kind is EditorSceneStepKind.Dialogue or EditorSceneStepKind.Move or EditorSceneStepKind.Animation or EditorSceneStepKind.Hide or EditorSceneStepKind.Show)
            .Select(step => step.Message is int id ? ShortLine(SceneMessagePreview(ReadOriginalMessage(selected, id)), 44) : SceneStepTitle(step)).Take(2).ToArray();
        return descriptions.Length > 0 ? string.Join("\n", descriptions) : T("Scene setup", "Настройка сцены");
    }

    private void DrawAuthoredScene(EditorDocument selected, EditorScene scene, FieldScriptEdit edit, int? focusLine)
    {
        if (selected.OriginalQuestion(edit) is { } original && selected.ExtendedChoice(original) is { } extension)
        {
            sceneBody.Children.Add(Heading(extension.Label));
            if (extension.Reply.Length > 0)
            {
                sceneBody.Children.Add(Copy(extension.Reply));
            }
            foreach (string phrase in BranchTitles(selected, EditorSceneSyntax.Read(extension.Actions)))
            {
                sceneBody.Children.Add(Copy(phrase));
            }
            sceneBody.Children.Add(Copy(ChoiceEndings(selected, original)[(int)extension.Ending]));
            InspectSceneStep(selected, original);
            return;
        }
        EditorSceneSyntax syntax = EditorSceneSyntax.ForActions(edit.Actions, edit.AuthoringSource);
        EditorSceneCommand[] commands = syntax.Commands;
        int[] questions = Enumerable.Range(0, commands.Length).Where(index => commands[index].Words[0] == "ask").ToArray();
        var key = (selected.Field.Id, scene.Key);
        int focus = Array.FindIndex(commands, command => command.Line == focusLine);
        int ask = focus < 0
            ? questions.FirstOrDefault(index => commands[index].Line == selectedQuestionLines.GetValueOrDefault(key, -1), -1)
            : questions.LastOrDefault(index => index <= focus, -1);
        if (ask < 0)
        {
            ask = questions.FirstOrDefault(-1);
        }
        if (ask >= 0)
        {
            selectedQuestionLines[key] = commands[ask].Line;
        }
        if (questions.Length > 1)
        {
            string[] prompts = questions.Select(index => $"#{commands[index].Line + 1} · {ShortLine(AuthoredMessage(selected, commands[index].Words[1]), 44)}").ToArray();
            ComboBox questionPicker = new() { Name = "SceneQuestion", ItemsSource = prompts, SelectedIndex = Array.IndexOf(questions, ask) };
            questionPicker.SelectionChanged += (_, _) =>
            {
                if (questionPicker.SelectedIndex >= 0)
                {
                    ChangeSceneSelection(() => SelectQuestion(questions[questionPicker.SelectedIndex]));
                }
            };
            sceneBody.Children.Add(Labeled(T("Question", "Вопрос"), questionPicker));
        }
        string[] options = ask >= 0 ? AuthoredOptions(selected, commands[ask].Words).ToArray() : [];
        EditorChoicePath[] routes = options.Select((_, index) => EditorChoicePath.Trace(syntax, ask, index)).ToArray();
        int active = sceneBranches.GetValueOrDefault(key) ?? -1;
        if ((uint)active >= routes.Length)
        {
            active = -1;
        }
        EditorChoicePath path = active < 0 ? EditorChoicePath.Trace(syntax, ask, null) : routes[active];
        int answerEnd = routes.Length > 1 ? Enumerable.Range(ask + 1, commands.Length - ask - 1).Where(index => routes.Any(route => route.Visible.Contains(index)) && !routes.All(route => route.Visible.Contains(index))).DefaultIfEmpty(ask).Max() : commands.Length;
        int end = ask < 0 ? Array.FindIndex(commands, command => command.Words[0] is "restore-input" or "transfer") : -1;
        if (options.Length > 1)
        {
            ComboBox picker = new() { Name = "SceneChoicePath", ItemsSource = options.Prepend(T("All branches", "Все ветки")).ToArray(), SelectedIndex = active + 1 };
            picker.SelectionChanged += (_, _) => ChangeSceneSelection(() =>
            {
                sceneBranches[key] = picker.SelectedIndex - 1;
                DrawScene(scene, edit);
            });
            sceneBody.Children.Add(Labeled(T("Choice path", "Ветка ответа"), picker));
        }
        if (path.Uncertain.Count > 0)
        {
            sceneBody.Children.Add(Copy(T("◇ Depends on game state or another choice. Both possible paths are shown in script order.", "◇ Зависит от состояния игры или другого выбора. Показаны обе возможные ветки в порядке сценария.")));
        }
        Grid matrix = PhaseGrid(ask >= 0 ? T("Conversation", "Разговор") : T("Scene actions", "Действия"), T("After the answer", "После ответа"), T("Exit and completion", "Выход и завершение"));
        int row = AddActorRow(matrix, scene.Entry.ObjectName);
        var groups = commands.Select((command, index) => (command.Words, Index: index)).Where(item => path.Visible.Contains(item.Index))
            .ToLookup(item => item.Index > answerEnd || end >= 0 && item.Index >= end ? 2 : ask >= 0 && item.Index > ask ? 1 : 0);
        for (int phase = 0; phase < 3; phase++)
        {
            StackPanel cells = new() { Spacing = 5 };
            var visible = groups[phase].Where(item => active < 0 || !path.Decisions.Contains(item.Index) || EditorChoicePath.Compare(active, item.Words[1], int.Parse(item.Words[2], CultureInfo.InvariantCulture)));
            foreach (var group in visible.GroupBy(item => questions.LastOrDefault(index => index <= item.Index, -1)))
            {
                string[] phrases = group.Select(item => AuthoredActionTitle(selected, item.Words, item.Index, path, options)).ToArray();
                string summary = string.Join("\n", phrases);
                Button cell = PhaseButton(summary, () =>
                {
                    if (group.Key >= 0 && group.Key != ask)
                    {
                        SelectQuestion(group.Key);
                    }
                    else
                    {
                        Inspect(phrases, commands[group.First().Index].Line);
                    }
                    return Task.CompletedTask;
                });
                cell.Content = new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap };
                cells.Children.Add(cell);
            }
            if (cells.Children.Count > 0)
            {
                AddCell(matrix, cells, row, phase + 1);
            }
        }
        sceneBody.Children.Add(matrix);
        foreach (FieldScriptActor npc in selected.SceneNpcs(scene, new HashSet<EditorHandler>(), null))
        {
            sceneBody.Children.Add(BuildNpcRow(npc));
        }
        Inspect(focus >= 0 ? [AuthoredActionTitle(selected, commands[focus].Words, focus, path, options)] : [], focusLine);

        void SelectQuestion(int index)
        {
            sceneBranches.Remove(key);
            DrawScene(scene, edit, commands[index].Line);
        }

        void Inspect(IReadOnlyList<string> phrases, int? line)
        {
            int questionLine = ask >= 0 ? commands[ask].Line : 0;
            InspectAuthoredScene(selected, scene, edit, syntax, phrases, options, ask >= 0 ? commands[ask].Words[1] : null, questionLine, line ?? questionLine);
        }
    }

    private void InspectAuthoredScene(EditorDocument selected, EditorScene scene, FieldScriptEdit edit, EditorSceneSyntax syntax, IReadOnlyList<string> phrases, IReadOnlyList<string> options, string? question, int questionLine, int line)
    {
        sceneInspector.Children.Clear();
        sceneInspector.Children.Add(Heading(edit.Title!));
        if (question is not null)
        {
            sceneInspector.Children.Add(Copy(AuthoredMessage(selected, question)));
            if (EditorQuestionBlock.Read(syntax, question, AuthoredMessage(selected, question), questionLine) is { } block)
            {
                sceneInspector.Children.Add(Action(T("Edit question and answers…", "Изменить вопрос и ответы…"), () => EditQuestionBlockAsync(selected, scene, edit, block)));
            }
            sceneInspector.Children.Add(Action(T("Edit text", "Изменить реплику"), async () =>
            {
                await ShowDialogueBankAsync(selected, question, this);
                await DraftChangedAsync();
            }));
            foreach (string option in options)
            {
                sceneInspector.Children.Add(Copy(option));
            }
        }
        foreach (string phrase in phrases)
        {
            sceneInspector.Children.Add(Copy(phrase));
        }
        sceneInspector.Children.Add(Action(T("Edit scene…", "Изменить сцену…"), () => ComposeEpisodeAsync(selected, scene.Entry, null, edit)));
        sceneInspector.Children.Add(Action(T("Code", "Код"), () => OpenAuthoredCodeAsync(scene.Entry, edit, line)));
    }

    private string AuthoredActionTitle(EditorDocument selected, string[] words, int index, EditorChoicePath path, string[] options)
    {
        if (path.Decisions.Contains(index) && options.Length > 0)
        {
            int expected = int.Parse(words[2], CultureInfo.InvariantCulture);
            string[] answers = options.Where((_, answer) => EditorChoicePath.Compare(answer, words[1], expected)).ToArray();
            return T("If the answer is ", "Если ответ ") + (answers.Length == 0 ? T("outside the listed answers", "вне списка") : string.Join(" / ", answers));
        }
        return (path.Uncertain.Contains(index) ? "◇ " : "") + AuthoredStepTitle(selected, words);
    }

    private string AuthoredStepTitle(EditorDocument selected, string[] words)
    {
        string Target(string label)
        {
            if (label.Split('_') is not [var kind, var id, var branch] || !Guid.TryParseExact(id, "N", out _))
            {
                return label;
            }
            return (kind, branch) switch
            {
                ("question", "end") => T("After the question", "После вопроса"),
                ("question", _) => T("Next answer", "Следующий ответ"),
                ("battle", "defeat") => T("Check defeat", "Проверка поражения"),
                ("battle", "escape") => T("Check retreat", "Проверка отступления"),
                ("card", "failed") => T("Card unavailable", "Карта недоступна"),
                ("state", "else") => T("Otherwise", "Иначе"),
                (_, "done") => T("Continue", "Продолжить"),
                _ => label
            };
        }

        string NamedState(int index)
        {
            FieldScriptVariableScope scope = words[1] == "global" ? FieldScriptVariableScope.Global : FieldScriptVariableScope.Field;
            FieldScriptVariableDeclaration? variable = selected.Patch.Variables.FirstOrDefault(item => item.Scope == scope && item.Name == words[2]);
            string value = variable?.States?.GetValueOrDefault(int.Parse(words[index], CultureInfo.InvariantCulture)) ?? words[index];
            string comparison = index == 3 ? "=" : words[3] switch { "eq" => "=", "ne" => "≠", "gt" => ">", "ge" => "≥", "lt" => "<", "le" => "≤", _ => words[3] };
            string name = variable is null ? $"{words[1]} {words[2]}" : VariableName(variable);
            return $"{name} {comparison} {value}";
        }

        string Condition(int first) => string.Join(" ", words.Skip(first).SkipLast(1)) + T(" · otherwise → ", " · иначе → ") + Target(words[^1]);
        return words[0] switch
        {
            "ask" => T("Ask a question", "Задать вопрос") + " · " + ShortLine(AuthoredMessage(selected, words[1]), 44),
            "say" => ShortLine(AuthoredMessage(selected, words[1]), 52),
            "move" => T("Move along the route", "Пройти по маршруту") + " · " + string.Join(", ", words.Skip(1).Take(3)),
            "if-variable" => T("Check variable ", "Проверка переменной ") + NamedState(4) + T(" · otherwise → ", " · иначе → ") + Target(words[^1]),
            "if-memory" => T("Check memory ", "Проверка памяти ") + Condition(1),
            "if-result" => T("Check result ", "Проверка результата ") + Condition(1),
            "set" => T("Set ", "Установить ") + NamedState(3),
            "write" => T("Write state ", "Записать состояние ") + $"{words[1]} {words[2]}",
            "read" => T("Read state ", "Прочитать состояние ") + $"{words[1]} {words[2]}",
            "wait" => T("Wait · frames ", "Ждать · кадров ") + words[1],
            "jump" => "→ " + Target(words[1]),
            "branch" => T("If false → ", "Если нет → ") + Target(words[1]),
            "label" => "▸ " + Target(words[1]),
            "stop" => T("Stop this handler", "Остановить обработчик"),
            "return" => T("Return from handler", "Вернуться из обработчика"),
            "lock-input" => T("Lock player control", "Ограничить управление"),
            "face-player" => T("Turn to player", "Повернуться к игроку"),
            "hide" => T("Hide actor", "Скрыть актёра"),
            "show" => T("Show actor", "Показать актёра"),
            "transfer" => T("Go to field", "Перейти на поле") + " " + words[1],
            "battle" => T("Start battle", "Начать бой") + " " + words[1],
            "give-card" => T("Give card", "Выдать карту") + " " + words[1],
            "restore-input" => T("Return player control", "Вернуть управление игроку"),
            "request" or "request-actor" => RequestTitle(words[1] switch { "started" => EditorRequestWait.Started, "returned" => EditorRequestWait.Returned, "shared" => EditorRequestWait.SharedCall, _ => EditorRequestWait.Continue },
                words[0] == "request-actor" ? words[2] : int.TryParse(words[2], out int id) ? selected.Field.Handlers.FirstOrDefault(handler => handler.ObjectId == id)?.ObjectName : null),
            _ => string.Join(" ", words)
        };
    }

    private string AuthoredMessage(EditorDocument selected, string key)
    {
        if (!selected.Patch.Dialogue.TryGetValue(key, out Dictionary<string, string>? translations))
        {
            return key;
        }
        string language = selected.Field.Language == "jp" ? "ja" : selected.Field.Language;
        return (translations.GetValueOrDefault(language) ?? translations.GetValueOrDefault("en") ?? translations.Values.FirstOrDefault() ?? key)
            .Replace("{Line}", "\n", StringComparison.Ordinal).Replace("{End}", "", StringComparison.Ordinal);
    }

    private IEnumerable<string> AuthoredOptions(EditorDocument selected, string[] words)
    {
        if (words.Length < 6 || !int.TryParse(words[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int first)
            || !int.TryParse(words[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int last) || first < 0 || last < first || last > byte.MaxValue)
        {
            yield break;
        }
        string[] lines = AuthoredMessage(selected, words[1]).Split('\n');
        for (int index = first; index <= last; index++)
        {
            yield return lines.ElementAtOrDefault(index) ?? T("Missing answer text", "Нет текста ответа");
        }
    }

    private string RequestTitle(EditorSceneStep step) => RequestTitle(step.Request, step.Recipient?.ObjectName);

    private string RequestTitle(EditorRequestWait? request, string? recipient)
    {
        string wait = request switch
        {
            EditorRequestWait.Started => T("wait for start", "ждать запуска"),
            EditorRequestWait.Returned => T("wait for completion", "ждать завершения"),
            EditorRequestWait.SharedCall => T("shared handler", "общий обработчик"),
            _ => T("continue in parallel", "продолжить параллельно")
        };
        return $"{recipient ?? T("Request", "Запрос")} · {wait}";
    }

    private Grid PhaseGrid(string start, string answer, string end)
    {
        Grid matrix = new() { ColumnDefinitions = new("Auto,*,*,*"), ColumnSpacing = 6, RowSpacing = 6 };
        matrix.RowDefinitions.Add(new(GridLength.Auto));
        AddCell(matrix, Copy(T("Actors", "Участники")), 0, 0);
        AddCell(matrix, Copy(start), 0, 1);
        AddCell(matrix, Copy(answer), 0, 2);
        AddCell(matrix, Copy(end), 0, 3);
        return matrix;
    }

    private int AddActorRow(Grid matrix, string actor)
    {
        int row = matrix.RowDefinitions.Count;
        matrix.RowDefinitions.Add(new(GridLength.Auto));
        AddCell(matrix, new TextBlock { Text = actor, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 6, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 130 }, row, 0);
        return row;
    }

    private Button PhaseButton(string title, Func<Task> command)
    {
        Button button = Action(title, command);
        button.Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, MaxLines = 4, TextTrimming = TextTrimming.CharacterEllipsis };
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        return button;
    }

    private static void AddCell(Grid matrix, Control content, int row, int column)
    {
        Grid.SetRow(content, row);
        Grid.SetColumn(content, column);
        matrix.Children.Add(content);
    }

    private static string ShortLine(string text, int limit)
    {
        string line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        return line.Length > limit ? line[..limit] + "…" : line;
    }
}
