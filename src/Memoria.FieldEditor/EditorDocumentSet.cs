namespace Memoria.FieldEditor;

internal sealed class EditorDocumentSet
{
    private readonly Dictionary<int, EditorDocument> fields = [];
    private readonly HashSet<EditorDocument> alternate = [];

    public EditorQuestIndex Quests { get; private set; } = new();
    public EditorMod? Package { get; private set; }
    public EditorDocument? Current { get; private set; }
    public IReadOnlyDictionary<int, EditorDocument> Fields => fields;
    public IReadOnlySet<EditorDocument> AlternateFields => alternate;
    public bool UsesAlternateResource => Current is not null && alternate.Contains(Current);

    public void Open(EditorMod? package)
    {
        Quests = new();
        fields.Clear();
        alternate.Clear();
        Current = null;
        Package = package;
    }

    public void Attach(EditorMod package)
    {
        if (fields.Values.Any(item => item.Mod != package))
        {
            throw new InvalidOperationException("Attach all drafts to the selected package first.");
        }
        Quests = new();
        Package = package;
    }

    public void Track(EditorDocument item)
    {
        if (item.Mod != Package || !fields.TryAdd(item.Field.Id, item) && fields[item.Field.Id] != item)
        {
            throw new InvalidOperationException("This field belongs to another package or is already open.");
        }
    }

    public void Select(EditorDocument item)
    {
        Track(item);
        Current = item;
    }

    public void Replace(EditorDocument previous, EditorDocument next, bool isAlternate)
    {
        int id = previous.Field.Id;
        if (next.Field.Id != id || next.Mod != Package || fields.GetValueOrDefault(id) != previous)
        {
            throw new InvalidOperationException("The selected document has changed.");
        }
        previous.DiscardHistory();
        alternate.Remove(previous);
        if (isAlternate)
        {
            alternate.Add(next);
        }
        fields[id] = next;
        if (Current == previous)
        {
            Current = next;
        }
    }

    public void Adopt(EditorMod target, IReadOnlyList<EditorDocument> merged)
    {
        if (merged.Count != fields.Count || merged.Any(item => !fields.ContainsKey(item.Field.Id) || item.Mod != target) || merged.Select(item => item.Field.Id).Distinct().Count() != fields.Count)
        {
            throw new InvalidOperationException("Merge every open field into the same package.");
        }
        Quests = new();
        Package = target;
        foreach (EditorDocument item in merged)
        {
            EditorDocument previous = fields[item.Field.Id];
            Replace(previous, item, alternate.Contains(previous));
        }
    }

    public EditorDocument[] Unsaved(EditorDocument? source, bool pendingReply)
    {
        return fields.Values.Where(item => item.IsDirty || item == source || item == Current && pendingReply).OrderBy(item => item.Field.Id).ToArray();
    }
}
