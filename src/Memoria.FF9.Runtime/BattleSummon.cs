using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    public HashSet<int> SeenSummons { get; set; } = [];
}

public sealed partial class Ff9Battle
{
    private BattleUnit? PhoenixCaster => Units.FirstOrDefault(unit => unit.Active && unit.Guest == null && unit.Member?.SerialId is 10 or 11);

    private bool LastPhoenixActive => PhoenixCaster is { } actor &&
        (_currentCommand is { CommandId: 58 } || _commands.Any(command => command.CommandId == 58 && command.Slot == actor.Slot));

    private bool TryLastPhoenix()
    {
        if (PhoenixCaster is not { } caster || caster.Has(BattleCondition.Petrify | BattleCondition.Venom | BattleCondition.Zombie | BattleCondition.Stop) || _progress.ItemCount(249) <= _random.Byte())
        {
            return false;
        }
        CancelCommands();
        _commands.Enqueue(new Command(BattleActionKind.Spell, caster.Slot, ActiveMask & 15, 73, 58));
        Phase = ActivePhase;
        return true;
    }

    private int _eidolonOwner = -1;
    private int _eidolonAbility;
    private int _eidolonTime;

    private static int SummonVariant(PartyMember caster, int ability)
    {
        return (ability, caster.Equipment[4]) switch
        {
            (66, 222) => 67,
            (68, 228) => 69,
            (68, 229) => 70,
            (68, 227) => 71,
            _ => ability
        };
    }

    private bool FullSummon(BattleUnit actor, int ability)
    {
        bool first = ability != 187 && !_progress.SeenSummons.Contains(ability);
        // The wind form of Fenrir uses the opposite history test.
        return (ability == 67 ? !first : first) || actor.Supports(SupportAbility.Boost);
    }

    private bool UseShortSummon(BattleUnit actor, int ability, BattleAttack attack)
    {
        bool full = FullSummon(actor, ability);
        if (ability != 187)
        {
            _progress.SeenSummons.Add(ability);
        }
        if (full)
        {
            return false;
        }
        int threshold = actor.Mp > attack.MpCost * 2 ? 230 : 170;
        return _random.Byte() < threshold;
    }

    private int SummonBonus(BattleUnit actor, int ability)
    {
        if (ability == 74)
        {
            return actor.Level;
        }
        if (ability == 64)
        {
            return _progress.ItemCount(235);
        }

        int learned = ability == 67 ? 66 : ability;
        int gem = Array.FindIndex(_catalog.Items, item => item.Type == 14 && item.Abilities.Contains(learned));
        return gem < 0 ? 0 : _progress.ItemCount(gem);
    }

    private int CapMagicDamage(int damage, bool recovery = false)
    {
        if (_currentCommand is { ShortSummon: true })
        {
            damage = (int)(damage * 2L / 3);
        }
        return Math.Min(HitPointLimit(recovery), damage);
    }

    private int? Atomos(BattleUnit actor, BattleUnit target, BattleAttack ability, ref BattleImpactSymbol symbols)
    {
        int percent = ability.Power;
        int defense = 0;
        bool recovery = false;
        if (target.Has(BattleCondition.EasyKill))
        {
            return null;
        }
        symbols = ApplyMagicElement(actor, target, ability.Element, ref percent, ref defense, ref recovery);
        if (symbols != BattleImpactSymbol.None)
        {
            return null;
        }
        percent = Math.Min(100, percent + SummonBonus(actor, _currentCommand!.Value.Ability));
        int amount = CapMagicDamage(target.MaxHp * percent / 100, recovery);
        return recovery ? -amount : amount;
    }

    private int? Odin(BattleUnit actor, BattleUnit target, BattleAttack ability, ref BattleImpactSymbol symbols)
    {
        int ore = _progress.ItemCount(254);
        int chance = Math.Clamp(ability.Rate + actor.Magic / 4 + actor.Level - target.Level, 1, 100) + ore / 2;
        if (target.Has(BattleCondition.EasyKill))
        {
            symbols = BattleImpactSymbol.Guard;
        }
        else if (_random.Word() % 100 < chance && _random.Word() % 100 >= target.MagicEvasion && ApplyStatus(target, _catalog.AddedStatuses[ability.AddedStatus], out symbols).HasValue)
        {
            return 0;
        }
        if (!actor.Supports(SupportAbility.OdinsSword))
        {
            return null;
        }
        symbols = BattleImpactSymbol.None;
        int multiplier = actor.Magic + _random.Word() % (1 + ((actor.Level + actor.Magic) >> 3));
        int power = ability.Power + 100 - ore;
        return CapMagicDamage(Math.Max(1, multiplier) * Math.Max(1, power - target.MagicDefense));
    }

    private void StartEidolon(BattleUnit actor, Command command)
    {
        if (command.CommandId == 18)
        {
            int shortEffect = _catalog.Abilities[command.Ability].SecondaryVisualId;
            int repeat = Array.FindIndex(_catalog.Abilities, attack => attack.VisualId == shortEffect && attack.MpCost == 0);
            if (repeat < 0)
            {
                throw new InvalidDataException($"Missing follow-up ability for Eidolon {command.Ability}.");
            }
            _eidolonOwner = actor.Slot;
            _eidolonAbility = repeat;
        }
        _eidolonTime = Math.Max(0, (60 - actor.Spirit) * 4 * 50);
    }

    private void ClearEidolon(BattleUnit actor)
    {
        if (_eidolonOwner != actor.Slot)
        {
            return;
        }
        _eidolonOwner = -1;
        _eidolonAbility = 0;
        _eidolonTime = 0;
        for (int i = _commands.Count; i > 0; i--)
        {
            Command command = _commands.Dequeue();
            if (command.Slot != actor.Slot || command.CommandId != 57)
            {
                _commands.Enqueue(command);
            }
        }
    }

    private void TickEidolon(BattleUnit actor, int rate)
    {
        if (_eidolonOwner != actor.Slot)
        {
            return;
        }
        if (!actor.Has(BattleCondition.Trance))
        {
            ClearEidolon(actor);
            return;
        }
        if (_eidolonTime > 0)
        {
            _eidolonTime = Math.Max(0, _eidolonTime - rate);
            return;
        }
        if (_eidolonTime == 0)
        {
            int targets = Units.Where(IsEnemyTarget).Sum(target => target.Mask);
            if (targets != 0)
            {
                _commands.Enqueue(new Command(BattleActionKind.Spell, actor.Slot, targets, _eidolonAbility, 57));
                _eidolonTime = -1;
            }
        }
    }
}
