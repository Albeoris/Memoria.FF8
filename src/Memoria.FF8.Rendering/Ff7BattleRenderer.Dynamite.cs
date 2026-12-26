using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string DynamiteDirectory = "ff7/data/battle/limit3/dynamite/";
    private Ff7BattleEffectModel? dynamiteStick;
    private Ff7BattleEffectModel? dynamiteBlast;
    private Ff7BattleBillboardRenderer? dynamitePiece;
    private Ff7BattleBillboardRenderer? dynamiteFadingPiece;

    private void DrawDynamite(ITriangleRenderer renderer, Ff7BattlePrimaryDynamiteModelDraw draw, CameraView view)
    {
        var model = draw.Resource switch
        {
            0 => dynamiteStick ??= Ff7BattleEffectModel.Read(MagicArchive(), DynamiteDirectory, "kayaku.rsd", vertexScale: 25),
            1 => dynamiteBlast ??= Ff7BattleEffectModel.Read(MagicArchive(), DynamiteDirectory, "dynamite.rsd", vertexScale: 25),
            _ => throw new InvalidDataException("Unknown FFVII Dynamite mesh.")
        };
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Resource == 0 ? 4 : 1);
    }

    private void DrawDynamite(ITriangleRenderer renderer, Ff7BattlePrimaryDynamiteFragmentDraw draw, CameraView view)
    {
        if (dynamitePiece is null || dynamiteFadingPiece is null)
        {
            var frames = BattleBillboard.Read(Read(MagicArchive(), "b_piece.s"));
            if (frames.Count != 3)
            {
                throw new InvalidDataException("FFVII Dynamite requires three debris images.");
            }
            PcTexture[] pages = [ReadMagicTexture(MagicArchive(), "b_piece.tex")];
            dynamitePiece = new(frames, pages, _ => 0, TriangleBlend.Replace);
            dynamiteFadingPiece = new(frames, pages, _ => 0, TriangleBlend.AlphaAdd);
        }
        bool opaque = draw.Weight == 255;
        DrawBlastSprite(renderer, view, opaque ? dynamitePiece : dynamiteFadingPiece, draw.Position, draw.Frame, 2048, draw.Weight, draw.Roll, opaque ? 1 : 128f / 255);
    }

    private static void DrawDynamite(ITriangleRenderer renderer, Ff7BattlePrimaryDynamiteFuseDraw draw, CameraView view)
    {
        if (renderer is not ILineRenderer lines)
        {
            throw new NotSupportedException("FFVII Dynamite sparks require a line-capable raster backend.");
        }
        Vector3 start = view.Transform(draw.Origin.Position);
        Vector4 dark = new(0, 0, 0, 1);
        Vector4 glow = new(128f / 255, 64f / 255, 0, 1);
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        float pixel = view.Focal / view.NativeFocal;
        for (int i = 0; i < draw.Points.Length; i++)
        {
            Ff7BattleParticlePoint p = draw.Points[i];
            Vector3 end = view.Transform(new(p.X, p.Y, p.Z));
            if (end.Z <= 0)
            {
                continue;
            }
            TriangleVertex a = ProjectLineVertex(view, end, glow);
            if ((i & 1) == 0)
            {
                if (start.Z > 0)
                {
                    lines.DrawLine(ProjectLineVertex(view, start, dark), a, material);
                }
                continue;
            }
            TriangleVertex b = a with { Position = a.Position + new Vector2(pixel, 0) };
            TriangleVertex c = a with { Position = a.Position + new Vector2(0, pixel) };
            TriangleVertex d = a with { Position = a.Position + new Vector2(pixel, pixel) };
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
        }
    }
}
