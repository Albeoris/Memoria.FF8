using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private PixelImage? deathForceScreen;
    private Ff7BattleEffectModel? deathForceLight;

    private void DrawDeathForce(ITriangleRenderer renderer, Ff7BattlePrimaryDeathForceDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        switch (draw.Part)
        {
            case Ff7BattleDeathForcePart.Screen:
                deathForceScreen ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), "dethfo_1.tex"));
                DrawDeathForceScreen(renderer, draw, view, deathForceScreen);
                break;
            case Ff7BattleDeathForcePart.Light:
                deathForceLight ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/blue/dethfo", "light1.rsd", vertexScale: 50);
                Ff7BattleSearchScopeBasis basis = draw.Basis ?? throw new InvalidDataException("Missing FFVII Death Force light rotation.");
                Matrix4x4 transform = basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
                DrawModel(renderer, deathForceLight.Mesh, deathForceLight.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
                break;
            case Ff7BattleDeathForcePart.Spark:
                Vector3 anchor = SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, draw.Scale >> 4, view);
                SharedParticleStrip(0x7847, 32).Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f);
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Death Force draw.");
        }
    }

    private static void DrawDeathForceScreen(ITriangleRenderer renderer, Ff7BattlePrimaryDeathForceDraw draw, CameraView view, PixelImage texture)
    {
        float unit = view.Height / 240f;
        float left = (view.Width - 320 * unit) / 2;
        Vector4 color = new(new Vector3(draw.Weight / 255f), 1);
        TriangleMaterial material = new(texture, TriangleBlend.Add, TriangleDepthComparison.Always, false, Sampler: TriangleSampler.PointClamp);
        // Each two-pixel strip starts one row after its predecessor. Overlap is additive.
        for (int row = 0; row < 166; row++)
        {
            int phase = ((draw.Frame << 7) + (row << 5)) & 4095;
            int sine = (int)Math.Round(Math.Sin(phase * (Math.PI / 2048)) * 4096);
            int x = 77 + (draw.Scale * sine >> 12);
            TriangleVertex Vertex(int dx, int dy)
            {
                return new(new(left + (x + dx) * unit, (row + dy) * unit), 0.5f, 1, new(dx / (float)texture.Width, (row + dy) / (float)texture.Height), color);
            }
            TriangleVertex a = Vertex(0, 0);
            TriangleVertex b = Vertex(166, 0);
            TriangleVertex c = Vertex(0, 2);
            TriangleVertex d = Vertex(166, 2);
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
        }
    }
}
