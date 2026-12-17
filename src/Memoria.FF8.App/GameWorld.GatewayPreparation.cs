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
        // Only the destination's assets are prepared. The live request supplies the arrival
        // coordinates, direction and native packet, including for a scripted door.
        PreparedGateway? result = !restoring && arrival?.FieldId == fieldId && gatewayPreparation?.Destination == fieldId ? ReadPreparedGateway() : null;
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
        int? destination = SelectNearbyGateway(Events.FieldId, new Vector3(player.X, player.Y, player.Z), Events.InfGateways, Events.Actors, assets);
        long generation = FieldResourceCatalogGeneration;
        if (gatewayPreparation is { } current)
        {
            if (!current.Cancelled && current.SourceFieldId == Events.FieldId && current.Destination == destination && current.CatalogGeneration == generation)
            {
                return;
            }
            CancelGatewayPreparation();
        }
        if (gatewayPreparation is not null || destination is not int fieldId || !assets.CanPrepareField(fieldId))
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
        bool prepareAtlas = PrepareGatewayBackgroundAtlas;
        Task<PreparedGateway?> task = Task.Run(() => PrepareGateway(directory, fieldId, snapshot, prepareAtlas, token));
        gatewayPreparation = new(Events.FieldId, fieldId, generation, cancellation, task);
    }

    internal static int? SelectNearbyGateway(int sourceFieldId, Vector3 position, IReadOnlyList<InfGateway> gateways, IReadOnlyList<ActorState> actors, GameAssets? assets = null)
    {
        int? destination = null;
        float distance = GatewayPreparationDistance * GatewayPreparationDistance;
        for (int index = 0; index < gateways.Count; index++)
        {
            InfGateway gateway = gateways[index];
            FieldTransition target = gateway.Destination;
            if (target.FieldId is < 0 or >= 0x7FFF || target.Direction is < 0 or > 255 ||
                target.FieldId >= 72 && (target.X == 0x7FFF || target.Triangle is < 0 or >= 0x7FFF))
            {
                continue;
            }
            Consider(target.FieldId, gateway.Start, gateway.End);
        }
        for (int index = 0; index < actors.Count; index++)
        {
            if (actors[index] is { Active: true, LineEnabled: true, PreparedFieldId: int fieldId, LineStart: Vector3 start, LineEnd: Vector3 end } && fieldId is >= 72 and < 0x7FFF)
            {
                Consider(fieldId, start, end);
            }
        }
        return destination >= 72 && destination != sourceFieldId ? destination : null;

        void Consider(int fieldId, Vector3 start, Vector3 end)
        {
            Vector3 segment = end - start;
            float length = segment.LengthSquared();
            if (length == 0 || fieldId != sourceFieldId && assets?.HasCachedField(fieldId) == true)
            {
                return;
            }
            float projection = Math.Clamp(Vector3.Dot(position - start, segment) / length, 0, 1);
            float candidateDistance = Vector3.DistanceSquared(position, start + projection * segment);
            if (candidateDistance <= distance)
            {
                destination = fieldId;
                distance = candidateDistance;
            }
        }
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

    private sealed class GatewayPreparation(int sourceFieldId, int destination, long catalogGeneration, CancellationTokenSource cancellation, Task<PreparedGateway?> task) : IDisposable
    {
        internal int SourceFieldId { get; } = sourceFieldId;
        internal int Destination { get; } = destination;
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
