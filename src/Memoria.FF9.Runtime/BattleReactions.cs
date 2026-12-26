using System.Numerics;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private Command OfferCover(Command command, BattleAttack attack)
    {
        if (command.Kind != BattleActionKind.EnemyCommand || (attack.Category & 8) == 0 || !BitOperations.IsPow2(command.TargetMask) || command.TargetMask >= 16)
        {
            return command;
        }
        BattleUnit ally = Unit(BitOperations.TrailingZeroCount((uint)command.TargetMask));
        if (!ally.Alive || ally.Has(BattleCondition.Petrify))
        {
            return command;
        }
        BattleUnit? protector = null;
        if ((ally.Member!.Category & 2) != 0 && ally.Hp < ally.MaxHp / 2)
        {
            protector = Find(SupportAbility.ProtectGirls);
        }
        if (protector == null && ally.Has(BattleCondition.LowHp))
        {
            protector = Find(SupportAbility.Cover);
        }
        if (protector == null)
        {
            return command;
        }
        protector.FaceOpponent();
        protector.CoveredAlly = ally;
        ally.Covered = true;
        return command with { TargetMask = protector.Mask };

        BattleUnit? Find(SupportAbility ability)
        {
            return Units.Where(candidate => candidate != ally && candidate.CanReact && !candidate.Has(BattleCondition.Heat) && candidate.Supports(ability))
                .OrderByDescending(candidate => candidate.Hp).FirstOrDefault();
        }
    }

    private bool CounterAttack(BattleUnit defender, BattleUnit attacker, Command incoming, BattleAttack attack)
    {
        if (Phase != ActivePhase || !defender.CanReact || incoming.Kind != BattleActionKind.EnemyCommand)
        {
            return false;
        }
        if (defender.Supports(SupportAbility.Counter) && (attack.Category & 8) != 0)
        {
            int chance = defender.Spirit * (defender.Supports(SupportAbility.EyeForEye) ? 2 : 1);
            if (chance > _random.Word() % 100)
            {
                QueueReaction(new Command(BattleActionKind.Attack, defender.Slot, attacker.Mask, 176, 49));
                return true;
            }
        }
        if (defender.Supports(SupportAbility.ReturnMagic) && (attack.Category & 128) != 0)
        {
            QueueReaction(new Command(BattleActionKind.Spell, defender.Slot, attacker.Mask, incoming.Ability, 50));
            return true;
        }
        return false;
    }

    private void AutoPotion(BattleUnit target)
    {
        if (Phase != ActivePhase || !target.CanReact || !target.Supports(SupportAbility.AutoPotion))
        {
            return;
        }
        for (int item = 236; item <= 237; item++)
        {
            if (CanUseBattleItem(item, target))
            {
                QueueReaction(new Command(BattleActionKind.Item, target.Slot, target.Mask, item, 51));
                return;
            }
        }
    }

    private void QueueReaction(Command command)
    {
        if (_commands.Any(queued => queued.Reaction && queued.Slot == command.Slot))
        {
            return;
        }

        // Reacting uses a separate command slot. It must not replace the actor's queued normal turn.
        int pending = _commands.Count;
        _commands.Enqueue(command);
        for (int i = 0; i < pending; i++)
        {
            _commands.Enqueue(_commands.Dequeue());
        }
    }
}
