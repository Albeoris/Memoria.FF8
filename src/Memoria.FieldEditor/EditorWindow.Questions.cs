using System.Globalization;
using Avalonia.Controls;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private Task ComposeQuestionAsync(EditorDocument selected, TextBox body)
    {
        Window owner = (Window?)TopLevel.GetTopLevel(body) ?? this;
        return QuestionFormAsync(selected, owner, null, source => InsertSceneBlock(body, source));
    }

    private async Task EditQuestionBlockAsync(EditorDocument selected, EditorScene scene, FieldScriptEdit edit, EditorQuestionBlock block)
    {
        EnsureVisualEdit();
        if (await QuestionFormAsync(selected, this, block, Apply))
        {
            sceneBranches.Remove((selected.Field.Id, scene.Key));
            if (CurrentWorkspace == EditorWorkspaceMode.Cutscene)
            {
                lastScene[selected.Field.Id] = scene.Key;
                sceneSearch.Text = "";
            }
            await DraftChangedAsync();
        }

        void Apply(string source)
        {
            selected.SetEpisode(scene.Entry, edit.Operation, edit.Expect.Count, edit.Title!, EditorSceneActions.Parse(source), edit, source);
        }
    }

    private async Task<bool> QuestionFormAsync(EditorDocument selected, Window owner, EditorQuestionBlock? previous, Action<string> apply)
    {
        TextBox prompt = new() { Name = "QuestionPrompt", Text = previous?.Question.Prompt };
        string suggestedKey = previous?.Question.Key ?? NextKey();
        TextBox name = new() { Name = "QuestionKey", Text = suggestedKey, IsReadOnly = previous is not null };
        ComboBox initial = new() { Name = "QuestionInitial", Width = 270 };
        ComboBox cancel = new() { Name = "QuestionCancel", Width = 270 };
        TextBlock reassigned = Copy("", Accent);
        reassigned.Name = "QuestionReassigned";
        CheckBox confirm = new() { Name = "ConfirmQuestionAssignments", Content = T("I checked the new assignments", "Я проверил новые назначения"), IsVisible = false };
        string? removedInitial = null;
        string? removedCancel = null;
        bool updatingOptions = false;
        initial.SelectionChanged += (_, _) => ReviewAssignments();
        cancel.SelectionChanged += (_, _) => ReviewAssignments();
        TextBlock failure = Copy("");
        StackPanel choices = new() { Spacing = 12 };
        List<(TextBox Label, TextBox Body, int? OriginalLine)> responses = [];
        if (previous is null)
        {
            AddAnswer();
            AddAnswer();
            cancel.SelectedIndex = 1;
        }
        else
        {
            foreach (EditorAnswer answer in previous.Question.Answers)
            {
                AddAnswer(answer);
            }
            initial.SelectedIndex = previous.Question.Initial;
            cancel.SelectedIndex = previous.Question.Cancel;
        }
        Button add = Action(T("Add answer", "Добавить ответ"), () =>
        {
            AddAnswer();
            return Task.CompletedTask;
        });
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Question", "Вопрос"), prompt), choices, add,
            Row(Labeled(T("Initially selected", "Выбран по умолчанию"), initial), Labeled(T("On cancel", "При отмене"), cancel)),
            reassigned, confirm, new Expander { Header = T("Dialogue key", "Ключ реплики"), Content = name }, failure);
        form.Width = 640;
        return await selected.EditFormAsync(() => EditorDialogs.FormAsync(owner, text, T("Question and answers", "Вопрос и ответы"), form, Commit));

        string NextKey()
        {
            int sequence = 1;
            string key;
            do
            {
                key = "question_" + (sequence++).ToString(CultureInfo.InvariantCulture);
            }
            while (selected.Patch.Dialogue.ContainsKey(key));
            return key;
        }

        void RefreshOptions(int removed = -1)
        {
            int first = initial.SelectedIndex;
            int back = cancel.SelectedIndex;
            string[] names = responses.Select(item => AnswerName(item.Label)).ToArray();
            for (int index = 0; index < names.Length; index++)
            {
                if (responses.Count(item => AnswerName(item.Label) == names[index]) > 1)
                {
                    names[index] = $"{index + 1}. {names[index]}";
                }
            }
            updatingOptions = true;
            initial.ItemsSource = names;
            cancel.ItemsSource = names;
            initial.SelectedIndex = Adjust(first, 0);
            cancel.SelectedIndex = Adjust(back, responses.Count - 1);
            updatingOptions = false;
            ReviewAssignments();

            int Adjust(int index, int fallback) => index < 0 || index == removed ? fallback : removed >= 0 && removed < index ? index - 1 : index;
        }

        string AnswerName(TextBox label) => string.IsNullOrWhiteSpace(label.Text) ? T("Untitled answer", "Ответ без названия") : label.Text.Trim();

        void ReviewAssignments()
        {
            if (updatingOptions)
            {
                return;
            }
            List<string> changes = [];
            if (removedInitial is not null)
            {
                changes.Add(T($"Initially selected: {removedInitial} → {initial.SelectedItem}", $"Выбран по умолчанию: {removedInitial} → {initial.SelectedItem}"));
            }
            if (removedCancel is not null)
            {
                changes.Add(T($"On cancel: {removedCancel} → {cancel.SelectedItem}", $"При отмене: {removedCancel} → {cancel.SelectedItem}"));
            }
            string description = string.Join(Environment.NewLine, changes);
            if (reassigned.Text != description)
            {
                reassigned.Text = description;
                confirm.IsChecked = false;
            }
            reassigned.IsVisible = confirm.IsVisible = changes.Count > 0;
        }

        void AddAnswer(EditorAnswer? answer = null)
        {
            TextBox label = new() { Name = "QuestionAnswerLabel", Text = answer?.Label, Width = 430, Watermark = T("Answer text", "Текст ответа") };
            TextBox actions = ActionTextEditor(answer?.Source ?? "");
            actions.CaretIndex = actions.Text?.Length ?? 0;
            actions.Name = "QuestionAnswerActions";
            responses.Add((label, actions, answer is null ? null : responses.Count + 1));
            label.TextChanged += (_, _) => RefreshOptions();
            Button remove = Action(T("Remove", "Удалить"), () =>
            {
                if (responses.Count <= 2)
                {
                    failure.Text = T("Keep at least two answers.", "Оставьте не менее двух ответов.");
                    return Task.CompletedTask;
                }
                int index = responses.FindIndex(item => item.Label == label);
                if (index == initial.SelectedIndex || index == cancel.SelectedIndex)
                {
                    confirm.IsChecked = false;
                }
                if (index == initial.SelectedIndex)
                {
                    removedInitial = AnswerName(label);
                }
                if (index == cancel.SelectedIndex)
                {
                    removedCancel = AnswerName(label);
                }
                responses.RemoveAt(index);
                choices.Children.RemoveAt(index);
                RefreshOptions(index);
                failure.Text = "";
                return Task.CompletedTask;
            });
            choices.Children.Add(EditorDialogs.FormColumn(Row(label, remove), BranchActions(selected, actions)));
            RefreshOptions();
        }

        bool Commit()
        {
            RefreshOptions();
            if (confirm.IsVisible && confirm.IsChecked != true)
            {
                failure.Text = T("Check and confirm the assignments after removing an answer.", "Проверьте и подтвердите назначения после удаления ответа.");
                confirm.BringIntoView();
                return false;
            }
            try
            {
                EditorAnswer[] answers = responses.Select(item => new EditorAnswer(item.Label.Text ?? "", item.Body.Text ?? "", item.OriginalLine - 1 ?? -1)).ToArray();
                string key = name.Text?.Trim() ?? "";
                if (previous is null && key == suggestedKey && selected.Patch.Dialogue.ContainsKey(key))
                {
                    key = NextKey();
                }
                EditorSceneQuestion question = new(key, prompt.Text ?? "", answers, initial.SelectedIndex, cancel.SelectedIndex);
                if (previous is not null && question.Message != previous.Question.Message && EditorDocument.DialogueUses(selected.Patch)[key].Skip(1).Any())
                {
                    question = question with { Key = NextKey() };
                }
                string source = previous is null ? question.Compose() : previous.Replace(question);
                if (previous is not null && question.Message == previous.Question.Message)
                {
                    apply(source);
                    return true;
                }
                Dictionary<string, string> translations = new(StringComparer.OrdinalIgnoreCase);
                if (previous is null && selected.Patch.Dialogue.ContainsKey(question.Key))
                {
                    throw new InvalidDataException(T("This dialogue key is already in use. Choose a different key.", "Этот ключ реплики уже занят. Выберите другой ключ."));
                }
                if (previous is not null)
                {
                    translations = new(selected.Patch.Dialogue[previous.Question.Key], StringComparer.OrdinalIgnoreCase);
                    if (responses.Count != previous.Question.Answers.Count || responses.Any(item => item.OriginalLine is null))
                    {
                        foreach ((string locale, string value) in translations.ToArray())
                        {
                            string[] lines = value.Replace("{End}", "", StringComparison.Ordinal).Replace("{Line}", "\n", StringComparison.Ordinal).ReplaceLineEndings("\n").Split('\n');
                            if (lines.Length == previous.Question.Answers.Count + 1)
                            {
                                translations[locale] = string.Join("{Line}", responses.Select(item => item.OriginalLine is int line ? lines[line] : item.Label.Text!.Trim()).Prepend(lines[0]));
                            }
                        }
                    }
                }
                string language = selected.Field.Language == "jp" ? "ja" : selected.Field.Language;
                translations[language] = question.Message;
                selected.ApplyAtomically(() =>
                {
                    selected.SetDialogueBank(question.Key, translations);
                    apply(source);
                });
                return true;
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException or OverflowException)
            {
                failure.Text = exception.Message;
                return false;
            }
        }
    }

    private string[] BranchTitles(EditorDocument selected, EditorSceneSyntax syntax)
    {
        int ask = Array.FindIndex(syntax.Commands, command => command.Words[0] == "ask");
        string[] options = ask >= 0 ? AuthoredOptions(selected, syntax.Commands[ask].Words).ToArray() : [];
        EditorChoicePath path = EditorChoicePath.Trace(syntax, ask, null);
        return syntax.Commands.Select((command, index) => AuthoredActionTitle(selected, command.Words, index, path, options)).ToArray();
    }

    private Control BranchActions(EditorDocument selected, TextBox body, bool additionalAnswer = false)
    {
        StackPanel preview = new() { Spacing = 3 };
        body.IsVisible = false;
        CheckBox code = new() { Content = T("Show commands", "Показать команды") };
        code.IsCheckedChanged += (_, _) => body.IsVisible = code.IsChecked == true;
        body.TextChanged += (_, _) => Refresh();
        Refresh();
        return EditorDialogs.FormColumn(preview, BuildActionPalette(selected, body, additionalAnswer), code, body);

        void Refresh()
        {
            preview.Children.Clear();
            string source = body.Text ?? "";
            try
            {
                EditorSceneSyntax syntax = EditorSceneSyntax.Read(source);
                if (additionalAnswer)
                {
                    EditorChoiceExtension.ValidateActions(syntax);
                }
                string[] titles = BranchTitles(selected, syntax);
                foreach (string title in titles)
                {
                    preview.Children.Add(Copy("• " + title));
                }
                if (titles.Length == 0)
                {
                    preview.Children.Add(Copy(T("No actions yet", "Действия пока не добавлены")));
                }
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException)
            {
                preview.Children.Add(Copy(exception.Message));
            }
        }
    }
}
