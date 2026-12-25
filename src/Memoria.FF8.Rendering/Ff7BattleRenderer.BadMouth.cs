using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string BadMouthDirectory = "ff7/data/battle/special/nonosi/";
    private readonly Ff7BattleEffectModel?[] badMouthModels = new Ff7BattleEffectModel?[6];
    private Ff7BattleBillboardRenderer? badMouthSpark;
    private Ff7BattleBillboardRenderer? badMouthSmoke;
    private Ff7BattleExplosionMesh? badMouthFragments;

    private void DrawBadMouth(ITriangleRenderer renderer, Ff7BattlePrimaryBadMouthDraw draw, CameraView view)
    {
        if (draw.Resource == 8)
        {
            DrawBadMouthFragments(renderer, draw, view);
            return;
        }

        bool ring = draw.Resource == 5;
        if (ring && draw.Age == 0)
        {
            return;
        }
        Ff7BattleEffectModel model = badMouthModels[draw.Resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), BadMouthDirectory, ring ? "wa.rsd" : $"mozi{draw.Resource + 1}.rsd", vertexScale: ring ? 60 : 25);
        Matrix4x4 basis = draw.Basis.Matrix;
        basis.Translation = draw.Position.Position;
        ModelColorBlend? blend = ring ? new(0, 0, 0, (byte)Math.Min(255, 256 - draw.Age * 12)) : null;
        DrawModel(renderer, model.Mesh, model.Textures, basis, view, BeginEffectMaterial(), colorBlend: blend, effectBlendMode: ring ? 1 : 4);
    }

    private void DrawBadMouthFragments(ITriangleRenderer renderer, Ff7BattlePrimaryBadMouthDraw draw, CameraView view)
    {
        Ff7BattleExplosionMesh mesh = badMouthFragments ??= Ff7PcExecutableData.LoadBattleBadMouth(EffectInstallation());
        float brightness = 1 - draw.Age * (200 / 4096f);
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        Matrix4x4 transform = Matrix4x4.CreateScale(3) * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawEffectFragments(renderer, view, mesh, draw.Parts, transform, draw.Basis.Matrix, brightness, material);
    }

    private static void DrawEffectFragments(ITriangleRenderer renderer, CameraView view, Ff7BattleExplosionMesh mesh, ImmutableArray<Ff7BattleFragmentMotion> fragments, Matrix4x4 transform, Matrix4x4 rotation, float brightness, TriangleMaterial material, Vector2 textureSize = default)
    {
        for (int i = 0; i < mesh.Faces.Length; i++)
        {
            Ff7BattleExplosionFace face = mesh.Faces[i];
            Vector3 center = Vector3.Zero;
            Vector3 origin = Vector3.Zero;
            if (!fragments.IsDefault)
            {
                Vector3 average = (mesh.Vertices[face.A.Index] + mesh.Vertices[face.B.Index] + mesh.Vertices[face.C.Index]) / 3;
                center = new((int)average.X, (int)average.Y, (int)average.Z);
                Ff7BattleParticlePoint shift = fragments[i].Offset;
                origin = center + new Vector3(shift.X, shift.Y, shift.Z);
            }
            CameraSpaceTriangleSubmission.Draw(renderer, Vertex(face.A), Vertex(face.B), Vertex(face.C), view.Width, view.Height, view.Focal, material);

            CameraSpaceVertex Vertex(Ff7BattleExplosionCorner corner)
            {
                Vector3 point = origin + Vector3.TransformNormal(mesh.Vertices[corner.Index] - center, rotation);
                Vector3 position = view.Transform(Vector3.Transform(point, transform));
                if (face.Textured)
                {
                    Vector2 uv = new Vector2(corner.U + 0.5f, corner.V + 0.5f) / textureSize;
                    return new(position, uv, new(new Vector3(brightness), 1));
                }
                Vector3 color = new(MathF.Round(corner.Red * brightness), MathF.Round(corner.Green * brightness), MathF.Round(corner.Blue * brightness));
                return new(position, Vector2.Zero, new(color / 255, 1));
            }
        }
    }

    private void DrawBadMouthBurst(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        if (draw.Resource == 6)
        {
            badMouthSmoke ??= LoadBillboard(BadMouthDirectory + "hassya1.s", ["hassya1.tex"], 8, _ => 0, TriangleBlend.AlphaAdd);
            DrawBlastSprite(renderer, view, badMouthSmoke, draw.Position, draw.Frame, 6144, 255, 0, 128f / 255);
            return;
        }
        badMouthSpark ??= LoadSharedHitmarkBillboard(BadMouthDirectory + "jo_c04.s", 6);
        DrawBlastSprite(renderer, view, badMouthSpark, draw.Position, draw.Frame, 4096, 255, 0, 1);
    }
}
