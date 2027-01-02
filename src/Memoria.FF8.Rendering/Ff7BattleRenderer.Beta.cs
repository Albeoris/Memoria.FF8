using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string BetaDirectory = "ff7/data/battle/blue/beata/";
    private Ff7BattleEffectModel? betaLower;
    private Ff7BattleEffectModel? betaUpper;

    private void DrawBeta(ITriangleRenderer renderer, Ff7BattlePrimaryBetaDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        if (draw.Part == Ff7BattleBetaPart.Flash)
        {
            DrawScreenPulse(renderer, draw.Weight, draw.Weight, draw.Weight, view);
            return;
        }
        if (draw.Part == Ff7BattleBetaPart.Sparks)
        {
            DrawBetaSparks(renderer, draw, view);
            return;
        }

        Ff7BattleEffectModel model = draw.Part == Ff7BattleBetaPart.Lower
            ? betaLower ??= Ff7BattleEffectModel.Read(MagicArchive(), BetaDirectory, "beata_1.rsd", vertexScale: 50)
            : betaUpper ??= Ff7BattleEffectModel.Read(MagicArchive(), BetaDirectory, "beata_2.rsd", vertexScale: 200);
        Matrix4x4 transform = (draw.Basis ?? throw new InvalidDataException("FFVII Beta lost its orientation.")).Matrix;
        transform.Translation = draw.Center.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private static void DrawBetaSparks(ITriangleRenderer renderer, Ff7BattlePrimaryBetaDraw draw, CameraView view)
    {
        Vector4 head = new(66 / 255f, 50 / 255f, 34 / 255f, 1);
        Vector4 upper = new(48 / 255f, 20 / 255f, 16 / 255f, 1);
        Vector4 lower = new(50 / 255f, 22 / 255f, 18 / 255f, 1);
        Vector4 tail = new(4 / 255f, 4 / 255f, 4 / 255f, 1);
        TriangleMaterial material = new(null, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false);
        float pixel = view.Focal / view.NativeFocal;
        foreach (Ff7BattleBetaSpark spark in draw.Sparks)
        {
            if (!spark.Drawn)
            {
                continue;
            }
            Vector3 current = view.Transform(new(spark.X, spark.Y, spark.Z));
            Vector3 previous = view.Transform(new(spark.PreviousX, spark.PreviousY, spark.PreviousZ));
            if (current.Z < 1 || previous.Z < 1)
            {
                continue;
            }
            Vector2 point = CameraSpaceTriangleSubmission.Project(new(current, default), view.Width, view.Height, view.Focal).Position;
            Vector2 end = CameraSpaceTriangleSubmission.Project(new(previous, default), view.Width, view.Height, view.Focal).Position;
            TriangleVertex a = new(point, 1 / current.Z, 1, default, head);
            TriangleVertex b = a with { Position = point + new Vector2(pixel, pixel) };
            TriangleVertex c = a with { Position = point + new Vector2(-pixel, pixel) };
            TriangleVertex d = a with { Position = point + new Vector2(0, pixel * 2) };
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
            renderer.Draw(a with { Color = upper }, d with { Color = lower }, new(end, 1 / previous.Z, 1, default, tail), material);
        }
    }
}
