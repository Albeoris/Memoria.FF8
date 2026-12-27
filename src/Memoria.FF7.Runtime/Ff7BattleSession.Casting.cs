using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private readonly record struct PreparedCast(Ff7BattleAttack? Record, Ff7BattleSummon? Summon, ushort RemainingMp, byte MpTurboLevel);

    // Test the live resources before the source script starts. Only the successful action commits the debit.
    private bool TryPrepareCast(Ff7BattleActionState active, out PreparedCast cast, out bool insufficientMp)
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
        bool free = command.Priority == 3 || command.MimeSource is not null || command.QuadraMagic is { Followup: true };
        if (!command.StatusCountdown && active.Animation != 0x34)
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
