using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public readonly record struct WorldCamera(Vector3 Eye, Vector3 Aim, float FieldOfView, float FogStart, float FogEnd, WorldWeather Weather);

public sealed partial class WorldState
{
    /// <summary>Obtain a world-space camera from the installed pose groups and the terrain behind the actor.</summary>
    public WorldCamera GetCamera(WorldResources world, Vector3 focus, WorldTerrain terrain)
    {
        WorldMotionProfile profile = world.Controllers[CameraTransition ? 0 : Control];
        WorldCameraPose pose = world.Cameras.Select(profile.Camera, terrain.AreaId, focus.Y * WorldGrid.FixedPointScale, CameraRaise / 4096f);
        float degrees = profile.Kind switch
        {
            WorldMotionKind.Ship => pose.Perspective / 9.5f,
            WorldMotionKind.Air => 43.75f,
            _ when profile.Camera == 1 && terrain.Topography is >= 36 and <= 38 => 43.75f,
            _ => pose.Perspective / 8
        };
        (float eyeLift, float aimLift) = profile.Kind switch
        {
            WorldMotionKind.Ship => (320, 701),
            WorldMotionKind.Air => (1419, 996),
            _ => (558, 312)
        };
        (float sin, float cos) = MathF.SinCos(CameraYaw * MathF.Tau / 4096);
        Vector3 eye = focus + new Vector3(sin * pose.Distance, pose.Height, cos * pose.Distance) / WorldGrid.FixedPointScale;
        Vector3 probe = Vector3.Lerp(eye, focus, 0.25f);
        float ceiling = (profile.Flying ? 8500 : 9500) / (float)WorldGrid.FixedPointScale;
        float correction = pose.Correction / WorldGrid.FixedPointScale;
        const float radius = 1408f / WorldGrid.FixedPointScale;
        ReadOnlySpan<Vector2> offsets = [new(radius, 0), new(-radius, 0), new(0, radius), new(0, -radius)];
        ReadOnlySpan<Vector2> probes = profile.Flying ? [Vector2.Zero] : offsets;
        foreach (Vector2 offset in probes)
        {
            if (world.TryProject(probe.X + offset.X, probe.Z + offset.Y, out WorldLocation hit, verifyPlacement: true))
            {
                eye.Y = Math.Max(eye.Y, Math.Min(ceiling, hit.Position.Y) + correction);
            }
        }
        eye += Vector3.UnitY * (eyeLift / WorldGrid.FixedPointScale);
        Vector3 aim = focus + Vector3.UnitY * ((pose.Aim + aimLift) / WorldGrid.FixedPointScale);
        WorldWeather weather = world.WeatherAt(focus, Parameters.GetValueOrDefault(0, 4));
        float altitude = Math.Clamp(eye.Y / 52.1875f, 0, 1);
        (float nearLow, float nearHigh, float farLow, float farHigh) = Scenario switch
        {
            2970 => (46.8f, 82.8f, 85.8f, 114.2f),
            < 5990 or > 11090 => (26, 77.4f, 65.9f, 114.9f),
            _ => (88.6f, 92.6f, 158.8f, 168.5f)
        };
        float fogStart = float.Lerp(nearLow, nearHigh, altitude);
        float fogEnd = float.Lerp(farLow, farHigh, altitude);
        return new WorldCamera(eye, aim, degrees, fogStart, fogEnd, weather);
    }
}
