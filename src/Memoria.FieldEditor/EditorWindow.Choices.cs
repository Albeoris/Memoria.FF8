using Avalonia.Controls;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private string[] ChoiceEndings(EditorDocument selected, EditorSceneStep step)
    {
        string original = ChoiceText(selected, step, step.Choice![0]);
        return [T("Finish conversation and return control", "Завершить разговор и вернуть управление"), T("Continue as ", "Продолжить как ") + original, T("Transfer to another field", "Перейти на другое поле")];
    }

    private Control? CreateExtendChoice(EditorDocument selected, EditorSceneStep step)
    {
        if (step.Kind != EditorSceneStepKind.Choice)
        {
            return null;
        }
        if (!selected.CanExtendChoice(step))
        {
            return Copy(T("Open Code to edit this question's branches.", "Откройте код, чтобы изменить ветки этого вопроса."));
        }
        EditorChoiceExtension? existing = selected.ExtendedChoice(step);
        StackPanel controls = new() { Spacing = 5 };
        if (existing is not null)
        {
            controls.Children.Add(Copy(existing.Label));
            if (existing.Reply.Length > 0)
            {
                controls.Children.Add(Copy(existing.Reply));
            }
            foreach (string phrase in BranchTitles(selected, EditorSceneSyntax.Read(existing.Actions)))
            {
                controls.Children.Add(Copy(phrase));
            }
            controls.Children.Add(Copy(ChoiceEndings(selected, step)[(int)existing.Ending]));
        }
        controls.Children.Add(Action(existing is null ? T("Add answer", "Добавить ответ") : T("Edit added answer", "Изменить добавленный ответ"), async () =>
        {
            EnsureVisualEdit();
            TextBox label = new() { Text = existing?.Label, MaxLength = 100, Name = "AdditionalAnswerLabel" };
            TextBox reply = new() { Text = existing?.Reply, AcceptsReturn = true, MinHeight = 75, Name = "AdditionalAnswerReply" };
            TextBox body = ActionTextEditor(existing?.Actions ?? "");
            body.Name = "AdditionalAnswerActions";
            string[] endings = ChoiceEndings(selected, step);
            ComboBox ending = new() { Name = "AdditionalAnswerEnding", ItemsSource = endings, SelectedIndex = (int)(existing?.Ending ?? EditorChoiceEnding.FinishConversation), MaxWidth = 610 };
            Button transfer = Action(T("Choose destination…", "Выбрать место назначения…"), () => ChooseAnswerDestinationAsync(selected, body));
            transfer.IsVisible = ending.SelectedIndex == (int)EditorChoiceEnding.Transfer;
            ending.SelectionChanged += (_, _) => transfer.IsVisible = ending.SelectedIndex == (int)EditorChoiceEnding.Transfer;
            body.TextChanged += (_, _) =>
            {
                if (EditorSceneSyntax.TryRead(body.Text ?? "")?.Commands.LastOrDefault()?.Words is ["transfer", ..])
                {
                    ending.SelectedIndex = (int)EditorChoiceEnding.Transfer;
                }
            };
            TextBlock failure = Copy("");
            StackPanel form = EditorDialogs.FormColumn(Labeled(T("Option text", "Текст варианта"), label), Labeled(T("Opening reply (optional)", "Первая реплика (необязательно)"), reply),
                BranchActions(selected, body, additionalAnswer: true), Labeled(T("After these actions", "После этих действий"), ending), transfer, failure);
            form.Width = 640;
            if (await selected.EditFormAsync(() => EditorDialogs.FormAsync(this, text, T("Additional answer", "Дополнительный ответ"), form, Commit)))
            {
                await DraftChangedAsync();
            }

            bool Commit()
            {
                try
                {
                    selected.ExtendChoice(step, label.Text ?? "", reply.Text ?? "", body.Text ?? "", (EditorChoiceEnding)ending.SelectedIndex);
                    return true;
                }
                catch (Exception exception) when (exception is InvalidDataException or ArgumentException or OverflowException)
                {
                    failure.Text = exception.Message;
                    return false;
                }
            }
        }));
        return controls;
    }
}
