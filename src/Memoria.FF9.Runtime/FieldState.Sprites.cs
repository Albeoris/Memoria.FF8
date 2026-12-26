using System.Numerics;

namespace Memoria.FF9.Runtime;

/// <summary>SPS animation phase at the last change of rate, visibility or frame. One frame is 16 units.</summary>
public readonly record struct FieldSpriteClock(int Tick, long Phase);

public sealed partial class FieldState
{
    public int? SpriteMap { get; set; }
    public Dictionary<int, FieldSpriteClock> SpriteClocks { get; set; } = [];

    public ModelEffect SpriteValue(int slot, int operation, int initial = 0)
    {
        return Sprites.GetValueOrDefault((slot << 8) | operation, new ModelEffect(operation, initial, 0, 0));
    }

    public Vector3 SpriteVector(int slot, int operation)
    {
        ModelEffect value = SpriteValue(slot, operation);
        return new Vector3(value.A, value.B, value.C);
    }

    public int SpriteFlags(int slot)
    {
        if (!Sprites.TryGetValue((slot << 8) | 131, out ModelEffect value))
        {
            return 3;
        }
        // Older snapshots stored the last set/clear instruction without its clock.
        if (!SpriteClocks.ContainsKey(slot))
        {
            return value.B == 0 ? 3 & ~value.A : 3 | value.A;
        }
        return value.A;
    }

    public bool SpriteVisible(int slot)
    {
        int flags = SpriteFlags(slot);
        bool updated = (flags & 2) != 0 || ((flags & 4) != 0 && SpriteClocks.GetValueOrDefault(slot).Tick == Frame);
        return (flags & 17) == 1 && updated;
    }

    public long SpritePhase(int slot)
    {
        return Phase(slot, Frame);
    }

    private long Phase(int slot, int frame)
    {
        FieldSpriteClock clock = SpriteClocks.GetValueOrDefault(slot, new FieldSpriteClock(0, SpriteValue(slot, 161).A * 16L));
        int rate = (SpriteFlags(slot) & 1) != 0 ? SpriteValue(slot, 160, 16).A : 0;
        return clock.Phase + (long)Math.Max(frame - clock.Tick, 0) * rate;
    }

    public void SetSprite(int slot, ModelEffect value)
    {
        int operation = value.Operation;
        int flags = SpriteFlags(slot);
        switch (operation)
        {
            case 129:
                SpriteMap = value.A;
                Sprites.Clear();
                SpriteClocks.Clear();
                return;
            case 130:
                if (value.A == -1)
                {
                    foreach (int key in Sprites.Keys.Where(key => key >> 8 == slot).ToArray())
                    {
                        Sprites.Remove(key);
                    }
                    SpriteClocks.Remove(slot);
                    return;
                }
                Sprites[(slot << 8) | 131] = new ModelEffect(131, flags | 2, 1, 0);
                SpriteClocks[slot] = new FieldSpriteClock(Frame + 1, 0);
                break;
            case 131:
                SpriteClocks[slot] = new FieldSpriteClock(Frame + 1, Phase(slot, Frame + 1));
                int updated = value.B != 0 ? flags | value.A : flags & ~value.A;
                value = new ModelEffect(operation, updated, 1, 0);
                break;
            case 160:
                SpriteClocks[slot] = new FieldSpriteClock(Frame + 1, Phase(slot, Frame + 1));
                break;
            case 161:
                SpriteClocks[slot] = new FieldSpriteClock(Frame + 1, value.A * 16L);
                break;
            case 151:
                operation = 150;
                value = SpriteValue(slot, operation, -1) with { B = value.A };
                break;
            case >= 136 and <= 138:
            case >= 141 and <= 143:
            case >= 166 and <= 168:
                int axis = operation % 5;
                operation -= axis;
                ModelEffect current = SpriteValue(slot, operation);
                value = axis switch
                {
                    1 => current with { A = value.A },
                    2 => current with { B = value.A },
                    _ => current with { C = value.A }
                };
                break;
        }
        Sprites[(slot << 8) | operation] = value;
    }
}
