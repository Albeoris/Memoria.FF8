using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Memoria.FF8.Mods;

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
            .Select(step => step.Kind == EditorSceneStepKind.Choice && steps.Any(item => item.Kind == EditorSceneStepKind.Dialogue) ? T("Conversation and choice", "Разговор и выбор") : SceneStepTitle(step)).Distinct().ToArray();
        if (important.Length > 0)
        {
            return string.Join("\n", important.Take(3));
        }
        string[] descriptions = steps.Where(step => step.Kind is EditorSceneStepKind.Dialogue or EditorSceneStepKind.Move or EditorSceneStepKind.Animation or EditorSceneStepKind.Hide or EditorSceneStepKind.Show)
            .Select(step => step.Message is int id ? ShortLine(SceneMessagePreview(ReadOriginalMessage(selected, id)), 44) : SceneStepTitle(step)).Distinct().Take(2).ToArray();
        return descriptions.Length > 0 ? string.Join("\n", descriptions) : T("Scene setup", "Настройка сцены");
    }

    private void DrawAuthoredScene(EditorDocument selected, EditorScene scene, FieldScriptEdit edit)
    {
        string[][] lines = EditorSceneActions.Format(edit.Actions, edit.AuthoringSource).Split('\n')
            .Select(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Where(words => words.Length > 0 && !words[0].StartsWith('#')).ToArray();
        int ask = Array.FindIndex(lines, words => words[0] == "ask");
        string[] options = ask >= 0 ? AuthoredOptions(selected, lines[ask]).ToArray() : [];
        IReadOnlySet<int>[] routes = options.Select((_, index) => AuthoredAnswerPath(lines, ask, index)).OfType<IReadOnlySet<int>>().ToArray();
        var key = (selected.Field.Id, scene.Key);
        int active = sceneBranches.GetValueOrDefault(key) ?? -1;
        int answerEnd = routes.Length > 1 ? Enumerable.Range(ask + 1, lines.Length - ask - 1).Where(index => routes.Any(path => path.Contains(index)) && !routes.All(path => path.Contains(index))).DefaultIfEmpty(ask).Max() : lines.Length;
        int end = ask < 0 ? Array.FindIndex(lines, words => words[0] is "restore-input" or "transfer") : -1;
        if (routes.Length == options.Length && options.Length > 1)
        {
            ComboBox path = new() { ItemsSource = options.Prepend(T("All branches", "Все ветки")).ToArray(), SelectedIndex = active + 1 };
            path.SelectionChanged += (_, _) =>
            {
                sceneBranches[key] = path.SelectedIndex - 1;
                DrawScene(scene, edit);
            };
            sceneBody.Children.Add(Labeled(T("Choice path", "Ветка ответа"), path));
        }
        Grid matrix = PhaseGrid(ask >= 0 ? T("Conversation", "Разговор") : T("Scene actions", "Действия"), T("After the answer", "После ответа"), T("Exit and completion", "Выход и завершение"));
        int row = AddActorRow(matrix, scene.Entry.ObjectName);
        var groups = lines.Select((words, index) => (Words: words, Index: index)).Where(item => active < 0 || active >= routes.Length || routes[active].Contains(item.Index))
            .ToLookup(item => item.Index > answerEnd || end >= 0 && item.Index >= end ? 2 : ask >= 0 && item.Index > ask ? 1 : 0);
        for (int phase = 0; phase < 3; phase++)
        {
            var actions = groups[phase].Select(item => (Command: item.Words[0], Title: AuthoredStepTitle(selected, item.Words))).Where(item => item.Title is not null).ToArray();
            string[] phrases = actions.Select(item => item.Title!).Distinct().ToArray();
            if (phrases.Length == 0 && phase != 0)
            {
                continue;
            }
            string? ending = actions.FirstOrDefault(item => item.Command == "transfer").Title;
            string summary = phrases.Length == 0 ? T("Edited source", "Изменённый исходник") : string.Join("\n", ending is null ? phrases.Take(3) : phrases.Take(2).Append(ending).Distinct());
            AddCell(matrix, PhaseButton(summary, () =>
            {
                InspectAuthoredScene(selected, scene, edit, phrases, options, ask >= 0 ? lines[ask][1] : null);
                return Task.CompletedTask;
            }), row, phase + 1);
        }
        sceneBody.Children.Add(matrix);
        foreach (FieldScriptActor npc in selected.SceneNpcs(scene, new HashSet<EditorHandler>(), null))
        {
            sceneBody.Children.Add(BuildNpcRow(npc));
        }
        InspectAuthoredScene(selected, scene, edit, [], options, ask >= 0 ? lines[ask][1] : null);
    }

    private void InspectAuthoredScene(EditorDocument selected, EditorScene scene, FieldScriptEdit edit, IReadOnlyList<string> phrases, IReadOnlyList<string> options, string? question)
    {
        sceneInspector.Children.Clear();
        sceneInspector.Children.Add(Heading(edit.Title!));
        if (question is not null)
        {
            sceneInspector.Children.Add(Copy(AuthoredMessage(selected, question)));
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
        sceneInspector.Children.Add(Action(T("Code", "Код"), () => OpenCodeAsync(scene.Entry, edit.Operation)));
    }

    private string? AuthoredStepTitle(EditorDocument selected, string[] words)
    {
        return words[0] switch
        {
            "ask" => T("Ask a question", "Задать вопрос") + " · " + ShortLine(AuthoredMessage(selected, words[1]), 44),
            "say" => ShortLine(AuthoredMessage(selected, words[1]), 52),
            "move" => T("Move along the route", "Пройти по маршруту"),
            "transfer" => T("Go to field", "Перейти на поле") + " " + words[1],
            "battle" => T("Start battle", "Начать бой") + " " + words[1],
            "give-card" => T("Give card", "Выдать карту") + " " + words[1],
            "restore-input" => T("Return player control", "Вернуть управление игроку"),
            "request" or "request-actor" => RequestTitle(words[1] switch { "started" => EditorRequestWait.Started, "returned" => EditorRequestWait.Returned, "shared" => EditorRequestWait.SharedCall, _ => EditorRequestWait.Continue },
                words[0] == "request-actor" ? words[2] : int.TryParse(words[2], out int id) ? selected.Field.Handlers.FirstOrDefault(handler => handler.ObjectId == id)?.ObjectName : null),
            _ => null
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
            || !int.TryParse(words[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int last) || last < first || last - first > 7)
        {
            yield break;
        }
        string[] lines = AuthoredMessage(selected, words[1]).Split('\n');
        for (int index = first; index <= last; index++)
        {
            yield return lines.ElementAtOrDefault(index) ?? $"{T("Answer", "Ответ")} {index}";
        }
    }

    private static IReadOnlySet<int>? AuthoredAnswerPath(string[][] lines, int question, int result)
    {
        int decision = question + 1;
        if (decision >= lines.Length || lines[decision] is not ["if-result", "eq" or "ne", var compare, _] || !int.TryParse(compare, out int expected))
        {
            return null;
        }
        var labels = lines.Select((words, index) => (words, index)).Where(item => item.words is ["label", _]).ToDictionary(item => item.words[1], item => item.index, StringComparer.Ordinal);
        HashSet<int> visited = [];
        Queue<int> remaining = new([0]);
        while (remaining.TryDequeue(out int index))
        {
            if ((uint)index >= (uint)lines.Length || !visited.Add(index))
            {
                continue;
            }
            string[] words = lines[index];
            string command = words[0];
            if (command is "return" or "stop" or "transfer")
            {
                continue;
            }
            bool conditional = command.StartsWith("if-", StringComparison.Ordinal);
            bool fallThrough = index != decision || (words[1] == "eq") == (result == expected);
            if ((command is "jump" or "branch" || conditional && (index != decision || !fallThrough)) && labels.TryGetValue(command is "jump" or "branch" ? words[1] : words[^1], out int target))
            {
                remaining.Enqueue(target);
            }
            if (command != "jump" && fallThrough)
            {
                remaining.Enqueue(index + 1);
            }
        }
        return visited;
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
