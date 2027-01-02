using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed record Ff7CondorUnitState(int Slot, byte Type, short X, short Y, byte FractionX, byte FractionY, int Path, int PathIndex, short TargetX, short TargetY, short VelocityX, short VelocityY, ushort Timer, ushort Interval, int Cell, int State, ushort Tint)
{
    public int Hp { get; init; } = -1;
    public int MaxHp { get; init; } = -1;
    public int Direction { get; init; }
    public int Motion { get; init; }
    public int MotionFrames { get; init; }
    public int WaveIndex { get; init; } = -1;
    public int BehaviorMode { get; init; }
    public int TargetSlot { get; init; } = -1;
    public int DuelSlot { get; init; } = -1;
    public int DuelStage { get; init; }
    public int Delay { get; init; }
    public int Stun { get; init; }
    public bool RepairPending { get; init; }
    public bool MinePlaced { get; init; }
    public bool Evading { get; init; }
}

internal static class Ff7CondorUnit
{
    internal static Ff7CondorUnitState Spawn(Ff7CondorResources resources, ReadOnlySpan<Ff7CondorGeometry.TerrainCell> terrain, Ff7CondorEnemyWave row, int slot, ushort tint)
    {
        Ff7CondorUnitType type = resources.ReadUnitType(row.RowType);
        if (row.RowType is < 16 or > 19 || row.Extra > 4 || type.Behavior != 7 || type.Interval == 0 || slot is < 20 or >= 40)
        {
            throw new NotSupportedException("The FFVII Condor enemy requires its native unit behavior.");
        }
        short x = checked((short)(row.X * 16));
        short y = checked((short)(1024 - row.Y * 16));
        Ff7CondorUnitState unit = new(slot, row.RowType, x, y, 0, 0, row.Path, 0, 0, 0, 0, 0, checked((ushort)(type.Interval + slot + 1)), type.Interval, -1, 0, tint) { Hp = type.Hp, MaxHp = type.Hp, BehaviorMode = row.Extra, Delay = type.Delay };
        unit = NextWaypoint(resources, unit);
        if (unit.TargetX == x && unit.TargetY == y)
        {
            unit = NextWaypoint(resources, unit);
        }
        return unit with { Cell = FindCell(terrain, unit.X, unit.Y, unit.Cell) };
    }

    internal static Ff7CondorUnitState Move(Ff7CondorResources resources, ReadOnlySpan<Ff7CondorGeometry.TerrainCell> terrain, Ff7CondorUnitState unit)
    {
        if (unit.TargetX == 0 && unit.TargetY == 0 || unit.VelocityX == 0 && unit.VelocityY == 0)
        {
            return unit;
        }
        Ff7CondorUnitState moved = Integrate(unit);
        int cell = FindCell(terrain, moved.X, moved.Y, unit.Cell);
        if (cell < 0)
        {
            Ff7CondorUnitState further = Integrate(Integrate(moved));
            cell = FindCell(terrain, further.X, further.Y, unit.Cell);
            if (cell >= 0)
            {
                moved = further;
            }
            else
            {
                moved = Steer(terrain, unit);
                cell = moved.Cell;
            }
        }
        else if (unit.Evading && (moved.X != unit.TargetX || moved.Y != unit.TargetY))
        {
            (short x, short y) = Ff7CondorGeometry.Normalize(moved.X, moved.Y, unit.TargetX, unit.TargetY);
            Ff7CondorUnitState corrected = Integrate(moved with { VelocityX = x, VelocityY = y });
            int newCell = FindCell(terrain, corrected.X, corrected.Y, cell);
            if (newCell >= 0)
            {
                moved = corrected with { Evading = false };
                cell = newCell;
            }
        }
        short vx = moved.X == moved.TargetX ? (short)0 : moved.VelocityX;
        short vy = moved.Y == moved.TargetY ? (short)0 : moved.VelocityY;
        moved = moved with { Cell = cell, VelocityX = vx, VelocityY = vy, Motion = 1 };
        if (vx != 0 || vy != 0)
        {
            return moved;
        }
        moved = moved with { TargetX = 0, TargetY = 0, Evading = false };
        return moved.Slot >= 20 ? NextWaypoint(resources, moved) : moved with { State = 0, Motion = 0, TargetSlot = -1 };
    }

    private static Ff7CondorUnitState Integrate(Ff7CondorUnitState unit)
    {
        (short x, byte fractionX) = Ff7CondorGeometry.Integrate(unit.X, unit.FractionX, unit.VelocityX);
        (short y, byte fractionY) = Ff7CondorGeometry.Integrate(unit.Y, unit.FractionY, unit.VelocityY);
        return unit with { X = x, Y = y, FractionX = fractionX, FractionY = fractionY };
    }

    private static Ff7CondorUnitState Steer(ReadOnlySpan<Ff7CondorGeometry.TerrainCell> terrain, Ff7CondorUnitState unit)
    {
        int edge = unit.Cell >= 0 ? terrain[unit.Cell].Boundary : -1;
        int direction = Ff7CondorGeometry.Direction(unit.VelocityX, unit.VelocityY);
        int along = ((4096 - direction + edge + 1024) & 4095) < 2048 ? edge + 64 : edge + 2048 - 64;
        ReadOnlySpan<int> offsets = [0, -128, 128, -1056, 1056, -1824, 1824];
        foreach (int offset in offsets)
        {
            if (edge < 0 && offset == 0)
            {
                continue;
            }
            (short vx, short vy) = Ff7CondorGeometry.Velocity(offset == 0 ? along : unit.Direction + offset);
            Ff7CondorUnitState moved = Integrate(unit with { VelocityX = vx, VelocityY = vy, Evading = true });
            int cell = FindCell(terrain, moved.X, moved.Y, unit.Cell);
            if (cell >= 0)
            {
                return moved with { Cell = cell };
            }
        }
        return unit with { Evading = true };
    }

    internal static bool ReachedShed(Ff7CondorUnitState unit)
    {
        return unit.Cell is >= 204 and <= 207 || unit.X - 256 == 48 && unit.Y - 512 == -96;
    }

    internal static Ff7CondorUnitState NextWaypoint(Ff7CondorResources resources, Ff7CondorUnitState unit)
    {
        IReadOnlyList<Ff7CondorPathPoint> path = resources.ReadPath(unit.Path);
        if (unit.PathIndex == path.Count)
        {
            return unit with { VelocityX = 0, VelocityY = 0, Direction = 2048, TargetX = 0, TargetY = 0 };
        }
        if ((uint)unit.PathIndex > path.Count)
        {
            throw new InvalidDataException("The FFVII Condor path cursor lies outside its native resource.");
        }
        Ff7CondorPathPoint point = path[unit.PathIndex];
        short x = checked((short)(point.X * 16));
        short y = checked((short)(1024 - point.Y * 16));
        (short vx, short vy) = Ff7CondorGeometry.Normalize(unit.X, unit.Y, x, y);
        return unit with { TargetX = x, TargetY = y, VelocityX = vx, VelocityY = vy, FractionX = 0, FractionY = 0, Direction = Ff7CondorGeometry.Direction(vx, vy) & 4095, PathIndex = unit.PathIndex + 1 };
    }

    internal static int FindCell(ReadOnlySpan<Ff7CondorGeometry.TerrainCell> terrain, short unitX, short unitY, int previousCell)
    {
        short x = unchecked((short)(unitX - 256));
        short y = unchecked((short)(unitY - 512));
        if ((uint)previousCell < terrain.Length && terrain[previousCell].Contains(x, y))
        {
            return previousCell;
        }
        if ((uint)previousCell < terrain.Length)
        {
            Ff7CondorGeometry.TerrainCell cell = terrain[previousCell];
            ReadOnlySpan<int> neighbors = [cell.FirstNeighbor, cell.SecondNeighbor, cell.ThirdNeighbor];
            foreach (int neighbor in neighbors)
            {
                if ((uint)neighbor < terrain.Length && terrain[neighbor].Contains(x, y))
                {
                    return neighbor;
                }
            }
        }
        for (int index = 0; index < terrain.Length; index++)
        {
            if (terrain[index].Contains(x, y))
            {
                return index;
            }
        }
        return -1;
    }
}
