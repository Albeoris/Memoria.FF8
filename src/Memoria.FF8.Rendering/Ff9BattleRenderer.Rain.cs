using System.Numerics;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9BattleRenderer
{
    private readonly GameplayRandom rainRandom = new();
    private readonly Ff9Rain rainShader = new(resources);

    private void DrawRain(ITriangleRenderer renderer, View view, Ff9Battle battle, int sceneFrame)
    {
        int count = battle.RainStrength;
        if (count == 0)
        {
            return;
        }

        // Repeated draws of a paused frame must use the same drops without advancing combat RNG.
        rainRandom.State = ((ulong)battle.Resources.Id << 32) | (uint)sceneFrame;
        TriangleMaterial material = rainShader.Material;
        Vector4 topColor = Ff9Rain.Color(25, 25, 50);
        Vector4 bottomColor = Ff9Rain.Color(80, 80, 130);
        for (int i = 0; i < count; i++)
        {
            int x = Horizontal();
            int y = 220 - (Sample() & 255) * 50 / 32;
            int z = Horizontal();
            int length = 85 + (Sample() & 31);
            if (x == 0 && z == 0)
            {
                continue;
            }

            Vector3 top = new Vector3(x, y, z) * 10;
            Vector3 bottom = top - Vector3.UnitY * (length * 10);
            Vector3 halfWidth = Vector3.Normalize(new Vector3(-x, 0, -z)) * 5;
            CameraSpaceVertex a = Vertex(bottom - halfWidth, bottomColor);
            CameraSpaceVertex b = Vertex(bottom + halfWidth, bottomColor);
            CameraSpaceVertex c = Vertex(top + halfWidth, topColor);
            CameraSpaceVertex d = Vertex(top - halfWidth, topColor);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material, cull: false);
            CameraSpaceTriangleSubmission.Draw(renderer, a, c, d, view.Width, view.Height, view.Focal, material, cull: false);
        }

        int Sample() => rainRandom.Range(8190) - 4095;
        int Horizontal() => ((Sample() & 511) - 256) * 41 / 32;
        CameraSpaceVertex Vertex(Vector3 position, Vector4 color) => new(Vector3.Transform(position, view.Camera), Vector2.Zero, color);
    }
}
