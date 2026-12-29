using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed record Ff7CondorProjectile(int Type, int Owner, int X, int Y, int VelocityX, int VelocityY, int Remaining)
{
    public int FractionX { get; init; }
    public int FractionY { get; init; }
    public int TargetX { get; init; }
    public int TargetY { get; init; }
    public int Arc { get; init; }
    public int Elevation { get; init; }
    public int Explosion { get; init; } = -1;

    public static (int X, int Y) ProjectTarget(Ff7CondorUnitState source, int range)
    {
        bool catapult = source.Type is 7 or 8;
        (int dx, int dy) = Displacement(source.Direction, catapult ? range : 100);
        if (catapult)
        {
            return (source.X + dx, source.Y - 40 + dy);
        }
        (short vx, short vy) = Ff7CondorGeometry.Normalize(0, 0, dx, dy);
        return (source.X + (vx * range >> 8), source.Y + (vy * range >> 8));
    }

    internal static (int X, int Y) Displacement(int direction, int distance)
    {
        double radians = (float)((direction & 1023) * 0.087890625) * 0.017453292519944444;
        int sine = (int)(Math.Sin(radians) * 4096) * distance >> 12;
        int cosine = (int)(Math.Cos(radians) * 4096) * distance >> 12;
        return (direction & 3072) switch
        {
            0 => (-sine, cosine),
            1024 => (-cosine, -sine),
            2048 => (sine, -cosine),
            _ => (cosine, sine)
        };
    }
}

public sealed partial class Ff7CondorRuntime
{
    private bool TryShoot(ref Ff7CondorUnitState unit, Ff7CondorUnitType type)
    {
        if (unit.Delay > 0)
        {
            unit = unit with { Delay = unit.Delay - 1 };
            return unit.Motion == 2;
        }
        if (unit.Motion == 2)
        {
            unit = unit.Slot >= 20 ? ResumePath(unit, false) : unit with { Motion = 0 };
            return true;
        }
        if (unit.Slot < 20 && unit.State != 0 && unit.TargetSlot < 0)
        {
            return false;
        }
        int start = unit.Slot < 20 ? 20 : 0;
        for (int i = start; i < start + 20; i++)
        {
            if (unit.TargetSlot >= 0 && unit.TargetSlot != i || slots[i] is not { Hp: > 0 } target || !InRange(unit.X, unit.Y, type.Range, target))
            {
                continue;
            }
            Ff7CondorUnitState aimed = Aim(unit, target.X, target.Y);
            if (Launch(aimed))
            {
                unit = Play(unit, 2) with { Delay = type.Cooldown, Direction = aimed.Direction };
                return true;
            }
        }
        unit = unit with { Delay = type.Delay };
        return false;
    }

    private Ff7CondorUnitState AdvanceEmplacement(Ff7CondorUnitState unit, Ff7CondorUnitType type)
    {
        if (unit.Delay > 0)
        {
            return unit with { Delay = unit.Delay - 1 };
        }
        if (unit.State == 0)
        {
            return Play(unit, 2) with { State = 2 };
        }
        if (unit.State == 2 && unit.MotionFrames == 0 && Launch(unit))
        {
            return unit with { State = 3 };
        }
        if (unit.State == 3 && !projectiles.Any(projectile => projectile.Owner == unit.Slot && projectile.Explosion < 0))
        {
            return unit with { State = 4, Motion = 5, Delay = type.Cooldown };
        }
        if (unit.State == 4)
        {
            return unit with { State = 0, Motion = 0, Delay = type.Delay };
        }
        return unit;
    }

    private bool Launch(Ff7CondorUnitState source)
    {
        if (projectiles.Count(p => p.Explosion < 0) >= 29)
        {
            return false;
        }
        int type = source.Type == 13 ? 11 : source.Type;
        int range = Type(source.Type).Range;
        RollTint();
        if (type == 11)
        {
            projectiles.Add(new(type, source.Slot, source.X, source.Y, 0, 0, 0));
            return true;
        }
        bool catapult = type is 7 or 8;
        int y = source.Y - (catapult ? 40 : type is 4 or 19 ? 16 : 0);
        (int dx, int dy) = Ff7CondorProjectile.Displacement(source.Direction, catapult ? range : 100);
        (short vx, short vy) = type is 4 or 19 ? (source.VelocityX, source.VelocityY) : Ff7CondorGeometry.Normalize(0, 0, dx, dy);
        int length = Math.Abs(vx == 256 ? dx : dy);
        Ff7CondorProjectile shot = new(type, source.Slot, source.X, y, vx, vy, range)
        {
            TargetX = source.X + dx,
            TargetY = y + dy,
            Arc = 2 * length - 20 * (length / 2)
        };
        projectiles.Add(shot);
        if (type == 6)
        {
            ReadOnlySpan<int> offsets = [-16, 16];
            foreach (int offset in offsets)
            {
                if (projectiles.Count(p => p.Explosion < 0) < 29)
                {
                    RollTint();
                    projectiles.Add(shot with { X = shot.X + offset });
                }
            }
        }
        return true;
    }

    private void AdvanceProjectiles()
    {
        for (int i = 0; i < projectiles.Count; i++)
        {
            Ff7CondorProjectile shot = projectiles[i];
            if (shot.Explosion >= 0)
            {
                int age = shot.Explosion + 1;
                if (age == (shot.Type == 7 ? 28 : 38))
                {
                    HitArea(shot, shot.Type == 7 ? 32 : 64, 32, 16);
                }
                if (age >= 64)
                {
                    projectiles.RemoveAt(i--);
                }
                else
                {
                    projectiles[i] = shot with { Explosion = age };
                }
                continue;
            }
            if (shot.Type == 11)
            {
                if (Intersects(shot, Type(11).Width, Type(11).Height, 0, 20) >= 0)
                {
                    if (shot.Owner >= 0 && slots[shot.Owner] is { Type: 13 } worker)
                    {
                        slots[shot.Owner] = worker with { MinePlaced = false };
                    }
                    Explode(i, shot);
                }
                continue;
            }
            bool arrow = shot.Type is 4 or 19;
            int steps = arrow ? 3 : 1;
            int x = shot.X + ((shot.FractionX + shot.VelocityX * steps) >> 8);
            int y = shot.Y + ((shot.FractionY + shot.VelocityY * steps) >> 8);
            shot = shot with { X = x, Y = y, FractionX = (shot.FractionX + shot.VelocityX * steps) & 255, FractionY = (shot.FractionY + shot.VelocityY * steps) & 255 };
            if (shot.Type is 7 or 8)
            {
                int elevation = shot.Elevation + (shot.Arc >> 8);
                if (shot.TargetY < shot.Y + elevation || x == shot.TargetX && y == shot.TargetY)
                {
                    Explode(i, shot with { Y = shot.Y + elevation });
                }
                else
                {
                    projectiles[i] = shot with { VelocityX = x == shot.TargetX ? 0 : shot.VelocityX, VelocityY = y == shot.TargetY ? 0 : shot.VelocityY, Elevation = elevation, Arc = shot.Arc + 20 };
                }
                continue;
            }
            int remaining = shot.Remaining;
            if (arrow && remaining > 3)
            {
                int victim = Intersects(shot, 2, 2, 0, shot.Type == 4 ? 20 : 0);
                if (victim >= 0)
                {
                    Damage(slots[victim]!, shot.Type, true);
                    remaining = 2;
                }
            }
            else if (!arrow)
            {
                HitArea(shot, Type(24).Width, Type(24).Height, 0);
            }
            if (--remaining <= 0)
            {
                projectiles.RemoveAt(i--);
            }
            else
            {
                projectiles[i] = shot with { Remaining = remaining };
            }
        }
    }

    private void Explode(int index, Ff7CondorProjectile shot)
    {
        if (projectiles.Count(p => p.Explosion >= 0) < 8)
        {
            projectiles[index] = shot with { Explosion = 0 };
        }
        else
        {
            projectiles.RemoveAt(index);
        }
    }

    private int Intersects(Ff7CondorProjectile shot, int width, int height, int offset, int start)
    {
        for (int i = start; i < start + 20; i++)
        {
            if (slots[i] is { Hp: > 0 } target && (target.Stun == 0 || shot.Type == 4) && Hits(shot, width, height, offset, target))
            {
                return i;
            }
        }
        return -1;
    }

    private bool Hits(Ff7CondorProjectile shot, int width, int height, int offset, Ff7CondorUnitState target)
    {
        int y = shot.Y + offset;
        return Math.Abs(shot.X - target.X) <= (width + Type(target.Type).Width) / 2 && Math.Abs(y - target.Y) <= (y >= target.Y ? height : Type(target.Type).Height);
    }

    private void HitArea(Ff7CondorProjectile shot, int width, int height, int offset)
    {
        for (int i = 20; i < 40; i++)
        {
            if (slots[i] is { Hp: > 0, Stun: 0 } target && Hits(shot, width, height, offset, target))
            {
                Damage(target, shot.Type == 11 ? 13 : shot.Type, true);
            }
        }
    }
}
