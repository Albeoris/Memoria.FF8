using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private const float GatewayPreparationDistance = 2048;
    private GatewayPreparation? gatewayPreparation;

    internal bool PrepareGatewayBackgroundAtlas { get; init; }
    internal FieldAssets? PreparedGatewayField => ReadPreparedGateway()?.Field.Presentation;
    internal FieldRenderer.BackgroundAtlasCache.PreparedAtlas? PreparedGatewayAtlas => ReadPreparedGateway()?.Atlas;
    internal long FieldResourceCatalogGeneration => assets.Resources.CatalogGeneration;

    private PreparedGateway? ReadPreparedGateway()
    {
        if (gatewayPreparation is { Cancelled: false } request && request.CatalogGeneration == FieldResourceCatalogGeneration &&
            request.SourceFieldId == Field?.Id && request.Task.IsCompletedSuccessfully && request.Task.Result is { } result &&
            result.Field.CatalogGeneration == request.CatalogGeneration)
        {
            return result;
        }
        return null;
    }

    private PreparedGateway? TakeGatewayPreparation(int fieldId, FieldTransition? arrival, bool restoring)
    {
        PreparedGateway? result = !restoring && arrival?.FieldId == fieldId && gatewayPreparation?.Destination == arrival ? ReadPreparedGateway() : null;
        CancelGatewayPreparation();
        return result;
    }

    private void UpdateGatewayPreparation()
    {
        if (modelOverrides is not GameResourceHost host || !ReferenceEquals(assets.Resources, host.Resources) ||
            session.State.Scene != SceneKind.Field || HasPendingBattle || battle is not null || Events.Scene.MapJumpDisabled ||
            !Events.IsUserControlEnabled || Events.IsMovementBlockedByDialogue || Events.PlayerActor is not { Active: true, Visible: true } player)
        {
            CancelGatewayPreparation();
            return;
        }
        FieldTransition? destination = SelectNearbyGateway(Events.FieldId, new Vector3(player.X, player.Y, player.Z), Events.InfGateways);
        long generation = FieldResourceCatalogGeneration;
        if (gatewayPreparation is { } current)
        {
            if (!current.Cancelled && current.SourceFieldId == Events.FieldId && current.Destination == destination && current.CatalogGeneration == generation)
            {
                return;
            }
            CancelGatewayPreparation();
        }
        if (gatewayPreparation is not null || destination is null || !assets.CanPrepareField(destination.FieldId))
        {
            return;
        }
        DetachedGameResourceSnapshot snapshot;
        try
        {
            snapshot = host.CaptureDetachedResources();
        }
        catch (Exception exception) when (IsSpeculativeFailure(exception))
        {
            return;
        }
        CancellationTokenSource cancellation = new();
        CancellationToken token = cancellation.Token;
        string directory = assets.GameDirectory;
        int fieldId = destination.FieldId;
        bool prepareAtlas = PrepareGatewayBackgroundAtlas;
        Task<PreparedGateway?> task = Task.Run(() => PrepareGateway(directory, fieldId, snapshot, prepareAtlas, token));
        gatewayPreparation = new(Events.FieldId, destination, generation, cancellation, task);
    }

    internal static FieldTransition? SelectNearbyGateway(int sourceFieldId, Vector3 position, IReadOnlyList<InfGateway> gateways)
    {
        FieldTransition? destination = null;
        float distance = GatewayPreparationDistance * GatewayPreparationDistance;
        foreach (InfGateway gateway in gateways)
        {
            FieldTransition target = gateway.Destination;
            if (target.FieldId is < 0 or >= 0x7FFF || target.Direction is < 0 or > 255 ||
                target.FieldId >= 72 && (target.X == 0x7FFF || target.Triangle is < 0 or >= 0x7FFF))
            {
                continue;
            }
            Vector3 segment = gateway.End - gateway.Start;
            float length = segment.LengthSquared();
            if (length == 0)
            {
                continue;
            }
            float projection = Math.Clamp(Vector3.Dot(position - gateway.Start, segment) / length, 0, 1);
            float candidateDistance = Vector3.DistanceSquared(position, gateway.Start + projection * segment);
            if (candidateDistance <= distance)
            {
                destination = target;
                distance = candidateDistance;
            }
        }
        return destination is { FieldId: >= 72 } && destination.FieldId != sourceFieldId ? destination : null;
    }

    private static PreparedGateway? PrepareGateway(string directory, int fieldId, DetachedGameResourceSnapshot snapshot, bool prepareAtlas, CancellationToken token)
    {
        using (snapshot)
        {
            try
            {
                token.ThrowIfCancellationRequested();
                using DetachedGameResources detached = snapshot.Open();
                using GameAssets worker = new(directory, resources: detached.Resources, modelOverrides: detached.ModelOverrides);
                if (worker.PrepareField(fieldId, token) is not { Presentation: { } presentation } field)
                {
                    return null;
                }
                token.ThrowIfCancellationRequested();
                FieldRenderer.BackgroundAtlasCache.PreparedAtlas? atlas = null;
                if (prepareAtlas)
                {
                    try
                    {
                        atlas = FieldRenderer.BackgroundAtlasCache.Prepare(presentation);
                    }
                    catch (Exception exception) when (IsSpeculativeFailure(exception))
                    {
                        // Field entry still has the authoritative renderer and error handling.
                    }
                }
                token.ThrowIfCancellationRequested();
                return new(field, atlas);
            }
            catch (Exception exception) when (IsSpeculativeFailure(exception))
            {
                return null;
            }
        }
    }

    private static bool IsSpeculativeFailure(Exception exception)
    {
        return exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or ArgumentException or OperationCanceledException;
    }

    private void CancelGatewayPreparation()
    {
        if (gatewayPreparation is not { } current)
        {
            return;
        }
        current.Cancel();
        if (current.Task.IsCompleted)
        {
            current.Dispose();
            gatewayPreparation = null;
        }
    }

    private sealed record PreparedGateway(GameAssets.PreparedField Field, FieldRenderer.BackgroundAtlasCache.PreparedAtlas? Atlas);

    private sealed class GatewayPreparation(int sourceFieldId, FieldTransition destination, long catalogGeneration, CancellationTokenSource cancellation, Task<PreparedGateway?> task) : IDisposable
    {
        internal int SourceFieldId { get; } = sourceFieldId;
        internal FieldTransition Destination { get; } = destination;
        internal long CatalogGeneration { get; } = catalogGeneration;
        internal Task<PreparedGateway?> Task { get; } = task;
        internal bool Cancelled => cancellation.IsCancellationRequested;

        internal void Cancel()
        {
            if (!Cancelled)
            {
                cancellation.Cancel();
            }
        }

        public void Dispose()
        {
            Cancel();
            if (Task.IsCompleted)
            {
                _ = Task.Exception;
                cancellation.Dispose();
            }
            else
            {
                _ = Task.ContinueWith(completed =>
                {
                    _ = completed.Exception;
                    cancellation.Dispose();
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
    }
}
