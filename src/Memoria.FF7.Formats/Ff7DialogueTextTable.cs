namespace Memoria.FF7.Formats;

/// <summary>Shares immutable tokens between readers of one field or world text directory.</summary>
public sealed class Ff7DialogueTextTable(IReadOnlyList<ReadOnlyMemory<byte>> texts, bool japanese, IFf7TextLocalizer? localizer, string? field = null)
{
    private sealed record Entry(string? Key, string? Translation, IReadOnlyList<FieldTextToken> Tokens);

    private Entry?[]? entries;

    private string Key(int index) => field is null ? Ff7TextKeys.World(index) : Ff7TextKeys.Field(field, index);

    public string? Translation(int index)
    {
        Entry?[]? table = Volatile.Read(ref entries);
        return localizer?.Find(table is null ? Key(index) : Volatile.Read(ref table[index])?.Key ?? Key(index));
    }

    public IReadOnlyList<FieldTextToken> Read(int index)
    {
        Entry?[]? table = Volatile.Read(ref entries);
        if (table is null)
        {
            Entry?[] created = new Entry?[texts.Count];
            table = Interlocked.CompareExchange(ref entries, created, null) ?? created;
        }
        ref Entry? slot = ref table[index];
        Entry? entry = Volatile.Read(ref slot);
        string? key = localizer is null ? null : entry?.Key ?? Key(index);
        string? translation = key is null ? null : localizer!.Find(key);
        if (entry is null || entry.Translation != translation)
        {
            entry = new Entry(key, translation, Ff7DialogueText.Resolve(texts[index].Span, japanese, translation));
            Volatile.Write(ref slot, entry);
        }
        return entry.Tokens;
    }
}
