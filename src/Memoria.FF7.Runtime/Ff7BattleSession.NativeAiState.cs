using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private void RestoreNativeAiState(byte[]? initialSaveBank1, uint initialGil, bool fresh = false)
    {
        if (state.AiGlobalMemory is { Length: not 64 } || state.AiSaveBank1 is { Length: not (256 or Ff7BattleAi.NativeSaveBankSize) } || initialSaveBank1 is { Length: not (256 or Ff7BattleAi.NativeSaveBankSize) } || state.FormationAiMemory is { Length: not Ff7BattleAi.LocalMemorySize } || state.PartyAiAliases is not { Length: Ff7KernelBattleAi.IdentityCount } || state.AiSaveBankDirty?.Distinct().Count() != state.AiSaveBankDirty?.Length)
        {
            throw new InvalidDataException("Native battle AI memory has an invalid shape.");
        }
        if (state.AiSaveBankExtendedDirty is { Length: > 0 } extended && (state.AiSaveBank1 is not { Length: Ff7BattleAi.NativeSaveBankSize } || extended.Any(address => address is < 256 or >= Ff7BattleAi.NativeSaveBankSize) || extended.Distinct().Count() != extended.Length))
        {
            throw new InvalidDataException("Native battle AI has invalid extended persistent writes.");
        }
        if (state.ImprisonedType > 3 || state.CounterProcessedMask is ushort processed && (processed & ~0x3FF) != 0 || state.Actors.Any(actor => actor.SuccessorSlot is int successor && (successor is < 0 or 3 or > 9 || !state.Actors.Any(candidate => candidate.Actor.Slot == successor))))
        {
            throw new InvalidDataException("Native battle continuation has an invalid actor or status owner.");
        }
        state = state with { Actors = state.Actors.Select(actor => actor with { Actor = actor.Actor with { Size = actor.Actor.Size ?? 16 } }).ToArray() };
        byte[] globals = state.AiGlobalMemory?.ToArray() ?? new byte[64];
        if (state.AiGlobalMemory is null)
        {
            globals[4] = (byte)Ff7NativeAtb.BattleTypeForLayout(state.Layout);
            BinaryPrimitives.WriteUInt16LittleEndian(globals.AsSpan(0x28), checked((ushort)Formation.FormationId));
            BinaryPrimitives.WriteUInt16LittleEndian(globals.AsSpan(0x2C), Formation.BattleFlags);
            BinaryPrimitives.WriteUInt32LittleEndian(globals.AsSpan(0x38), initialGil);
        }
        byte[] saveBank = new byte[Ff7BattleAi.NativeSaveBankSize];
        initialSaveBank1?.CopyTo(saveBank, 0);
        state.AiSaveBank1?.CopyTo(saveBank, 0);
        state = state with { AiGlobalMemory = globals, AiSaveBank1 = saveBank, AiSaveBankDirty = state.AiSaveBankDirty?.ToArray() ?? [], AiSaveBankExtendedDirty = state.AiSaveBankExtendedDirty?.ToArray(), FormationAiMemory = state.FormationAiMemory?.ToArray() ?? new byte[Ff7BattleAi.LocalMemorySize] };
        foreach (Ff7BattleActorState runtime in state.Actors.ToArray())
        {
            Ff7BattleAiActor actor = runtime.Actor;
            Ff7BattleDamageActor stats = actor.Slot < 3 ? party[actor.Slot]!.Value.Actor : Ff7NativeBattleDamage.FromEnemy(Enemy(actor.Slot));
            SceneBattleEnemy? enemy = actor.Slot >= 4 ? Enemy(actor.Slot) : null;
            Ff7EquipmentEffects equipment = ResidentEquipment(actor.Slot);
            uint ElementMask(byte rate) => enemy is null ? 0 : enemy.Affinities.Where(affinity => affinity.Type < 16 && affinity.Rate == rate).Aggregate(0U, (mask, affinity) => mask | 1U << affinity.Type);
            Replace(runtime with
            {
                Actor = actor with
                {
                    Level = actor.Level ?? stats.Level,
                    EnemyId = actor.EnemyId ?? (enemy is null ? null : unchecked((ushort)enemy.Placement.EnemyId)),
                    Strength = actor.Strength ?? stats.Attack,
                    Magic = actor.Magic ?? stats.Magic,
                    Speed = actor.Speed ?? stats.Dexterity,
                    FormationRow = actor.FormationRow ?? (enemy is null ? (byte)0 : unchecked((byte)enemy.Placement.Row)),
                    Variant = enemy is null || actor.Level is not null ? actor.Variant : checked((byte)Data.Enemies.Count(previous => previous.FormationSlot < enemy.FormationSlot && previous.Placement.EnemyId == enemy.Placement.EnemyId)),
                    ElementHalve = actor.ElementHalve ?? (ElementMask(4) | equipment.HalfElements),
                    ElementNullify = actor.ElementNullify ?? (ElementMask(5) | equipment.NullElements),
                    ElementAbsorb = actor.ElementAbsorb ?? (ElementMask(6) | equipment.AbsorbElements),
                    ElementWeakness = actor.ElementWeakness ?? (ElementMask(2) | equipment.WeakElements),
                    ExtraElementAbsorb = actor.ExtraElementAbsorb ?? 0,
                    PreviousStatuses = actor.PreviousStatuses ?? (fresh ? 0U : actor.Statuses),
                    CaptureMask = actor.CaptureMask ?? 0,
                    PresentationByte = actor.PresentationByte ?? byte.MaxValue,
                    LastPhysicalAttackerMask = actor.LastPhysicalAttackerMask ?? 0,
                    LastMagicAttackerMask = actor.LastMagicAttackerMask ?? 0,
                    PhysicalEvasion = actor.PhysicalEvasion ?? stats.Evade,
                    HitEffect = actor.HitEffect ?? (enemy is null ? (byte)8 : (byte)2),
                    CoveredCharacter = actor.CoveredCharacter ?? (actor.LastAttackerMask != 0 ? byte.MaxValue : (byte)0)
                }
            });
        }
        if (state.AiMasks is null)
        {
            RefreshNativeAiMasks();
        }
        Ff7BattleAiMasks masks = state.AiMasks!.Value;
        ushort allocated = Ff7BattleAiCallbacks.ProjectActiveMasks(state.Actors, NativeImprisonedType).Allocated;
        Ff7BattleAi.WriteMembership(globals, allocated);
        state = state with { WithdrawnMask = state.WithdrawnMask ?? 0 };
        if ((state.WithdrawnMask.GetValueOrDefault() & ~0x3FF) != 0)
        {
            throw new InvalidDataException("Native withdrawal mask exceeds the physical actor table.");
        }
        if (masks.Allocated != allocated || ((masks.Targetable | masks.ScriptActive | masks.KnockedOut | masks.ExcludedOpponents | masks.TurnEligible) & ~allocated) != 0)
        {
            throw new InvalidDataException("Native battle AI masks reference an unallocated actor.");
        }
    }

    private void InitializeNativeEnemyAi()
    {
        foreach (SceneBattleEnemy enemy in Data.Enemies)
        {
            InvokeAi(enemy.FormationSlot + 4, 0);
        }

        // A later initializer can set a status on an earlier enemy. Only subsequent changes count as transitions.
        foreach (Ff7BattleActorState member in state.Actors)
        {
            Ff7BattleAiActor actor = member.Actor;
            if (actor.Slot >= 4 && actor.PreviousStatuses != actor.Statuses)
            {
                Replace(member with { Actor = actor with { PreviousStatuses = actor.Statuses } });
            }
        }
    }

    private void RefreshNativeAiMasks()
    {
        Ff7BattleAiMasks masks = Ff7BattleAiCallbacks.ProjectActiveMasks(state.Actors, NativeImprisonedType);
        RefreshEnemyRows(masks.Targetable);
        if (state.AiMasks is { } previous && previous.Allocated != masks.Allocated)
        {
            byte[] globals = state.AiGlobalMemory!.ToArray();
            Ff7BattleAi.WriteMembership(globals, masks.Allocated);
            state = state with { AiGlobalMemory = globals };
        }
        if (state.AiMasks != masks)
        {
            state = state with { AiMasks = masks };
        }
    }

    private const uint CoveredByFrontRow = 0x800;

    private void RefreshEnemyRows(ushort targetable)
    {
        int frontRow = int.MaxValue;
        for (int index = partyActorCount; index < state.Actors.Length; index++)
        {
            Ff7BattleAiActor actor = state.Actors[index].Actor;
            if ((targetable & 1 << actor.Slot) != 0)
            {
                frontRow = Math.Min(frontRow, actor.FormationRow.GetValueOrDefault());
            }
        }
        for (int index = partyActorCount; index < state.Actors.Length; index++)
        {
            Ff7BattleActorState member = state.Actors[index];
            Ff7BattleAiActor actor = member.Actor;
            if ((targetable & 1 << actor.Slot) == 0)
            {
                continue;
            }
            uint conditions = actor.Conditions & ~(0x40U | CoveredByFrontRow);
            int row = actor.FormationRow.GetValueOrDefault();
            if (row > frontRow)
            {
                conditions |= 0x40;
                ushort columns = Formation.Enemies[actor.Slot - 4].CoverFlags;
                if (columns != 0 && HasCoveringEnemy(targetable, row, columns))
                {
                    conditions |= CoveredByFrontRow;
                }
            }
            if (actor.Conditions != conditions)
            {
                state.Actors[index] = member with { Actor = actor with { Conditions = conditions } };
            }
        }
    }

    private bool HasCoveringEnemy(ushort targetable, int row, ushort columns)
    {
        for (int index = partyActorCount; index < state.Actors.Length; index++)
        {
            Ff7BattleAiActor actor = state.Actors[index].Actor;
            if ((targetable & 1 << actor.Slot) != 0 && actor.FormationRow < row && (Formation.Enemies[actor.Slot - 4].CoverFlags & columns) != 0)
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsCoveredEnemy(Ff7BattleAiActor actor) => actor.Slot >= 4 && (actor.Conditions & CoveredByFrontRow) != 0;

    private ushort CloseRangeTargets(ushort targetable)
    {
        for (int index = partyActorCount; index < state.Actors.Length; index++)
        {
            Ff7BattleAiActor actor = state.Actors[index].Actor;
            if (IsCoveredEnemy(actor))
            {
                targetable &= (ushort)~(1 << actor.Slot);
            }
        }
        return targetable;
    }

    private void FlushFormationAi()
    {
        byte pending = state.FormationAiPending;
        state = state with { FormationAiPending = 0 };
        if (Data.FormationScripts is null)
        {
            return;
        }
        for (byte callback = 0; callback < 8; callback++)
        {
            if ((pending & 1 << callback) == 0)
            {
                continue;
            }
            Ff7BattleAiActor[] actors = ActiveAiActors();
            Ff7BattleAiMasks masks = state.AiMasks!.Value;
            Ff7BattleAiResult result = Ff7BattleAi.Run(Data.FormationScripts[callback].Span, new(3, actors, masks.Targetable, masks.KnockedOut, masks.ExcludedOpponents, callback, QueuePriority: 0, GlobalMemory: state.AiGlobalMemory, SaveBank1: state.AiSaveBank1), state.FormationAiMemory ?? [], Data, random, kernel[1].Data);
            state = state with { FormationAiMemory = result.LocalMemory, AiGlobalMemory = result.GlobalMemory.ToArray() };
            PublishNativeAiResult(actors, result);
        }
    }

    private void PublishNativeAiResult(IReadOnlyList<Ff7BattleAiActor> previousActors, Ff7BattleAiResult result, byte? actorCallback = null)
    {
        ApplyNativeSaveWrites(result);
        ApplyNativeAiTransfers(result.TransferUpdates);
        if (actorCallback is byte callback && callback < 8)
        {
            state = state with { FormationAiPending = (byte)(state.FormationAiPending | 1 << callback) };
        }
        PublishActorSizeChanges(previousActors, result.ActorUpdates);
        foreach (Ff7BattleAiActor updated in result.ActorUpdates)
        {
            Ff7BattleActorState previous = Actor(updated.Slot);
            Replace(previous with { Actor = updated, Timers = Ff7NativeBattleStatusClock.Apply(previous.Timers, previous.Actor.Statuses, updated.Statuses) });
        }
        foreach (Ff7BattleAiCommand command in result.Commands)
        {
            Ff7BattleQueuedCommand queued = Ff7BattleQueuedCommand.FromAi(command);
            state = state with { Queue = Ff7BattleCommandQueue.Enqueue(state.Queue, queued) };
            ApplyQueueConditions(queued);
        }
    }

    private void ApplyNativeAiTransfers(IReadOnlyList<Ff7BattleAiTransfer> transfers)
    {
        foreach (Ff7BattleAiTransfer transfer in transfers)
        {
            Ff7BattleActorState source = Actor(transfer.SourceSlot);
            Ff7BattleActorState destination = Actor(transfer.DestinationSlot);
            // A transfer continues existing statuses. Only script changes from this baseline start fresh counters.
            // Fractional clock accumulators and the ATB gauge belong to the destination slot.
            state.Actors[ActorIndex(transfer.DestinationSlot)] = destination with
            {
                Actor = destination.Actor with { Statuses = source.Actor.Statuses },
                Timers = source.Timers with
                {
                    Remainder = destination.Timers.Remainder,
                    FixedRemainder = destination.Timers.FixedRemainder,
                    HitPointRemainder = destination.Timers.HitPointRemainder
                },
                ReflectionCount = source.ReflectionCount,
                AttackModifier = source.AttackModifier,
                MagicModifier = source.MagicModifier,
                DefensiveModifier = source.DefensiveModifier,
                EvasionModifier = source.EvasionModifier
            };
            Replace(Actor(source.Actor.Slot) with { SuccessorSlot = destination.Actor.Slot, StatusProtection = source.StatusProtection | Ff7NativeBattleActionResolver.Death });
        }
    }

    private void PublishNativeActionContext(Ff7BattleQueuedCommand command, ushort elements = 0, ushort? attackFlags = null)
    {
        byte[] globals = state.AiGlobalMemory?.ToArray() ?? new byte[64];
        Ff7GuestScriptInteraction? interaction = command.GuestAttack ? (GetGuestAttack(command.ActorSlot) as IFf7BattleGuestScriptActions)?.DescribeScriptInteraction(command.CommandId, command.GuestAbility, System.Numerics.BitOperations.TrailingZeroCount(command.TargetMask)) : null;
        globals[0] = interaction?.CommandId ?? command.CommandId;
        globals[1] = unchecked((byte)(interaction?.ActionId ?? (command.GuestAttack ? ushort.MaxValue : command.AttackId ?? command.Argument)));
        BinaryPrimitives.WriteUInt16LittleEndian(globals.AsSpan(0x24), elements == ushort.MaxValue ? (ushort)0 : elements);
        BinaryPrimitives.WriteUInt16LittleEndian(globals.AsSpan(0x2A), interaction?.ActionId ?? (command.GuestAttack ? ushort.MaxValue : command.AttackId ?? command.Argument));
        if (attackFlags is ushort properties)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(globals.AsSpan(0x2E), properties);
        }
        state = state with { AiGlobalMemory = globals };
    }

    private void PublishGuestSourceInteraction(Ff7BattleQueuedCommand command, int recipient)
    {
        Ff7GuestScriptInteraction? interaction = (GetGuestAttack(command.ActorSlot) as IFf7BattleGuestScriptActions)?.DescribeScriptInteraction(command.CommandId, command.GuestAbility, recipient);
        if (interaction?.DrawSourceSlot is not int source || interaction.HasRecipientEffect && (command.GroupTarget ? (command.TargetMask & 1 << source) != 0 : source == recipient) || !IsAlive(Actor(source)))
        {
            return;
        }
        byte[] globals = state.AiGlobalMemory?.ToArray() ?? new byte[64];
        globals[0] = byte.MaxValue;
        globals[1] = byte.MaxValue;
        BinaryPrimitives.WriteUInt16LittleEndian(globals.AsSpan(0x2A), ushort.MaxValue);
        state = state with { AiGlobalMemory = globals };
        PublishActorCounters(command, Actor(source).Actor, false, false, typed: false);
    }

    private Ff7BattleDamageAffinity ResolveNativeEnemyAffinity(int slot, ushort elements)
    {
        // The script can replace the four ordinary resistance masks during combat.
        Ff7BattleDamageAffinity innate = Ff7NativeBattleDamage.ResolveEnemyAffinity(Enemy(slot), elements) & (Ff7BattleDamageAffinity.InstantDeath | Ff7BattleDamageAffinity.AlwaysHit);
        return innate | ReadActorElementAffinity(Actor(slot).Actor, elements);
    }

    private static Ff7BattleDamageAffinity ReadActorElementAffinity(Ff7BattleAiActor actor, ushort elements)
    {
        return Ff7NativeBattleDamage.ElementFlags(elements, actor.ElementWeakness ?? 0, actor.ElementHalve ?? 0, actor.ElementNullify ?? 0, (actor.ElementAbsorb ?? 0) | (actor.ExtraElementAbsorb ?? 0));
    }

    private ushort RedirectNativeSuccessorTargets(ushort queued, ushort eligible)
    {
        ushort targets = queued;
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            ushort bit = (ushort)(1 << actor.Actor.Slot);
            if ((queued & bit) == 0 || (eligible & bit) != 0 || actor.SuccessorSlot is not int successor || (eligible & 1 << successor) == 0)
            {
                continue;
            }
            targets = (ushort)((targets & ~bit) | 1 << successor);
        }
        return targets;
    }
}
