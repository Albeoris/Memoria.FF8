using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private readonly record struct PreparedCast(Ff7BattleAttack? Record, Ff7BattleSummon? Summon, ushort RemainingMp, byte MpTurboLevel);

    private bool UsesResidentCastRows(Ff7BattleQueuedCommand command)
    {
        return command.CommandId is (byte)Ff7BattleCommand.Magic or (byte)Ff7BattleCommand.Summon &&
            command.ActorSlot is >= 0 and < 3 && !command.GuestAttack && !IsVisitor(command.ActorSlot) &&
            (command.Priority >= 5 || command.EquipmentReaction is not null || command.MimeSource is not null);
    }

    // The resident's ability row spends one stock before either status or MP can refuse the action.
    private bool TrySpendCastStock(ref Ff7BattleQueuedCommand command, Ff7BattleSummon? summon, out int casts)
    {
        if (command.MimeSource is { } original)
        {
            casts = original.QuadraMagicCasts;
            return true;
        }
        Ff7BattleActorState actor = Actor(command.ActorSlot);
        casts = SpendQuadraMagicUse(command, actor);
        if (casts > 0)
        {
            return true;
        }
        if (summon is not null)
        {
            int uses = SummonUses(actor, summon);
            if (uses <= 0)
            {
                return false;
            }
            Dictionary<byte, int> remaining = actor.SummonUses is null ? [] : new(actor.SummonUses);
            remaining[summon.AttackId] = uses == byte.MaxValue ? uses : uses - 1;
            Replace(actor with { SummonUses = remaining });
            return true;
        }
        // The original mask determines grouping, including empty automatic selections.
        bool group = command.CommandId == (byte)Ff7BattleCommand.Magic && !BitOperations.IsPow2(command.TargetMask) && GroupUses(actor, Ff7BattleCommand.Magic, command.Argument) > 0;
        if (command.GroupTarget != group)
        {
            command = command with { GroupTarget = group };
        }
        return !group || SpendCommandAllUse(command);
    }

    private bool TryPrepareCast(ref Ff7BattleActionState active, out PreparedCast cast, out bool insufficientMp)
    {
        cast = default;
        insufficientMp = false;
        Ff7BattleQueuedCommand command = active.Command;
        if (command.CommandId is not ((byte)Ff7BattleCommand.Magic or (byte)Ff7BattleCommand.Summon or (byte)Ff7BattleCommand.EnemySkill or 0x20))
        {
            return true;
        }
        int slot = command.ActorSlot;
        Ff7BattleAiActor source = Actor(slot).Actor;
        Ff7BattleAttack? record = null;
        Ff7BattleSummon? summon = null;
        byte turbo = 0;
        if (slot < 3 && command.CommandId == (byte)Ff7BattleCommand.Magic)
        {
            IReadOnlyList<Ff7BattleSpell> spells = NativeBattleSpells(slot, command.ActiveVisitorMenu);
            for (int index = 0; index < spells.Count; index++)
            {
                Ff7BattleSpell spell = spells[index];
                if (spell.AttackId == command.Argument)
                {
                    record = spell.Attack;
                    turbo = spell.MpTurboLevel;
                    break;
                }
            }
        }
        else if (command.CommandId == (byte)Ff7BattleCommand.Summon)
        {
            IReadOnlyList<Ff7BattleSummon> summons = NativeBattleSummons(slot);
            for (int index = 0; index < summons.Count; index++)
            {
                if (summons[index].AttackId == command.Argument)
                {
                    summon = summons[index];
                    record = summon.Attack;
                    turbo = summon.MpTurboLevel;
                    break;
                }
            }
        }
        record ??= ReadCommandAttack(command, AttackRecordSelection.Queued) ?? throw new InvalidDataException("A native casting command requires an attack record.");
        Ff7BattleActionVitals vitals = new(source.HitPoints, source.MaxHitPoints, source.MagicPoints, source.MaxMagicPoints, source.Statuses);
        bool followup = command.QuadraMagic is { Followup: true };
        bool resolveCast = !followup && UsesResidentCastRows(command);
        int casts = 0;
        if (resolveCast && !TrySpendCastStock(ref command, summon, out casts))
        {
            return false;
        }
        bool free = command.Priority == 3 || command.MimeSource is not null;
        if (!followup && !command.StatusCountdown && active.Animation != 0x34)
        {
            if (!Ff7NativeBattleStatuses.CanUseCommand(source.Statuses, command.CommandId, command.Argument, free ? 0 : record.CastingCost, source.Conditions))
            {
                return false;
            }
            if (!free && !Ff7NativeBattleActionResolver.TrySpendCastingCost(vitals, record, out vitals, source.Conditions))
            {
                insufficientMp = true;
                return false;
            }
        }
        if (resolveCast)
        {
            ushort targets = ResolveQueuedTargets(command, out ushort mimeTargets, casts > 0);
            command = command with { TargetMask = targets, QuadraMagic = casts > 0 && targets != 0 ? new(casts, targets) : null };
            active = active with { Command = command, MimeTargets = mimeTargets };
        }
        // The menu cost includes MP Turbo even for reactions. Only a normal command loads the support byte.
        byte damageBonus = command.MimeSource?.MpTurboLevel ?? (command.Priority >= 5 ? turbo : (byte)0);
        cast = new(record, summon, vitals.Mp, damageBonus);
        return true;
    }

    private static int FailedCastAnimation(byte command)
    {
        return (Ff7BattleCommand)command switch
        {
            Ff7BattleCommand.Magic => 0x38,
            Ff7BattleCommand.Summon => 0x36,
            Ff7BattleCommand.EnemySkill => 0x37,
            _ => throw new InvalidDataException("Invalid party casting failure.")
        };
    }

    private Ff7BattleActionState BeginCastFailure(Ff7BattleActionState active, bool insufficientMp)
    {
        Ff7BattleQueuedCommand command = active.Command;
        bool playFailure = command.ActorSlot < 3 && animations is not null;
        if (insufficientMp && !playFailure)
        {
            PublishInsufficientMp(command.ActorSlot);
        }
        active = active with
        {
            Command = command with { TargetMask = 0 },
            Applied = true,
            MimeTargets = 0,
            Animation = playFailure ? FailedCastAnimation(command.CommandId) : -1,
            InsufficientMpMessagePending = playFailure && insufficientMp
        };
        if (playFailure)
        {
            BeginSourceModel(active);
        }
        return active;
    }

    private void PublishInsufficientMp(int slot)
    {
        if (systemMessages is null)
        {
            return;
        }
        string text = slot < 3 ? systemMessages.ReadPlainMessage(Ff7BattleSystemMessages.InsufficientMp) : systemMessages.FormatEnemyInsufficientMp(EnemyOccurrenceName(slot));
        state = state with { Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, text) };
    }

    private static void ValidateCastingSnapshot(Ff7BattleSnapshot snapshot)
    {
        if (snapshot.Action is { InsufficientMpMessagePending: true } action && (!action.Applied || action.Command.ActorSlot >= 3 || action.Command.TargetMask != 0 || action.Animation != FailedCastAnimation(action.Command.CommandId)))
        {
            throw new InvalidDataException("Invalid pending MP refusal in the FFVII battle snapshot.");
        }
    }
}
