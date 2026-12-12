namespace Memoria.FF8.Assets;

internal sealed class BattleResourceResidency<T>(Func<int, (T Asset, IDisposable Ownership)> load, Func<T, T> project, int retiredCapacity = 2) : IDisposable
{
    private sealed class Entry(T asset, IDisposable ownership)
    {
        internal T Asset { get; } = asset;
        internal IDisposable Ownership { get; } = ownership;
        internal int Consumers;
        internal bool Unscoped;
        internal LinkedListNode<int>? Retired;
    }

    private readonly Dictionary<int, Entry> entries = [];
    private readonly LinkedList<int> retired = [];
    private bool disposed;

    internal T LoadUnscoped(int resourceId)
    {
        Entry entry = Read(resourceId, out T selected);
        entry.Unscoped = true;
        RemoveRetired(entry);
        return selected;
    }

    internal BattleResourceLease<T> Acquire(int resourceId, Func<Func<T>, Action, BattleResourceLease<T>> lease)
    {
        Entry entry = Read(resourceId, out _);
        entry.Consumers++;
        RemoveRetired(entry);
        return lease(() =>
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return project(entry.Asset);
        }, () => Release(resourceId, entry));
    }

    private Entry Read(int resourceId, out T selected)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (entries.TryGetValue(resourceId, out Entry? entry))
        {
            selected = project(entry.Asset);
            return entry;
        }
        (T asset, IDisposable ownership) = load(resourceId);
        try
        {
            selected = project(asset);
            entry = new(asset, ownership);
            entries.Add(resourceId, entry);
            return entry;
        }
        catch
        {
            ownership.Dispose();
            throw;
        }
    }

    private void Release(int resourceId, Entry entry)
    {
        if (disposed)
        {
            return;
        }
        entry.Consumers--;
        if (entry.Consumers != 0 || entry.Unscoped)
        {
            return;
        }
        entry.Retired = retired.AddLast(resourceId);
        while (retired.Count > retiredCapacity)
        {
            int retiredId = retired.First!.Value;
            Entry removed = entries[retiredId];
            RemoveRetired(removed);
            entries.Remove(retiredId);
            removed.Ownership.Dispose();
        }
    }

    private void RemoveRetired(Entry entry)
    {
        if (entry.Retired is { } node)
        {
            retired.Remove(node);
            entry.Retired = null;
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        foreach (Entry entry in entries.Values)
        {
            entry.Ownership.Dispose();
        }
        entries.Clear();
        retired.Clear();
    }
}
