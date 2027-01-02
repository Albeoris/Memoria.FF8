namespace Memoria.FF9.Runtime;

public enum BattleFigureKind
{
    Hp,
    Mp,
    Miss,
    Critical,
    Guard,
    Death
}

public readonly record struct BattleFigure(int Frame, int Slot, BattleFigureKind Kind, int Amount)
{
    public bool Periodic { get; init; }
}

public sealed partial class Ff9Battle
{
    private const int FigureCapacity = 16;
    private readonly Queue<BattleFigure> figures = new(FigureCapacity);
    public IReadOnlyCollection<BattleFigure> Figures => figures;

    private void QueueFigures(BattlePerformance? performance, int? onlyFrame)
    {
        foreach (BattleUnit unit in Units)
        {
            if (unit.LastImpact is not { } impact || onlyFrame.HasValue && impact.Frame != onlyFrame.Value)
            {
                continue;
            }

            QueueImpact(unit, impact, performance?.FigureFrame(impact.Frame, unit.Mask) ?? impact.Frame);
        }
    }

    private void QueueImpact(BattleUnit unit, BattleImpact impact, int frame)
    {
        if (unit.Hidden)
        {
            return;
        }
        if ((impact.Symbols & BattleImpactSymbol.Guard) != 0)
        {
            AddFigure(new BattleFigure(frame, unit.Slot, BattleFigureKind.Guard, 0));
            return;
        }
        if (impact.Symbols != BattleImpactSymbol.None)
        {
            if ((impact.Symbols & BattleImpactSymbol.Miss) != 0)
            {
                AddFigure(new BattleFigure(frame, unit.Slot, BattleFigureKind.Miss, 0));
                frame += 2;
            }
            if ((impact.Symbols & BattleImpactSymbol.Death) != 0)
            {
                AddFigure(new BattleFigure(frame, unit.Slot, BattleFigureKind.Death, 0));
            }
            return;
        }
        if (impact.DirectHp)
        {
            return;
        }
        if (impact.Damage is int amount && (amount != 0 || impact.ShowZeroHp))
        {
            if (impact.Critical)
            {
                AddFigure(new BattleFigure(frame, unit.Slot, BattleFigureKind.Critical, 0));
                frame += 2;
            }
            AddFigure(new BattleFigure(frame, unit.Slot, BattleFigureKind.Hp, amount));
            frame += 4;
        }
        if (impact.MpDamage is int magic)
        {
            AddFigure(new BattleFigure(frame, unit.Slot, BattleFigureKind.Mp, magic));
        }
    }

    private void ShowStatusSymbol(BattleUnit unit, BattleImpactSymbol symbol)
    {
        BattleImpact impact = new(Frame, 0, false, 0) { Symbols = symbol };
        unit.LastImpact = impact;
        QueueImpact(unit, impact, Frame);
    }

    private void ShowPeriodicChange(BattleUnit unit, int hp, int? mp)
    {
        if (unit.Hidden)
        {
            return;
        }

        // Status ticks have their own presentation. They must not replace
        // a simultaneous command impact or start a hit reaction.
        AddFigure(new BattleFigure(Frame, unit.Slot, BattleFigureKind.Hp, hp) { Periodic = true });
        if (mp is int mana)
        {
            AddFigure(new BattleFigure(Frame + 4, unit.Slot, BattleFigureKind.Mp, mana) { Periodic = true });
        }
    }

    private void AddFigure(BattleFigure figure)
    {
        if (figures.Count == FigureCapacity)
        {
            figures.Dequeue();
        }
        figures.Enqueue(figure);
    }

    private void RestoreFigures(BattleFigure[]? saved)
    {
        if (saved == null)
        {
            QueueFigures(Performance, null);
            return;
        }
        if (saved.Length > FigureCapacity)
        {
            throw new InvalidDataException("Too many battle figures.");
        }
        foreach (BattleFigure figure in saved)
        {
            if ((uint)figure.Slot >= _slots.Length || _slots[figure.Slot] == null || !Enum.IsDefined(figure.Kind) || figure.Frame < 0 || figure.Amount == int.MinValue)
            {
                throw new InvalidDataException("Invalid saved battle figure.");
            }
            AddFigure(figure);
        }
    }
}
