using System.Numerics;
using System.Text.Json.Serialization;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public readonly record struct WorldCamera(Vector3 Eye, Vector3 Aim, float FieldOfView, float FogStart, float FogEnd, WorldWeather Weather)
{
    public Vector3 SkyCenter { get; init; }
    public bool HasMist { get; init; }
    public float Roll { get; init; }
    public WorldProjection Projection { get; init; } = new(0.3f, 1000);
}

public sealed partial class WorldState
{
    internal const int ForcedDescentRate = -128;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CameraDescentPending { get; set; }

    internal bool CameraDescentForced => CameraDescentPending || CameraRaiseRate == ForcedDescentRate;

    public WorldCameraPose? PreviousCamera { get; set; }
    public int CameraBlend { get; set; } = 4096;
    public int CameraBlendSpeed { get; set; }
    public float? CameraEyeHeight { get; set; }
    public float? CameraAimHeight { get; set; }

    /// <summary>Compute the pose without advancing the simulation when the scene is redrawn.</summary>
    public WorldCamera GetCamera(WorldResources world, Vector3 focus, WorldTerrain terrain) => CameraPose(world, focus, terrain, false, false);

    internal WorldCamera GetCamera(WorldResources world, Vector3 focus, WorldTerrain terrain, Vector3? eventEye, Vector3? eventAim) => CameraPose(world, focus, terrain, false, false, eventEye, eventAim);

    internal void UpdateCameraHeight(WorldResources world, Vector3 focus, WorldTerrain terrain, bool steering)
    {
        CameraPose(world, focus, terrain, true, steering);
    }

    internal bool RequiresLowCamera(int area) => Scenario < 4990 && area == 12;

    internal void AdvanceCameraTilt(int area)
    {
        if (CameraDescentPending)
        {
            CameraRaiseRate = ForcedDescentRate;
        }
        CameraRaise = Math.Clamp(CameraRaise + CameraRaiseRate, 0, 4096);
        if (CameraRaise is 0 or 4096)
        {
            CameraRaiseRate = 0;
        }
        // The terrain check follows the current update. Keep this tick's speed for native saves.
        CameraDescentPending = CameraRaise > 0 && CameraRaiseRate != ForcedDescentRate && RequiresLowCamera(area);
    }

    private WorldCamera CameraPose(WorldResources world, Vector3 focus, WorldTerrain terrain, bool advance, bool steering, Vector3? eventEye = null, Vector3? eventAim = null)
    {
        WorldMotionProfile profile = world.Controllers[CameraTransition ? 0 : Control];
        if (advance)
        {
            AdvanceCameraTilt(terrain.AreaId);
        }
        if (advance && PreviousCamera != null)
        {
            CameraBlend = Math.Min(4096, CameraBlend + CameraBlendSpeed);
            if (CameraBlend == 4096)
            {
                PreviousCamera = null;
                CameraBlendSpeed = 0;
            }
        }
        WorldCameraPose pose = CameraSettings(world, terrain, focus.Y);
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
        Vector3 aim = focus + Vector3.UnitY * (pose.Aim / WorldGrid.FixedPointScale);

        if (advance || CameraEyeHeight == null || CameraAimHeight == null)
        {
            bool aircraft = profile.Kind == WorldMotionKind.Air;
            float obstruction = Clearance(world, profile, focus, eye, pose, steering, out float correctionRate);
            float target = Math.Max(eye.Y, obstruction);
            if (aircraft)
            {
                target = Math.Max(target, 4500f / WorldGrid.FixedPointScale);
            }
            if (advance)
            {
                bool vehicle = aircraft || profile.Kind == WorldMotionKind.Ship;
                CameraEyeHeight = Math.Min(18383f / WorldGrid.FixedPointScale, FollowHeight(CameraEyeHeight, target, vehicle, true, correctionRate));
                CameraAimHeight = FollowHeight(CameraAimHeight, aim.Y, vehicle, false, 1);
            }
            eye.Y = target;
        }

        eye.Y = (CameraEyeHeight ?? eye.Y) + eyeLift / WorldGrid.FixedPointScale;
        aim.Y = (CameraAimHeight ?? aim.Y) + aimLift / WorldGrid.FixedPointScale;
        eye = eventEye ?? eye;
        aim = (eventAim ?? aim) + CameraShake;
        WorldWeather weather = CurrentWeather(world, focus);
        float altitude = Math.Clamp(eye.Y / 52.1875f, 0, 1);
        (float nearLow, float nearHigh, float farLow, float farHigh) = Scenario switch
        {
            2970 => (46.8f, 82.8f, 85.8f, 114.2f),
            < 5990 or > 11090 => (26, 77.4f, 65.9f, 114.9f),
            _ => (88.6f, 92.6f, 158.8f, 168.5f)
        };
        float fogStart = float.Lerp(nearLow, nearHigh, altitude);
        float fogEnd = float.Lerp(farLow, farHigh, altitude);
        return new WorldCamera(eye, aim, degrees, fogStart, fogEnd, weather)
        {
            SkyCenter = new Vector3(focus.X, 20, focus.Z),
            HasMist = HasMist,
            Projection = world.Projection,
            Roll = CameraBank * MathF.Tau / 4096
        };
    }

    internal WorldCameraPose CameraSettings(WorldResources world, WorldTerrain terrain, float height)
    {
        int group = world.Controllers[CameraTransition ? 0 : Control].Camera;
        float raised = CameraRaise / 4096f;
        if (PreviousCamera == null)
        {
            raised = MathF.Sin(raised * (MathF.PI / 2));
        }
        WorldCameraPose target = world.Cameras.Select(group, terrain.AreaId, height * WorldGrid.FixedPointScale, raised);
        return PreviousCamera is WorldCameraPose source ? WorldCameraPose.Interpolate(source, target, CameraBlend / 4096f) : target;
    }

    private float Clearance(WorldResources world, WorldMotionProfile profile, Vector3 focus, Vector3 eye, WorldCameraPose pose, bool steering, out float correctionRate)
    {
        Vector3 probe = Vector3.Lerp(eye, focus, 0.25f);
        float ceiling = (profile.Flying ? 8500 : 9500) / (float)WorldGrid.FixedPointScale;
        float correction = pose.Correction / WorldGrid.FixedPointScale;
        const float radius = 1408f / WorldGrid.FixedPointScale;
        ReadOnlySpan<Vector2> offsets = [new(radius, 0), new(-radius, 0), new(0, radius), new(0, -radius)];
        ReadOnlySpan<Vector2> probes = profile.Flying ? [Vector2.Zero] : offsets;
        float height = float.NegativeInfinity;
        correctionRate = 1;
        foreach (Vector2 offset in probes)
        {
            if (world.TryProject(probe.X + offset.X, probe.Z + offset.Y, out WorldLocation hit, verifyPlacement: true) && hit.Position.Y > height)
            {
                height = hit.Position.Y;
                correctionRate = steering || hit.Terrain.Topography == 49 ? 4 : 1;
            }
        }
        float surface = Math.Min(ceiling, height) + correction;
        if (surface <= eye.Y)
        {
            correctionRate = 1;
        }
        else if (CameraRaise is > 0 and < 4096)
        {
            correctionRate = 8;
        }
        return surface;
    }

    private float FollowHeight(float? current, float target, bool vehicle, bool eye, float correctionRate)
    {
        if (!current.HasValue)
        {
            return target;
        }
        const float minimum = 4f / WorldGrid.FixedPointScale;
        float delta = target - current.Value;
        float tolerance = eye ? 1 : 0.5f;
        if (Parameters.GetValueOrDefault(5) == 1 || Math.Abs(delta) <= tolerance)
        {
            return current.Value;
        }

        float amount = delta - MathF.CopySign(tolerance, delta);
        float step;
        if (vehicle)
        {
            float divisor = eye ? (amount > 0 ? 4 : 32) : (amount > 0 ? 8 : 2);
            step = amount / divisor;
        }
        else if (eye)
        {
            float speed = Math.Min(1, Math.Abs(delta) / 16);
            float divisor = amount > 0 ? 14 * 8 - 18 / correctionRate : 16 * 3;
            step = amount * WorldGrid.FixedPointScale / (divisor * speed);
            step *= (16 + (2 - Math.Min(2, Math.Abs(step))) * 4) / 4096;
        }
        else
        {
            float speed = Math.Clamp(Math.Abs(delta) / 32, 0.125f, 1);
            step = amount / (32 * speed);
        }
        return Math.Abs(step) > minimum ? current.Value + step : current.Value;
    }
}

public sealed partial class Ff9Session
{
    private void BeginWorldCameraTransition(int target, int speed)
    {
        if (State.Frame < WorldStartupFrames || WorldPlayer is not Vector3 focus || WorldPosition is not WorldLocation surface)
        {
            return;
        }
        WorldState state = Progress.World!;
        state.PreviousCamera = state.CameraSettings(World!, surface.Terrain, focus.Y);
        state.CameraBlend = 0;
        state.CameraBlendSpeed = speed;
        if (World!.Controllers[target].Sound != 0 && state.CameraRaise > 0)
        {
            state.CameraRaiseRate = WorldState.ForcedDescentRate;
        }
    }
}
