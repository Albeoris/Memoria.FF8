using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session
{
    /// <summary>Finds the position reported to the landing script, in fixed event coordinates.</summary>
    public bool TryWorldDismount(out Vector3 position)
    {
        position = default;
        if (World is not WorldResources world || WorldPosition is not WorldLocation origin)
        {
            return false;
        }
        FieldActor actor = Actor(Machine.ControlId);
        int control = Progress.World!.Control;
        WorldMotionProfile profile = world.Controllers[control];
        bool ship = control == 7;
        bool aircraft = control is 8 or 9;
        Vector3 flat = origin.Position with { Y = 0 };
        int surface = origin.Terrain.Topography;
        if (surface == 23 && world.Landmarks.Sources[1].Distance(actor.Position) < 22)
        {
            return false;
        }
        if (ship)
        {
            if (surface != 53 || !world.Controllers[10].Supports(origin.Terrain))
            {
                return false;
            }
        }
        else
        {
            if (!world.Controllers[0].Supports(origin.Terrain) || surface == 52)
            {
                return false;
            }
            if (aircraft)
            {
                int dx = ((int)actor.Position.X >> 3) - 6140;
                int dz = ((int)actor.Position.Z >> 3) + 15176;
                if (surface is 45 or 46 || (long)dx * dx + (long)dz * dz < 120 * 120)
                {
                    return false;
                }
            }
            foreach (WorldLandingZone zone in world.LandingZones)
            {
                if (Vector3.DistanceSquared(flat, zone.Center) < zone.Radius * zone.Radius)
                {
                    return false;
                }
            }
        }

        // Try both sides of the actor, sweeping in sixteenth-turn increments.
        int heading = actor.Direction * 16 + actor.WalkRemainder + 1024;
        for (int angle = 0; angle < 2048; angle += 256)
        {
            for (int side = 0; side < 2; side++)
            {
                (float x, float z) = MathF.SinCos((heading + (side == 0 ? angle : -angle)) * (MathF.Tau / 4096));
                WorldLocation sample = default;
                bool clear = true;
                for (int step = 1; step <= 8; step++)
                {
                    int divisor = ship ? 4 : aircraft ? 5 : 8;
                    if (aircraft && angle == 0 && side == 0 && step == 8)
                    {
                        divisor = 8;
                    }
                    float distance = (profile.Radius * step / divisor) / (float)WorldGrid.FixedPointScale;
                    if (!world.TryProject(flat.X + x * distance, flat.Z + z * distance, out sample, verifyPlacement: true, flying: profile.Flying) ||
                        !world.Traversable(world.Controllers[0], origin.Terrain, sample.Terrain))
                    {
                        clear = false;
                        break;
                    }
                }
                if (!clear || ship && world.IsGround(sample.Terrain))
                {
                    continue;
                }

                float height = sample.Position.Y * WorldGrid.FixedPointScale;
                if (control == 0 && Math.Abs(height + actor.Position.Y) > 500 || aircraft && Math.Abs(height + ReadWorldParameter(world, 194)) > 350)
                {
                    continue;
                }
                height += world.SurfaceOffset(1, sample.Terrain);
                return VerifyWorldLanding(world, (int)(sample.Position.X * WorldGrid.FixedPointScale), -(int)height, (int)(sample.Position.Z * WorldGrid.FixedPointScale), out position);
            }
        }
        return false;
    }

    private static bool VerifyWorldLanding(WorldResources world, int x, int y, int z, out Vector3 position)
    {
        if (Test(x, z, out position))
        {
            return true;
        }

        // Quantization may place a shoreline candidate just outside its triangle.
        for (int dx = 20; dx < 200; dx += 20)
        {
            for (int dz = 20; dz < 200; dz += 20)
            {
                if (Test(x + dx, z + dz, out position) || Test(x - dx, z + dz, out position) ||
                    Test(x + dx, z - dz, out position) || Test(x - dx, z - dz, out position))
                {
                    return true;
                }
            }
        }
        return false;

        bool Test(int px, int pz, out Vector3 result)
        {
            result = default;
            if (!world.TryProject(px / (float)WorldGrid.FixedPointScale, pz / (float)WorldGrid.FixedPointScale, out WorldLocation hit, verifyPlacement: true))
            {
                return false;
            }
            result = new Vector3(hit.Position.X * WorldGrid.FixedPointScale, y, hit.Position.Z * WorldGrid.FixedPointScale);
            return true;
        }
    }

    private void ProbeWorldLanding(Dictionary<int, int> parameters)
    {
        if (!TryWorldDismount(out Vector3 position))
        {
            position = new Vector3(10000);
        }
        parameters[16] = (int)position.X;
        parameters[17] = -(int)position.Y;
        parameters[18] = (int)position.Z;
    }
}
