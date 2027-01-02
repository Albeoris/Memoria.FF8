using Memoria.Battle;
using Memoria.FF7.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private BattleGuestCommand SevenLimit(CrossoverFf7Guest member, Ff7BattleSpell limit, BattleGuestGauge gauge)
    {
        BattleTechnique technique = member.DescribeLimit(limit);
        BattleGuestCommand command = Ff9BattleProfile.BindContact(technique.Name, 0, technique.Contact);
        return Present(command with
        {
            Attack = command.Attack with { Category = (byte)(command.Attack.Category & ~2) },
            Contacts = technique.Contacts,
            Visible = () => gauge.Current.Active,
            Spend = gauge.TryConsume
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
        CrossoverFf7Guest.CommandSource source = member.DescribeCommand(player, command);
        string name = source.Name;
        bool flash = source.StatusOnly;
        bool grouped = source.Targets.Scope is TargetScope.Group or TargetScope.Random;
        bool weapon = source.Weapon;
        if (!weapon && !source.Inspect && command != Ff7BattleCommand.Steal)
        {
            return Unavailable(name, 0, "This command needs a source selection or target record.");
        }
        Ff7BattleDamageAction action = source.Action;
        Ff7LinkedCommandEffect link = source.Link;
        int groupUses = source.GroupUses;
        BattleCondition statuses = flash ? BattleCondition.Death | (BattleCondition)CrossoverFf9Affinity.NineStatuses(player.Equipment.AttackStatuses) : 0;
        byte program = source.Inspect ? (byte)59 : weapon ? (byte)1 : (byte)0;
        uint cursor = grouped ? 8u : groupUses > 0 ? 5u : 2u;
        BattleAttack attack = new(cursor, program, 0, 0, 0, (byte)(weapon ? 8 : 0), 0, 0, 0, 0, 0);
        return new BattleGuestCommand(name, attack, 0, statuses)
        {
            UseWeapon = weapon,
            StatusOnly = flash,
            RequiresReach = weapon && !action.LongRange,
            ForceCritical = action.ForceCritical,
            Accuracy = action.Accuracy,
            RandomTarget = source.Targets.Scope == TargetScope.Random,
            Retarget = command == Ff7BattleCommand.DoubleCut,
            Steal = source.Steal,
            Contacts = source.Contacts,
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
