using System.Buffers;

namespace Memoria.FF8.Runtime;

/// <summary>Publishes completed JSON chunks even inside a single large field document or converter.</summary>
internal sealed class SnapshotJsonBuffer(Stream destination) : IBufferWriter<byte>, IDisposable
{
    private const int ChunkSize = 64 * 1024;
    private byte[] buffer = [];

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sizeHint);
        // A single unsegmented JSON token may require a larger contiguous span.
        if (buffer.Length == 0 || sizeHint > buffer.Length)
        {
            Release();
            buffer = ArrayPool<byte>.Shared.Rent(Math.Max(ChunkSize, sizeHint));
        }
        return buffer;
    }

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        return GetMemory(sizeHint).Span;
    }

    public void Advance(int count)
    {
        ReadOnlySpan<byte> remaining = buffer.AsSpan(0, count);
        while (!remaining.IsEmpty)
        {
            int length = Math.Min(ChunkSize, remaining.Length);
            destination.Write(remaining[..length]);
            remaining = remaining[length..];
        }
        if (buffer.Length > ChunkSize)
        {
            Release();
        }
    }

    public void Dispose()
    {
        Release();
    }

    private void Release()
    {
        if (buffer.Length == 0)
        {
            return;
        }
        ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        buffer = [];
    }
}
