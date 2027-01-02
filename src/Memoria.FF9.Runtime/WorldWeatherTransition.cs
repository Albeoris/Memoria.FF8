using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class WorldState
{
    // Keep interpolation weights so restoring a scene still uses the selected lighting table.
    public Vector4 WeatherSource { get; set; }
    public int? WeatherTarget { get; set; }
    public int WeatherProgress { get; set; } = 4096;
    public int WeatherRate { get; set; } = 128;
    public Vector2 CloudOffset { get; set; }
    public bool HasMist => Scenario is < 5990 or > 11090;

    public static int RainAt(Vector3 position, byte storyFlags)
    {
        if (storyFlags is not (0 or 8))
        {
            return 0;
        }

        Vector3 offset = position * 32 - new Vector3(30986, 101, -23243);
        int intensity = 1148 - (int)offset.Length();
        return intensity > 16 ? Math.Min(1024, intensity) >> 4 : 0;
    }

    internal void ValidateWeather()
    {
        if (WeatherTarget is < 0 or > 3 || WeatherProgress is < 0 or > 4096 || WeatherRate is < 0 or > 4096 || !float.IsFinite(WeatherSource.LengthSquared()) || !float.IsFinite(CloudOffset.LengthSquared()))
        {
            throw new InvalidDataException("Invalid world weather transition.");
        }
        if (WeatherProgress < 4096 && (WeatherTarget == null || Vector4.Min(WeatherSource, Vector4.Zero) != Vector4.Zero || Math.Abs(Vector4.Dot(WeatherSource, Vector4.One) - 1) > 0.0001f))
        {
            throw new InvalidDataException("Invalid world weather weights.");
        }
    }

    internal void SelectWeather(int mode)
    {
        if ((uint)mode > 5)
        {
            throw new InvalidDataException($"Invalid world weather selector {mode}.");
        }
        Parameters[0] = mode;
        if (mode < 4)
        {
            ChangeWeather(mode, Math.Clamp(Parameters.GetValueOrDefault(16), 0, 4096));
        }
    }

    internal void AdvanceWeather(WorldResources world, Vector3? position)
    {
        int mode = Parameters.GetValueOrDefault(0, 4);
        if (mode == 4 && position.HasValue)
        {
            ChangeWeather(world.WeatherRegion(position.Value), 128);
        }
        else if (WeatherTarget == null && (uint)mode < 4)
        {
            WeatherTarget = mode;
        }
        else if (WeatherTarget == null && mode == 5 && position.HasValue)
        {
            WeatherTarget = world.WeatherRegion(position.Value);
        }
        WeatherProgress = Math.Min(4096, WeatherProgress + WeatherRate);
        (float sin, float cos) = MathF.SinCos(CameraYaw * MathF.Tau / 4096);
        CloudOffset = new Vector2((CloudOffset.X + world.CloudSpeed * sin) % 1, (CloudOffset.Y - world.CloudSpeed * cos) % 1);
    }

    private void ChangeWeather(int target, int speed)
    {
        if (target == WeatherTarget)
        {
            return;
        }
        if (WeatherTarget is int previous)
        {
            WeatherSource = Weights(previous);
            WeatherProgress = 0;
            WeatherRate = speed;
        }
        WeatherTarget = target;
    }

    private Vector4 Weights(int target)
    {
        Vector4 destination = Vector4.Zero;
        destination[target] = 1;
        return Vector4.Lerp(WeatherSource, destination, WeatherProgress / 4096f);
    }

    private WorldWeather CurrentWeather(WorldResources world, Vector3 position)
    {
        if (WeatherTarget is not int target)
        {
            int mode = Parameters.GetValueOrDefault(0, 4);
            return world.WeatherAt(position, mode == 5 ? 4 : mode);
        }
        if (WeatherProgress == 4096)
        {
            return world.Weather[target];
        }
        Vector4 weights = Weights(target);
        WorldWeather result = default;
        for (int i = 0; i < 4; i++)
        {
            WorldWeather region = world.Weather[i];
            float amount = weights[i];
            result = new WorldWeather(
                result.Fog + region.Fog * amount,
                result.Sky + region.Sky * amount,
                result.SkyFog + region.SkyFog * amount,
                result.CharacterBias + region.CharacterBias * amount,
                result.SkyOffset + region.SkyOffset * amount,
                result.SkyScale + region.SkyScale * amount,
                result.LightFactor + region.LightFactor * amount)
            {
                Ambient = result.Ambient + region.Ambient * amount,
                Light0 = result.Light0 + region.Light0 * amount,
                Light1 = result.Light1 + region.Light1 * amount,
                Light2 = result.Light2 + region.Light2 * amount,
                ShadowFactor = result.ShadowFactor + region.ShadowFactor * amount
            };
        }
        return result;
    }
}
