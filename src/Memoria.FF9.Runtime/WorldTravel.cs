using System.Buffers.Binary;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

/// <summary>On-foot position shared between field exit and world actor scripts. The event Y axis points down.</summary>
public readonly record struct WorldEntry(int X, int Y, int Z, byte Heading)
{
    public static WorldEntry FromGlobals(ReadOnlySpan<byte> globals)
    {
        if (globals.Length < 73)
        {
            throw new InvalidDataException("Truncated world entry in event memory.");
        }

        // Two signed 24-bit coordinates surround a signed 16-bit elevation.
        return new WorldEntry(Signed24(globals[64..]), BinaryPrimitives.ReadInt16LittleEndian(globals[67..]), Signed24(globals[69..]), globals[72]);
    }

    private static int Signed24(ReadOnlySpan<byte> data)
    {
        return data[0] | data[1] << 8 | (sbyte)data[2] << 16;
    }
}

public static class WorldTravel
{
    /// <summary>Validate the actor's entry point against collision geometry. The placement search is only used for gaps.</summary>
    public static bool TryLand(this WorldResources world, WorldEntry entry, out WorldLocation location, bool? secondForm = null, int controller = 0)
    {
        if ((uint)controller >= world.Controllers.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(controller));
        }
        WorldMotionProfile profile = world.Controllers[controller];
        if (Cast(0, 0, out location))
        {
            return profile.Supports(location.Terrain);
        }

        // The placement search samples four quadrants at 20-unit fixed-point intervals.
        for (int dx = 20; dx < 200; dx += 20)
        {
            for (int dz = 20; dz < 200; dz += 20)
            {
                if (Cast(dx, dz, out location) || Cast(-dx, dz, out location) || Cast(dx, -dz, out location) || Cast(-dx, -dz, out location))
                {
                    return profile.Supports(location.Terrain);
                }
            }
        }

        return false;

        bool Cast(int dx, int dz, out WorldLocation hit)
        {
            float x = (entry.X + dx) / (float)WorldGrid.FixedPointScale;
            float z = (entry.Z + dz) / (float)WorldGrid.FixedPointScale;
            return world.TryProject(x, z, out hit, secondForm, verifyPlacement: true, flying: profile.Flying);
        }
    }

    /// <summary>Request the occupied cell's function when world events are enabled by the host.</summary>
    public static bool RequestEvent(this WorldLocation location, EventMachine machine)
    {
        int tag = location.EventTag;
        return tag != 0 && machine.Request(0, tag, 1);
    }
}
