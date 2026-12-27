using Memoria.FF7.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private BattleGuestCommand SevenLimit(CrossoverFf7Guest member, Ff7BattleSpell limit)
    {
        string name = member.LimitName(limit.AttackId);
        var record = limit.Attack;
        int contacts = Ff7BattleSession.ContactCount(Ff7BattleCommand.Limit, record);
        if (record.AdditionalEffect == 0 && contacts > 0)
        {
            record = record with { AdditionalEffect = byte.MaxValue };
        }
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record);
        BattleGuestCommand command = Spell(name, action, record, action.NativeElements, record.TargetFlags, 0);
        return Present(command with
        {
            Attack = command.Attack with { Category = (byte)(command.Attack.Category & ~2) },
            Contacts = Math.Max(1, contacts),
            Accuracy = action.Accuracy,
            ForceCritical = action.ForceCritical,
            Visible = () => Ff7NativeBattleLimits.IsReady(member.LimitGauge),
            Spend = member.SpendLimit
        });
    }

    private static IReadOnlyList<BattleGuestCommand> AddedCut(CrossoverFf7Guest member, Ff7LinkedCommandEffect link)
    {
        if (!link.Effects.HasFlag(Ff7MateriaCommandEffect.AddedCut))
        {
            return [];
        }
        Ff7BattleDamageAction weapon = member.BattleStats.Attack;
        return [new BattleGuestCommand(member.CommandName(Ff7BattleCommand.Attack), new BattleAttack(2, 1, 0, 0, 0, 8, 0, 0, 0, 0, 0), 0)
        {
            UseWeapon = true,
            RequiresReach = !weapon.LongRange,
            Accuracy = weapon.Accuracy,
            ForceCritical = weapon.ForceCritical
        }];
    }

    private static BattleGuestCommand SevenCommand(CrossoverFf7Guest member, Ff7BattlePlayerStats player, Ff7BattleCommand command)
    {
        string name = member.CommandName(command);
        bool flash = command == Ff7BattleCommand.Flash;
        bool grouped = command is Ff7BattleCommand.SlashAll or Ff7BattleCommand.Flash or Ff7BattleCommand.FourCut;
        bool weapon = command is Ff7BattleCommand.Attack or Ff7BattleCommand.Deathblow or Ff7BattleCommand.DoubleCut or Ff7BattleCommand.FourCut or Ff7BattleCommand.SlashAll or Ff7BattleCommand.Mug || flash;
        if (!weapon && command is not (Ff7BattleCommand.Steal or Ff7BattleCommand.Sense))
        {
            return Unavailable(name, 0, "This command needs a source selection or target record.");
        }
        Ff7BattleDamageAction action = Ff7BattleSession.ReadWeaponCommandDamage(command, player.Attack);
        Ff7LinkedCommandEffect link = Ff7NativeLinkedCommandEffects.ActionEntry(player.LinkedCommandEffects, (byte)command, 0);
        int groupUses = member.Stats.GroupTargeting.FirstOrDefault(entry => entry.Command == command).Uses ?? 0;
        BattleCondition statuses = flash ? BattleCondition.Death | (BattleCondition)CrossoverFf9Affinity.NineStatuses(player.Equipment.AttackStatuses) : 0;
        byte program = command == Ff7BattleCommand.Sense ? (byte)59 : weapon ? (byte)1 : (byte)0;
        uint cursor = grouped ? 8u : groupUses > 0 ? 5u : 2u;
        BattleAttack attack = new(cursor, program, 0, 0, 0, (byte)(weapon ? 8 : 0), 0, 0, 0, 0, 0);
        return new BattleGuestCommand(name, attack, 0, statuses)
        {
            UseWeapon = weapon,
            StatusOnly = flash,
            RequiresReach = weapon && !action.LongRange,
            ForceCritical = action.ForceCritical,
            Accuracy = action.Accuracy,
            RandomTarget = command == Ff7BattleCommand.FourCut,
            Retarget = command == Ff7BattleCommand.DoubleCut,
            Steal = command is Ff7BattleCommand.Steal or Ff7BattleCommand.Mug || link.Effects.HasFlag(Ff7MateriaCommandEffect.Steal),
            Contacts = Ff7BattleSession.ContactCount(command, null),
            GroupUses = groupUses > 0 ? () => groupUses : null,
            SpendGroupUse = groupUses > 0 ? () =>
            {
                groupUses--;
            } : null,
            FollowUps = AddedCut(member, link),
            ActivateLinks = split => new BattleGuestLinks(
                ScaleDamage: amount => Ff7NativeBattleDamage.LinkedDamage(amount, false, split, false, 0),
                Absorb: (amount, hp, mp) => Ff7NativeBattleActionResolver.LinkedRecovery(link.Effects, amount, hp, mp))
        };
    }
}
