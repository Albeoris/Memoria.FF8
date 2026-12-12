using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;

namespace Memoria.FF8;

internal sealed record AutoPlayWalkResult(bool Arrived, bool Interrupted, int? GatewayIndex = null, bool ContactTriggered = false, int? InterruptingObjectId = null);

internal sealed partial class GameWorld
{
    internal bool StepAsideForAutoPlay(NativeScriptMovementState move)
    {
        if (Events.PlayerActor is not ActorState player || Events.Scene.NativePlayerPosition is not FieldFixedPosition position)
        {
            return false;
        }
        Vector2 start = new(move.FixedX / 4096f, move.FixedY / 4096f);
        Vector2 segment = new Vector2(move.TargetX / 4096f, move.TargetY / 4096f) - start;
        float lengthSquared = segment.LengthSquared();
        if (lengthSquared == 0)
        {
            return false;
        }
        float Clearance(Vector2 point)
        {
            float along = Math.Clamp(Vector2.Dot(point - start, segment) / lengthSquared, 0, 1);
            return Vector2.DistanceSquared(point, start + along * segment);
        }
        float best = Clearance(new(position.X / 4096f, position.Y / 4096f));
        Vector2? selected = null;
        for (int heading = 0; heading < 16; heading++)
        {
            float angle = heading * MathF.PI / 8;
            Vector2 delta = new(MathF.Sin(angle), -MathF.Cos(angle));
            NativePlayerMovementResult probe = Events.ProbeAutoPlayMovement(position, player.WalkmeshTriangle, delta);
            if (!probe.Accepted)
            {
                continue;
            }
            float clearance = Clearance(new(probe.FixedX / 4096f, probe.FixedY / 4096f));
            if (clearance > best)
            {
                best = clearance;
                selected = delta;
            }
        }
        if (selected is not Vector2 direction)
        {
            return false;
        }
        // Publish an ordinary input callback and leave all collision and script state native.
        StepAutoPlayWalking(direction, Events.FieldId, [], -1, null, out bool moved, allowFast: false);
        return moved;
    }

    public AutoPlayWalkResult WalkAutoPlayApproach(AutoPlayTarget target, Action onProgress, AutoPlayIdleDeadline? idleDeadline = null, IReadOnlySet<int>? avoidedLines = null, int? requiredGateway = null)
    {
        return WalkAutoPlayApproach(target, onProgress, idleDeadline, avoidedLines, requiredGateway, yieldFieldWork: null).GetAwaiter().GetResult();
    }

    internal async ValueTask<AutoPlayWalkResult> WalkAutoPlayApproach(AutoPlayTarget target, Action onProgress, AutoPlayIdleDeadline? idleDeadline, IReadOnlySet<int>? avoidedLines, int? requiredGateway, Func<ValueTask>? yieldFieldWork)
    {
        bool restoreFast = AutoPlayFastMovement && Events.FieldId == 561 &&
            Events.EventMemory.Read(376, 1).Values is [0] && Events.EventMemory.Read(373, 1).Values is [int keys] && (keys & 4) == 0 &&
            ReadAutoPlayFieldProgramHash(561) == AutoPlayTraversalPolicy.CastleBridgeProgram;
        if (!restoreFast)
        {
            return await WalkAutoPlayApproachCore(target, onProgress, idleDeadline, avoidedLines, requiredGateway, yieldFieldWork);
        }
        try
        {
            // NG-083: Walk on the bridge until the original key is picked up.
            AutoPlayFastMovement = false;
            return await WalkAutoPlayApproachCore(target, onProgress, idleDeadline, avoidedLines, requiredGateway, yieldFieldWork);
        }
        finally
        {
            AutoPlayFastMovement = true;
        }
    }

    private async ValueTask<AutoPlayWalkResult> WalkAutoPlayApproachCore(AutoPlayTarget target, Action onProgress, AutoPlayIdleDeadline? idleDeadline, IReadOnlySet<int>? avoidedLines, int? requiredGateway, Func<ValueTask>? yieldFieldWork)
    {
        int field = Events.FieldId;
        if (field == 777 && target is { ObjectId: 11, Kind: AutoPlayTargetKind.Contact, RequiresConfirm: false } && Events.Variables.GetValueOrDefault(256) == 467 &&
            TryWalkMissileLauncherApproach(target, onProgress) is { } launcherApproach)
        {
            return launcherApproach;
        }
        HashSet<int> pending = Events.Actors.Where(actor => Events.HasPendingAutoPlayInteraction(actor.ObjectId)).Select(actor => actor.ObjectId).ToHashSet();
        Vector2 destination = new(target.ApproachX ?? target.X, target.ApproachY ?? target.Y);
        WalkmeshPosition waypoint = new(new Vector3(destination, target.ApproachZ ?? target.Z), target.ApproachTriangle ?? target.Triangle);
        int approachObjectId = target.ObjectId;
        AutoPlayTarget? contactTarget = target.Kind == AutoPlayTargetKind.Talk ? null : target;
        if (target.Kind == AutoPlayTargetKind.Contact && target.CoverageId.StartsWith($"{field}:push:", StringComparison.Ordinal) && Events.PlayerActor is { } leader)
        {
            ActorState peer = Events.Actors[approachObjectId];
            Vector2 delta = new(peer.X - leader.X, peer.Y - leader.Y);
            if (delta != Vector2.Zero && Events.ProbeAutoPlayPushContact(approachObjectId, delta))
            {
                return StepAutoPlayWalking(delta, field, pending, approachObjectId, contactTarget, out _, allowFast: false);
            }
        }

        bool CrossesOtherTransition(FieldFixedPosition position, int fixedX, int fixedY, int fixedZ)
        {
            FieldFixedPosition proposed = new(fixedX, fixedY, fixedZ);
            return avoidedLines is { Count: > 0 } && avoidedLines.Any(line => line != approachObjectId && Events.CrossesAutoPlayDoor(position, proposed, line)) ||
                requiredGateway is int expected && Events.ProbeInfMovementGateway(position, proposed) is >= 0 and int crossing && crossing != expected;
        }
        NativePlayerMovementResult AvoidOtherTransitions(FieldFixedPosition position, NativePlayerMovementResult result)
        {
            return result.Accepted && CrossesOtherTransition(position, result.FixedX, result.FixedY, result.FixedZ) ? result with { Accepted = false } : result;
        }
        NativePlayerMovementEndpoint AvoidOtherEndpointTransitions(FieldFixedPosition position, NativePlayerMovementEndpoint result)
        {
            return result.Accepted && CrossesOtherTransition(position, result.FixedX, result.FixedY, result.FixedZ) ? result with { Accepted = false } : result;
        }
        NativePlayerMovementResult ProbeLiveStep(FieldFixedPosition position, int triangle, Vector2 delta)
        {
            return AvoidOtherTransitions(position, Events.ProbeAutoPlayMovement(position, triangle, delta));
        }
        int plannedTriangle = -1;
        for (int frame = 0; frame < 20_000; frame++)
        {
            if (yieldFieldWork is not null)
            {
                await yieldFieldWork();
            }
            if (Events.FieldId != field || NextTrigger.Kind != PlayerTriggerKind.Playable || !Events.CanAcceptMovementInput)
            {
                return new(false, true);
            }
            var nativeProbe = Events.CreateAutoPlayRouteEndpointProbe();
            NativePlayerMovementEndpoint ProbeRoute(FieldFixedPosition position, int triangle, Vector2 delta)
            {
                return AvoidOtherEndpointTransitions(position, nativeProbe(position, triangle, delta));
            }
            int currentTriangle = Events.PlayerActor!.WalkmeshTriangle;
            bool searchRoute = plannedTriangle != currentTriangle;
            plannedTriangle = currentTriangle;
            ValueTask<AutoPlayWalkResult> WalkRoute(AutoPlayWalkingRoute route)
            {
                return WalkAutoPlayRouteCooperatively(route, onProgress, approachObjectId, contact: null, contactTarget, avoidedLines is { Count: > 0 } || requiredGateway is not null ? ProbeLiveStep : null, allowFast: true, yieldFieldWork);
            }
            if (searchRoute && TryFindAutoPlayWalkingEndpointRoute(target, out AutoPlayWalkingRoute route, idleDeadline, ProbeRoute))
            {
                return await WalkRoute(route);
            }
            // A frozen peer layout cannot prove that future party-following steps
            // are unavailable. Reprobe each local step against live peers. Rebuild
            // the full route on triangle changes or when local progress stops.
            FieldFixedPosition position = Events.Scene.NativePlayerPosition ?? throw new NotSupportedException("Autoplay approach requires a retained native player position.");
            if (!searchRoute && Field is { } fieldAssets && AutoPlayWalkingWaypointReached(fieldAssets.Walkmesh, position, currentTriangle, waypoint, Math.Max(0.125f, Events.AutoPlayMovementStepDistance * 0.75f)))
            {
                return new(true, false);
            }
            Vector2 location = new(position.X / 4096f, position.Y / 4096f);
            float distance = Vector2.DistanceSquared(location, destination);
            Vector2? advance;
            using (idleDeadline?.Suspend())
            {
                advance = FindAutoPlayWalkingEndpointAdvance(position, currentTriangle, destination, ProbeRoute);
            }
            if (advance is null)
            {
                if (!searchRoute && TryFindAutoPlayWalkingEndpointRoute(target, out AutoPlayWalkingRoute refreshed, idleDeadline, ProbeRoute))
                {
                    return await WalkRoute(refreshed);
                }
                return new(false, false);
            }
            if (yieldFieldWork is not null)
            {
                await yieldFieldWork();
            }
            AutoPlayWalkResult step = StepAutoPlayWalking(advance.Value, field, pending, approachObjectId, contactTarget, out bool moved);
            if (step.Interrupted)
            {
                return step;
            }
            FieldFixedPosition actual = Events.Scene.NativePlayerPosition ?? throw new NotSupportedException("Autoplay approach requires the executed native player position.");
            if (!moved || Vector2.DistanceSquared(new(actual.X / 4096f, actual.Y / 4096f), destination) >= distance)
            {
                return new(false, false);
            }
            onProgress();
        }
        throw new NotSupportedException("Autoplay approach exceeded its bounded movement callback budget.");
    }

    private AutoPlayWalkResult? TryWalkMissileLauncherApproach(AutoPlayTarget target, Action onProgress)
    {
        if (Events.PlayerActor is not { Y: < -450 } || ReadAutoPlayFieldProgramHash(777) != AutoPlayTraversalPolicy.MissileLauncherProgram)
        {
            return null;
        }
        // NG-028: The west aisle avoids the launcher and the two workers.
        List<WalkmeshPosition> waypoints = [];
        foreach (Vector2 point in new Vector2[] { new(-155, -700), new(-350, -450), new(-400, -300), new(-400, -20), new(-280, -20), new(-250, -20) })
        {
            if (Events.ResolveWalkmesh?.Invoke(point.X, point.Y) is not { } waypoint)
            {
                return null;
            }
            waypoints.Add(waypoint);
        }
        AutoPlayWalkResult result = WalkAutoPlayRoute(new(waypoints), onProgress, target.ObjectId, approachTarget: target);
        return result.Interrupted ? result : null;
    }

    internal AutoPlayWalkResult? PrepareAutoPlayBridgeLift(AutoPlayTarget target, Action onProgress)
    {
        const string bridgeProgram = "7483B7BF06F1899A2760BA6CFB3310E429D9415AD7223FE62A922F7847EE73C4";
        if (Field is not { Id: 254 } field || target is not { Kind: AutoPlayTargetKind.Talk, ObjectId: 6 } || ReadAutoPlayFieldProgramHash(field.Id) != bridgeProgram || NativeFieldPartyBinding.ResolveActor(Events.Scene, Events.Actors, 2) is not { ObjectId: 5 } follower)
        {
            return null;
        }

        bool FollowerIsOnWalkmesh()
        {
            FieldNativeGroundProbe probe = FieldNativeMovementProbe.Probe(field.Walkmesh, follower.WalkmeshTriangle, (int)(follower.X * 4096), (int)(follower.Y * 4096), 0, 0, Events.Scene.LockedTriangles);
            return probe.Supported && probe.Steering == 0 && probe.Triangle == follower.WalkmeshTriangle;
        }

        if (FollowerIsOnWalkmesh())
        {
            return null;
        }

        // NG-037: Walk down the passage so the follower leaves the entry placement before the lift script takes control.
        if (Events.ResolveWalkmesh?.Invoke(27, 980) is not { } waypoint)
        {
            return new(false, false);
        }
        AutoPlayWalkResult walk = WalkAutoPlayRoute(new([waypoint]), onProgress, target.ObjectId, allowFast: false);
        return walk.Arrived && !FollowerIsOnWalkmesh() ? new(false, false) : walk;
    }

    internal static Vector2? FindAutoPlayWalkingAdvance(FieldFixedPosition position, int triangle, Vector2 destination, Func<FieldFixedPosition, int, Vector2, NativePlayerMovementResult> probe)
    {
        return FindAutoPlayWalkingEndpointAdvance(position, triangle, destination, (origin, currentTriangle, delta) => ProjectWalkingEndpoint(probe(origin, currentTriangle, delta)));
    }

    internal static Vector2? FindAutoPlayWalkingEndpointAdvance(FieldFixedPosition position, int triangle, Vector2 destination, Func<FieldFixedPosition, int, Vector2, NativePlayerMovementEndpoint> probe)
    {
        Vector2 location = new(position.X / 4096f, position.Y / 4096f);
        Vector2 direct = destination - location;
        float originalDistance = Vector2.DistanceSquared(location, destination);
        float Distance(NativePlayerMovementEndpoint result) => result.Accepted ? Vector2.DistanceSquared(new(result.FixedX / 4096f, result.FixedY / 4096f), destination) : float.PositiveInfinity;
        if (Distance(probe(position, triangle, direct)) < originalDistance)
        {
            return direct;
        }
        Vector2? selected = null;
        float bestDistance = originalDistance;
        for (int direction = 0; direction <= byte.MaxValue; direction++)
        {
            float angle = direction * MathF.PI / 128;
            Vector2 delta = new(MathF.Sin(angle), -MathF.Cos(angle));
            float distance = Distance(probe(position, triangle, delta));
            if (distance < bestDistance)
            {
                selected = delta;
                bestDistance = distance;
            }
        }
        return selected;
    }

    public AutoPlayWalkResult WalkAutoPlayRoute(AutoPlayWalkingRoute route, Action onProgress, int approachObjectId = -1, AutoPlayTarget? contact = null, AutoPlayTarget? approachTarget = null, Func<FieldFixedPosition, int, Vector2, NativePlayerMovementResult>? stepProbe = null, bool allowFast = true)
    {
        return WalkAutoPlayRouteCooperatively(route, onProgress, approachObjectId, contact, approachTarget, stepProbe, allowFast, yieldFieldWork: null).GetAwaiter().GetResult();
    }

    private async ValueTask<AutoPlayWalkResult> WalkAutoPlayRouteCooperatively(AutoPlayWalkingRoute route, Action onProgress, int approachObjectId, AutoPlayTarget? contact, AutoPlayTarget? approachTarget, Func<FieldFixedPosition, int, Vector2, NativePlayerMovementResult>? stepProbe, bool allowFast, Func<ValueTask>? yieldFieldWork)
    {
        int field = Events.FieldId;
        HashSet<int> pending = Events.Actors.Where(actor => Events.HasPendingAutoPlayInteraction(actor.ObjectId)).Select(actor => actor.ObjectId).ToHashSet();
        int frames = 0;
        foreach (WalkmeshPosition waypoint in route.Waypoints)
        {
            HashSet<(int X, int Y, int Triangle)> visited = [];
            float bestDistance = float.PositiveInfinity;
            while (true)
            {
                if (yieldFieldWork is not null)
                {
                    await yieldFieldWork();
                }
                if (Events.FieldId != field || NextTrigger.Kind != PlayerTriggerKind.Playable || !Events.CanAcceptMovementInput)
                {
                    return new(false, true);
                }
                FieldFixedPosition position = Events.Scene.NativePlayerPosition ?? throw new NotSupportedException("Autoplay walking requires a retained native player position.");
                ActorState player = Events.PlayerActor!;
                Vector2 delta = new(waypoint.Position.X - position.X / 4096f, waypoint.Position.Y - position.Y / 4096f);
                float distance = delta.Length();
                if (contact is null && AutoPlayWalkingWaypointReached(Field!.Walkmesh, position, player.WalkmeshTriangle, waypoint, Math.Max(0.125f, Events.AutoPlayMovementStepDistance * 0.75f)))
                {
                    break;
                }
                if (!visited.Add((position.X, position.Y, player.WalkmeshTriangle)))
                {
                    return new(false, false);
                }
                if (++frames > 20_000)
                {
                    throw new NotSupportedException("Autoplay walking exceeded its bounded movement callback budget.");
                }
                if (delta == Vector2.Zero && contact is not null)
                {
                    float angle = contact.Direction * MathF.PI / 128;
                    delta = new(MathF.Sin(angle), -MathF.Cos(angle));
                }
                if (stepProbe is not null && !stepProbe(position, player.WalkmeshTriangle, delta).Accepted)
                {
                    return new(false, false);
                }
                AutoPlayWalkResult step = StepAutoPlayWalking(delta, field, pending, approachObjectId, contact ?? approachTarget, out bool moved, allowFast);
                if (step.Interrupted)
                {
                    return step;
                }
                if (!moved)
                {
                    return new(false, false);
                }
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    onProgress();
                }
            }
        }
        return new(true, false);
    }

    private AutoPlayWalkResult StepAutoPlayWalking(Vector2 delta, int field, HashSet<int> pending, int approachObjectId, AutoPlayTarget? contact, out bool moved, bool allowFast = true)
    {
        Vector2 axes = Events.AutoPlayMovementAxes(delta);
        (bool? accepted, int? gateway) = Events.ObserveAutoPlayMovement(() => Apply(new(PlayerActionKind.Move, Horizontal: axes.X, Vertical: axes.Y)), allowFast ? delta.Length() : 0);
        moved = accepted == true;
        bool contacted = contact is { ObjectId: >= 0 } && Events.HasPendingAutoPlayInteraction(contact.ObjectId);
        int[] owners = Events.Actors.Where(actor => actor.ObjectId != approachObjectId && !pending.Contains(actor.ObjectId) && Events.HasPendingAutoPlayInteraction(actor.ObjectId)).Select(actor => actor.ObjectId).ToArray();
        bool interrupted = contacted || gateway is not null || Events.FieldId != field || NextTrigger.Kind != PlayerTriggerKind.Playable || !Events.CanAcceptMovementInput || Events.FieldFade?.Physical.Mode == 4 || owners.Length != 0;
        return new(false, interrupted, gateway, contacted, owners.Length == 1 ? owners[0] : null);
    }

    public bool IsAutoPlayTalkInReach(int objectId)
    {
        ActorState player = Events.PlayerActor!;
        ActorState actor = Events.Actors[objectId];
        long dx = (long)MathF.Floor(actor.X) - (long)MathF.Floor(player.X);
        long dy = (long)MathF.Floor(actor.Y) - (long)MathF.Floor(player.Y);
        int dz = (int)MathF.Floor(player.Z) - (int)MathF.Floor(actor.Z);
        long squared = dx * dx + dy * dy;
        return squared is > 0 and <= int.MaxValue && dz is > -256 and < 256 && (int)Math.Sqrt(squared) < (ushort)player.PushRadius + (ushort)actor.TalkRadius;
    }

    public AutoPlayWalkResult FaceAutoPlayActor(int objectId)
    {
        ActorState player = Events.PlayerActor!;
        ActorState actor = Events.Actors[objectId];
        return FaceAutoPlayDirection(new(actor.X - player.X, actor.Y - player.Y), objectId);
    }

    public AutoPlayWalkResult FaceAutoPlayTarget(AutoPlayTarget target)
    {
        float angle = target.Direction * MathF.PI / 128;
        return FaceAutoPlayDirection(new(MathF.Sin(angle), -MathF.Cos(angle)), target.ObjectId);
    }

    private AutoPlayWalkResult FaceAutoPlayDirection(Vector2 delta, int objectId)
    {
        HashSet<int> pending = Events.Actors.Where(actor => Events.HasPendingAutoPlayInteraction(actor.ObjectId)).Select(actor => actor.ObjectId).ToHashSet();
        // The ordinary talk query arbitrates this actor's slot7 against its own
        // push slot6; unrelated contacts still interrupt the facing step.
        return StepAutoPlayWalking(delta, Events.FieldId, pending, objectId, null, out _, allowFast: false);
    }

    public AutoPlayWalkResult WalkAutoPlayContact(AutoPlayTarget target, Action onProgress)
    {
        // The final segment must publish the ordinary collision, line and gateway callbacks.
        // Push targets can stop against their peer envelope before reaching the sample itself.
        AutoPlayWalkingRoute crossing = new([new WalkmeshPosition(new Vector3(target.X, target.Y, target.Z), target.Triangle)]);
        return WalkAutoPlayRoute(crossing, onProgress, target.ObjectId, target);
    }
}
