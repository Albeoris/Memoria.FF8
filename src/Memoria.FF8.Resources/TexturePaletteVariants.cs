namespace Memoria.FF8.Resources;

/// <summary>Immutable-generation native palette alternatives, decoded only when a consumer selects a slot.</summary>
public sealed class TexturePaletteVariants<T>(Func<int, T?> resolve) where T : class
{
    private readonly Dictionary<int, T?> selected = [];
    private long generation;

    public long Generation => Volatile.Read(ref generation);

    public IReadOnlyList<T> MaterializedValues
    {
        get
        {
            lock (selected)
            {
                return selected.Values.OfType<T>().ToArray();
            }
        }
    }

    public T? Select(int slot)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        lock (selected)
        {
            if (!selected.TryGetValue(slot, out T? replacement))
            {
                replacement = resolve(slot);
                selected.Add(slot, replacement);
                Interlocked.Increment(ref generation);
            }
            return replacement;
        }
    }
}
