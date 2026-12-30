using System.Numerics;
using Memoria.Battle;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    // A null amount means no HP calculation. The symbol distinguishes immunity from a miss.
    private int? ApplyAbility(BattleUnit actor, BattleUnit target, BattleAttack ability, out int? mpDamage, out BattleImpactSymbol symbols, out bool directHp, out bool damageAtZero)
    {
        directHp = ability.Program is 22 or 25 or 27 or 93;
        damageAtZero = ability.Program is 26 or 28 or 29 or 32 or 38 or 39 or 67 or 68 or 104;
        mpDamage = null;
        symbols = BattleImpactSymbol.None;
        switch (ability.Program)
        {
            case 9:
            case 10:
            case 15:
            case 16:
            case 18:
            case 21:
            case 23:
            case 85:
                damageAtZero = ability.Program == 16 && !IsUndead(target);
                return MagicDamage(actor, target, ability, ref symbols, ref mpDamage);
            case 11:
            case 14:
            case 108:
            case 109:
            {
                if (ability.Program is 14 or 108 && target.Has(BattleCondition.EasyKill))
                {
                    symbols = BattleImpactSymbol.Guard;
                    return null;
                }
                if (ability.Program == 14 && IsUndead(target))
                {
                    directHp = true;
                    return target.Has(BattleCondition.Petrify | BattleCondition.Death) ? null : target.Hp - target.MaxHp;
                }
                if (!(ability.Program == 109 && target.Has(BattleCondition.Mini)) && !MagicHits(actor, target, ability))
                {
                    return null;
                }

                return ApplyStatus(target, AbilityStatuses(ability), out symbols);
            }
            case 12:
                return RemoveStatuses(target, AbilityStatuses(ability)) == 0 ? null : 0;
            case 13:
                directHp = IsUndead(target);
                return Revive(actor, target, ability);
            case 17:
            case 91:
            {
                BattleGuestCommand? contact = _guestCast?.Current;
                bool physical = contact != null && (ability.Category & 8) != 0;
                if (target.Has(BattleCondition.EasyKill) || (physical ? !contact!.AlwaysHits && !Hits(actor, target) : !MagicHits(actor, target, ability)))
                {
                    return null;
                }
                CombatFraction fraction = contact?.Fraction ?? new(ability.Power, 100);
                int numerator = fraction.Numerator;
                bool absorbed = false;
                int defense = 0;
                symbols = ApplyMagicElement(actor, target, ability.Element, ref numerator, ref defense, ref absorbed);
                if (symbols != BattleImpactSymbol.None)
                {
                    return null;
                }
                int baseHp = ability.Program == 17 ? target.MaxHp : target.Hp;
                int amount = Math.Min(HitPointLimit(absorbed), (fraction with { Numerator = Math.Min(fraction.Denominator, numerator) }).Of(baseHp));
                damageAtZero = !absorbed;
                return absorbed ? -amount : amount;
            }
            case 19:
            {
                ItemWeapon weapon = actor.Weapon ?? throw new InvalidDataException("A weapon is required for this combat skill.");
                int? damage = Damage(actor, target, 19, WeaponSkillPower(weapon.Power, ability.Power), false, out _, weapon.Element, boostElement: ability.Element);
                if (!damage.HasValue)
                {
                    symbols = BattleImpactSymbol.Guard;
                    return null;
                }
                if (ability.Rate > _random.Word() % 100)
                {
                    symbols |= AlterStatus(target, ability) & BattleImpactSymbol.Death;
                }

                return damage;
            }
            case 20:
            case 32:
            case 39:
                return WeaponSkill(actor, target, ability, out mpDamage, ref symbols);
            case 22:
            case 25:
                bool eligible = ability.Program == 22 ? ability.Rate > 0 && target.Level % ability.Rate == 0 : !target.Has(BattleCondition.EasyKill);
                return eligible && !target.Has(BattleCondition.Petrify | BattleCondition.Death) ? target.Hp - ability.Power : null;
            case 24:
                return ReduceDefenses(target, ability);
            case 26:
                if (_guestCast?.Current.FixedDamage is int fixedDamage)
                {
                    return Math.Min(fixedDamage, HitPointLimit(false));
                }
                return ability.Power * 100 + ability.Rate;
            case 28:
                return actor.Hp == 1 ? ability.Power * 100 + ability.Rate : null;
            case 27:
                return !target.Has(BattleCondition.EasyKill | BattleCondition.Petrify | BattleCondition.Death) && MagicHits(actor, target, ability) ? target.Hp - ability.Power : null;
            case 29:
                return actor.MaxHp - actor.Hp;
            case 30:
                return (target.Has(BattleCondition.Zombie) ? actor.MaxHp : -actor.MaxHp) / 3;
            case 31:
                mpDamage = target.Mp > 0 ? Math.Min(9999, _random.Word() % target.Mp) : 0;
                return 0;
            case 33:
            case 34:
            case 35:
            case 36:
                return BreakStat(actor, target, ability);
            case 37:
                int divisor = actor.Supports(SupportAbility.PowerUp) ? 50 : 100;
                mpDamage = -(target.MaxMp * ability.Power / divisor);
                return -(target.MaxHp * ability.Power / divisor);
            case 38:
                return SpareChange(actor, ability);
            case 43:
                if (ability.Power == 0)
                {
                    throw new InvalidDataException("A strength increase needs a nonzero divisor.");
                }
                target.Strength = Math.Min(99, target.Strength + target.Strength / ability.Power);
                return 0;
            case 44:
                if (ability.Power == 0)
                {
                    throw new InvalidDataException("A magic increase needs a nonzero divisor.");
                }
                target.Magic = Math.Min(99, target.Magic + target.Magic / ability.Power);
                return 0;
            case 46:
                if (actor.Member?.Equipment[0] is not (>= 7 and <= 15))
                {
                    return null;
                }
                uint effect = _catalog.AddedStatuses[actor.Weapon!.AddedStatus];
                if ((effect & (uint)BattleCondition.Death) != 0 && target.Has(BattleCondition.EasyKill))
                {
                    symbols = BattleImpactSymbol.Guard;
                    return null;
                }
                return ApplyStatus(target, effect, out symbols);
            case 48:
            case 83:
                return SpearDamage(actor, target, ability);
            case 49:
                if (target.IsPlayer)
                {
                    directHp = IsUndead(target);
                    return Revive(actor, target, _catalog.Abilities[73]);
                }
                return MagicDamage(actor, target, _catalog.Abilities[72] with { Program = 9 }, ref symbols, ref mpDamage);
            case 50:
                return SixDragons(target);
            case 51:
                return Curse(target, _currentCommand is { CurseElement: > 0 } command ? command.CurseElement : ability.Element);
            case 52:
                return AngelsSnack(target, ability.Power);
            case 53:
                if (actor.Hp % 10 != 7)
                {
                    return 1;
                }
                return (_random.Byte() % 4) switch
                {
                    0 => 7,
                    1 => 77,
                    2 => 777,
                    _ => 7777
                };
            case 54:
                return Distract(actor, target);
            case 55:
                target.Row ^= 1;
                return 0;
            case 59:
                if (target.Has(BattleCondition.EasyKill))
                {
                    return null;
                }
                Inspect(target, detectItems: false);
                return 0;
            case 60:
                if (!target.IsPlayer)
                {
                    Inspect(target, detectItems: true);
                }
                return 0;
            case 63:
            {
                int multiplier = SwordStrength(actor.Level, actor.Strength, _random.Word());
                int defense = target.Defense;
                bool absorbed = false;
                symbols = ApplyMagicElement(actor, target, ability.Element, ref multiplier, ref defense, ref absorbed);
                if (symbols != BattleImpactSymbol.None)
                {
                    return null;
                }
                int power = actor.Weapon!.Power + ability.Power;
                int damage = PhysicalAmount(multiplier, power, defense);
                return absorbed ? -damage : damage;
            }
            case 64:
                return 0;
            case 65:
                return Eat(actor, target, ability);
            case 66:
            case 67:
            case 68:
                return ProgressDamage(ability.Program, _progress, actor.Level, actor.Dexterity);
            case 84:
                if (!MagicHits(actor, target, ability))
                {
                    return null;
                }
                _progress.AddItem(254, 1);
                return 0;
            case 86:
                return Atomos(actor, target, ability, ref symbols);
            case 87:
                return Odin(actor, target, ability, ref symbols);
            case 88:
                BattlePerformance source = Performance ?? throw new InvalidOperationException("Self-destruct requires an active command.");
                source.Sacrifice ??= actor.Hp;
                actor.Hp = 0;
                actor.UpdateHealth();
                return Math.Min(9999, source.Sacrifice.Value);
            case 89:
            {
                if (target.Has(BattleCondition.EasyKill | BattleCondition.Petrify | BattleCondition.Death))
                {
                    return null;
                }

                int hp = actor.Hp;
                actor.Hp = Math.Min(actor.MaxHp, target.Hp);
                target.Hp = Math.Min(target.MaxHp, hp);
                actor.UpdateHealth();
                return 0;
            }
            case 93:
                if (target.Has(BattleCondition.Petrify | BattleCondition.Death | BattleCondition.EasyKill))
                {
                    return null;
                }
                int remaining = 1 + _random.Byte() % 9;
                AlterStatus(target, ability);
                return target.Hp - remaining;
            case 94:
                target.Magic /= 2;
                actor.Magic = Math.Min(255, actor.Magic * 2);
                return 0;
            case 95:
                target.Strength /= 2;
                actor.Strength = Math.Min(255, actor.Strength * 2);
                return 0;
            case 96:
                if (!target.IsPlayer || target.Has(BattleCondition.Death))
                {
                    return null;
                }

                ChangeTrance(target, true);
                return 0;
            case 97:
                return target.Member != null && (target.Member.Category & 2) == 0 ? ApplyStatus(target, _catalog.AddedStatuses[ability.AddedStatus], out symbols) : null;
            case 99:
                return MagicHits(actor, target, ability) ? target.Level * ability.Power : null;
            case 101:
            case 102:
                if (ability.Program == 101 && !Hits(actor, target))
                {
                    FollowMessage(10);
                    return null;
                }
                int? stolenHit = ability.Program == 102 ? Damage(actor, target, 102, ability.Power, true, out _) : 0;
                if (_progress.ItemCount(ability.Rate) == 0)
                {
                    FollowMessage(10);
                }
                else
                {
                    _progress.RemoveItem(ability.Rate, 1);
                    FollowMessage(31, Resources.Assets.ItemNames[ability.Rate]);
                }
                return stolenHit;
            case 103:
                uint status = AbilityStatuses(ability);
                if (_currentCommand is { CommandId: 20, ShortSummon: false })
                {
                    status |= (uint)BattleCondition.Protect;
                }
                return ApplyStatus(target, status, out symbols);
            case 104:
                int count = _machine.Globals[192];
                return count == 0 ? 0 : count > 13 ? 9999 : 1 << (count - 1);
            case 105:
                return RandomAilments(target, ref symbols, out directHp);
            case 106:
                if (!target.IsPlayer)
                {
                    return null;
                }
                ClearEidolon(target);
                target.Expelled = true;
                target.Commit();
                RemoveReady(target);
                target.Hidden = true;
                ((Memoria.FF9.Events.IBattleEventHost)this).WriteMember(target.Slot, 33, 0);
                return 0;
            default:
                throw new NotSupportedException($"Unsupported enemy attack program {ability.Program}.");
        }
    }

    private static bool IsUndead(BattleUnit target)
    {
        return target.Has(BattleCondition.Zombie) || (target.Monster?.Category & 16) > 0;
    }

    private int? RandomAilments(BattleUnit target, ref BattleImpactSymbol symbols, out bool directHp)
    {
        int damage = 0;
        directHp = false;
        if (target.Has(BattleCondition.Petrify | BattleCondition.Death))
        {
            return null;
        }
        const BattleCondition pool = BattleCondition.Petrify | BattleCondition.Silence | BattleCondition.Blind | BattleCondition.Trouble | BattleCondition.Zombie | BattleCondition.Death | BattleCondition.Confuse | BattleCondition.Berserk | BattleCondition.Stop | BattleCondition.Poison | BattleCondition.Sleep | BattleCondition.Heat | BattleCondition.Freeze | BattleCondition.Doom | BattleCondition.Mini;
        for (int bit = 0; bit < 32; bit++)
        {
            if (_random.Byte() >= 32)
            {
                continue;
            }

            BattleCondition condition = (BattleCondition)(1u << bit);
            if ((condition & pool) != 0)
            {
                symbols |= AlterStatus(target, (uint)condition) & BattleImpactSymbol.Death;
            }
            else if (condition == BattleCondition.LowHp && target.Alive)
            {
                directHp = true;
                damage = target.Hp - Math.Min(target.MaxHp, 1 + _random.Byte() % 9);
            }
        }
        return damage;
    }

    private bool MagicHits(BattleUnit actor, BattleUnit target, BattleAttack ability)
    {
        int chance = Math.Clamp(ability.Rate + actor.Magic / 4 + actor.Level - target.Level, 1, 100);
        if (ability.Program is not (13 or 14) && target.Has(BattleCondition.Shell))
        {
            chance /= 2;
        }
        if (ability.Program is 11 or 17 or 91 or 99 or 108 or 109 && SplitCast(ability))
        {
            chance /= 2;
        }
        return _random.Word() % 100 < chance && _random.Word() % 100 >= target.MagicEvasion;
    }

    private bool SplitCast(BattleAttack ability)
    {
        return ability.Cursor is >= 3 and <= 5 && _guestCast?.Links.ScaleDamage == null && BitOperations.PopCount((uint)(CurrentTiming?.TargetMask ?? _guestCast?.Targets ?? 0)) > 1;
    }

    private void RemoveElementalAilments(BattleUnit target, int element)
    {
        if ((element & 0x12) != 0)
        {
            RemoveStatuses(target, (uint)BattleCondition.Heat);
        }
        if ((element & 1) != 0)
        {
            RemoveStatuses(target, (uint)BattleCondition.Freeze);
        }
    }

    private BattleImpactSymbol ApplyMagicElement(BattleUnit actor, BattleUnit target, int element, ref int multiplier, ref int defense, ref bool recovery, bool checkFlight = true)
    {
        BattleImpactSymbol result = MagicElementResponse(actor, target, element, ref multiplier, ref defense, ref recovery, checkFlight);
        if (result != BattleImpactSymbol.Guard && !actor.Supports(SupportAbility.MagicElementNull))
        {
            RemoveElementalAilments(target, element);
        }
        return result;
    }

    private static BattleImpactSymbol MagicElementResponse(BattleUnit actor, BattleUnit target, int element, ref int multiplier, ref int defense, ref bool recovery, bool checkFlight = true)
    {
        BoostElement(actor, element, ref multiplier);
        if (!actor.Supports(SupportAbility.MagicElementNull) && !ApplyElement(target, element, ref multiplier, ref defense, ref recovery, magic: true))
        {
            return BattleImpactSymbol.Guard;
        }
        // Earth checks the target's position separately from elemental immunity.
        if (checkFlight && (element & 8) != 0 && (target.Has(BattleCondition.Float) || (target.Monster?.Category & 128) > 0))
        {
            return BattleImpactSymbol.Miss;
        }
        return BattleImpactSymbol.None;
    }

    private static void BoostElement(BattleUnit actor, int element, ref int multiplier)
    {
        if ((element & actor.ElementBoost) != 0)
        {
            multiplier += multiplier / 2;
        }
    }

    private static bool ApplyElement(BattleUnit target, int element, ref int multiplier, ref int defense, ref bool recovery, bool magic = false)
    {
        BattleElementDefense resistance = target.Elements;
        int? source = element != 0 && target.Guest is { ElementPercent: { } scale } guest && (element & BattleUnit.ChangedElements(guest.Elements, resistance)) == 0
            ? scale(element, (BattleCondition)target.Status, magic)
            : null;
        if (source == 0 || source == null && (element & resistance.Immune) != 0)
        {
            return false;
        }
        if (source is int percent)
        {
            if (percent < 0)
            {
                recovery = true;
                defense = 0;
            }
            multiplier = checked((int)((long)multiplier * Math.Abs(percent) / 100));
            return true;
        }
        if ((element & resistance.Half) != 0)
        {
            multiplier /= 2;
        }
        if ((element & resistance.Absorb) != 0)
        {
            recovery = true;
            defense = 0;
        }
        if ((element & resistance.Weak) != 0)
        {
            multiplier += multiplier / 2;
        }
        return true;
    }

    private int? MagicDamage(BattleUnit actor, BattleUnit target, BattleAttack ability, ref BattleImpactSymbol symbols, ref int? mpDamage)
    {
        bool drain = ability.Program is 15 or 16;
        if (drain && (actor == target || target.Has(BattleCondition.Petrify | BattleCondition.Death)))
        {
            return null;
        }

        if (ability.Program == 23 && (ability.Rate == 0 || target.Level % ability.Rate != 0 || target.Has(BattleCondition.Petrify | BattleCondition.Death)))
        {
            return null;
        }
        if (ability.Program == 18 && (_currentCommand is { MeteorMiss: true } || ability.VisualId == 56 && _random.Byte() > 170))
        {
            return null;
        }

        int defense = ability.Program == 18 || _guestCast?.Current.IgnoreDefense == true ? 0 : target.MagicDefense;
        int multiplier;
        if (_guestCast?.Current.MagicDamage is { } formula)
        {
            multiplier = formula(defense, _random.Byte());
            defense = 0;
        }
        else
        {
            multiplier = ability.Program == 18 ? _random.Word() % Math.Max(1, actor.Magic + actor.Level) : RecoveryMagic.Roll(actor.Magic, actor.Level, _random);
        }
        if (ability.Program == 21 && actor.Level == target.Level)
        {
            multiplier += actor.Level;
            defense = 0;
        }

        bool undead = IsUndead(target);
        if (ability.Program == 10)
        {
            if (target.Has(BattleCondition.Death))
            {
                return null;
            }

            int heal = RecoveryMagic.Heal(ability.Power, multiplier, actor.Supports(SupportAbility.Concentrate), SplitCast(ability), actor.Has(BattleCondition.Mini));
            return undead ? heal : -heal;
        }

        if (actor.Has(BattleCondition.Mini))
        {
            multiplier /= 2;
        }
        if (target.Has(BattleCondition.Shell))
        {
            multiplier /= 2;
        }

        bool recovery = drain && undead;
        if (ability.Program is 9 or 18 or 23 or 85)
        {
            if (ability.Program is 9 or 18 && SplitCast(ability))
            {
                multiplier /= 2;
            }
            symbols = ApplyMagicElement(actor, target, ability.Element, ref multiplier, ref defense, ref recovery, checkFlight: ability.Program != 23);
            if (symbols != BattleImpactSymbol.None)
            {
                return null;
            }

            if (ability.Program is 9 or 18 or 85 && ability.Rate > _random.Word() % 100)
            {
                symbols |= AlterStatus(target, ability) & BattleImpactSymbol.Death;
            }
        }

        int power = ability.Power + (ability.Program == 85 ? SummonBonus(actor, _currentCommand!.Value.Ability) : 0);
        int raw = _guestCast?.Current.MagicDamage != null ? multiplier : Math.Max(1, multiplier) * Math.Max(drain ? 0 : 1, power - defense);
        if (ability.Program == 15)
        {
            int mana = Math.Min(Math.Min(9999, raw / 4), recovery ? actor.Mp : target.Mp);
            if (recovery)
            {
                mana = -mana;
            }
            ApplyMpDamage(actor, -mana);
            actor.ShowImpact(Frame, 0, false, 0, -mana);
            mpDamage = mana;
            return 0;
        }
        int amount = CapMagicDamage(raw, recovery);
        if (drain)
        {
            // Unlike Osmose, Drain applies the rolled amount independently
            // to both HP pools even when the target has less HP remaining.
            int change = recovery ? -amount : amount;
            ApplyHpDamage(actor, -change);
            actor.UpdateHealth();
            actor.ShowImpact(Frame, -change, false, 0);
        }

        return recovery ? -amount : amount;
    }

    private int? ApplyStatus(BattleUnit target, uint statuses, out BattleImpactSymbol symbols)
    {
        symbols = AlterStatus(target, statuses);
        return symbols is BattleImpactSymbol.Guard or BattleImpactSymbol.Miss ? null : 0;
    }

    private BattleImpactSymbol AlterStatus(BattleUnit target, BattleAttack ability)
    {
        return AlterStatus(target, AbilityStatuses(ability));
    }

    private BattleImpactSymbol AlterStatus(BattleUnit target, uint statuses)
    {
        // A multi-status command is guarded only if every requested bit is immune.
        uint susceptible = statuses & ~target.ImmuneStatuses;
        if (susceptible == 0)
        {
            return BattleImpactSymbol.Guard;
        }

        bool applied = false;
        BattleImpactSymbol symbols = BattleImpactSymbol.None;
        for (uint bits = susceptible; bits != 0; bits &= bits - 1)
        {
            int index = BitOperations.TrailingZeroCount(bits);
            BattleStatusData status = _catalog.Statuses[index];
            uint bit = 1u << index;
            uint blocked = target.PermanentStatuses | (target.Status & 0x8800ff7f);
            for (uint current = target.Status; current != 0; current &= current - 1)
            {
                blocked |= _catalog.Statuses[BitOperations.TrailingZeroCount(current)].Block;
            }
            if ((blocked & bit) != 0)
            {
                continue;
            }

            BattleCondition condition = (BattleCondition)bit;
            if (target.Guest?.Resistances is { } resistances && resistances.TryGetValue(condition, out int chance) && _random.Byte() * 100 >> 8 < chance)
            {
                continue;
            }
            applied = true;
            if (condition is BattleCondition.Slow or BattleCondition.Haste)
            {
                BattleCondition opposite = condition == BattleCondition.Haste ? BattleCondition.Slow : BattleCondition.Haste;
                if (target.Has(opposite))
                {
                    target.Status &= ~(uint)opposite;
                    continue;
                }
            }

            if (condition == BattleCondition.Mini && target.Has(BattleCondition.Mini))
            {
                target.Status &= ~(uint)BattleCondition.Mini;
                continue;
            }
            if (condition is BattleCondition.Venom or BattleCondition.Confuse or BattleCondition.Berserk or BattleCondition.Sleep)
            {
                InterruptOrders(target);
            }
            if (condition == BattleCondition.Zombie && target.IsPlayer && !target.Has(BattleCondition.Trance))
            {
                target.Trance = 0;
            }
            if (condition == BattleCondition.Death)
            {
                if (target.Hp > 0)
                {
                    symbols |= BattleImpactSymbol.Death;
                }
                target.Hp = 0;
                target.UpdateHealth();
                continue;
            }
            RemoveStatuses(target, status.Clear);
            target.Status |= (uint)condition;
            StartStatusTimers(target, (uint)condition);
        }

        return applied ? symbols : BattleImpactSymbol.Miss;
    }
}
