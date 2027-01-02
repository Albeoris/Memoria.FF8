using System.Numerics;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

/// <summary>SPS animation phase at the last change of rate, visibility or frame. One frame is 16 units.</summary>
public readonly record struct FieldSpriteClock(int Tick, long Phase, int FrameCount = 0)
{
    internal long Advance(int tick, int rate, int frameCount)
    {
        long steps = Math.Max(0, (long)tick - Tick);
        if (rate == 0 || steps == 0 || frameCount <= 0)
        {
            return Phase + steps * rate;
        }

        // Service discards the excess on crossing either end. Backwards playback
        // restarts at the beginning of the last frame, not at its final subframe.
        long length = frameCount * 16L;
        long first = rate > 0 ? Math.Max(1, (length - Phase + rate - 1) / rate) : Math.Max(1, Phase / -(long)rate + 1);
        if (steps < first)
        {
            return Phase + steps * rate;
        }
        long reset = rate > 0 ? 0 : length - 16;
        long period = rate > 0 ? (length + rate - 1) / rate : reset / -(long)rate + 1;
        return reset + (steps - first) % period * rate;
    }
}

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
            return 1;
        }
        // Older snapshots stored the last set/clear instruction without its clock.
        if (!SpriteClocks.ContainsKey(slot))
        {
            return value.B == 0 ? 1 & ~value.A : 1 | value.A;
        }
        return value.A;
    }

    public bool SpriteVisible(int slot)
    {
        return (SpriteFlags(slot) & 1) != 0;
    }

    public long SpritePhase(int slot, int frameCount = 0)
    {
        return Phase(slot, Frame, frameCount);
    }

    private long Phase(int slot, int frame, int frameCount)
    {
        FieldSpriteClock clock = SpriteClocks.GetValueOrDefault(slot, new FieldSpriteClock(0, SpriteValue(slot, 161).A * 16L));
        int rate = SpriteVisible(slot) ? SpriteValue(slot, 160, 16).A : 0;
        return clock.Advance(frame, rate, frameCount > 0 ? frameCount : clock.FrameCount);
    }

    public void SetSprite(int slot, ModelEffect value, FieldResources? field = null, int frameCount = 0)
    {
        int operation = value.Operation;
        int flags = SpriteFlags(slot);
        if (frameCount == 0 && operation != 130)
        {
            frameCount = SpriteClocks.GetValueOrDefault(slot).FrameCount;
        }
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
                    if (field?.ResetsSpriteTransform(SpriteValue(slot, 130, -1).A) == true)
                    {
                        Sprites.Remove((slot << 8) | 135);
                        Sprites.Remove((slot << 8) | 140);
                        Sprites.Remove((slot << 8) | 145);
                    }
                    Sprites.Remove((slot << 8) | 130);
                    Sprites.Remove((slot << 8) | 150);
                    Sprites.Remove((slot << 8) | 161);
                    SpriteClocks.Remove(slot);
                    if (flags != 1)
                    {
                        Sprites[(slot << 8) | 131] = new ModelEffect(131, flags, 1, 0);
                        SpriteClocks[slot] = new FieldSpriteClock(Frame + 1, 0);
                    }
                    else
                    {
                        Sprites.Remove((slot << 8) | 131);
                    }
                    return;
                }
                Sprites[(slot << 8) | 131] = new ModelEffect(131, flags, 1, 0);
                SpriteClocks[slot] = new FieldSpriteClock(Frame + 1, 0, frameCount);
                break;
            case 131:
                SpriteClocks[slot] = new FieldSpriteClock(Frame + 1, Phase(slot, Frame + 1, frameCount), frameCount);
                int updated = value.B != 0 ? flags | value.A : flags & ~value.A;
                value = new ModelEffect(operation, (byte)updated, 1, 0);
                break;
            case 135 when field?.RequiresSpritePositionTarget == true && !Sprites.ContainsKey((slot << 8) | 130):
                return;
            case 160:
                SpriteClocks[slot] = new FieldSpriteClock(Frame + 1, Phase(slot, Frame + 1, frameCount), frameCount);
                break;
            case 161:
                SpriteClocks[slot] = new FieldSpriteClock(Frame + 1, value.A * 16L, frameCount);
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

public sealed partial class Ff9Session
{
    private void ApplyFieldSprite(int slot, ModelEffect value)
    {
        if (value.Operation is 155 or 156)
        {
            value = value with { A = (byte)value.A };
        }
        int count = 0;
        bool loading = value.Operation == 130 && value.A >= 0;
        bool restore = value.Operation is 131 or 160 or 161 && State.SpriteClocks.GetValueOrDefault(slot).FrameCount == 0;
        if (loading || restore)
        {
            int reference = loading ? value.A : State.SpriteValue(slot, 130, -1).A;
            if (reference >= 0)
            {
                string? origin = State.SpriteMap is int map ? resources.Catalog.Backgrounds[map] : Field.BackgroundId;
                count = origin == null ? 0 : resources.FindFieldSps(origin, reference)?.Frames.Length ?? 0;
                if (loading && count == 0)
                {
                    return;
                }
            }
        }
        State.SetSprite(slot, value, Field, count);
    }
}
