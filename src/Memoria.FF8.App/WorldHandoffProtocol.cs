using System.IO.Pipes;

namespace Memoria.FF8;

/// <summary>Confirms visible coverage before the source gives up platform ownership.</summary>
internal sealed class WorldHandoffProtocol(PipeStream pipe, Task peerExited, CancellationToken cancellation)
{
    internal const byte ReadyMarker = (WorldLaunchSpecification.CurrentVersion << 4) | 1;
    internal const byte RequestCoverMarker = (WorldLaunchSpecification.CurrentVersion << 4) | 2;
    internal const byte CoveredMarker = (WorldLaunchSpecification.CurrentVersion << 4) | 3;
    internal const byte CommitMarker = (WorldLaunchSpecification.CurrentVersion << 4) | 4;

    private Task? ready;
    private Task? activation;
    private Task? covered;
    private volatile bool coverRequested;
    private bool coverAcknowledged;

    internal bool DestinationReady => ready?.IsCompletedSuccessfully == true;
    internal bool CoverRequested => covered is not null;
    internal bool CoverRequestReceived => coverRequested;
    internal bool CanActivate => coverAcknowledged && activation?.IsCompletedSuccessfully == true;
    internal bool IsCovered => covered?.IsCompletedSuccessfully == true;
    internal bool Committed { get; private set; }

    internal Task WaitForReadyAsync()
    {
        return ready ??= ExpectAsync(ReadyMarker, "The destination game host did not acknowledge readiness for this transfer protocol.");
    }

    internal void AcknowledgeReady()
    {
        if (activation is not null)
        {
            return;
        }

        Send(ReadyMarker);
        activation = WaitForCommitAsync();
    }

    internal void AcknowledgeCover()
    {
        if (!CoverRequestReceived)
        {
            throw new InvalidOperationException("The originating game host has not requested visible coverage.");
        }

        if (coverAcknowledged)
        {
            return;
        }

        Send(CoveredMarker);
        coverAcknowledged = true;
    }

    internal void RequestCover()
    {
        if (!DestinationReady)
        {
            throw new InvalidOperationException("The destination game host is not ready.");
        }

        if (CoverRequested)
        {
            throw new InvalidOperationException("The destination game host has already been asked for visible coverage.");
        }

        Send(RequestCoverMarker);
        covered = ExpectAsync(CoveredMarker, "The destination game host did not acknowledge visible coverage.");
    }

    internal void Commit(Action shutdown)
    {
        if (!IsCovered || Committed)
        {
            throw new InvalidOperationException("Only a covered and uncommitted world transfer can release the source.");
        }
        shutdown();
        Send(CommitMarker);
        Committed = true;
    }

    internal void ThrowIfFailed()
    {
        ThrowIfFailed(ready);
        ThrowIfFailed(activation);
        ThrowIfFailed(covered);
    }

    private static void ThrowIfFailed(Task? task)
    {
        if (task?.IsCompleted == true)
        {
            task.GetAwaiter().GetResult();
        }
    }

    private async Task WaitForCommitAsync()
    {
        await ExpectAsync(RequestCoverMarker, "The world transfer was cancelled before the destination was revealed.");
        coverRequested = true;
        await ExpectAsync(CommitMarker, "The world transfer was cancelled before the source committed.");
        await peerExited.WaitAsync(cancellation);
    }

    private async Task ExpectAsync(byte expected, string error)
    {
        byte[] message = new byte[1];
        try
        {
            await pipe.ReadExactlyAsync(message, cancellation);
        }
        catch (EndOfStreamException failure)
        {
            throw new EndOfStreamException(error, failure);
        }
        if (message[0] != expected)
        {
            throw new IOException(error);
        }
    }

    private void Send(byte message)
    {
        pipe.WriteByte(message);
        pipe.Flush();
    }
}
