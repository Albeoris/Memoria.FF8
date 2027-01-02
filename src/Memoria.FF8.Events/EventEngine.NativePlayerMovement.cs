using System.Numerics;

namespace Memoria.FF8.Events;

public sealed record NativePlayerMovementQuery(int ObjectId, int Triangle, int FixedX, int FixedY, int FixedZ, int Direction, short Speed, int Radius, byte? EarlyRetryState = null, Func<NativePlayerGroundProbe, bool>? HasActorCollision = null, int SpeedPercent = 100, int FastSpeed = 0, int StrideCount = 1);
public sealed record NativePlayerGroundProbe(int FixedX, int FixedY, int NativeHeight, bool ActorCollision = false);
public sealed record NativePlayerMovementResult(int FixedX, int FixedY, int FixedZ, int Triangle, int Direction, IReadOnlyList<NativeJoinMovementProposal> Proposals, IReadOnlyList<IReadOnlyList<NativePlayerGroundProbe>>? ProposalGroundProbes = null, bool Accepted = true)
{
    /// <summary>Whole-unit floor height at the final attempted center when the player's committed position stays put.</summary>
    public int? BlockedCenterHeight { get; init; }
}
public readonly record struct NativePlayerMovementEndpoint(int FixedX, int FixedY, int FixedZ, int Triangle, int Direction, bool Accepted);
public sealed record NativeReleasedPlayerPlacement(FieldFixedPosition Position, int Triangle);

public sealed partial class EventEngine
{
    private sealed record NativePlayerMovementProviders(Func<NativePlayerMovementQuery, NativePlayerMovementResult?>? Full, Func<NativePlayerMovementQuery, NativePlayerMovementEndpoint?>? Endpoint);
    private NativePlayerMovementProviders nativePlayerMovementProviders = new(null, null);

    public Func<NativePlayerMovementQuery, NativePlayerMovementResult?>? ResolveNativePlayerMovement
    {
        get => nativePlayerMovementProviders.Full;
        set => nativePlayerMovementProviders = new(value, null);
    }

    /// <summary>Optional projection paired with the current full provider. Replacing the full provider invalidates this companion.</summary>
    public Func<NativePlayerMovementQuery, NativePlayerMovementEndpoint?>? ResolveNativePlayerMovementEndpoint => nativePlayerMovementProviders.Endpoint;

    /// <summary>Atomically installs one movement implementation and its matching endpoint projection.</summary>
    public void SetNativePlayerMovementProviders(Func<NativePlayerMovementQuery, NativePlayerMovementResult?> full, Func<NativePlayerMovementQuery, NativePlayerMovementEndpoint?> endpoint)
    {
        ArgumentNullException.ThrowIfNull(full);
        ArgumentNullException.ThrowIfNull(endpoint);
        nativePlayerMovementProviders = new(full, endpoint);
    }

    public Func<ActorState, bool>? CanUseNativePlayerMovement { get; set; }

    private bool IsNativePartyPlayerBody(ActorState actor)
    {
        // Native4789A0 selects the current runtime body, not saved BYTE194.
        return NativeFieldPartyBinding.TryGetObjectId(Scene, 0, out int objectId) && objectId == actor.ObjectId;
    }

    private void PreserveNativePositionOnPlayerRebind(int nextNativeActor)
    {
        if (Scene.NativePartyTraceVersion != 1 || Scene.FieldPartyNativeActorIds.Count != 3 || Scene.FieldPartyNativeActorIds[0] == nextNativeActor)
        {
            return;
        }

        // The original mapping changes the input owner. Each actor keeps its own DWORD400/404/408.
        if (ResolvePartyActor(0) is { } previous && Scene.NativePlayerPosition is { } raw && previous.X == raw.X / 4096f && previous.Y == raw.Y / 4096f && previous.Z == raw.Z / 4096f)
        {
            previous.NativeReleasedPlayerPosition = new(raw, previous.WalkmeshTriangle);
        }
        if ((uint)nextNativeActor < Scene.NativeActorObjectIds.Count && ReadNativeScriptPosition(actors[Scene.NativeActorObjectIds[nextNativeActor]]) is { } incoming)
        {
            Scene.NativePlayerPosition = incoming;
        }
    }

    private void RecordNativeScriptPlacement(ActorState actor)
    {
        if (Scene.NativePartyTraceVersion != 1 || !IsNativePartyPlayerBody(actor))
        {
            return;
        }
        // SET3 writes the native fixed coordinates directly. Retain this executed
        // write before the next ordinary step; never infer it from a saved float.
        if (actor.X is < short.MinValue or > short.MaxValue || actor.Y is < short.MinValue or > short.MaxValue || actor.Z is < short.MinValue or > short.MaxValue || actor.X != MathF.Truncate(actor.X) || actor.Y != MathF.Truncate(actor.Y) || actor.Z != MathF.Truncate(actor.Z))
        {
            throw new NotSupportedException("Native player SET3 placement exceeds its signed coordinate contract.");
        }
        Scene.NativePlayerPosition = new FieldFixedPosition((int)actor.X * 4096, (int)actor.Y * 4096, (int)actor.Z * 4096);
    }

    private (WalkmeshPosition Position, FieldFixedPosition FixedPosition, int Direction, int[] PushContacts, bool NativeMovement, FieldFixedPosition? TriggerPosition, bool MovementSucceeded) ResolveCertifiedNativePlayerStep(ActorState player, FieldFixedPosition current, int direction, int speed, int strideCount)
    {
        if (ResolveNativePlayerMovement is null || CanUseNativePlayerMovement?.Invoke(player) != true)
        {
            throw new NotSupportedException("Persisted native player movement requires its certified bounded-attempt adapter; original state preserved.");
        }
        byte earlyRetry = Scene.NativePlayerEarlyRetryState is byte known && known <= 1 ? known : throw new NotSupportedException("Native player movement requires executed retry-state provenance; the snapshot is missing required native state");
        if (strideCount > 1 && !CanCombineNativePlayerStrides(player, current, strideCount * speed))
        {
            strideCount = 1;
        }
        int fastSpeed = AutoPlayFastStepSpeed(player, current, speed, autoPlayMovementDistance);
        NativePlayerMovementQuery query = new(player.ObjectId, player.WalkmeshTriangle, current.X, current.Y, current.Z, direction, (short)speed, player.PushRadius, earlyRetry, probe => EvaluateNativePlayerGroundContacts(player, probe).Collision, EffectivePlayerMovementSpeedPercent, fastSpeed, strideCount);
        NativePlayerMovementResult movement = ResolveNativePlayerMovement(query) ?? throw new NotSupportedException("Native player movement requires a certified original retry-state result; unproved retry/contact chains preserve original state.");
        bool blocked = !movement.Accepted;
        int maximumAttempts = earlyRetry == 0 ? 16 : 2;
        // Only accepted ground steps write height << 12. A blocked step retains
        // the exact prior XYZ, including fractional height after ladder interpolation.
        if (movement.Proposals is null || movement.Proposals.Count < 1 || movement.Proposals.Count > maximumAttempts || movement.Direction is < 0 or > byte.MaxValue || movement.Proposals[0].Direction != direction || movement.Accepted && movement.Proposals[^1].Direction != movement.Direction || movement.Accepted && (movement.FixedX != movement.Proposals[^1].FixedX || movement.FixedY != movement.Proposals[^1].FixedY) || blocked && (movement.FixedX != current.X || movement.FixedY != current.Y || movement.FixedZ != current.Z) || movement.Triangle is < 0 or > short.MaxValue || (movement.FixedX >> 12) is < short.MinValue or > short.MaxValue || (movement.FixedY >> 12) is < short.MinValue or > short.MaxValue || (movement.FixedZ >> 12) is < short.MinValue or > short.MaxValue || movement.Accepted && (movement.FixedZ & 4095) != 0)
        {
            throw new NotSupportedException("Native bounded-attempt adapter returned an inconsistent fixed proposal, direction or geometry result; original state preserved.");
        }
        for (int index = 0; index < movement.Proposals.Count; index++)
        {
            NativeJoinMovementProposal proposal = movement.Proposals[index];
            if (proposal.Direction is < 0 or > byte.MaxValue || (proposal.FixedX >> 12) is < short.MinValue or > short.MaxValue || (proposal.FixedY >> 12) is < short.MinValue or > short.MaxValue)
            {
                throw new NotSupportedException("Native player retry proposal exceeds its original coordinate or direction width; original state preserved.");
            }
            if (index > 0 && proposal.Direction != movement.Proposals[index - 1].Direction && proposal.Direction != ((movement.Proposals[index - 1].Direction + 8) & 255) && proposal.Direction != ((movement.Proposals[index - 1].Direction - 8) & 255))
            {
                throw new NotSupportedException("Native player retry changed direction outside the proved ground steering increments; original state preserved.");
            }
        }
        int lastDirection = movement.Proposals[^1].Direction;
        if (!movement.Accepted && movement.Direction != lastDirection && movement.Direction != ((lastDirection + 8) & 255) && movement.Direction != ((lastDirection - 8) & 255))
        {
            throw new NotSupportedException("Native blocked movement changed its final direction outside the last ground steering increment; original state preserved.");
        }
        ValidatePendingNativePushContacts();
        int[] pushContacts;
        if (movement.ProposalGroundProbes is not null)
        {
            if (movement.ProposalGroundProbes.Count != movement.Proposals.Count || movement.ProposalGroundProbes.Any(probes => probes is null))
            {
                throw new NotSupportedException("Native retry ground probes must match every ordered proposal without an ambiguous legacy triple; original state preserved.");
            }
            if (movement.ProposalGroundProbes.Any(probes => probes.Any(probe => probe.ActorCollision)) && (movement.Accepted || movement.ProposalGroundProbes.Take(movement.Proposals.Count - 1).Any(probes => probes.Any(probe => probe.ActorCollision))))
            {
                throw new NotSupportedException("Native ordinary player actor collision must stop at its first contacting proposal and reject XYZ; original state preserved.");
            }
            List<int> contacts = [];
            HashSet<int> seen = [];
            for (int index = 0; index < movement.Proposals.Count; index++)
            {
                foreach (int objectId in ValidateNativePlayerGroundContacts(player, movement.Proposals[index], movement.ProposalGroundProbes[index]))
                {
                    if (seen.Add(objectId))
                    {
                        contacts.Add(objectId);
                    }
                }
            }
            pushContacts = contacts.ToArray();
        }
        else
        {
            throw new NotSupportedException("Native player movement requires all ordered original fan ground heights; original state preserved.");
        }
        // SETLINE tests the last attempted center even when a fan blocks the XYZ commit.
        int triggerZ = movement.FixedZ;
        if (blocked && Scene.NativeDoorDriverVersion == 2)
        {
            if (movement.BlockedCenterHeight is not int height || height is < short.MinValue or > short.MaxValue)
            {
                throw new NotSupportedException("A blocked field step requires the attempted center height for SETLINE.");
            }
            triggerZ = height << 12;
        }
        WalkmeshPosition position = new(new Vector3(movement.FixedX / 4096f, movement.FixedY / 4096f, movement.FixedZ / 4096f), movement.Triangle);
        PreparePartyTraceFollowers(position, movement.Direction, movement.FixedX != current.X || movement.FixedY != current.Y);
        NativeJoinMovementProposal trigger = movement.Proposals[^1];
        return (position, new FieldFixedPosition(movement.FixedX, movement.FixedY, movement.FixedZ), movement.Direction, pushContacts, true, new FieldFixedPosition(trigger.FixedX, trigger.FixedY, triggerZ), movement.Accepted);
    }
}
