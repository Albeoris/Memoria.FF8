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
        if (field.Id < 72 || !SupportsBinding(scene, query.ObjectId) || query.Direction is < 0 or > byte.MaxValue || query.EarlyRetryState is null or > 1 || query.EarlyRetryState != scene.NativePlayerEarlyRetryState || query.Radius is < 0 or > ushort.MaxValue || !SupportsSpeed(scene, query))
        {
            return null;
        }
        FieldNativeMovementRequest request = new(query.Triangle, query.FixedX, query.FixedY, query.FixedZ, (byte)query.Direction, query.Speed, (ushort)query.Radius, true, false, query.EarlyRetryState.Value, true);
        bool HasCollision(FieldNativeGroundProbe probe)
        {
            return query.HasActorCollision?.Invoke(new NativePlayerGroundProbe(probe.FixedX, probe.FixedY, probe.NativeHeight!.Value)) == true;
        }
        FieldNativeMovementResult result = FieldNativeMovementProbe.Resolve(field.Walkmesh, request, scene.LockedTriangles, HasCollision);
        // Each extra stride starts at the original fixed-point endpoint.
        // Leave steering, triangle changes and blocked probes to their own callback.
        for (int stride = 1; stride < query.StrideCount && IsStraightInteriorStep(result, request); stride++)
        {
            FieldNativeMovementRequest next = request with { FixedX = result.FixedX, FixedY = result.FixedY, FixedZ = result.FixedZ, EarlyRetryState = 0 };
            FieldNativeMovementResult candidate = FieldNativeMovementProbe.Resolve(field.Walkmesh, next, scene.LockedTriangles, HasCollision);
            if (!IsStraightInteriorStep(candidate, next))
            {
                break;
            }
            result = candidate;
        }
        // A triangle is convex. If the first ordinary step and the accelerated
        // endpoint have the same clear center and fans in this triangle, the
        // intermediate movement stays inside it without crossing an edge.
        if (query.StrideCount == 1 && scene.MovieActors?.Active != true && query.FastSpeed > query.Speed && query.FastSpeed <= 7929 * PlayerMovementSpeed.AutoPlayTranslationMultiplier && IsStraightInteriorStep(result, request))
        {
            FieldNativeMovementResult fast = FieldNativeMovementProbe.Resolve(field.Walkmesh, request with { Speed = query.FastSpeed }, scene.LockedTriangles, HasCollision);
            if (IsStraightInteriorStep(fast, request))
            {
                result = fast;
            }
        }
        bool blocked = result.Status == FieldNativeMovementStatus.Blocked;
        int maximumAttempts = request.EarlyRetryState == 1 ? 2 : 16;
        if (result.Status != FieldNativeMovementStatus.Accepted && !blocked || result.Proposals.Count < 1 || result.Proposals.Count > maximumAttempts || result.RetryCount != result.Proposals.Count + (result.RetryCount > maximumAttempts ? 1 : 0) || result.Proposals[0].Direction != query.Direction || result.Status == FieldNativeMovementStatus.Accepted && result.Direction != result.Proposals[^1].Direction || result.EarlyRetryState != 0 || result.Proposals.Any(proposal => proposal.FanProbes.Count != 3 || proposal.FanProbes.Any(probe => !probe.Supported || probe.NativeHeight is null)))
        {
            return null;
        }
        NativeJoinMovementProposal[] proposals = result.Proposals.Select(proposal => new NativeJoinMovementProposal(proposal.FixedX, proposal.FixedY, proposal.Direction)).ToArray();
        IReadOnlyList<NativePlayerGroundProbe>[] probes = result.Proposals.Select(proposal => (IReadOnlyList<NativePlayerGroundProbe>)proposal.FanProbes.Select(probe => new NativePlayerGroundProbe(probe.FixedX, probe.FixedY, probe.NativeHeight!.Value, probe.ActorCollision)).ToArray()).ToArray();
        return new NativePlayerMovementResult(result.FixedX, result.FixedY, result.FixedZ, result.Triangle, result.Direction, proposals, ProposalGroundProbes: probes, Accepted: !blocked);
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
