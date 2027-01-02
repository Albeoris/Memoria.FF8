using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private PixelImage? tifaArenaPage;
    private Ff7BattleTifaArena? tifaArena;
    private Vector2[]? tifaChargeCircle;

    private void PrepareTifaCapture(ITriangleRenderer renderer, Ff7BattlePrimaryState? primary)
    {
        Ff7BattleTifaArena? arena = null;
        if (primary != null)
        {
            for (int i = 0; i < primary.Draws.Count; i++)
            {
                if (primary.Draws[i] is Ff7BattlePrimaryTifaChargeDraw { Arena: { } impact })
                {
                    arena = impact;
                    break;
                }
                if (primary.Draws[i] is Ff7BattlePrimaryTifaModelDraw { Arena: { } selection })
                {
                    arena = selection;
                    break;
                }
            }
        }
        if (tifaArena == arena)
        {
            return;
        }
        if (arena == null)
        {
            tifaArenaPage = null;
            tifaArena = null;
            return;
        }
        float scale = (4096 / arena.Divisor) / 4096f;
        float direction = arena.Reverse ? -scale : scale;
        Vector3 position = new((arena.X / arena.Divisor) / scale, -512 * 4096, (arena.Z / arena.Divisor) / scale);
        tifaArenaPage = CaptureArenaPage(renderer, position, new(direction, 0, 0), new(0, 0, direction), 128, 1f / 4096);
        tifaArena = arena;
    }

    private void DrawTifa(ITriangleRenderer renderer, Ff7BattlePrimaryTifaChargeDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Fade >= 4096)
        {
            return;
        }
        tifaChargeCircle ??= TifaCircle(32, 1024);
        Vector3 origin = OffsetTowardCamera(view.Transform(draw.Position.Position), draw.Scale >> 4);
        Vector4 center = TifaColor(0x108888, draw.Fade);
        Vector4 edge = TifaColor(0x1028, draw.Fade);
        SubmitTifaCircle(renderer, view, tifaChargeCircle, origin, center, edge, draw.Scale);
    }

    private static void SubmitTifaCircle(ITriangleRenderer renderer, CameraView view, Vector2[] points, Vector3 position, Vector4 center, Vector4 edge, int size)
    {
        if (position.Z <= 0)
        {
            return;
        }
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        CameraSpaceVertex anchor = new(position, Vector2.Zero, center);
        float scale = size / 4096f;
        CameraSpaceVertex previous = new(position + new Vector3(points[0] * scale, 0), Vector2.Zero, edge);
        for (int i = 1; i <= points.Length; i++)
        {
            CameraSpaceVertex next = new(position + new Vector3(points[i % points.Length] * scale, 0), Vector2.Zero, edge);
            CameraSpaceTriangleSubmission.Draw(renderer, anchor, next, previous, view.Width, view.Height, view.Focal, material);
            previous = next;
        }
    }

    private static void DrawTifa(ITriangleRenderer renderer, Ff7BattlePrimaryTifaStreakDraw draw, CameraView view)
    {
        if (renderer is not ILineRenderer lines)
        {
            throw new NotSupportedException("Final Heaven requires a line-capable raster backend.");
        }
        Vector3 start = view.Transform(new(draw.Start.X, draw.Start.Y, draw.Start.Z));
        Vector3 end = view.Transform(new(draw.End.X, draw.End.Y, draw.End.Z));
        if (start.Z > 0 && end.Z > 0)
        {
            Vector4 color = TifaColor(0x200020 | (draw.Green << 8));
            TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
            lines.DrawLine(ProjectLineVertex(view, start, color), ProjectLineVertex(view, end, color), material);
        }
    }

    private void DrawTifaRock(ITriangleRenderer renderer, Ff7BattlePrimaryTifaModelDraw draw, CameraView view)
    {
        tifaModels ??= new Ff7BattleEffectModel?[16];
        string name = draw.Resource switch
        {
            13 => "rock_1.rsd",
            14 => "rock_2.rsd",
            15 => "rock_3.rsd",
            _ => throw new InvalidDataException("Unknown Final Heaven rock.")
        };
        var model = tifaModels[draw.Resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), TifaDirectory, name, vertexScale: draw.Resource == 14 ? 25 : 50);
        Matrix4x4 basis = draw.Basis!.Matrix;
        basis.Translation = draw.Position.Position;
        PixelImage? image = draw.Shadow ? null : tifaArenaPage ?? throw new InvalidOperationException("Final Heaven lost its arena capture.");
        DrawModel(renderer, model.Mesh, model.Textures, basis, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 4, effectTexture: image);
    }
}
