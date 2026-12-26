namespace Memoria.FF9.Formats;

public sealed record EffectLayer(byte Type, EffectGraphic Image);
public sealed record EffectEmitterSlot(ReadOnlyMemory<byte> Parameters, EffectLayer Primary, EffectLayer? Secondary);

/// <summary>Particle descriptor and its local graphic offsets. Multiple slots may reference the same image.</summary>
public sealed record EffectEmitter(ReadOnlyMemory<byte> Settings, EffectEmitterSlot[] Slots, ReadOnlyMemory<byte> Parameters) : EffectSupplement
{
    internal static bool Matches(EffectData source)
    {
        int extra = source.Byte(1) * 96;
        return source.Byte(0) <= 2 && source.Byte(1) <= 1 && source.Length >= 180 + extra &&
            source.Int(88 + extra) == 140 + extra + source.Word(44 + extra) * 40;
    }

    internal static EffectEmitter ReadEmitter(EffectData source)
    {
        int start = 60 + source.Byte(1) * 96;
        int count = source.Word(start - 16);
        int directory = start + 40 * count;
        int first = directory + 80;
        if (count == 0 || first >= source.Length)
        {
            throw new InvalidDataException("Invalid effect layer directory.");
        }

        SortedSet<int> offsets = [source.Length];
        for (int i = 0; i < count; i++)
        {
            int record = start + 40 * i;
            for (int index = 0; index < 2; index++)
            {
                int offset = source.Int(record + 28 + index * 4);
                if (offset == 0 && index != 0)
                {
                    continue;
                }
                if (offset < first || offset >= source.Length || offset % 4 != 0)
                {
                    throw new InvalidDataException("Invalid effect layer payload address.");
                }
                offsets.Add(offset);
            }
        }
        int[] limits = [.. offsets];
        Dictionary<(int, byte), EffectLayer> layers = [];
        EffectEmitterSlot[] slots = new EffectEmitterSlot[count];
        for (int i = 0; i < count; i++)
        {
            int record = start + 40 * i;
            EffectLayer primary = Layer(source.Byte(record), source.Int(record + 28));
            int next = source.Int(record + 32);
            slots[i] = new EffectEmitterSlot(source.Slice(record, 40), primary, next == 0 ? null : Layer(source.Byte(record + 1), next));
        }
        return new EffectEmitter(source.Slice(0, start), slots, source.Slice(directory, 80));

        EffectLayer Layer(byte type, int offset)
        {
            if (layers.TryGetValue((offset, type), out EffectLayer? cached))
            {
                return cached;
            }
            int end = limits[Array.BinarySearch(limits, offset) + 1];
            ReadOnlyMemory<byte> data = source.Slice(offset, end - offset);
            EffectGraphic image = type switch
            {
                0 or 1 => EffectCells.Read(new EffectData(data)),
                2 or 3 => new EffectGraphic.Sprites(FieldSps.Parse(data.Span)),
                6 => EffectRing.Read(new EffectData(data)),
                7 => EffectScaledSprite.Read(new EffectData(data)),
                8 => EffectGradient.Read(new EffectData(data)),
                _ => throw new NotSupportedException($"Unknown emitter layer type {type}.")
            };
            EffectLayer result = new(type, image);
            layers.Add((offset, type), result);
            return result;
        }
    }
}

public abstract record EffectGraphic
{
    public sealed record Sprites(FieldSps Animation) : EffectGraphic;
}
