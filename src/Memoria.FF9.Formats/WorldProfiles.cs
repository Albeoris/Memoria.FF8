using System.Numerics;

namespace Memoria.FF9.Formats;

public enum WorldMotionKind
{
    Ground,
    Air,
    Ship,
    Script
}

public sealed record WorldMotionProfile(int Index, WorldMotionKind Kind, int Speed, int TurnSpeed, int ClimbSpeed, int RollSpeed, ulong Mask, bool CheckCoast, bool Flying, bool CanRaiseCamera, int FetchDistance, int Radius, bool Encounters, int Music, int Sound)
{
    public int Camera { get; init; }

    public bool Supports(WorldTerrain terrain)
    {
        return (Mask & (1UL << terrain.Topography)) != 0;
    }
}

public readonly record struct WorldActorProfile(int Controller, int Slice, int Flight, int ShadowSize, int ShadowOpacity, int ShadowBone, int ShadowOffset);

public readonly record struct WorldWeather(Vector3 Fog, Vector3 Sky, Vector3 SkyFog, Vector3 CharacterBias, float SkyOffset, float SkyScale, float LightFactor)
{
    public Vector3 Ambient { get; init; }
    public Vector3 Light0 { get; init; }
    public Vector3 Light1 { get; init; }
    public Vector3 Light2 { get; init; }
    public float ShadowFactor { get; init; }

    public Vector3 SurfaceLight => Lighting(new Vector3(0.5f));

    public Vector3 Lighting(Vector3 weights)
    {
        float directional = Vector3.Dot(new Vector3(Light0.X, Light1.X, Light2.X), weights) * LightFactor;
        return Vector3.Clamp(Ambient * 2 + new Vector3(directional), Vector3.Zero, Vector3.One);
    }

    public Vector3 ActorLight
    {
        get
        {
            // The installed world vertex pass uses each light's red channel as
            // an intensity and applies the saturated illumination twice.
            Vector3 light = Lighting(new Vector3(0.8f));
            return light * light;
        }
    }
}

public readonly record struct WorldCameraPose(float Perspective, float Distance, float Height, float Correction, float Aim)
{
    public static WorldCameraPose Interpolate(WorldCameraPose first, WorldCameraPose second, float fraction)
    {
        return new WorldCameraPose(
            float.Lerp(first.Perspective, second.Perspective, fraction),
            float.Lerp(first.Distance, second.Distance, fraction),
            float.Lerp(first.Height, second.Height, fraction),
            float.Lerp(first.Correction, second.Correction, fraction),
            float.Lerp(first.Aim, second.Aim, fraction));
    }
}

public readonly record struct WorldCameraChoice(int Low, int High, int Overhead);

public sealed class WorldCameraTable(WorldCameraPose[] poses, WorldCameraChoice[] groups, int[] areas)
{
    public WorldCameraPose Select(int group, int area, float altitude, float raised)
    {
        if ((uint)group >= 5 || (uint)area >= areas.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(group));
        }
        WorldCameraChoice choice = groups[group * 3 + areas[area]];
        float height = Math.Clamp((altitude + 1000) / 4500f, 0, 1);
        WorldCameraPose selected = WorldCameraPose.Interpolate(poses[choice.Low], poses[choice.High], height);
        return WorldCameraPose.Interpolate(selected, poses[choice.Overhead], raised);
    }
}

public sealed class WorldFormTable(int[] thresholds, int[] selections, int[][] groups)
{
    public IReadOnlySet<int> Select(int disc, int scenario, byte flags) => Select(disc, scenario, flags, out _);

    public IReadOnlySet<int> Select(int disc, int scenario, byte flags, out int forms)
    {
        forms = 0;
        HashSet<int> active = [];
        int stage = Array.FindLastIndex(thresholds, t => t <= scenario);
        if (disc == 1 && stage >= 0)
        {
            for (int i = stage; i < selections.Length; i += thresholds.Length)
            {
                int choice = selections[i];
                if (choice != 0)
                {
                    if ((uint)(choice - 1) >= groups.Length || groups[choice - 1] == null)
                    {
                        throw new InvalidDataException($"Invalid world form group {choice}.");
                    }
                    active.UnionWith(groups[choice - 1]);
                    forms |= 1 << (choice - 1);
                }
            }
        }
        if ((flags & 128) != 0)
        {
            active.UnionWith(groups[12]);
            forms |= 1 << 12;
        }
        if ((flags & 64) != 0)
        {
            active.UnionWith(groups[7]);
            forms |= 1 << 7;
        }
        return active;
    }
}
