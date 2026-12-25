using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string PandoraDirectory = "ff7/data/battle/blue/nanntoka/";
    private Ff7BattleEffectModel?[]? pandoraModels;
    private Vector3[]? pandoraPositions;
    private PixelImage? pandoraCapture;
    private Ff7BattlePandoraGrid? pandoraGrid;

    private void PreparePandoraCapture(Ff7BattlePrimaryState? primary)
    {
        if (pandoraCapture is null)
        {
            return;
        }
        if (primary is not null)
        {
            for (int i = 0; i < primary.Draws.Count; i++)
            {
                if (primary.Draws[i] is not Ff7BattlePrimaryPandoraShatterDraw draw)
                {
                    continue;
                }
                // A restored draw and callback have distinct arrays until the next pass.
                if (!ReferenceEquals(draw.Grid, pandoraGrid) && (pandoraGrid is null || draw.Grid.Focal != pandoraGrid.Focal || !draw.Grid.Spin.AsSpan().SequenceEqual(pandoraGrid.Spin.AsSpan()) || !draw.Grid.Tiles.AsSpan().SequenceEqual(pandoraGrid.Tiles.AsSpan())))
                {
                    break;
                }
                pandoraGrid = draw.Grid;
                return;
            }
        }
        pandoraCapture = null;
        pandoraGrid = null;
    }

    private void DrawPandoraModel(ITriangleRenderer renderer, Ff7BattlePrimaryPandoraModelDraw draw, CameraView view)
    {
        (string descriptor, int multiplier) = draw.Model switch
        {
            0 => ("hatena.rsd", 75),
            1 => ("inseki_1.rsd", 100),
            2 => ("inseki_2.rsd", 100),
            3 => ("inseki_3.rsd", 100),
            4 => ("light.rsd", 25),
            5 => ("ster.rsd", 1000),
            _ => throw new InvalidDataException("FFVII Pandora's Box has an unknown model.")
        };
        pandoraModels ??= new Ff7BattleEffectModel?[6];
        Ff7BattleEffectModel model = pandoraModels[draw.Model] ??= Ff7BattleEffectModel.Read(MagicArchive(), PandoraDirectory, descriptor, vertexScale: multiplier);
        int count = model.Mesh.Vertices.Count;
        if (pandoraPositions is null || pandoraPositions.Length < count)
        {
            pandoraPositions = new Vector3[count];
        }
        Matrix4x4 transform = draw.Basis.Matrix;
        transform.Translation = draw.Position.Position;
        for (int i = 0; i < count; i++)
        {
            Vector3 point = Vector3.Transform(model.Mesh.Vertices[i], transform);
            pandoraPositions[i] = point with { Y = -point.Y };
        }
        DrawModel(renderer, model.Mesh, model.Textures, Matrix4x4.Identity, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), cameraPositions: pandoraPositions.AsMemory(0, count), effectBlendMode: draw.Model == 4 ? 1 : null);
    }

    private static void DrawPandoraLines(ITriangleRenderer renderer, Ff7BattlePrimaryPandoraLinesDraw draw, CameraView view)
    {
        if (renderer is not ILineRenderer lines)
        {
            throw new NotSupportedException("FFVII Pandora's Box requires a line renderer.");
        }
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        foreach (Ff7BattlePandoraStar star in draw.Stars)
        {
            if (!star.Visible(draw.Focal))
            {
                continue;
            }
            Vector3 start = new(star.X, -star.Y, star.Z);
            int x = star.X + (-star.X * star.Length >> 12);
            int y = star.Y + ((-1100 - star.Y) * star.Length >> 12);
            int z = star.Z + ((20000 - star.Z) * star.Length >> 12);
            Vector3 end = new(x, -y, z);
            if (end.Z <= 0)
            {
                continue;
            }
            lines.DrawLine(Project(start, new(star.Red, star.Green, star.Blue)), Project(end, new(4, 3, 1)), material);
        }

        TriangleVertex Project(Vector3 point, Vector3 color)
        {
            CameraSpaceScreenVertex projected = CameraSpaceTriangleSubmission.Project(new(point, Vector2.Zero), view.Width, view.Height, view.Focal);
            return new(projected.Position, projected.ReciprocalZ, projected.ReciprocalZ, Vector2.Zero, new(color / 128, 1));
        }
    }

    private void DrawPandoraShatter(ITriangleRenderer renderer, Ff7BattlePrimaryPandoraShatterDraw draw, CameraView view)
    {
        Ff7BattlePandoraGrid grid = draw.Grid;
        if (grid.Spin.Length != 15 || grid.Tiles.Length != Ff7BattlePandoraGrid.Rows * Ff7BattlePandoraGrid.Columns || (uint)draw.Frame > 30)
        {
            throw new InvalidDataException("FFVII Pandora's Box has an invalid fragment grid.");
        }
        pandoraCapture ??= CaptureBattleSurface(renderer, view);
        pandoraGrid = grid;
        TriangleMaterial material = new(pandoraCapture, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true, Sampler: TriangleSampler.PointClamp);
        Span<Matrix4x4> rotations = stackalloc Matrix4x4[15];
        for (int index = 0; index < rotations.Length; index++)
        {
            rotations[index] = grid.Rotation(index, draw.Frame);
        }
        PixelBounds viewport = ViewportLayout.Fit(320, 240, view.Width, view.Height);
        float focal = view.NativeFocal * viewport.Width / 320f;
        for (int i = 0; i < grid.Tiles.Length; i++)
        {
            Matrix4x4 transform = rotations[grid.Tiles[i].Rotation];
            transform.Translation = grid.Center(i, draw.Frame);
            int x = i % Ff7BattlePandoraGrid.Columns * 8;
            int y = i / Ff7BattlePandoraGrid.Columns * 8;
            CameraSpaceVertex a = Corner(-16, -16, x, y);
            CameraSpaceVertex b = Corner(16, -16, x + 8, y);
            CameraSpaceVertex c = Corner(-16, 16, x, y + 8);
            CameraSpaceVertex d = Corner(16, 16, x + 8, y + 8);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, focal, material);

            CameraSpaceVertex Corner(int dx, int dy, int u, int v)
            {
                Vector3 position = Vector3.Transform(new Vector3(dx, dy, 0), transform);
                return new(position with { Y = -position.Y }, new(u / 320f, v / 168f));
            }
        }
    }
}
