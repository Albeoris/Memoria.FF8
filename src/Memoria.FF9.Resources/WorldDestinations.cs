using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Resources;

/// <summary>Map marker coordinates in the original UI and its travel destination in fixed world units.</summary>
public readonly record struct WorldDestination(int Id, Vector2 Marker, Vector2 Target);

public sealed partial class WorldResources
{
    private string[]? navigationNames;

    public bool ExpandedMap { get; }
    public IReadOnlyList<WorldDestination> Destinations { get; }

    public string DestinationName(int id)
    {
        if ((uint)id >= Destinations.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(id));
        }
        if (navigationNames == null)
        {
            if (!Messages.TryGetValue(0, out string? names))
            {
                throw new InvalidDataException("Missing world navigation text.");
            }
            navigationNames = FieldMessages.PlainText(names).Split('\n');
        }
        int index = (id == 63 ? 49 : id) + 1;
        if ((uint)index >= navigationNames.Length)
        {
            throw new InvalidDataException($"Missing world destination name {id}.");
        }
        return navigationNames[index].Trim();
    }

    public ulong DestinationFlags(ReadOnlySpan<byte> globals)
    {
        if (globals.Length < 100)
        {
            throw new InvalidDataException("Missing world navigation flags.");
        }
        ulong flags = BinaryPrimitives.ReadUInt64LittleEndian(globals[92..]);
        if (ExpandedMap)
        {
            flags |= 0x7c0;
            if ((flags & 0xc000) != 0)
            {
                flags |= 0xc000;
            }
        }
        return flags;
    }

    public bool HasDestination(int id, ulong flags)
    {
        return (uint)id < Destinations.Count && (flags & (1UL << id)) != 0 && Destinations[id].Marker != Vector2.Zero;
    }

    /// <summary>Convert world units to a map fraction with a bottom-left origin.</summary>
    public Vector2 NavigationPosition(Vector3 position)
    {
        Vector2 start = ExpandedMap ? Vector2.Zero : new Vector2(645.12f, 428.80002f);
        Vector2 extent = new Vector2(WorldGrid.Width, WorldGrid.Depth) - start;
        return new Vector2((position.X - start.X) / extent.X, 1 - (-position.Z - start.Y) / extent.Y);
    }

    public Vector2 FullMapPosition(Vector3 position)
    {
        Vector2 offset = ExpandedMap ? new Vector2(-18, 14) : new Vector2(0, 32);
        Vector2 size = ExpandedMap ? new Vector2(1182, 1000) : new Vector2(1178, 990);
        return NavigationPosition(position) * size + offset;
    }

    public Vector2 DestinationPosition(int id)
    {
        Vector2 marker = Destinations[id].Marker;
        float x = 12.5f + marker.X * (1543f / 320) + (ExpandedMap ? 0 : 10);
        float y = (ExpandedMap ? 1000 : 990) - 12.5f - marker.Y * (1080f / 224);
        return new Vector2(x, y);
    }
}
