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

    internal enum InsertionMode
    {
        Before,
        Replace,
        After,
        Custom
    }

    internal static (int Operation, int Count) SceneSpan(EditorSceneStep step, InsertionMode mode)
    {
        return mode switch
        {
            InsertionMode.Before => (step.Start, 0),
            InsertionMode.Replace => (step.Start, step.Operation - step.Start + 1),
            InsertionMode.After => (step.Operation + 1, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }

    private Task ComposeEpisodeAsync(EditorDocument selected, EditorHandler owner, EditorSceneStep? seed, FieldScriptEdit? previous = null)
    {
        return ShowEpisodeAsync(selected, owner, seed, previous, null);
    }

    private async Task ShowEpisodeAsync(EditorDocument selected, EditorHandler owner, EditorSceneStep? seed, FieldScriptEdit? previous, EditorDialogueUse? focus)
    {
        EnsureVisualEdit();
        TextBox title = new() { Name = "SceneTitle", Text = previous?.Title ?? "" };
        IReadOnlyList<EditorSceneStep> steps = selected.Field.ReadSceneSteps(owner, owner.Script.Start + 1);
        EditorSceneStep[] anchors = steps.Where(step => selected.Field.IsAuthoringSpan(owner, step.Start, 0)).ToArray();
        TextBox operation = IntegerBox(previous?.Operation ?? seed?.Start ?? anchors.FirstOrDefault()?.Start ?? owner.Script.Start + 1);
        TextBox span = IntegerBox(previous?.Expect.Count ?? 0);
        operation.Name = "SceneAnchor";
        span.Name = "SceneSpan";
        string Describe(EditorSceneStep step)
        {
            string detail = step.Message is int id ? " · " + ShortLine(ReadOriginalMessage(selected, id), 42) : "";
            return $"{step.Start} · {SceneStepTitle(step)}{detail}";
        }

        int start = previous?.Operation ?? seed?.Start ?? anchors.FirstOrDefault()?.Start ?? -1;
        int initial = Array.FindIndex(anchors, step => step.Start == start);
        ComboBox anchor = new() { Name = "SceneAnchorAction", ItemsSource = anchors.Select(Describe).ToArray(), SelectedIndex = initial, MaxWidth = 540 };
        InsertionMode initialMode = initial < 0 ? InsertionMode.Custom : previous is null || previous.Expect.Count == 0 ? InsertionMode.Before
            : previous.Expect.Count == SceneSpan(anchors[initial], InsertionMode.Replace).Count ? InsertionMode.Replace : InsertionMode.Custom;
        ComboBox mode = new()
        {
            Name = "SceneInsertionMode",
            ItemsSource = new[] { T("Before this action", "Перед действием"), T("Replace this action", "Заменить действие"), T("After this action", "После действия"), T("Custom range", "Свой диапазон") },
            SelectedIndex = (int)initialMode
        };
        TextBlock preview = Copy("", Accent);
        StackPanel address = Row(Labeled(T("Original operation", "Исходная операция"), operation), Labeled(T("Replace words (0 inserts)", "Заменить слов (0 — вставить)"), span));
        anchor.SelectionChanged += (_, _) =>
        {
            if (mode.SelectedIndex == (int)InsertionMode.Custom)
            {
                mode.SelectedIndex = (int)InsertionMode.Before;
            }
            RefreshTarget();
        };
        mode.SelectionChanged += (_, _) => RefreshTarget();
        operation.TextChanged += (_, _) => PreviewTarget();
        span.TextChanged += (_, _) => PreviewTarget();
        RefreshTarget();
        TextBox body = ActionTextEditor(previous is null ? "" : EditorSceneActions.Format(previous.Actions, previous.AuthoringSource));
        body.Name = "SceneActions";
        FocusDialogueUse(body, focus);
        TextBlock failure = Copy("");
        int committedAnchor = 0;
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Scene name", "Название сцены"), title), Labeled(T("Native anchor", "Действие-привязка"), anchor), mode, address, preview, BuildActionPalette(selected, body), body, failure);
        form.Children.Add(new Expander { Header = T("Scene command reference", "Справочник команд сцены"), Content = Copy(EditorSceneActions.Reference) });
        if (await selected.EditFormAsync(() => EditorDialogs.FormAsync(this, text, previous is null ? T("Compose a scene", "Собрать сцену") : T("Edit a scene contribution", "Изменить вклад сцены"), form, Commit)))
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

        void RefreshTarget()
        {
            address.IsVisible = mode.SelectedIndex == (int)InsertionMode.Custom;
            if (!address.IsVisible && anchor.SelectedIndex >= 0 && mode.SelectedIndex >= 0)
            {
                (int pc, int count) = SceneSpan(anchors[anchor.SelectedIndex], (InsertionMode)mode.SelectedIndex);
                operation.Text = pc.ToString(CultureInfo.InvariantCulture);
                span.Text = count.ToString(CultureInfo.InvariantCulture);
            }
            PreviewTarget();
        }

        void PreviewTarget()
        {
            if (!int.TryParse(operation.Text, out int pc) || !int.TryParse(span.Text, out int count) || !selected.Field.IsAuthoringSpan(owner, pc, count))
            {
                preview.Text = T("Choose a range inside this handler.", "Выберите диапазон внутри обработчика.");
                return;
            }
            string range = count == 0 ? T($"Insert at {pc}", $"Вставка в {pc}") : T($"Replace {pc}–{pc + count - 1}", $"Замена {pc}–{pc + count - 1}");
            EditorSceneStep? before = steps.LastOrDefault(step => step.Operation < pc);
            EditorSceneStep? after = steps.FirstOrDefault(step => step.Operation >= pc + count);
            string affected = count > 0 ? string.Join(", ", steps.Where(step => step.Operation >= pc && step.Start < pc + count).Select(Describe).Take(3)) : "";
            preview.Text = string.Join(Environment.NewLine, new[] { before is null ? null : Describe(before), $"→ {range} {affected}", after is null ? null : Describe(after) }.OfType<string>());
        }

        bool Commit()
        {
            try
            {
                if (mode.SelectedIndex != (int)InsertionMode.Custom && anchor.SelectedIndex < 0)
                {
                    failure.Text = T("Select an action first.", "Выберите действие.");
                    return false;
                }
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

    private Control BuildActionPalette(EditorDocument selected, TextBox body, bool additionalAnswer = false)
    {
        WrapPanel palette = new() { MaxWidth = 610 };
        Add(T("Insert action…", "Добавить действие…"), () => AppendSceneActionAsync(selected, body));
        Add(T("New dialogue key…", "Новый ключ реплики…"), () => ShowDialogueBankAsync(selected, null, (Window?)TopLevel.GetTopLevel(palette) ?? this));
        Add(T("Question…", "Вопрос…"), () => ComposeQuestionAsync(selected, body));
        Add(T("Set variable…", "Задать переменную…"), () => ComposeVariableAsync(selected, body, false));
        Add(T("Condition…", "Условие…"), () => ComposeVariableAsync(selected, body, true));
        Add(T("Transfer…", "Переход…"), () => additionalAnswer ? ChooseAnswerDestinationAsync(selected, body) : ComposeTransferAsync(selected, body));
        Add(T("Battle…", "Бой…"), () => ComposeBattleAsync(selected, body));
        Add(T("Give card…", "Выдать карту…"), () => ComposeCardAsync(selected, body));
        TextBlock hint = Copy("", Accent);
        hint.Name = "NextActionPosition";
        body.PropertyChanged += (_, change) =>
        {
            if (change.Property == TextBox.TextProperty || change.Property == TextBox.CaretIndexProperty)
            {
                RefreshInsertionHint();
            }
        };
        RefreshInsertionHint();
        return EditorDialogs.FormColumn(palette, hint);

        void RefreshInsertionHint()
        {
            try
            {
                var point = ActionInsertion(body.Text ?? "", body.CaretIndex);
                hint.IsVisible = point.BeforeTransfer;
                if (point.BeforeTransfer)
                {
                    hint.Text = T($"New actions go before the transfer on line {point.Line}. Transfer… changes its destination.", $"Новые действия вставляются перед переходом на строке {point.Line}. Кнопка «Переход…» меняет его назначение.");
                }
            }
            catch (InvalidDataException exception)
            {
                hint.Text = exception.Message;
                hint.IsVisible = true;
            }
        }

        void Add(string title, Func<Task> command)
        {
            Button button = Action(title, command);
            button.Margin = new Thickness(0, 0, 5, 5);
            palette.Children.Add(button);
        }
    }

    private static (int Offset, int Line, bool BeforeTransfer) ActionInsertion(string source, int caret)
    {
        int newline = caret < source.Length ? source.IndexOf('\n', caret) : -1;
        int offset = newline < 0 ? source.Length : newline + 1;
        if (EditorChoiceExtension.TerminalTransfer(source) is [var first, ..] && offset >= first.LineStart)
        {
            return (first.LineStart, first.Line + 1, true);
        }
        return (offset, 0, false);
    }

    internal static void InsertSceneBlock(TextBox body, string block)
    {
        string before = body.Text ?? "";
        int at = ActionInsertion(before, body.CaretIndex).Offset;
        string newline = before.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : before.Contains('\n') ? "\n" : Environment.NewLine;
        string entry = (at > 0 && before[at - 1] != '\n' ? newline : "") + block.TrimEnd().ReplaceLineEndings(newline) + newline;
        body.Text = before.Insert(at, entry);
        body.CaretIndex = at + entry.Length - newline.Length;
    }

    private async Task AppendSceneActionAsync(EditorDocument selected, TextBox body)
    {
        string[] labels = [T("Say", "Сказать"), T("Move actor", "Переместить"), T("Turn to player", "Повернуться к игроку"), T("Wait", "Ждать"), T("Return player control", "Вернуть управление"), T("Request handler", "Вызвать обработчик")];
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
                    chosenKeys = selected.Patch.Dialogue.Keys.Order(StringComparer.Ordinal).ToArray();
                    Selection(T("Text key", "Ключ реплики"), chosenKeys);
                    break;
                case 1:
                    Number("X", 0);
                    Number("Y", 0);
                    Number("Z", 0);
                    Number(T("Stop distance", "Расстояние остановки"), 0);
                    break;
                case 2:
                case 3:
                    Number(T("Frames", "Кадры"), 12);
                    break;
                case 5:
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
                    1 => $"move {arguments}",
                    2 => $"face-player {arguments}",
                    3 => $"wait {arguments}",
                    4 => "restore-input",
                    5 => $"request {RequestModeName()} {Picked()} {arguments}",
                    _ => throw new InvalidDataException("Choose an action.")
                };
                InsertSceneBlock(body, line);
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
        EnsureVisualEdit();
        if (selected.Patch.Dialogue.Count == 0)
        {
            await ShowDialogueBankAsync(selected, null, this);
            await DraftChangedAsync();
            return;
        }
        string? query = null;
        bool unusedOnly = false;
        string? selectedKey = null;
        while (true)
        {
            string[] keys = selected.Patch.Dialogue.Keys.Order(StringComparer.Ordinal).ToArray();
            ILookup<string, string> uses = EditorDocument.DialogueUses(selected.Patch);
            TextBox search = new() { Name = "DialogueSearch", Text = query, Watermark = T("Search by key, translation, scene or NPC", "Поиск по ключу, переводу, сцене или NPC") };
            CheckBox unused = new() { Name = "UnusedDialogue", IsChecked = unusedOnly, Content = T("Unused only", "Только неиспользуемые") };
            ListBox picker = new() { Name = "DialogueKeys", Height = 290, Width = 560 };
            string[] visible = [];
            bool filtering = false;
            picker.SelectionChanged += (_, _) =>
            {
                if (!filtering && picker.SelectedIndex >= 0)
                {
                    selectedKey = picker.SelectedIndex == 0 ? null : visible[picker.SelectedIndex - 1];
                }
            };
            search.TextChanged += (_, _) => Filter();
            unused.IsCheckedChanged += (_, _) => Filter();
            Filter();
            if (!await EditorDialogs.FormAsync(this, text, T("Mod dialogue", "Реплики мода"), EditorDialogs.FormColumn(search, unused, picker), () => picker.SelectedIndex >= 0))
            {
                return;
            }
            query = search.Text;
            unusedOnly = unused.IsChecked == true;
            selectedKey = picker.SelectedIndex == 0 ? null : visible[picker.SelectedIndex - 1];
            if (!await EditDialogueBankAsync(selected, selectedKey, this, null))
            {
                await DraftChangedAsync();
                return;
            }

            void Filter()
            {
                string term = search.Text?.Trim() ?? "";
                bool Matches(string value) => value.Contains(term, StringComparison.CurrentCultureIgnoreCase);
                visible = keys.Where(key => (unused.IsChecked != true || !uses.Contains(key)) && (Matches(key) || selected.Patch.Dialogue[key].Values.Any(Matches) || uses[key].Any(Matches))).ToArray();
                filtering = true;
                picker.ItemsSource = visible.Select(key => $"{key} · {UsageCount(uses[key].Count())} · {ShortLine(AuthoredMessage(selected, key), 45)}").Prepend(T("New key", "Новый ключ")).ToArray();
                int restored = Array.IndexOf(visible, selectedKey);
                picker.SelectedIndex = selectedKey is not null ? (restored >= 0 ? restored + 1 : -1) : term.Length == 0 && unused.IsChecked != true ? 0 : visible.Length > 0 ? 1 : -1;
                filtering = false;
            }
        }
    }

    private string UsageCount(int count) => T(count == 1 ? "1 use" : $"{count} uses", $"Использований {count}");

    private Task ShowDialogueBankAsync(EditorDocument selected, string? key, Window owner) => EditDialogueBankAsync(selected, key, owner, null);

    private async Task<bool> EditDialogueBankAsync(EditorDocument selected, string? key, Window owner, string? actor)
    {
        EnsureVisualEdit();
        TextBox name = new() { Name = "DialogueKey", Text = key ?? "", IsReadOnly = key is not null };
        Dictionary<string, string>? previous = key is null ? null : selected.Patch.Dialogue.GetValueOrDefault(key);
        string[] locales = previous?.ContainsKey("jp") == true && !previous.ContainsKey("ja") ? SceneLanguages.Select(language => language == "ja" ? "jp" : language).ToArray() : SceneLanguages;
        string Value(string language)
        {
            string value = previous?.GetValueOrDefault(language)?.Replace("{Line}", "\n", StringComparison.Ordinal) ?? "";
            return value.EndsWith("{End}", StringComparison.Ordinal) ? value[..^5] : value;
        }
        IEnumerable<string> languages = (previous?.Keys.AsEnumerable() ?? []).Union(locales, StringComparer.OrdinalIgnoreCase);
        Dictionary<string, TextBox> editors = languages.ToDictionary(language => language, language => new TextBox { Name = $"Dialogue_{language}", AcceptsReturn = true, MinHeight = 62, TextWrapping = TextWrapping.Wrap, Text = Value(language) }, StringComparer.OrdinalIgnoreCase);
        TextBox extraLanguage = new() { Name = "DialogueExtraLanguage", Watermark = "pt-BR", MaxLength = 15 };
        TextBox extraText = new() { Name = "DialogueExtraText", AcceptsReturn = true, MinHeight = 62, TextWrapping = TextWrapping.Wrap };
        StackPanel translations = EditorDialogs.FormColumn();
        TextBlock failure = Copy("");
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Stable text key", "Постоянный ключ текста"), name), Copy(T("Use one line per option for a question. The question command links an explicit range of answer lines.", "Для вопроса пишите каждый ответ на отдельной строке. Команда вопроса связывает выбранные строки ответов.")));
        ComboBox? scope = null;
        CheckBox? remove = null;
        EditorDialogueUse? destination = null;
        if (key is not null)
        {
            EditorDialogueUse[] uses = EditorDocument.DialogueTargets(selected.Patch).Where(use => use.Key == key).ToArray();
            form.Children.Add(DialogueReferences(key, uses, FollowAsync));
            if (uses.Length > 1 && actor is not null)
            {
                scope = ReplyScope(actor);
                form.Children.Add(scope);
            }
            else if (uses.Length == 0)
            {
                remove = new() { Name = "RemoveDialogue", Content = T("Delete this unused key and all translations", "Удалить этот неиспользуемый ключ и все переводы") };
                remove.IsCheckedChanged += (_, _) => translations.IsEnabled = remove.IsChecked != true;
                form.Children.Add(remove);
            }
        }
        foreach (var (language, editor) in editors)
        {
            translations.Children.Add(Labeled(language.ToUpperInvariant(), editor));
        }
        translations.Children.Add(new Expander { Header = T("Add another language", "Добавить другой язык"), Content = EditorDialogs.FormColumn(Labeled(T("Language code", "Код языка"), extraLanguage), Labeled(T("Text and native controls", "Текст и управляющие теги"), extraText)) });
        form.Children.Add(translations);
        form.Children.Add(failure);
        await EditorDialogs.FormAsync(owner, text, T("Dialogue translations", "Переводы реплики"), form, () =>
        {
            try
            {
                string id = name.Text?.Trim() ?? "";
                if (remove?.IsChecked == true)
                {
                    selected.RemoveDialogue(id);
                    return true;
                }
                if (previous is null && selected.Patch.Dialogue.ContainsKey(id))
                {
                    throw new InvalidDataException($"A text key '{id}' already exists.");
                }
                Dictionary<string, string> entries = previous is null ? new(StringComparer.OrdinalIgnoreCase) : new(previous, StringComparer.OrdinalIgnoreCase);
                foreach (var (language, editor) in editors)
                {
                    if ((editor.Text ?? "") != Value(language))
                    {
                        entries[language] = (editor.Text ?? "").ReplaceLineEndings("{Line}");
                    }
                }
                string code = extraLanguage.Text?.Trim() ?? "";
                if (code.Length > 0 || !string.IsNullOrWhiteSpace(extraText.Text))
                {
                    if (code.Length == 0 || string.IsNullOrWhiteSpace(extraText.Text) || editors.ContainsKey(code))
                    {
                        throw new InvalidDataException(T("Enter a new language code and a translation.", "Укажите новый код языка и перевод."));
                    }
                    entries[code] = extraText.Text.ReplaceLineEndings("{Line}");
                }
                selected.SetDialogueBank(id, entries, scope?.SelectedIndex == 0 ? actor : null);
                return true;
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException)
            {
                failure.Text = exception.Message;
                return false;
            }
        });
        if (destination is null)
        {
            return false;
        }
        await OpenDialogueUseAsync(selected, destination);
        return true;

        Task FollowAsync(Window dialog, EditorDialogueUse use)
        {
            bool pendingTranslation = editors.Any(pair => (pair.Value.Text ?? "") != Value(pair.Key)) || !string.IsNullOrEmpty(extraLanguage.Text) || !string.IsNullOrEmpty(extraText.Text);
            if (owner != this || pendingTranslation || scope is { SelectedIndex: not 0 })
            {
                return PreviewDialogueUseAsync(dialog, use);
            }
            destination = use;
            dialog.Close(false);
            return Task.CompletedTask;
        }
    }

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
