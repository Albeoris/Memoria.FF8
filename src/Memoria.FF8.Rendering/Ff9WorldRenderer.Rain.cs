using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9WorldRenderer
{
    private readonly Ff9Rain rainShader = new(resources);
    private readonly GameplayRandom rainRandom = new();

    internal void DrawRain(ITriangleRenderer target, View view, Vector3 player, int intensity, int frame)
    {
        // The world scrolls in complete blocks. The ribbon's width follows the shifted
        // origin, but the projected position stays in the camera's absolute coordinates.
        Vector3 shift = new(Shift(player.X, 800), 0, Shift(player.Z, -672));
        TriangleMaterial material = rainShader.Material;
        rainRandom.State = (uint)frame;
        Vector3 step = Vector3.UnitY * 256;
        for (int i = 0; i < intensity; i++)
        {
            int bits = rainRandom.Range(255) | rainRandom.Range(255) << 8 | rainRandom.Range(255) << 16 | rainRandom.Range(255) << 24;
            Vector3 position = new(player.X + Signed((bits >> 3) & 8191), (bits & 255) - 4000, player.Z + Signed((bits >> 19) & 8191));
            Vector3 axis = shift - position;
            axis.Y = 0;
            if (axis.LengthSquared() == 0)
            {
                continue;
            }

            Vector3 side = Vector3.Normalize(axis) * 0.5f;
            Vector4 peak = Ff9Rain.Peak((int)Vector3.Distance(view.Eye, position + step));
            Vector3 start = position + Vector3.UnitY * 3474;
            CameraSpaceVertex a = Corner(start - side, Vector4.Zero);
            CameraSpaceVertex b = Corner(start + side, Vector4.Zero);
            CameraSpaceVertex c = Corner(start + step - side, peak);
            CameraSpaceVertex d = Corner(start + step + side, peak);
            CameraSpaceVertex e = Corner(start + 2 * step - side, Vector4.Zero);
            CameraSpaceVertex f = Corner(start + 2 * step + side, Vector4.Zero);
            DrawTriangle(target, view, a, b, d, material, float.MaxValue);
            DrawTriangle(target, view, a, d, c, material, float.MaxValue);
            DrawTriangle(target, view, c, d, f, material, float.MaxValue);
            DrawTriangle(target, view, c, f, e, material, float.MaxValue);
        }

        static float Shift(float coordinate, int center) => MathF.Round((coordinate - center) / WorldGrid.BlockSize) * WorldGrid.BlockSize;
        float Signed(int value) => (rainRandom.Range(2) == 0 ? -value : value) / 8f;
        CameraSpaceVertex Corner(Vector3 position, Vector4 color) => new(Vector3.Transform(position, view.Transform), Vector2.Zero, color);
    }
}
