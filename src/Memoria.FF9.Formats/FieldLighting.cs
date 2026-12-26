using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.FF9.Formats;

/// <summary>Actor tint in byte units, and the strength and radius of its ground shadow.</summary>
public readonly record struct FieldActorLight(Vector3 Color, int Intensity, int Radius);
public readonly record struct FieldZoneLight(sbyte Type, sbyte Number, FieldActorLight Light, sbyte FourthChannel, ReadOnlyMemory<byte> Floors);
public readonly record struct FieldModelLight(ushort Model, FieldActorLight Light, sbyte ShadowZ);

/// <summary>Lighting selected by model number and walkmesh floor in the map configuration.</summary>
public sealed class FieldLighting
{
    private readonly Dictionary<int, FieldActorLight> models = [];
    private readonly Dictionary<int, FieldActorLight> floors = [];
    private FieldActorLight ambient;
    private FieldActorLight? ladder;

    public ushort Attributes { get; private init; }
    public ushort Version { get; private init; }
    public ushort Background { get; private init; }
    public int ActiveZoneCount { get; private init; }
    public int ActiveModelCount { get; private init; }
    public int ActiveEventCount { get; private init; }
    public IReadOnlyList<FieldZoneLight> Zones { get; private init; } = [];
    public IReadOnlyList<FieldModelLight> Models { get; private init; } = [];
    public IReadOnlyList<ushort> Events { get; private init; } = [];

    public FieldActorLight Sample(int model, int floor, bool climbing)
    {
        if (!models.TryGetValue(model & ushort.MaxValue, out FieldActorLight profile) && !models.TryGetValue(ushort.MaxValue, out profile))
        {
            return new FieldActorLight(new Vector3(128), 0, 0);
        }

        FieldActorLight zone = floors.GetValueOrDefault(floor, ambient);
        Vector3 color = profile.Color + (climbing && ladder.HasValue ? ladder.Value.Color : zone.Color);
        // The signed channel sum is shifted by three and stored in an unsigned byte.
        color = new Vector3((int)color.X & 255, (int)color.Y & 255, (int)color.Z & 255);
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
        int events = data[10];
        if (data[7] > lights || data[9] > characters || data[11] > events || data.Length < 12 + lights * 12 + characters * 8 + events * 2)
        {
            throw new InvalidDataException("Invalid field lighting counts.");
        }

        FieldZoneLight[] zones = new FieldZoneLight[lights];
        FieldModelLight[] profiles = new FieldModelLight[characters];
        ushort[] eventIds = new ushort[events];
        FieldLighting result = new()
        {
            Attributes = BinaryPrimitives.ReadUInt16LittleEndian(data),
            Version = BinaryPrimitives.ReadUInt16LittleEndian(data[2..]),
            Background = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]),
            ActiveZoneCount = data[7],
            ActiveModelCount = data[9],
            ActiveEventCount = data[11],
            Zones = zones,
            Models = profiles,
            Events = eventIds
        };
        data = data[12..];
        for (int i = 0; i < zones.Length; i++, data = data[12..])
        {
            zones[i] = new FieldZoneLight((sbyte)data[0], (sbyte)data[1], Read(data), (sbyte)data[7], data[8..12].ToArray());
        }
        for (int i = 0; i < profiles.Length; i++, data = data[8..])
        {
            profiles[i] = new FieldModelLight(BinaryPrimitives.ReadUInt16LittleEndian(data), Read(data), (sbyte)data[7]);
        }
        for (int i = 0; i < eventIds.Length; i++, data = data[2..])
        {
            eventIds[i] = BinaryPrimitives.ReadUInt16LittleEndian(data);
        }

        // Floor and model searches return the first match in reverse order.
        // The default and ladder search visits the entire active range.
        for (int i = result.ActiveZoneCount - 1; i >= 0; i--)
        {
            FieldZoneLight zone = zones[i];
            switch (zone.Type)
            {
                case 0:
                    foreach (byte floor in zone.Floors.Span)
                    {
                        if (floor != byte.MaxValue)
                        {
                            result.floors.TryAdd(floor, zone.Light);
                        }
                    }
                    break;
                case 1:
                    result.ambient = zone.Light;
                    break;
                case 2:
                    result.ladder = zone.Light;
                    break;
            }
        }
        for (int i = result.ActiveModelCount - 1; i >= 0; i--)
        {
            result.models.TryAdd(profiles[i].Model, profiles[i].Light);
        }
        return result;
    }

    private static FieldActorLight Read(ReadOnlySpan<byte> data)
    {
        Vector3 color = new((sbyte)data[4], (sbyte)data[5], (sbyte)data[6]);
        return new FieldActorLight(color * 8, (sbyte)data[2] * 8, (sbyte)data[3]);
    }
}
