namespace Memoria.FF8.Assets;

/// <summary>Retains live battle resource materials until this consumer has finished using them.</summary>
public sealed class BattleResourceLease<T> : IDisposable
{
    private Func<T>? read;
    private Action? release;

    internal BattleResourceLease(Func<T> read, Action release)
    {
        this.read = read;
        this.release = release;
    }

    public T Value
    {
        get
        {
            Func<T>? current = read;
            ObjectDisposedException.ThrowIf(current is null, this);
            return current();
        }
    }

    public void Dispose()
    {
        Action? current = Interlocked.Exchange(ref release, null);
        read = null;
        current?.Invoke();
    }
}
