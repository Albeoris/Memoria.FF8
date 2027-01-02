using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleShieldResources? shieldResources;
    private PixelImage? shieldTexture;
    private Ff7BattleEffectModel? shieldShell;
    private Ff7BattleEffectModel? shieldSpin;

    private void DrawShield(ITriangleRenderer renderer, Ff7BattlePrimaryShieldDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        if (draw.Part == Ff7BattleShieldPart.Fragments)
        {
            shieldResources ??= Ff7PcExecutableData.LoadBattleShield(EffectInstallation());
            if (shieldTexture is null)
            {
                PcTexture texture = ReadMagicTexture(MagicArchive(), "seald.tex");
                int palette = (shieldResources.Mesh.Clut >> 6) - BinaryPrimitives.ReadInt32LittleEndian(texture.Header.Span[0xE0..]);
                shieldTexture = Ff7TextureDecoder.Decode(texture, paletteOverride: palette);
            }
            DrawShieldFragments(renderer, draw, view, transform, shieldResources, shieldTexture);
            return;
        }

        const string directory = "ff7/data/battle/magic/seald";
        Ff7BattleEffectModel model = draw.Part switch
        {
            Ff7BattleShieldPart.Shell => shieldShell ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, "seald.rsd", vertexScale: 25),
            Ff7BattleShieldPart.Spin => shieldSpin ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, "seald2.rsd", vertexScale: 25),
            _ => throw new InvalidDataException("Unknown FFVII Shield mesh.")
        };
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private static void DrawShieldFragments(ITriangleRenderer renderer, Ff7BattlePrimaryShieldDraw draw, CameraView view, Matrix4x4 transform, Ff7BattleShieldResources resources, PixelImage texture)
    {
        if (draw.Distances.Length != resources.Mesh.Faces.Length)
        {
            throw new InvalidDataException("FFVII Shield requires a starting distance for each face.");
        }
        Vector2 size = new(texture.Width, texture.Height);
        Vector4 color = new(new Vector3(draw.Weight / 255f), 1);
        TriangleMaterial material = new(texture, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        for (int i = 0; i < resources.Mesh.Faces.Length; i++)
        {
            Ff7BattleExplosionFace face = resources.Mesh.Faces[i];
            Vector3 offset = resources.Normals[i].Offset(draw.Distances[i], draw.Frame);
            CameraSpaceVertex Vertex(Ff7BattleExplosionCorner corner)
            {
                Vector3 world = Vector3.Transform(resources.Mesh.Vertices[corner.Index] + offset, transform);
                return new(view.Transform(world), (new Vector2(corner.U, corner.V) + new Vector2(0.5f)) / size, color);
            }
            CameraSpaceTriangleSubmission.Draw(renderer, Vertex(face.A), Vertex(face.B), Vertex(face.C), view.Width, view.Height, view.Focal, material);
        }
    }
}
