using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7CondorRuntime
{
    private void AdvanceCombat()
    {
        ushort clock = (ushort)(state.ClockFrames + 1);
        state = state with { ClockFrames = clock == 3600 ? (ushort)0 : clock, ClockMinutes = unchecked((ushort)(state.ClockMinutes + (clock == 3600 ? 1 : 0))) };
        SpawnEnemy();
        bool overrun = false;
        bool commanderDown = false;
        int retiring = Array.FindIndex(slots, unit => unit is { Hp: 0, MotionFrames: > 0 });
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] is not { } unit)
            {
                continue;
            }
            if (unit.Hp == 0)
            {
                if (retiring == -1)
                {
                    retiring = i;
                    slots[i] = unit with { MotionFrames = 80 };
                }
                else if (retiring == i)
                {
                    if (unit.MotionFrames <= 2)
                    {
                        commanderDown = unit.Type == 16;
                        ReleaseSlot(i);
                    }
                    else
                    {
                        slots[i] = unit with { MotionFrames = unit.MotionFrames - 2 };
                    }
                }
                continue;
            }
            if (unit.MotionFrames > 0)
            {
                unit = unit with { MotionFrames = unit.MotionFrames - 1 };
            }
            if (unit.Stun > 0)
            {
                unit = unit with { Stun = unit.Stun - 1 };
                if (unit.Stun == 0)
                {
                    unit = unit with { Motion = 1 };
                }
            }
            if (unit.DuelSlot >= 0)
            {
                slots[i] = AdvanceDuel(unit);
                continue;
            }
            ushort timer = unchecked((ushort)(unit.Timer - state.Speed));
            if (timer != 0 && timer < 0xFF00)
            {
                slots[i] = unit with { Timer = timer };
                continue;
            }
            unit = unit with { Timer = unit.Interval };
            if (unit.RepairPending)
            {
                unit = unit with { Hp = Math.Min(unit.MaxHp, unit.Hp + resources.RepairAmount), RepairPending = false };
            }
            if (unit.Stun != 0)
            {
                slots[i] = unit;
                continue;
            }
            unit = AdvanceUnit(unit);
            slots[i] = unit;
            if (i >= 20 && Ff7CondorUnit.ReachedShed(unit))
            {
                overrun = true;
            }
        }
        AdvanceProjectiles();
        bool victory = !overrun && (commanderDown || EnemyCount == 0 && state.NextEnemy > 0);
        if (victory || overrun || AllyCount == 0 && Funds < 400)
        {
            state = state with { Phase = victory ? Ff7CondorPhase.Victory : Ff7CondorPhase.Overrun, Won = victory, CommanderDefeated = victory && commanderDown, OutcomeCounter = 0, TextY = -32 };
        }
    }

    private void ReleaseSlot(int slot)
    {
        slots[slot] = null;
        for (int i = 0; i < projectiles.Count; i++)
        {
            if (projectiles[i].Owner == slot)
            {
                projectiles[i] = projectiles[i] with { Owner = -1 };
            }
        }
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] is not { Hp: > 0 } unit || unit.TargetSlot != slot && unit.DuelSlot != slot)
            {
                continue;
            }
            slots[i] = i >= 20 ? ResumePath(unit, unit.DuelSlot < 0) : Stop(unit);
        }
    }

    private void SpawnEnemy()
    {
        if (state.NextEnemy == wave.Count || EnemyCount == 20)
        {
            return;
        }
        state = state with { SpawnClock = unchecked(state.SpawnClock + (uint)state.Speed) };
        Ff7CondorEnemyWave row = wave[state.NextEnemy];
        if (row.SpawnTime > state.SpawnClock / 60)
        {
            return;
        }
        int slot = Array.IndexOf(slots, null, 20, 20);
        if (slot < 0 || Occupied(row.X * 16, 1024 - row.Y * 16))
        {
            return;
        }
        Ff7CondorUnitState unit = Ff7CondorUnit.Spawn(resources, terrain, row, slot, RollTint());
        if (unit.Cell < 0)
        {
            throw new InvalidDataException("A Condor wave entry has no native spawn cell.");
        }
        slots[slot] = unit with { WaveIndex = state.NextEnemy };
        state = state with { NextEnemy = state.NextEnemy + 1 };
    }

    private static Ff7CondorUnitState Stop(Ff7CondorUnitState unit)
    {
        return unit with { State = 0, TargetX = 0, TargetY = 0, TargetSlot = -1, DuelSlot = -1, DuelStage = 0, VelocityX = 0, VelocityY = 0, Motion = 0, MotionFrames = 0, Evading = false };
    }

    private static Ff7CondorUnitState Aim(Ff7CondorUnitState unit, short x, short y)
    {
        (short vx, short vy) = Ff7CondorGeometry.Normalize(unit.X, unit.Y, x, y);
        return unit with { TargetX = x, TargetY = y, VelocityX = vx, VelocityY = vy, Direction = Ff7CondorGeometry.Direction(vx, vy) & 4095 };
    }

    private Ff7CondorUnitState ResumePath(Ff7CondorUnitState unit, bool skipBehind)
    {
        unit = Ff7CondorUnit.NextWaypoint(resources, Stop(unit) with { PathIndex = Math.Max(0, unit.PathIndex - 1), State = 1 });
        return skipBehind && unit.TargetY >= unit.Y ? Ff7CondorUnit.NextWaypoint(resources, unit) : unit;
    }

    private Ff7CondorUnitState AdvanceUnit(Ff7CondorUnitState unit)
    {
        Ff7CondorUnitType type = Type(unit.Type);
        if (type.Behavior is 3 or 4)
        {
            return AdvanceEmplacement(unit, type);
        }
        if (unit.State == 10 && type.Behavior == 6)
        {
            if (unit.Motion != 6)
            {
                return Play(unit, 6);
            }
            if (unit.MotionFrames != 0)
            {
                return unit;
            }
            return Stop(unit) with { MinePlaced = Launch(unit) };
        }
        if (unit.Type is 4 or 19 && TryShoot(ref unit, type))
        {
            return unit;
        }
        if (unit.Slot >= 20)
        {
            unit = EnemyOrder(unit);
        }
        if (unit.TargetSlot >= 0)
        {
            if (slots[unit.TargetSlot] is not { Hp: > 0 } target)
            {
                unit = unit.Slot >= 20 ? ResumePath(unit, true) : Stop(unit);
            }
            else if (unit.State is 5 or 4 && Touching(unit, target))
            {
                if (target.Hp < target.MaxHp)
                {
                    slots[target.Slot] = target with { RepairPending = true };
                    return Stop(unit) with { Motion = 6, State = 4, TargetSlot = target.Slot, Timer = (ushort)(type.Cooldown * type.Interval) };
                }
                unit = Stop(unit);
            }
            else
            {
                unit = Aim(unit, target.X, target.Y);
            }
        }
        unit = Ff7CondorUnit.Move(resources, terrain, unit);
        int start = unit.Slot >= 20 ? 0 : 20;
        int best = int.MaxValue;
        Ff7CondorUnitState? opponent = null;
        for (int i = start; i < start + 20; i++)
        {
            if (slots[i] is not { Hp: > 0 } candidate || !Touching(unit, candidate))
            {
                continue;
            }
            int distance = Math.Min(Math.Abs(candidate.X - unit.X), Math.Abs(candidate.Y - unit.Y));
            if (distance < best)
            {
                opponent = candidate;
                best = distance;
            }
        }
        if (opponent is null)
        {
            return unit;
        }
        if (opponent.DuelSlot < 0 && Type(opponent.Type).Behavior is not (3 or 4))
        {
            slots[opponent.Slot] = Engage(opponent, unit);
        }
        return Engage(unit, opponent);
    }

    private Ff7CondorUnitState EnemyOrder(Ff7CondorUnitState unit)
    {
        if (unit.State == 0)
        {
            return unit with { State = 1 };
        }
        if (unit.TargetSlot >= 0)
        {
            return unit.Evading ? ResumePath(unit, true) : unit;
        }
        if (unit.BehaviorMode == 0)
        {
            return unit;
        }
        if (unit.BehaviorMode == 4 && EnemyCount == 1)
        {
            int path = unit.Path == 6 ? 2 : 10;
            return Ff7CondorUnit.NextWaypoint(resources, unit with { Path = path, PathIndex = 2, BehaviorMode = 0 });
        }
        if (unit.Delay > 0)
        {
            return unit with { Delay = unit.Delay - 1 };
        }
        unit = unit with { Delay = (unit.Slot + 20) & 7 };
        int preferred = unit.Type switch
        {
            17 => 3,
            18 => 4,
            19 => 2,
            _ => 0
        };
        int reach = Type(unit.Type).Reach;
        int best = int.MaxValue;
        int mostDamage = 0;
        int preferredDamage = 0;
        Ff7CondorUnitState? nearest = null;
        Ff7CondorUnitState? injured = null;
        Ff7CondorUnitState? priority = null;
        for (int i = 0; i < 20; i++)
        {
            if (slots[i] is not { Hp: > 0 } ally || !InRange(unit.X, unit.Y - reach / 4, reach, ally))
            {
                continue;
            }
            int distance = Math.Min(Math.Abs(unit.X - ally.X), Math.Abs(unit.Y - reach / 4 - ally.Y));
            if (distance < best)
            {
                best = distance;
                nearest = ally;
            }
            int missing = ally.MaxHp - ally.Hp;
            if (missing > 0 && missing >= mostDamage)
            {
                mostDamage = missing;
                injured = ally;
            }
            if (ally.Type == preferred && missing >= preferredDamage)
            {
                preferredDamage = missing;
                priority = ally;
            }
        }
        Ff7CondorUnitState? target = unit.BehaviorMode switch
        {
            2 => injured ?? nearest,
            3 => priority is null ? injured ?? nearest : preferredDamage > 0 ? priority : nearest,
            _ => nearest
        };
        return target is null ? unit : unit with { State = 3, TargetSlot = target.Slot };
    }

    private bool InRange(int x, int y, int radius, Ff7CondorUnitState target)
    {
        return Math.Abs(target.X - x) <= radius + Type(target.Type).Width && Math.Abs(target.Y - y) <= radius;
    }

    private bool Touching(Ff7CondorUnitState a, Ff7CondorUnitState b)
    {
        return Math.Abs(a.X - b.X) <= (Type(a.Type).Width + Type(b.Type).Width) / 2 && Math.Abs(a.Y - b.Y) <= Type(a.Y >= b.Y ? a.Type : b.Type).Height;
    }

    private static Ff7CondorUnitState Engage(Ff7CondorUnitState unit, Ff7CondorUnitState target)
    {
        (short x, short y) = Ff7CondorGeometry.Normalize(unit.X, unit.Y, target.X, target.Y);
        return unit with { DuelSlot = target.Slot, Direction = Ff7CondorGeometry.Direction(x, y) & 4095 };
    }

    private Ff7CondorUnitState Play(Ff7CondorUnitState unit, int motion)
    {
        return unit with { Motion = motion, MotionFrames = resources.ReadMotionDuration(unit.Type, motion) };
    }

    private Ff7CondorUnitState AdvanceDuel(Ff7CondorUnitState unit)
    {
        if (slots[unit.DuelSlot] is not { Hp: > 0 } victim || !Touching(unit, victim))
        {
            return unit.Slot >= 20 ? ResumePath(unit, false) : Stop(unit);
        }
        switch (unit.DuelStage)
        {
            case 0:
                return victim.DuelStage == 0 ? unit with { DuelStage = 1 } : unit;
            case 1:
                RollTint();
                return Play(unit, 2) with { DuelStage = 2 };
            case 2:
                return unit.MotionFrames == 0 ? unit with { Motion = 0, DuelStage = 3 } : unit;
            case 3:
                if (victim.Motion is 2 or 3)
                {
                    return unit with { DuelStage = 5 };
                }
                slots[victim.Slot] = Play(victim, 3) with { DuelStage = 0 };
                return unit with { DuelStage = 4 };
            case 4:
                return victim.Motion == 3 && victim.MotionFrames > 0 ? unit : unit with { DuelStage = 5 };
            case 5:
                Damage(victim, unit.Type, false);
                return unit with { Motion = 0, DuelStage = 0 };
            default:
                throw new InvalidDataException("The saved Condor duel has an invalid stage.");
        }
    }

    private void Damage(Ff7CondorUnitState victim, int sourceType, bool stun)
    {
        int hp = Math.Max(0, victim.Hp - resources.ReadDamage(sourceType, victim.Type));
        slots[victim.Slot] = hp == 0 ? Stop(victim) with { Hp = 0, Motion = 4 } : victim with { Hp = hp, Motion = stun ? 3 : 0, Stun = stun ? 40 : victim.Stun, Timer = stun ? (ushort)0 : victim.Timer };
    }
}
