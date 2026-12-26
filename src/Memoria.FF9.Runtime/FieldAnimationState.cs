namespace Memoria.FF9.Runtime;

public sealed class FieldAnimationState
{
    public int Clip { get; set; } = -1;
    public int Frame { get; set; }
    public int Fraction { get; set; }
    public int First { get; set; }
    public int Last { get; set; } = 255;
    public int Speed { get; set; } = 16;
    public int Mode { get; set; }
    public int Repeats { get; set; }
    public bool Executing { get; set; }

    internal void Start(int clip, int frames)
    {
        Clip = clip;
        Frame = First;
        Last = Math.Min(Last, frames - 1);
        Executing = true;
        Fraction = 0;
    }

    internal void Stop()
    {
        Executing = false;
        First = 0;
        Last = 255;
        if ((Mode & 1) == 0)
        {
            Clip = -1;
            Frame = 0;
        }
    }

    internal void Advance()
    {
        if (!Executing)
        {
            return;
        }
        Fraction += Speed;
        while (Fraction >= 16)
        {
            Fraction -= 16;
            if (Frame != Last)
            {
                Frame += Math.Sign(Last - First);
                continue;
            }

            if ((Mode & 6) == 0 || (Repeats > 0 && --Repeats == 0))
            {
                Stop();
                break;
            }
            if ((Mode & 4) != 0)
            {
                (First, Last) = (Last, First);
                Frame = First + Math.Sign(Last - First);
            }
            else
            {
                Frame = First;
            }
        }
    }
}
