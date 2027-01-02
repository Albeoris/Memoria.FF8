using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF9.Runtime;

public sealed partial class FieldState
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FloorSimulation? FloorSimulation { get; set; }
}

public sealed class FloorSimulation
{
    public SortedDictionary<int, FieldFloorMotion> Tracks { get; set; } = [];
    public Dictionary<int, Vector3> Positions { get; set; } = [];
}

/// <summary>One axis of scripted walkmesh motion. Phase and rate use eight fractional bits.</summary>
public sealed class FieldFloorMotion
{
    internal const int Capacity = 30;
    private const int Active = 1;
    private const int Running = 4;
    private const int Loop = 8;
    private const int Reverse = 16;

    public int Flags { get; set; } = 2;
    public int Floor { get; set; }
    public int Axis { get; set; }
    public int Algorithm { get; set; }
    public int Phase { get; set; }
    public short Rate { get; set; } = 256;
    public short Minimum { get; set; }
    public short Maximum { get; set; }
    public short Current { get; set; }
    public short Previous { get; set; }

    internal bool IsMoving => (Flags & Active) != 0 && (Flags & (Running | Loop)) != 0;

    public void SetMode(int mode)
    {
        Flags = (Flags & ~(Loop | Reverse)) | (mode & (Loop | Reverse));
    }

    public void SetActive(bool active)
    {
        Flags = active ? Flags | Active | Running : Flags & ~(Active | Running);
        Evaluate();
    }

    internal void Evaluate()
    {
        Phase += Rate;
        int span = Maximum - Minimum;
        if (span <= 0 || Rate == 0)
        {
            return;
        }

        // The script chooses a linear ramp or a cosine whose half-period is
        // the size of the displacement range in field units.
        int travel = Phase >> 8;
        Previous = Current;
        if (Algorithm == 1)
        {
            int angle = 2048 + (short)((travel << 12) / span);
            int weight = (int)(4096f * (1f + MathF.Cos(angle * (MathF.Tau / 4096f))));
            Current = (short)(Minimum + span * weight / 8192f);
        }
        else
        {
            Current = (short)(Minimum + travel);
        }

        if (Current >= Minimum && Current <= Maximum)
        {
            return;
        }

        bool above = Current > Maximum;
        bool reverse = (Flags & Reverse) != 0;
        Current = above == reverse ? Maximum : Minimum;
        if (reverse)
        {
            Rate = (short)-Rate;
        }
        Phase = above ? (span - 1) << 8 : 0;
        Flags &= ~Running;
    }
}
