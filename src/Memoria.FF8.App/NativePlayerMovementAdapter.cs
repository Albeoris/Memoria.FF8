using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

public static class NativePlayerMovementAdapter
{
    public static bool Supports(FieldAssets field, SceneEventState scene, ActorState actor)
    {
        return field.Id >= 72 && SupportsBinding(scene, actor.ObjectId) && (uint)actor.ModelId < field.Models.Count && actor.PushRadius is >= 0 and <= ushort.MaxValue;
    }

    public static NativePlayerMovementResult? Resolve(FieldAssets field, SceneEventState scene, NativePlayerMovementQuery query)
    {
        return ResolveCore(field, scene, query, true).Full;
    }

    public static NativePlayerMovementEndpoint? ResolveEndpoint(FieldAssets field, SceneEventState scene, NativePlayerMovementQuery query)
    {
        return ResolveCore(field, scene, query, false).Endpoint;
    }

    private static (NativePlayerMovementResult? Full, NativePlayerMovementEndpoint? Endpoint) ResolveCore(FieldAssets field, SceneEventState scene, NativePlayerMovementQuery query, bool includeDetails)
    {
        if (field.Id < 72 || !SupportsBinding(scene, query.ObjectId) || query.Direction is < 0 or > byte.MaxValue || query.EarlyRetryState is null or > 1 || query.EarlyRetryState != scene.NativePlayerEarlyRetryState || query.Radius is < 0 or > ushort.MaxValue || !SupportsSpeed(scene, query))
        {
            return default;
        }
        FieldNativeMovementRequest request = new(query.Triangle, query.FixedX, query.FixedY, query.FixedZ, (byte)query.Direction, query.Speed, (ushort)query.Radius, true, false, query.EarlyRetryState.Value, true);
        Func<FieldNativeGroundProbe, bool>? fullCollision = includeDetails ? probe => query.HasActorCollision?.Invoke(new NativePlayerGroundProbe(probe.FixedX, probe.FixedY, probe.NativeHeight!.Value)) == true : null;
        Func<FieldNativeGroundContact, bool>? endpointCollision = !includeDetails ? probe => query.HasActorCollision?.Invoke(new NativePlayerGroundProbe(probe.FixedX, probe.FixedY, probe.NativeHeight)) == true : null;
        (FieldNativeMovementEndpoint Endpoint, FieldNativeMovementResult? Report) Evaluate(FieldNativeMovementRequest input)
        {
            if (!includeDetails)
            {
                return (FieldNativeMovementProbe.ResolveEndpoint(field.Walkmesh, input, scene.LockedTriangles, endpointCollision), null);
            }
            FieldNativeMovementResult full = FieldNativeMovementProbe.Resolve(field.Walkmesh, input, scene.LockedTriangles, fullCollision);
            return (new(full.Status, full.FixedX, full.FixedY, full.FixedZ, full.Triangle, full.Direction, full.EarlyRetryState, full.RetryCount, IsStraightInteriorStep(full, input), full.UnsupportedReason), full);
        }
        var result = Evaluate(request);
        // Each extra stride starts at the original fixed-point endpoint.
        // Leave steering, triangle changes and blocked probes to their own callback.
        for (int stride = 1; stride < query.StrideCount && result.Endpoint.StraightInterior; stride++)
        {
            FieldNativeMovementRequest next = request with { FixedX = result.Endpoint.FixedX, FixedY = result.Endpoint.FixedY, FixedZ = result.Endpoint.FixedZ, EarlyRetryState = 0 };
            var candidate = Evaluate(next);
            if (!candidate.Endpoint.StraightInterior)
            {
                break;
            }
            result = candidate;
        }
        // A triangle is convex. If the first ordinary step and the accelerated
        // endpoint have the same clear center and fans in this triangle, the
        // intermediate movement stays inside it without crossing an edge.
        if (query.StrideCount == 1 && scene.MovieActors?.Active != true && query.FastSpeed > query.Speed && query.FastSpeed <= 7929 * PlayerMovementSpeed.AutoPlayTranslationMultiplier && result.Endpoint.StraightInterior)
        {
            var fast = Evaluate(request with { Speed = query.FastSpeed });
            if (fast.Endpoint.StraightInterior)
            {
                result = fast;
            }
        }
        FieldNativeMovementEndpoint endpoint = result.Endpoint;
        bool blocked = endpoint.Status == FieldNativeMovementStatus.Blocked;
        int maximumAttempts = request.EarlyRetryState == 1 ? 2 : 16;
        if (endpoint.Status != FieldNativeMovementStatus.Accepted && !blocked || endpoint.EarlyRetryState != 0 || endpoint.RetryCount < 1 || endpoint.RetryCount > maximumAttempts + 1 || !blocked && endpoint.RetryCount > maximumAttempts)
        {
            return default;
        }
        NativePlayerMovementEndpoint projected = new(endpoint.FixedX, endpoint.FixedY, endpoint.FixedZ, endpoint.Triangle, endpoint.Direction, !blocked);
        if (!includeDetails)
        {
            return (null, projected);
        }
        FieldNativeMovementResult detailed = result.Report!;
        if (detailed.Proposals.Count < 1 || detailed.Proposals.Count > maximumAttempts || detailed.RetryCount != detailed.Proposals.Count + (detailed.RetryCount > maximumAttempts ? 1 : 0) || detailed.Proposals[0].Direction != query.Direction || detailed.Status == FieldNativeMovementStatus.Accepted && detailed.Direction != detailed.Proposals[^1].Direction || detailed.Proposals.Any(proposal => proposal.FanProbes.Count != 3 || proposal.FanProbes.Any(probe => !probe.Supported || probe.NativeHeight is null)))
        {
            return default;
        }
        NativeJoinMovementProposal[] proposals = detailed.Proposals.Select(proposal => new NativeJoinMovementProposal(proposal.FixedX, proposal.FixedY, proposal.Direction)).ToArray();
        IReadOnlyList<NativePlayerGroundProbe>[] probes = detailed.Proposals.Select(proposal => (IReadOnlyList<NativePlayerGroundProbe>)proposal.FanProbes.Select(probe => new NativePlayerGroundProbe(probe.FixedX, probe.FixedY, probe.NativeHeight!.Value, probe.ActorCollision)).ToArray()).ToArray();
        NativePlayerMovementResult movement = new(detailed.FixedX, detailed.FixedY, detailed.FixedZ, detailed.Triangle, detailed.Direction, proposals, ProposalGroundProbes: probes, Accepted: !blocked)
        {
            BlockedCenterHeight = blocked ? detailed.CenterProbe?.NativeHeight : null
        };
        return (movement, projected);
    }

    private static bool IsStraightInteriorStep(FieldNativeMovementResult result, FieldNativeMovementRequest request)
    {
        return result.Status == FieldNativeMovementStatus.Accepted && result.Proposals.Count == 1 && result.Triangle == request.Triangle && result.CenterProbe?.TraversedTriangles.Count == 1 && result.Proposals[0].FanProbes.All(probe => probe.Triangle == request.Triangle && probe.TraversedTriangles.Count == 1);
    }

    private static bool SupportsBinding(SceneEventState scene, int objectId)
    {
        return scene.NativeFieldLoadVersion == 1 && scene.NativePartyTraceVersion == 1 && NativeFieldPartyBinding.TryGetObjectId(scene, 0, out int leaderObjectId) && leaderObjectId == objectId;
    }

    private static bool SupportsSpeed(SceneEventState scene, NativePlayerMovementQuery query)
    {
        if (query.SpeedPercent is < PlayerMovementSpeed.MinimumPercent or > PlayerMovementSpeed.MaximumPercent)
        {
            return false;
        }
        // Movie callbacks already compensate for their own cadence.
        if (scene.MovieActors?.Active == true)
        {
            return query.StrideCount == 1 && query.Speed is 5392 or 15859;
        }
        int maximumStrides = (query.SpeedPercent + 99) / 100;
        return query.StrideCount >= 1 && query.StrideCount <= maximumStrides && query.Speed is 2696 or 7929;
    }
}
