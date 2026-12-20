using System.Text.Json.Nodes;

namespace Memoria.FieldEditor;

internal sealed partial class EditorDocument
{
    private sealed class HistoryStep
    {
        public Dictionary<EditorDocument, Draft> Before { get; } = [];
    }

    private readonly List<HistoryStep> undo = [];
    private readonly List<HistoryStep> redo = [];
    private readonly Stack<HistoryStep> forms = new();
    private readonly HashSet<EditorDocument> linkedDocuments = [];

    public void Undo() => MoveHistory(undo, true);

    public void Redo() => MoveHistory(redo, false);

    private List<HistoryStep> History(bool backwards) => backwards ? undo : redo;

    public bool HasHistory(bool backwards) => History(backwards).Count > 0;

    public EditorDocument[] BlockingFields(bool backwards)
    {
        HistoryStep? step = History(backwards).LastOrDefault();
        return step is null ? [] : step.Before.Keys.Where(document => document.History(backwards).LastOrDefault() != step).OrderBy(document => document.Field.Id).ToArray();
    }

    // A later edit to any participant must be undone before restoring the shared snapshot.
    private static bool CanMove(List<HistoryStep> source, bool backwards)
    {
        return source.Count > 0 && source[^1].Before.Keys.All(document => document.History(backwards).LastOrDefault() == source[^1]);
    }

    private static void MoveHistory(List<HistoryStep> source, bool backwards)
    {
        if (!CanMove(source, backwards))
        {
            return;
        }
        HistoryStep step = source[^1];
        HistoryStep inverse = new();
        foreach ((EditorDocument document, Draft draft) in step.Before)
        {
            List<HistoryStep> stack = document.History(backwards);
            stack.RemoveAt(stack.Count - 1);
            inverse.Before.Add(document, document.Snapshot());
            document.History(!backwards).Add(inverse);
            document.Restore(draft);
        }
    }

    public void DiscardHistory()
    {
        DiscardThrough(undo.LastOrDefault(), true);
        DiscardThrough(redo.LastOrDefault(), false);
        foreach (EditorDocument document in linkedDocuments)
        {
            document.linkedDocuments.Remove(this);
        }
        linkedDocuments.Clear();
    }

    // Branching or replacing a resource invalidates dependent entries, preserving newer independent edits.
    private static void DiscardThrough(HistoryStep? step, bool backwards)
    {
        if (step is null)
        {
            return;
        }
        foreach (EditorDocument document in step.Before.Keys)
        {
            List<HistoryStep> stack = document.History(backwards);
            int index = stack.IndexOf(step);
            if (index < 0)
            {
                continue;
            }
            HistoryStep[] dependent = stack.Take(index).Where(item => item.Before.Count > 1).ToArray();
            stack.RemoveRange(0, index + 1);
            foreach (HistoryStep item in dependent)
            {
                DiscardThrough(item, backwards);
            }
        }
    }

    public async Task<bool> EditFormAsync(Func<Task<bool>> show)
    {
        BeginEdit();
        bool accepted = false;
        try
        {
            accepted = await show();
            return accepted;
        }
        finally
        {
            EndEdit(accepted);
        }
    }

    // A failed submission must roll back before the open form can retry.
    public void ApplyAtomically(Action apply)
    {
        BeginEdit();
        bool accepted = false;
        try
        {
            apply();
            accepted = true;
        }
        finally
        {
            EndEdit(accepted);
        }
    }

    private void BeginEdit()
    {
        HistoryStep form = new();
        form.Before.Add(this, Snapshot());
        forms.Push(form);
    }

    private void EndEdit(bool accepted)
    {
        HistoryStep form = forms.Pop();
        if (!accepted)
        {
            foreach ((EditorDocument document, Draft draft) in form.Before)
            {
                document.Restore(draft);
            }
        }
        else if (form.Before.Any(item => !ReferenceEquals(item.Value.Script, item.Key.Patch) || !JsonNode.DeepEquals(item.Value.Presentation, item.Key.Presentation.Snapshot())))
        {
            PushUndo(form);
        }
    }

    private void PushUndo(Draft previous)
    {
        if (forms.Count == 0)
        {
            HistoryStep step = new();
            step.Before.Add(this, previous);
            PushUndo(step);
        }
    }

    private void PushUndo(HistoryStep step)
    {
        if (forms.TryPeek(out HistoryStep? parent))
        {
            foreach ((EditorDocument document, Draft draft) in step.Before)
            {
                parent.Before.TryAdd(document, draft);
            }
            return;
        }
        foreach (EditorDocument document in step.Before.Keys)
        {
            DiscardThrough(document.redo.LastOrDefault(), false);
            document.undo.Add(step);
            if (document != this)
            {
                linkedDocuments.Add(document);
                document.linkedDocuments.Add(this);
            }
        }
    }
}
