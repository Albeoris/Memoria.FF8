namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleRibbonSegment(Ff7BattleParticlePoint Start, Ff7BattleParticlePoint End, short Remaining, byte Phase = 0);

public static partial class Ff7BattlePrimaryEffects
{
    private static void AddRibbonSegment(List<Ff7BattleRibbonSegment> rows, Ff7BattleRibbonSegment segment, int capacity)
    {
        int free = rows.FindIndex(static row => row.Remaining == 0);
        if (free >= 0)
        {
            rows[free] = segment;
        }
        else if (rows.Count < capacity)
        {
            rows.Add(segment);
        }
    }

    private static void AgeRibbonSegments(List<Ff7BattleRibbonSegment> rows)
    {
        // Interior holes stay addressable in first-free order for the next emitter.
        int active = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            Ff7BattleRibbonSegment segment = rows[i];
            if (segment.Remaining > 1)
            {
                rows[i] = segment with { Remaining = (short)(segment.Remaining - 1) };
                active = i + 1;
            }
            else
            {
                rows[i] = default;
            }
        }
        rows.RemoveRange(active, rows.Count - active);
    }
}
