using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    private readonly Ff9Rain rainShader = new(resources);

    private void DrawRain(ITriangleRenderer renderer, FieldState state, View view)
    {
        if (state.Rain is not { Strength: > 0, Speed: > 0 } rain)
        {
            return;
        }

        // Rain follows the camera, so only the field orientation affects projection.
        Matrix4x4 rotation = view.Camera.WorldToCamera;
        rotation.Translation = Vector3.Zero;
        FieldCamera camera = view.Camera with { WorldToCamera = rotation };
        TriangleMaterial material = rainShader.Material with { ClipRectangle = view.Clip };
        FieldRainVolume? volume = loaded?.RainVolume;
        bool specialized = volume != null && rain.Strength == volume.InputStrength && rain.Speed == volume.InputSpeed;
        int count = specialized ? volume!.Count : Math.Min(222, rain.Strength * 4);
        int step = specialized ? volume!.Step : rain.Speed * 24;
        Vector3 segment = new(0, step, 0);
        Vector4 endColor = new(0, 0, 0, 1);
        for (int i = 0; i < count; i++)
        {
            Vector3 position = volume == null ? RainPosition(i, rain, state.Frame, step) : RainPosition(i, rain, state.Frame, step, volume);
            if (!camera.TryProject(position, out Vector3 start) || !camera.TryProject(position + segment, out Vector3 middle) || !camera.TryProject(position + 2 * segment, out Vector3 end))
            {
                continue;
            }

            Vector4 peak = Ff9Rain.Peak((int)start.Z);
            Vector2 a = view.Screen(new Vector2(start.X, start.Y));
            Vector2 b = view.Screen(new Vector2(middle.X, middle.Y));
            Vector2 c = view.Screen(new Vector2(end.X, end.Y));
            DrawStrip(a, b, endColor, peak);
            DrawStrip(b, c, peak, endColor);
        }

        void DrawStrip(Vector2 start, Vector2 end, Vector4 from, Vector4 to)
        {
            // The orthographic pass constructs its perpendicular in a unit square.
            Vector2 aspect = new(1, ViewHeight / ViewWidth);
            Vector2 line = (end - start) / aspect;
            if (line.LengthSquared() < 0.0001f)
            {
                return;
            }
            Vector2 normal = Vector2.Normalize(new Vector2(-line.Y, line.X)) * aspect * (0.5f * view.Scale);
            TriangleVertex a = new(start - normal, 0, 1, default, from);
            TriangleVertex b = new(start + normal, 0, 1, default, from);
            TriangleVertex c = new(end - normal, 0, 1, default, to);
            TriangleVertex d = new(end + normal, 0, 1, default, to);
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
        }
    }

    internal static Vector3 RainPosition(int index, FieldRain rain, int frame, int step, FieldRainVolume volume)
    {
        // Empty slots start at the origin. Generation and projection each consume
        // one step until the stored point first reaches the lower boundary.
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(step);
        int elapsed = Math.Max(0, (rain.HoldFrame ?? frame) - rain.StartFrame);
        int warmup = (2000 + 2 * step - 1) / (2 * step);
        if (elapsed < warmup)
        {
            return new Vector3(0, (2 * elapsed + 1) * step, 0);
        }

        elapsed -= warmup;
        int cycle = 0;
        while (true)
        {
            uint seed = unchecked((uint)(cycle * 486187739 ^ index * 16777619 ^ rain.StartFrame));
            int x = Range(volume.Minimum.X, volume.Maximum.X);
            int y = Range(volume.Minimum.Y, volume.Maximum.Y);
            int z = Range(volume.Minimum.Z, volume.Maximum.Z);
            // The respawn tick places the first endpoint directly at the
            // sampled height. Subsequent ticks advance by two steps each.
            int ticks = 1 + (y + 2000 + step - 1) / (2 * step);
            if (elapsed < ticks)
            {
                return new Vector3(x, 2 * elapsed * step - y, z);
            }
            elapsed -= ticks;
            cycle++;

            int Range(float lower, float upper)
            {
                seed = unchecked(seed * 1664525 + 1013904223);
                return (int)lower + (int)(((ulong)seed * (uint)(upper - lower)) >> 32);
            }
        }
    }

    private static Vector3 RainPosition(int index, FieldRain rain, int frame, float step)
    {
        // Generate each streak from the presentation clock, independently of
        // the campaign RNG and the number of frames drawn since a restore.
        int altitude = step == 4080 ? 6000 : 4000;
        int lifetime = 1 + (int)((altitude + 2000) / (step * 2));
        int ticks = Math.Max(0, (rain.HoldFrame ?? frame) - rain.StartFrame) + index % lifetime;
        int cycle = ticks / lifetime;
        uint seed = unchecked((uint)(cycle * 486187739 ^ index * 16777619 ^ rain.StartFrame));

        int Sample(int bits)
        {
            seed = unchecked(seed * 1664525 + 1013904223);
            return (int)(seed >> (32 - bits));
        }

        int x = Sample(13) - 4096;
        int y = -altitude - Sample(8);
        int z = Sample(13) - 4096;
        return new Vector3(x, y + ticks % lifetime * (step * 2), z);
    }
}
