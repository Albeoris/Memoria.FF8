using System.Threading.Channels;

namespace Memoria.FF8.Media;

// One decoder produces frames. Consumers may return their leases from any thread.
internal sealed class MovieFrameBuffer(int frameBytes, int maximumBuffers)
{
    private readonly Channel<byte[]> available = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
    private int created;

    internal int Created => Volatile.Read(ref created);

    internal ValueTask<byte[]> RentAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (available.Reader.TryRead(out byte[]? pixels))
        {
            return ValueTask.FromResult(pixels);
        }
        if (created < maximumBuffers)
        {
            created++;
            return ValueTask.FromResult(GC.AllocateUninitializedArray<byte>(frameBytes));
        }
        return available.Reader.ReadAsync(cancellationToken);
    }

    internal void Return(byte[] pixels)
    {
        available.Writer.TryWrite(pixels);
    }

    internal void ReleaseRetainedBuffers()
    {
        available.Writer.TryComplete();
        while (available.Reader.TryRead(out _))
        {
        }
    }
}

/// <summary>Pixels belong to the borrower until it disposes the frame or detaches a public copy.</summary>
internal sealed class DecodedMovieFrame(long index, byte[] rgba, MovieFrameBuffer owner) : IDisposable
{
    private byte[]? pixels = rgba;

    internal long Index { get; } = index;
    internal byte[] Pixels => pixels ?? throw new ObjectDisposedException(nameof(DecodedMovieFrame));

    internal MovieFrame Detach()
    {
        return new(Index, Pixels.ToArray());
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref pixels, null) is { } returned)
        {
            owner.Return(returned);
        }
    }
}
