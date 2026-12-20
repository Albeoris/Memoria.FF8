using Avalonia.Controls;
using Avalonia.Layout;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private Control DialogueReferences(string key, IReadOnlyList<EditorDialogueUse> uses, Func<Window, EditorDialogueUse, Task> open)
    {
        StackPanel links = new() { Spacing = 3, MaxWidth = 540 };
        foreach (EditorDialogueUse use in uses)
        {
            Button link = Action("", () => open((Window)TopLevel.GetTopLevel(links)!, use));
            link.Name = "OpenDialogueUse";
            link.Content = Copy($"→ {use.Source}", Accent);
            link.HorizontalAlignment = HorizontalAlignment.Stretch;
            links.Children.Add(link);
        }
        return EditorDialogs.FormColumn(Copy($"{key} · {UsageCount(uses.Count)}", Accent), new ScrollViewer { MaxHeight = 130, Content = links });
    }

    private Task OpenDialogueUseAsync(EditorDocument selected, EditorDialogueUse use)
    {
        EnsureVisualEdit();
        if (selected.CanEditUse(use))
        {
            if (use.Actor is { } actor && use.Handler is { } handler)
            {
                return ShowNpcHandlerAsync(selected, actor, handler, handler.Event, use);
            }
            if (use.Edit is { Title: not null } edit && (uint)edit.ScriptPointer < selected.Field.Handlers.Count)
            {
                return ShowEpisodeAsync(selected, selected.Field.Handlers[edit.ScriptPointer], null, edit, use);
            }
        }
        return PreviewDialogueUseAsync(this, use);
    }

    private Task PreviewDialogueUseAsync(Window owner, EditorDialogueUse use)
    {
        string source = use.Edit is { } edit ? EditorSceneActions.Format(edit.Actions, edit.AuthoringSource) : EditorSceneActions.Format(use.Handler!.Actions, use.Handler.AuthoringSource);
        TextBox body = ActionTextEditor(source);
        body.IsReadOnly = true;
        body.Name = "DialogueUsePreview";
        FocusDialogueUse(body, use);
        return EditorDialogs.FormAsync(owner, text, T("Dialogue use (read-only)", "Использование реплики (только чтение)"), EditorDialogs.FormColumn(Copy(use.Source), body), () => true);
    }

    private static void FocusDialogueUse(TextBox body, EditorDialogueUse? use)
    {
        if (use is null)
        {
            return;
        }
        (int start, int end) = use.CommandRange(body.Text!);
        body.Loaded += (_, _) =>
        {
            body.Focus();
            body.CaretIndex = start;
            body.SelectionStart = start;
            body.SelectionEnd = end;
        };
    }
}
