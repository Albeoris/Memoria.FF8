using System.Buffers.Binary;

namespace Memoria.FF7.Runtime;

public sealed record Ff7BattlePartyChange(int Group, ushort EnemyMask, bool Pending = false, bool Accepted = false);
public sealed record Ff7BattleEnemyGroup(int Group, uint[] HitPoints);

public sealed partial class Ff7BattleSession
{
    internal const int EnemyGroupCount = 3;
    private const ushort EnemySlotMask = 0x3F0;
    private const int EnemySlotCount = 6;

    public bool PartyChangePending => state.PartyChange is { Pending: true };
    public bool PartyChangeAccepted => state.PartyChange is { Accepted: true };

    private ushort CurrentEnemyMask() => (ushort)(Ff7BattleAiCallbacks.ProjectActiveMasks(state.Actors, NativeImprisonedType).TurnEligible & EnemySlotMask);

    private void InitializeFormationControl(Ff7Progress progress)
    {
        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(state.AiGlobalMemory.AsSpan(0x2C));
        if ((flags & 0x20) != 0)
        {
            state = state with { FormationSuppressesRewards = true };
        }
        if ((flags & 4) == 0)
        {
            return;
        }

        // Every entry runs the current formation's AI first. Only the six 32-bit HP values survive an exchange.
        int group = BinaryPrimitives.ReadUInt16LittleEndian(state.AiGlobalMemory.AsSpan(0x30));
        if (group >= EnemyGroupCount)
        {
            throw new NotSupportedException($"FFVII formation selected enemy group {group} outside the native party table.");
        }
        if (progress.EnemyGroups?.SingleOrDefault(saved => saved.Group == group) is { } previous)
        {
            foreach (Ff7BattleActorState member in state.Actors)
            {
                Ff7BattleAiActor actor = member.Actor;
                if (actor.Slot < 4)
                {
                    continue;
                }
                uint hp = previous.HitPoints[actor.Slot - 4];
                actor = actor with { HitPoints = hp };
                if (hp == 0)
                {
                    actor = actor with
                    {
                        Statuses = actor.Statuses | Ff7NativeBattleActionResolver.Death,
                        PreviousStatuses = (actor.PreviousStatuses ?? actor.Statuses) | Ff7NativeBattleActionResolver.Death,
                        Conditions = actor.Conditions & ~0x18U
                    };
                }
                Replace(member with { Actor = actor });
            }
        }
        state = state with { PartyChange = new(group, CurrentEnemyMask()) };
    }

    private static void ValidatePartyChange(Ff7BattleSnapshot snapshot)
    {
        if (snapshot.PartyChange is not { } change)
        {
            return;
        }
        if (change.Group is < 0 or >= EnemyGroupCount || (change.EnemyMask & ~EnemySlotMask) != 0 ||
            snapshot.AiGlobalMemory is not { Length: 64 } globals || (globals[0x2C] & 4) == 0 ||
            BinaryPrimitives.ReadUInt16LittleEndian(globals.AsSpan(0x30)) != change.Group ||
            change.Pending && (change.Accepted || snapshot.Action is not null || snapshot.Outcome != Ff7BattleOutcome.Fighting) ||
            change.Accepted && snapshot.Outcome != Ff7BattleOutcome.Victory)
        {
            throw new InvalidDataException("FFVII battle has an invalid party change continuation.");
        }
    }

    private bool OfferPartyChange()
    {
        if (state.PartyChange is not { } change || state.Messages is { BlocksQueue: true } || state.Queue.Slots.Any(entry => entry is { Command.Priority: 0 }))
        {
            return false;
        }
        ushort current = CurrentEnemyMask();
        if (current == change.EnemyMask)
        {
            return false;
        }
        int remaining = current & change.EnemyMask;
        bool offer = remaining != 0 && remaining != change.EnemyMask;
        state = state with { PartyChange = change with { EnemyMask = current, Pending = offer } };
        return offer;
    }

    public bool AnswerPartyChange(bool accept)
    {
        if (state.PartyChange is not { Pending: true } change)
        {
            return false;
        }
        state = state with
        {
            PartyChange = change with { Pending = false, Accepted = accept },
            Outcome = accept ? Ff7BattleOutcome.Victory : Ff7BattleOutcome.Fighting
        };
        return true;
    }

    internal Ff7Progress PublishEnemyGroup(Ff7Progress progress)
    {
        if (state.PartyChange is not { } change)
        {
            return progress.EnemyGroups is null ? progress : progress with { EnemyGroups = null };
        }
        uint[] hp = new uint[EnemySlotCount];
        foreach (Ff7BattleActorState member in state.Actors)
        {
            if (member.Actor.Slot >= 4)
            {
                hp[member.Actor.Slot - 4] = member.Actor.HitPoints;
            }
        }
        return progress with { EnemyGroups = [.. (progress.EnemyGroups ?? []).Where(saved => saved.Group != change.Group), new(change.Group, hp)] };
    }
}
