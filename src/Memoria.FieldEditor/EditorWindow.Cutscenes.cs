using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private readonly TextBox sceneSearch = new();
    private readonly ListBox sceneEntries = new() { MinWidth = 270, MaxHeight = 340 };
    private readonly Button scenePicker = new();
    private readonly Flyout sceneMenu = new();
    private readonly StackPanel sceneCommands = new() { Orientation = Orientation.Horizontal, Spacing = 6, IsVisible = false };
    private readonly StackPanel sceneBody = new() { Spacing = 10, Margin = new Thickness(18, 12) };
    private readonly StackPanel sceneInspector = new() { Spacing = 8, Margin = new Thickness(12) };
    private readonly Dictionary<int, string> lastScene = [];
    private readonly Dictionary<(int Field, string Scene), int?> sceneBranches = [];
    private readonly Dictionary<(int Field, string Scene), int> selectedQuestionLines = [];
    private readonly Dictionary<(int Field, string Scene), (int Script, int Operation)> selectedSceneSteps = [];
    private EditorDocument? sceneDocument;
    private EditorHandler? sceneNavigationOwner;
    private EditorScene? visibleScene;
    private bool fillingSceneEntries;

    private Control BuildCutsceneWorkspace()
    {
        sceneSearch.Watermark = T("Find a scene, actor or text", "Найти сцену, актёра или реплику");
        sceneSearch.TextChanged += (_, _) => ChangeSceneSelection(FillSceneEntries);
        sceneEntries.SelectionChanged += (_, _) =>
        {
            if (!fillingSceneEntries && document is { } selected && sceneEntries.SelectedItem is SceneChoice choice)
            {
                ChangeSceneSelection(() =>
                {
                    lastScene[selected.Field.Id] = choice.Scene.Key;
                    sceneMenu.Hide();
                    ShowSceneMatch(selected, choice);
                });
            }
        };
        sceneMenu.Content = EditorDialogs.FormColumn(sceneSearch, sceneEntries);
        scenePicker.Content = T("Choose scene…", "Выбрать сцену…");
        scenePicker.Flyout = sceneMenu;
        sceneCommands.Children.Add(Action(T("New scene…", "Новая сцена…"), () => document is { } selected && visibleScene is { } scene ? ComposeEpisodeAsync(selected, scene.Entry, null) : Task.CompletedTask));
        MenuFlyout tools = new();
        tools.Items.Add(MenuCommand(T("Open entry code", "Код входа"), () => visibleScene is { } scene ? OpenCodeAsync(scene.Entry, scene.Start) : Task.CompletedTask));
        tools.Items.Add(MenuCommand(T("Mod dialogue…", "Реплики мода…"), () => document is { } selected ? OpenDialogueBankAsync(selected) : Task.CompletedTask));
        tools.Items.Add(MenuCommand(T("Variables…", "Переменные…"), () => document is { } selected ? OpenSceneVariablesAsync(selected) : Task.CompletedTask));
        Button sceneTools = new() { Content = "⋯", Flyout = tools };
        ToolTip.SetTip(sceneTools, T("Scene tools", "Инструменты сцены"));
        Avalonia.Automation.AutomationProperties.SetName(sceneTools, T("Scene tools", "Инструменты сцены"));
        sceneCommands.Children.Add(sceneTools);
        Grid split = new() { ColumnDefinitions = new("*,280"), RowDefinitions = new("Auto,*") };
        WrapPanel heading = new() { ItemSpacing = 6, LineSpacing = 4, Children = { scenePicker, sceneCommands } };
        Border title = new() { Child = heading, Padding = new Thickness(12, 8), BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 0, 1) };
        Grid.SetColumnSpan(title, 2);
        split.Children.Add(title);
        ScrollViewer actions = new() { Content = sceneBody };
        Grid.SetRow(actions, 1);
        split.Children.Add(actions);
        Border inspector = new() { Child = new ScrollViewer { Content = sceneInspector }, BorderBrush = Edge, BorderThickness = new Thickness(1, 0, 0, 0) };
        Grid.SetColumn(inspector, 1);
        Grid.SetRow(inspector, 1);
        split.Children.Add(inspector);
        return split;
    }

    private void ChangeSceneSelection(Action change)
    {
        if (!HasPendingNpcReply)
        {
            change();
            return;
        }
        WhenReady(() =>
        {
            change();
            return Task.CompletedTask;
        });
    }

    private void RefreshCutsceneWorkspace()
    {
        if (sceneDocument != document || sceneNavigationOwner != handler)
        {
            if (document is { } selected && handler is { } owner)
            {
                EditorScene? preferred = selected.Field.ReadScenes().FirstOrDefault(candidate => candidate.Entry == owner || candidate.Participants.Contains(owner));
                if (preferred is not null)
                {
                    lastScene[selected.Field.Id] = preferred.Key;
                }
            }
            sceneDocument = document;
            sceneNavigationOwner = handler;
        }
        FillSceneEntries();
    }

    private void FillSceneEntries()
    {
        fillingSceneEntries = true;
        try
        {
            sceneBody.Children.Clear();
            sceneInspector.Children.Clear();
            visibleScene = null;
            sceneCommands.IsVisible = false;
            if (document is not { } selected)
            {
                sceneEntries.ItemsSource = Array.Empty<SceneChoice>();
                return;
            }
            string query = sceneSearch.Text?.Trim() ?? "";
            IEnumerable<SceneChoice> authored = selected.ActiveEdits.Where(edit => edit.Title is not null).Select(edit => new SceneChoice(edit.Title!,
                new(AuthoredSceneKey(edit.ScriptPointer, edit.Operation), selected.Field.Handlers[edit.ScriptPointer], edit.Operation, [edit.Operation], [], false), edit));
            SceneChoice[] choices = selected.Field.ReadScenes().Select(scene => new SceneChoice(SceneTitle(selected, scene), scene)).Concat(authored)
                .SelectMany(choice => SceneMatches(selected, choice, query)).ToArray();
            sceneEntries.ItemsSource = choices;
            SceneChoice? active = choices.FirstOrDefault(choice => choice.Scene.Key == lastScene.GetValueOrDefault(selected.Field.Id)) ?? choices.FirstOrDefault();
            sceneEntries.SelectedItem = active;
            if (active is not null)
            {
                ShowSceneMatch(selected, active);
            }
            else
            {
                sceneBody.Children.Add(Copy(T("No matching scenes or handlers.", "Подходящих сцен и обработчиков нет.")));
            }
        }
        finally
        {
            fillingSceneEntries = false;
        }
    }

    private void ShowSceneMatch(EditorDocument selected, SceneChoice choice)
    {
        if (choice.Step is { } step)
        {
            sceneBranches.Remove((selected.Field.Id, choice.Scene.Key));
            selectedSceneSteps[(selected.Field.Id, choice.Scene.Key)] = (step.Owner.Pointer.Index, step.Operation);
        }
        if (choice.Line is not null)
        {
            sceneBranches.Remove((selected.Field.Id, choice.Scene.Key));
        }
        DrawScene(choice.Scene, choice.Edit, choice.Line);
        if (choice.Npc is { } actor)
        {
            sceneInspector.Children.Clear();
            sceneInspector.Children.Add(BuildNpcInspector(actor));
        }
    }

    internal static SceneChoice? MatchScene(EditorDocument selected, SceneChoice choice, string query) => SceneMatches(selected, choice, query).FirstOrDefault();

    private static IReadOnlyList<SceneChoice> SceneMatches(EditorDocument selected, SceneChoice choice, string query)
    {
        if (query.Length == 0)
        {
            return [choice];
        }
        bool Matches(string? value) => value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
        bool MatchesDialogue(string key) => selected.Patch.Dialogue.TryGetValue(key, out var variants) && variants.Values.Any(value => Matches(SceneMessagePreview(value.Replace("{Line}", "\n", StringComparison.Ordinal))));
        EditorScene scene = choice.Scene;
        if (choice.Edit is { } edit)
        {
            List<SceneChoice> matches = [];
            foreach (EditorSceneCommand command in EditorSceneSyntax.ForActions(edit.Actions, edit.AuthoringSource).Commands)
            {
                string[] words = command.Words;
                if (words is ["say" or "ask" or "text", var key, ..] && (Matches(key) || MatchesDialogue(key))
                    || words is ["request-actor", _, var name, ..] && Matches(name))
                {
                    matches.Add(choice with { Line = command.Line });
                }
            }
            if (matches.Count > 0)
            {
                return matches.Count == 1 ? matches : matches.Select(match => match with { SearchLabel = $"{choice.SearchLabel} · #{match.Line + 1}" }).ToArray();
            }
        }
        else
        {
            EditorSceneStep? actorStep = null;
            foreach (EditorHandler role in scene.Participants.Prepend(scene.Entry))
            {
                IReadOnlyList<EditorSceneStep> steps = selected.Field.ReadSceneSteps(scene, role);
                if (Matches(role.ObjectName))
                {
                    actorStep ??= steps.FirstOrDefault();
                }
                foreach (EditorSceneStep step in steps)
                {
                    if (step.Message is int id && Matches(SceneMessagePreview(ReadOriginalMessage(selected, id))))
                    {
                        return [choice with { Step = step }];
                    }
                    if (Matches(step.Recipient?.ObjectName))
                    {
                        actorStep ??= step;
                    }
                }
            }
            if (actorStep is not null)
            {
                return [choice with { Step = actorStep }];
            }
        }
        foreach (FieldScriptActor actor in selected.SceneNpcs(scene, scene.Participants.ToHashSet(), null))
        {
            if (Matches(actor.Name) || Matches(actor.DisplayName) || actor.Handlers.SelectMany(handler => handler.Actions).Any(action => action.Text is { } key && MatchesDialogue(key)))
            {
                return [choice with { Npc = actor }];
            }
        }
        return Matches(choice.SearchLabel) || Matches(scene.Key) || Matches(scene.Entry.ObjectName) ? [choice] : [];
    }

    private void DrawScene(EditorScene scene, FieldScriptEdit? edit = null, int? focusLine = null)
    {
        if (document is not { } selected)
        {
            return;
        }
        sceneBody.Children.Clear();
        visibleScene = scene;
        sceneCommands.IsVisible = true;
        scenePicker.Content = $"{edit?.Title ?? SceneTitle(selected, scene)}  ▾";
        sceneBody.Children.Add(Copy($"{TriggerName(scene.Entry)}   ·   {selected.Field.Name}   ·   {scene.Entry.Pointer.Index}:{scene.Start}"));
        if (edit is not null)
        {
            DrawAuthoredScene(selected, scene, edit, focusLine);
            return;
        }
        if (!selected.HasCurrentVariant)
        {
            sceneBody.Children.Add(Copy(T("This resource has no authored variant. Saving its first scene change uses its own original anchors.", "Для этого ресурса ещё нет варианта мода. Первая правка сцены сохранится с его собственными исходными привязками.")));
        }
        EditorSceneStep[] gates = selected.Field.ReadSceneConditions(scene).ToArray();
        if (gates.Length > 0)
        {
            Expander conditions = new() { Header = T("Conditions before this entry", "Условия до входа"), Content = Rows(gates.Select(step => BuildStep(selected, step))) };
            sceneBody.Children.Add(conditions);
        }
        IReadOnlyList<EditorSceneStep> entry = selected.Field.ReadSceneSteps(scene, scene.Entry);
        EditorSceneStep? question = entry.FirstOrDefault(step => step.Kind == EditorSceneStepKind.Choice && step.Choice is { Count: 4 });
        var branchKey = (selected.Field.Id, scene.Key);
        int? currentBranch = sceneBranches.GetValueOrDefault(branchKey);
        IReadOnlySet<int>? outcome = null;
        if (question?.Choice is { } choices && choices[1] >= choices[0] && choices[1] - choices[0] < 8 && selected.Field.ReadChoiceOutcome(scene, question, choices[0]) is not null)
        {
            ComboBox branch = new() { ItemsSource = Enumerable.Range(choices[0], choices[1] - choices[0] + 1).Select(value => ChoiceText(selected, question, value)).Prepend(T("All branches", "Все ветки")).ToArray(), SelectedIndex = currentBranch is int selectedBranch ? selectedBranch - choices[0] + 1 : 0 };
            branch.SelectionChanged += (_, _) => ChangeSceneSelection(() =>
            {
                sceneBranches[branchKey] = branch.SelectedIndex > 0 ? choices[0] + branch.SelectedIndex - 1 : null;
                DrawScene(scene);
            });
            sceneBody.Children.Add(Labeled(T("Choice path", "Ветка ответа"), branch));
            if (currentBranch is int value)
            {
                outcome = selected.Field.ReadChoiceOutcome(scene, question, value);
            }
        }
        EditorSceneStep[] visibleEntry = entry.Where(step => outcome is null || outcome.Contains(step.Operation)).ToArray();
        HashSet<EditorHandler> roles = outcome is null ? scene.Participants.ToHashSet() : visibleEntry.Select(step => step.Recipient).OfType<EditorHandler>().ToHashSet();
        IReadOnlyList<EditorSceneStep> allSteps = DrawSceneRoles(selected, scene, entry, visibleEntry, roles, question);
        foreach (FieldScriptActor npc in selected.SceneNpcs(scene, roles, outcome))
        {
            sceneBody.Children.Add(BuildNpcRow(npc));
        }
        var key = selectedSceneSteps.GetValueOrDefault(branchKey);
        EditorSceneStep? focused = allSteps.FirstOrDefault(step => step.Owner.Pointer.Index == key.Script && step.Operation == key.Operation)
            ?? visibleEntry.FirstOrDefault(step => step.Kind == EditorSceneStepKind.Choice) ?? visibleEntry.FirstOrDefault();
        if (focused is not null)
        {
            InspectSceneStep(selected, focused);
        }
    }

    private Control SceneStepDetails(EditorDocument selected, IReadOnlyList<EditorSceneStep> steps)
    {
        StackPanel body = new() { Spacing = 6 };
        WrapPanel actions = new() { ItemSpacing = 6, LineSpacing = 6 };
        int index = 0;
        while (index < steps.Count)
        {
            EditorSceneStep step = steps[index++];
            if (!Technical(step))
            {
                actions.Children.Add(BuildStep(selected, step));
                continue;
            }
            EditorSceneStep last = step;
            while (index < steps.Count && Technical(steps[index]))
            {
                last = steps[index++];
            }
            actions.Children.Add(BuildStep(selected, ReferenceEquals(last, step) && step.Kind == EditorSceneStepKind.Condition ? step
                : step with { Kind = EditorSceneStepKind.Native, Native = $"{step.Start}–{last.Operation}" }));
        }
        body.Children.Add(actions);
        return body;

        static bool Technical(EditorSceneStep step) => step.Kind is EditorSceneStepKind.Native or EditorSceneStepKind.Condition or EditorSceneStepKind.Jump or EditorSceneStepKind.Return or EditorSceneStepKind.Hold or EditorSceneStepKind.Write;
    }

    private Control BuildStep(EditorDocument selected, EditorSceneStep step)
    {
        Button action = Action(SceneStepTitle(step), () =>
        {
            if (visibleScene is { } scene)
            {
                selectedSceneSteps[(selected.Field.Id, scene.Key)] = (step.Owner.Pointer.Index, step.Operation);
            }
            InspectSceneStep(selected, step);
            return Task.CompletedTask;
        });
        action.DoubleTapped += (_, _) => WhenReady(() => OpenCodeAsync(step.Owner, step.Operation, step.Site));
        return action;
    }

    private void InspectSceneStep(EditorDocument selected, EditorSceneStep step)
    {
        sceneInspector.Children.Clear();
        sceneInspector.Children.Add(Heading(SceneStepTitle(step)));
        sceneInspector.Children.Add(Copy($"{step.Owner.ObjectName} · {step.Owner.Pointer.Index}:{step.Operation}"));
        if (step.Message is int message)
        {
            sceneInspector.Children.Add(Copy(ReadOriginalMessage(selected, message)));
            if (step.Choice is { Count: 4 } options)
            {
                sceneInspector.Children.Add(Copy($"{T("Initial choice", "Начальный выбор")} · {ChoiceText(selected, step, options[2])}\n{T("Cancel", "Отмена")} · {ChoiceText(selected, step, options[3])}"));
            }
        }
        WrapPanel buttons = new() { ItemSpacing = 6, LineSpacing = 4 };
        buttons.Children.Add(Action(T("Code", "Код"), () => OpenCodeAsync(step.Owner, step.Operation, step.Site)));
        if (step.Site is { Kind: EditorSiteKind.Move or EditorSiteKind.Follow or EditorSiteKind.Place or EditorSiteKind.Turn or EditorSiteKind.Direction } target)
        {
            buttons.Children.Add(Action(T("On field", "На поле"), () => NavigateWorkspaceAsync(EditorWorkspaceMode.Field, step.Owner, target)));
        }
        if (step.Site is { Kind: EditorSiteKind.Dialogue } dialogue)
        {
            buttons.Children.Add(Action(T("Edit text", "Изменить реплику"), () => EditDialogueAsync(dialogue)));
        }
        if (step.Recipient is { } recipient)
        {
            buttons.Children.Add(Action(recipient.ObjectName, () => OpenCodeAsync(recipient, recipient.Script.Start)));
        }
        if (step.BranchTo is int other)
        {
            buttons.Children.Add(Action(step.Kind == EditorSceneStepKind.Condition ? $"{T("If false", "Если нет")} → {other}" : $"→ {other}", () => OpenCodeAsync(step.Owner, other)));
        }
        if (selected.Field.IsAuthoringSpan(step.Owner, step.Start, 0))
        {
            buttons.Children.Add(Action(T("Insert action…", "Вставить действие…"), () => ComposeEpisodeAsync(selected, step.Owner, step)));
        }
        sceneInspector.Children.Add(buttons);
        if (CreateExtendChoice(selected, step) is { } extend)
        {
            sceneInspector.Children.Add(extend);
        }
        if (step.Recipient is { } called && selected.Field.Callers(called) is { Count: > 0 } callers)
        {
            sceneInspector.Children.Add(new Expander { Header = $"{T("Called from", "Откуда вызывают")} · {callers.Count}", Content = Rows(callers.Take(50).Select(caller => Action($"{caller.Owner.ObjectName} · {caller.Owner.Pointer.Index}:{caller.Operation}", () => OpenCodeAsync(caller.Owner, caller.Operation)))) });
        }
    }

    private string SceneStepTitle(EditorSceneStep step)
    {
        string title = step.Kind switch
        {
            EditorSceneStepKind.Condition => $"{T("If", "Если")} {step.Expression ?? T("computed condition", "вычисляемое условие")}",
            EditorSceneStepKind.Request => RequestTitle(step),
            EditorSceneStepKind.Wait when step.Number is int frames => $"{T("Wait", "Ждать")} {frames} {T("frames", "кадров")}",
            EditorSceneStepKind.Wait => $"{T("Wait", "Ждать")} · {step.Native}",
            EditorSceneStepKind.Dialogue => T("Say", "Реплика"),
            EditorSceneStepKind.Choice => T("Ask a question", "Вопрос"),
            EditorSceneStepKind.Move => T("Move", "Переместиться"),
            EditorSceneStepKind.Place => T("Place actor", "Разместить актёра"),
            EditorSceneStepKind.Turn => T("Turn", "Повернуться"),
            EditorSceneStepKind.Show => T("Show actor", "Показать актёра"),
            EditorSceneStepKind.Hide => T("Hide or disable the actor", "Скрыть или отключить актёра"),
            EditorSceneStepKind.Animation => T("Play animation", "Проиграть анимацию"),
            EditorSceneStepKind.Appearance => T("Set appearance", "Настроить внешний вид"),
            EditorSceneStepKind.RestoreInput => T("Return player control", "Вернуть управление игроку"),
            EditorSceneStepKind.LockInput => T("Lock player control", "Ограничить управление"),
            EditorSceneStepKind.Battle => $"{T("Battle", "Бой")} {step.Number}",
            EditorSceneStepKind.Card => step.Number is int card ? $"{T("Give card", "Выдать карту")} {card}" : T("Card game", "Карточная партия"),
            EditorSceneStepKind.Transfer => $"{T("Transfer", "Перейти на поле")} {step.Number}",
            EditorSceneStepKind.Jump => T("Continue at a label", "Продолжить с метки"),
            EditorSceneStepKind.Return => T("Return from handler", "Вернуться из обработчика"),
            EditorSceneStepKind.Hold => T("Stop this handler", "Остановить обработчик"),
            EditorSceneStepKind.Write => $"{T("Write state", "Записать состояние")} {step.Number}",
            _ => $"{T("Original fragment", "Исходный фрагмент")} · {step.Native}"
        };
        return title;
    }

    private string SceneTitle(EditorDocument selected, EditorScene scene)
    {
        EditorSceneStep? question = selected.Field.ReadSceneSteps(scene, scene.Entry).FirstOrDefault(step => step.Kind is EditorSceneStepKind.Choice or EditorSceneStepKind.Dialogue && step.Message is not null);
        string summary = question?.Message is int message ? ShortLine(SceneMessagePreview(ReadOriginalMessage(selected, message)), 37) : "";
        return $"{scene.Entry.ObjectName} · {(summary.Length == 0 ? TriggerName(scene.Entry) : summary)} · {scene.Start}";
    }

    private string TriggerName(EditorHandler owner) => HandlerName(owner);

    private static string AuthoredSceneKey(int scriptPointer, int operation) => $"authored-{scriptPointer}-{operation}";

    private static string SceneMessagePreview(string message) => Regex.Replace(message, @"\{Char ([^{}]+)\}", "$1");

    private static string ReadOriginalMessage(EditorDocument selected, int message)
    {
        return (uint)message < selected.Field.BankText.Count ? selected.Field.BankText[message].Replace("{Line}", "\n", StringComparison.Ordinal).Replace("{End}", "", StringComparison.Ordinal) : $"#{message}";
    }

    private static string ChoiceText(EditorDocument selected, EditorSceneStep question, int index)
    {
        return question.Message is int message ? ReadOriginalMessage(selected, message).Split('\n').ElementAtOrDefault(index) ?? "" : "";
    }

    private Task OpenCodeAsync(EditorHandler owner, int operation, EditorSite? target = null) => NavigateWorkspaceAsync(EditorWorkspaceMode.Code, owner, target, operation);

    private static StackPanel Rows(IEnumerable<Control> controls)
    {
        StackPanel result = new() { Spacing = 5 };
        foreach (Control control in controls)
        {
            result.Children.Add(control);
        }
        return result;
    }

    internal sealed record SceneChoice(string SearchLabel, EditorScene Scene, FieldScriptEdit? Edit = null, EditorSceneStep? Step = null, int? Line = null, FieldScriptActor? Npc = null)
    {
        public override string ToString() => SearchLabel;
    }
}
