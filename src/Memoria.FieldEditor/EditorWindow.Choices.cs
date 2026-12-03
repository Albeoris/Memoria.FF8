using Avalonia.Controls;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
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
            controls.Children.Add(Copy($"{existing.Index} · {existing.Label}"));
        }
        controls.Children.Add(Action(existing is null ? T("Add answer", "Добавить ответ") : T("Edit added answer", "Изменить добавленный ответ"), async () =>
        {
            EnsureVisualEdit();
            TextBox label = new() { Text = existing?.Label, MaxLength = 100, Name = "AdditionalAnswerLabel" };
            TextBox reply = new() { Text = existing?.Reply, AcceptsReturn = true, MinHeight = 75, Name = "AdditionalAnswerReply" };
            StackPanel form = EditorDialogs.FormColumn(Labeled(T("Option text", "Текст варианта"), label), Labeled(T("Reply", "Реплика"), reply));
            if (await EditorDialogs.FormAsync(this, text, T("Answer and return to the field", "Ответить и вернуться на поле"), form, () => !string.IsNullOrWhiteSpace(label.Text) && !string.IsNullOrWhiteSpace(reply.Text)))
            {
                selected.ExtendChoice(step, label.Text!, reply.Text!);
                await DraftChangedAsync();
            }
        }));
        return controls;
    }
}
