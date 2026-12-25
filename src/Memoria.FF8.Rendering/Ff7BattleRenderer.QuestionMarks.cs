using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string QuestionMarksDirectory = "ff7/data/battle/blue/hatena/";
    private Ff7BattleBillboardRenderer? questionMarksSparks;
    private Ff7BattleExplosionMesh? questionMarksModel;
    private PixelImage? questionMarksTexture;

    private void DrawQuestionMarks(ITriangleRenderer renderer, Ff7BattlePrimaryQuestionMarksSparkDraw draw, CameraView view)
    {
        questionMarksSparks ??= LoadBillboard(QuestionMarksDirectory + "hatena1.s", [QuestionMarksDirectory + "hatena_1.tex"], 12, _ => 0, TriangleBlend.AlphaAdd);
        questionMarksSparks.Draw(renderer, draw.Frame, SpriteAnchor(draw.X, 0, draw.Z, 0, view), view.Width, view.Height, view.Focal, 7021 / 4096f, opacity: 128f / 255);
    }

    private void DrawQuestionMarks(ITriangleRenderer renderer, Ff7BattlePrimaryQuestionMarksModelDraw draw, CameraView view)
    {
        Ff7BattleExplosionMesh mesh = questionMarksModel ??= Ff7PcExecutableData.LoadBattleQuestionMarks(EffectInstallation());
        if (questionMarksTexture is null)
        {
            PcTexture page = ReadMagicTexture(MagicArchive(), QuestionMarksDirectory + "hatena_2.tex");
            int palette = (mesh.Clut >> 6) - BinaryPrimitives.ReadInt32LittleEndian(page.Header.Span[0xE0..]);
            questionMarksTexture = Ff7TextureDecoder.Decode(page, paletteOverride: palette);
        }
        Vector2 size = new(questionMarksTexture.Width, questionMarksTexture.Height);
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        TriangleMaterial textured = new(questionMarksTexture, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        TriangleMaterial solid = new(null, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual);
        foreach (Ff7BattleExplosionFace face in mesh.Faces)
        {
            TriangleMaterial material = face.Textured ? textured : solid;
            CameraSpaceVertex a = Vertex(face.A);
            CameraSpaceVertex b = Vertex(face.B);
            CameraSpaceVertex c = Vertex(face.C);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            if (face.Quad)
            {
                CameraSpaceTriangleSubmission.Draw(renderer, b, Vertex(face.D), c, view.Width, view.Height, view.Focal, material);
            }

            CameraSpaceVertex Vertex(Ff7BattleExplosionCorner corner)
            {
                Vector3 position = Vector3.Transform(mesh.Vertices[corner.Index], transform);
                Vector2 uv = new Vector2(corner.U + 0.5f, corner.V + 0.5f) / size;
                Vector3 color = face.Textured ? Vector3.One : new Vector3(corner.Red, corner.Green, corner.Blue) / 255;
                return new(view.Transform(position), uv, new(color, 1));
            }
        }
    }
}
