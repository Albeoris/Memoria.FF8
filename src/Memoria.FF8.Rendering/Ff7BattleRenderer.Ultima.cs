using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string UltimaDirectory = "ff7/data/battle/magic/altema/";
    private ImmutableArray<Vector3> ultimaSteps;
    private Ff7BattleEffectModel? ultimaLight;
    private Ff7BattleEffectModel? ultimaCylinder;
    private Vector3[]? ultimaLightVertices;
    private Vector3[]? ultimaCylinderVertices;

    private void DrawUltima(ITriangleRenderer renderer, Ff7BattlePrimaryUltimaDraw draw, CameraView view)
    {
        switch (draw.Part)
        {
            case Ff7BattleUltimaPart.Spark:
                if (ultimaSteps.IsDefault)
                {
                    ultimaSteps = Ff7PcExecutableData.LoadBattleUltimaSteps(EffectInstallation());
                }
                Vector3 step = draw.Index < 0 ? new(draw.X, draw.Y, draw.Z) : ultimaSteps[draw.Index];
                Vector3 point = new Vector3(0, -30, 4096) + draw.Frame * step;
                float scale = draw.Scale / 4096f;
                Vector3 anchor = new(point.X, -point.Y + 128 * scale, point.Z);
                SharedParticleStrip(0x7847, 32).Draw(renderer, draw.SparkFrame(), anchor, view.Width, view.Height, view.Focal, scale);
                break;
            case Ff7BattleUltimaPart.Light:
                if (draw.Scale > 0)
                {
                    ultimaLight ??= Ff7BattleEffectModel.Read(MagicArchive(), UltimaDirectory, "light_1.rsd", vertexScale: 50);
                    DrawBillboardLight(renderer, view, ultimaLight, ref ultimaLightVertices, new(draw.X, -draw.Y, draw.Z), draw.Scale / 4096f, draw.Weight);
                }
                break;
            case Ff7BattleUltimaPart.Cylinder:
                ultimaCylinder ??= Ff7BattleEffectModel.Read(MagicArchive(), UltimaDirectory, "cyltest.rsd", vertexScale: 75);
                ultimaCylinderVertices ??= new Vector3[ultimaCylinder.Mesh.Vertices.Count];
                Matrix4x4 basis = (draw.Basis ?? throw new InvalidDataException("FFVII Ultima lost its cylinder orientation.")).Matrix;
                for (int i = 0; i < ultimaCylinderVertices.Length; i++)
                {
                    Vector3 local = Vector3.TransformNormal(ultimaCylinder.Mesh.Vertices[i], basis);
                    ultimaCylinderVertices[i] = new(draw.X + local.X, -draw.Y - local.Y, draw.Z + local.Z);
                }
                DrawModel(renderer, ultimaCylinder.Mesh, ultimaCylinder.Textures, Matrix4x4.Identity, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), cameraPositions: ultimaCylinderVertices, effectBlendMode: 1);
                break;
            case Ff7BattleUltimaPart.Flash:
            case Ff7BattleUltimaPart.Curtain:
                DrawUltimaScreen(renderer, draw, view);
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Ultima presentation.");
        }
    }

    private static void DrawUltimaScreen(ITriangleRenderer renderer, Ff7BattlePrimaryUltimaDraw draw, CameraView view)
    {
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.Always, false);
        float right = 319 * view.Width / 320f;
        float scale = view.Height / 240f;
        if (draw.Part == Ff7BattleUltimaPart.Flash)
        {
            Band(0, 180, draw.Weight, draw.Weight);
            return;
        }

        int shade = 0;
        for (int band = draw.Frame; band < 30; band++)
        {
            int edge = Math.Min(255, shade + draw.Weight);
            Band(90 - 3 * (band + 1), 90 - 3 * band, edge, shade);
            Band(90 + 3 * band, 90 + 3 * (band + 1), shade, edge);
            shade = edge;
        }

        void Band(int top, int bottom, int first, int last)
        {
            TriangleVertex a = new(new(0, top * scale), 1, 1, default, new(new Vector3(first / 255f), 1));
            TriangleVertex b = a with { Position = new(right, top * scale) };
            TriangleVertex c = new(new(0, bottom * scale), 1, 1, default, new(new Vector3(last / 255f), 1));
            TriangleVertex d = c with { Position = new(right, bottom * scale) };
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
        }
    }
}
