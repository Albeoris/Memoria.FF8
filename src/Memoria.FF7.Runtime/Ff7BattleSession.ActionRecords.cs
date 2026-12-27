using System.Runtime.CompilerServices;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private enum AttackRecordSelection
    {
        Queued,
        ResolvedImpact,
        Damage
    }

    private static readonly ConditionalWeakTable<KernelSection, KernelAttackRows> KernelAttacks = new();

    private Ff7BattleAttack ReadCasterSpell(int slot, ushort ability, bool? activeMenu = null)
    {
        return VisitorCommands(slot, activeMenu)?.Spells.FirstOrDefault(spell => spell.AttackId == ability) is { } spell
            ? spell.Attack : ReadKernelAttack(ability);
    }

    public (ushort Elements, uint Statuses) ReadCommandResistanceProfile(int slot, Ff7BattleCommandOption option)
    {
        if (UsesWeaponDamage((byte)option.Command) && party[slot] is not null)
        {
            if (Actor(slot).Actor.HitPoints == Ff7NativeBattleDamage.LuckySevensHitPoints)
            {
                return (0, 0);
            }
            Ff7EquipmentEffects equipment = ResidentEquipment(slot);
            return (equipment.AttackElements, WeaponStatuses(option.Command, equipment) & ~Ff7NativeBattleStatuses.BeneficialDispelMask);
        }
        Ff7BattleAttack? record = option.Command switch
        {
            Ff7BattleCommand.Technique when option.UnsupportedReason == null => ReadTechniqueAttack(VisitorTechnique(slot, option.Argument, Actor(slot).VisitorGauge?.Active == true)),
            Ff7BattleCommand.Magic => ReadCasterSpell(slot, option.Argument),
            Ff7BattleCommand.Summon => ReadKernelAttack(option.Argument),
            Ff7BattleCommand.EnemySkill => ReadKernelAttack(0x48 + option.Argument),
            Ff7BattleCommand.Item => ReadBattleItem(option.Argument),
            Ff7BattleCommand.Limit when (uint)(option.Argument - 0x80) < limits.Count => limits[option.Argument - 0x80],
            Ff7BattleCommand.ControlledEnemy when ControlledEnemySlot(slot) is int enemy => ReadControlledEnemyAttacks(enemy).FirstOrDefault(attack => attack.Argument == option.Argument).Scene?.Data,
            _ => null
        };
        if (record is null)
        {
            return default;
        }
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record);
        if (action.Healing)
        {
            return default;
        }
        uint statuses = Ff7NativeBattleStatuses.ReadRecordMode(record) is 0 or 2 ? Ff7NativeBattleStatuses.ReadRecordMask(record) : 0;
        return (action.IgnoreNativeAffinity ? (ushort)0 : action.NativeElements, statuses & ~Ff7NativeBattleStatuses.BeneficialDispelMask);
    }

    private Ff7BattleAttack? ReadCommandAttack(Ff7BattleQueuedCommand command, AttackRecordSelection selection)
    {
        return command.CommandId switch
        {
            0x20 => ReadSceneAttack(command),
            (byte)Ff7BattleCommand.Technique => ReadTechniqueAttack(Technique(command)),
            (byte)Ff7BattleCommand.Magic => ReadCasterSpell(command.ActorSlot, SelectedAttackId(command, selection), command.ActiveVisitorMenu),
            (byte)Ff7BattleCommand.Summon when selection != AttackRecordSelection.Damage => ReadKernelAttack(SelectedAttackId(command, selection)),
            (byte)Ff7BattleCommand.EnemySkill => ReadKernelAttack(0x48 + command.Argument),
            (byte)Ff7BattleCommand.Coin or (byte)Ff7BattleCommand.Throw => ReadNativeResourceAttack(command),
            (byte)Ff7BattleCommand.Item => ReadBattleItem(command.Argument) ?? (selection == AttackRecordSelection.Damage ? throw new InvalidDataException("FFVII action references a non-battle item.") : null),
            (byte)Ff7BattleCommand.Limit when IsCaitSlots(command) && command.AttackId is >= 0x69 and <= 0x6F => ReadKernelAttack(command.AttackId.Value),
            (byte)Ff7BattleCommand.Limit when command.Argument is >= 0x70 and <= 0x77 => ReadKernelAttack(command.Argument),
            (byte)Ff7BattleCommand.Limit => limits[command.Argument - 0x80],
            _ when UsesWeaponDamage(command.CommandId) || IsPlayerTheftCommand(command.CommandId) => null,
            _ when selection != AttackRecordSelection.Damage => null,
            _ => throw new NotSupportedException($"FFVII battle command {command.CommandId:X2} has no action consumer.")
        };
    }

    private Ff7BattleAttack ReadSceneAttack(Ff7BattleQueuedCommand command)
    {
        // Empty slots are omitted from the decoded table. Slot numbers remain unique.
        IReadOnlyList<SceneBattleAttack> attacks = Data.Attacks;
        for (int index = 0; index < attacks.Count; index++)
        {
            SceneBattleAttack attack = attacks[index];
            if (attack.Slot == command.Argument && attack.Id == command.AttackId)
            {
                return attack.Data;
            }
        }
        throw new InvalidDataException($"FFVII scene attack {command.AttackId:X} does not match slot {command.Argument}.");
    }

    private static ushort SelectedAttackId(Ff7BattleQueuedCommand command, AttackRecordSelection selection)
    {
        return selection == AttackRecordSelection.ResolvedImpact ? command.AttackId ?? command.Argument : command.Argument;
    }

    private Ff7BattleAttack ReadKernelAttack(int attackId)
    {
        KernelSection section = kernel[1];
        int offset = attackId * Ff7BattleAttack.RecordSize;
        ReadOnlySpan<byte> raw = section.Data.Span.Slice(offset, Ff7BattleAttack.RecordSize);
        KernelAttackRows rows = KernelAttacks.GetValue(section, static owner => new(owner.Data.Length / Ff7BattleAttack.RecordSize));
        return rows.Read(offset / Ff7BattleAttack.RecordSize, raw);
    }

    private Ff7BattleAttack? ReadBattleItem(ushort itemId)
    {
        return Ff7NativeBattleActionResolver.TryReadItem(itemId, kernel);
    }

    private sealed class KernelAttackRows(int length)
    {
        private readonly Row?[] rows = new Row?[length];

        public Ff7BattleAttack Read(int index, ReadOnlySpan<byte> raw)
        {
            Row? current = Volatile.Read(ref rows[index]);
            if (current is not null && raw.SequenceEqual(current.Raw))
            {
                return current.Attack;
            }

            byte[] snapshot = raw.ToArray();
            Ff7BattleAttack attack = Ff7BattleAttack.Read(snapshot);
            Volatile.Write(ref rows[index], new(snapshot, attack));
            return attack;
        }

        private sealed record Row(byte[] Raw, Ff7BattleAttack Attack);
    }
}
