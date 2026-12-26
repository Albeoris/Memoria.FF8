using System.Numerics;

namespace Memoria.FF9.Formats;

/// <summary>Actor tint in units of 1/128, and the strength and radius of its ground shadow.</summary>
public readonly record struct FieldActorLight(Vector3 Color, int Intensity, int Radius);

/// <summary>Lighting selected by model number and walkmesh floor in the map configuration.</summary>
public sealed class FieldLighting
{
    private readonly Dictionary<int, FieldActorLight> models = [];
    private readonly Dictionary<int, FieldActorLight> floors = [];
    private FieldActorLight ambient;
    private FieldActorLight? ladder;

    public FieldActorLight Sample(int model, int floor, bool climbing)
    {
        if (!models.TryGetValue(model, out FieldActorLight profile) && !models.TryGetValue(ushort.MaxValue, out profile))
        {
            profile = new FieldActorLight(new Vector3(128), 0, 0);
        }

        FieldActorLight zone = floors.GetValueOrDefault(floor, ambient);
        Vector3 color = profile.Color + (climbing && ladder.HasValue ? ladder.Value.Color : zone.Color);
        return new FieldActorLight(color, profile.Intensity + zone.Intensity, profile.Radius + zone.Radius);
    }

    public static FieldLighting Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12)
        {
            throw new InvalidDataException("Incomplete field lighting header.");
        }

        int lights = data[6];
        int characters = data[8];
        if (data.Length < 12 + lights * 12 + characters * 8 + data[10] * 2)
        {
            throw new InvalidDataException("Incomplete field lighting records.");
        }

        FieldLighting result = new();
        for (int i = 0; data[7] != 0 && i < lights; i++)
        {
            ReadOnlySpan<byte> record = data.Slice(12 + i * 12, 12);
            FieldActorLight value = Read(record);
            switch (record[0])
            {
                case 0:
                    foreach (byte floor in record[8..])
                    {
                        if (floor != byte.MaxValue)
                        {
                            result.floors.TryAdd(floor, value);
                        }
                    }
                    break;
                case 1:
                    result.ambient = value;
                    break;
                case 2:
                    result.ladder = value;
                    break;
            }
        }

        for (int i = 0; data[9] != 0 && i < characters; i++)
        {
            ReadOnlySpan<byte> record = data.Slice(12 + lights * 12 + i * 8, 8);
            int model = record[0] | record[1] << 8;
            result.models.TryAdd(model, Read(record));
        }
        return result;
    }

    private static FieldActorLight Read(ReadOnlySpan<byte> data)
    {
        Vector3 color = new((sbyte)data[4], (sbyte)data[5], (sbyte)data[6]);
        return new FieldActorLight(color * 8, (sbyte)data[2] * 8, (sbyte)data[3]);
    }
}
