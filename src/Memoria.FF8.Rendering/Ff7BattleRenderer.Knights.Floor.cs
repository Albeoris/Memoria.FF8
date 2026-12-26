using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private PixelImage? knightsFloor;
    private Ff7BattleSummonSpace knightsFloorSpace;
    private Ff7BattleEffectModel? knightsReversedTube;
    private static readonly (int Sine, int Cosine)[] KnightsDirections = Enumerable.Range(0, 32).Select(angle => ((int)(Math.Sin(angle * Math.PI / 16) * 4096), (int)(Math.Cos(angle * Math.PI / 16) * 4096))).ToArray();

    private Ff7BattlePrimaryKnightsFloorDraw? PrepareKnightsFloor(ITriangleRenderer renderer, Ff7BattlePrimaryState? primary)
    {
        if (primary is not null)
        {
            for (int i = 0; i < primary.Draws.Count; i++)
            {
                if (primary.Draws[i] is not Ff7BattlePrimaryKnightsFloorDraw draw)
                {
                    continue;
                }
                if (knightsFloor is null || knightsFloorSpace != draw.Space)
                {
                    float scale = 0.25f * draw.Space.Sign;
                    Vector3 origin = draw.Space.World(new Vector3(0, -24576, 0));
                    knightsFloor = CaptureArenaPage(renderer, origin, new(scale, 0, 0), new(0, 0, scale), height: 196, width: 196);
                    knightsFloorSpace = draw.Space;
                }
                return draw;
            }
        }
        knightsFloor = null;
        return null;
    }

    private void DrawKnightsFloor(ITriangleRenderer renderer, Ff7BattlePrimaryKnightsFloorDraw draw, CameraView view)
    {
        PixelImage texture = knightsFloor ?? throw new InvalidOperationException("FFVII Knights requires a terrain capture.");
        TriangleMaterial material = new(texture, TriangleBlend.Replace, TriangleDepthComparison.Always, true, Sampler: TriangleSampler.PointClamp);
        if (draw.Age is >= 1 and < 40)
        {
            Span<CameraSpaceVertex> vertices = stackalloc CameraSpaceVertex[64];
            for (int ring = 0; ring <= 16; ring++)
            {
                int current = (ring & 1) * 32;
                int previous = 32 - current;
                int radius = Math.Min(95, ring * 6);
                var (height, intensity) = Ff7BattlePrimaryEffects.KnightsFloorRing(draw.Age, ring);
                Vector4 tint = new(new Vector3(intensity / 128f), 1);
                for (int sector = 0; sector < 32; sector++)
                {
                    var (sine, cosine) = KnightsDirections[sector];
                    int x = radius * 48 * sine >> 12;
                    int z = -radius * 48 * cosine >> 12;
                    int u = 96 + (radius * sine >> 12);
                    int v = 96 + (radius * cosine >> 12);
                    Vector3 point = draw.Space.World(new Vector3(x, height, z));
                    vertices[current + sector] = new(view.Transform(point), new(u / 196f, v / 196f), tint);
                }
                if (ring == 0)
                {
                    continue;
                }
                for (int sector = 0; sector < 32; sector++)
                {
                    int next = (sector + 1) & 31;
                    var a = vertices[previous + sector];
                    var b = vertices[previous + next];
                    var c = vertices[current + sector];
                    var d = vertices[current + next];
                    CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
                    CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
                }
            }
        }
        material = material with { DepthComparison = TriangleDepthComparison.GreaterEqual };
        foreach (var piece in draw.Dust)
        {
            var position = draw.Space.World(piece.Position);
            var anchor = view.Transform(new(position.X, position.Y, position.Z));
            if (anchor.Z <= 0)
            {
                continue;
            }
            int shade = 128 - (Math.Max(0, piece.Age - 5) * 4096 / 5 + 31 >> 5);
            Vector4 tint = new(new Vector3(shade / 128f), 1);
            float scale = anchor.Z / view.NativeFocal;
            CameraSpaceVertex Corner(int x, int y)
            {
                return new(anchor + new Vector3(x * scale, -y * scale, 0), new((94 + x) / 196f, (94 + y) / 196f), tint);
            }
            var a = Corner(0, 0);
            var b = Corner(piece.Size, 0);
            var c = Corner(0, piece.Size);
            var d = Corner(piece.Size, piece.Size);
            CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
            CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
        }
    }

    private void DrawKnightsGate(ITriangleRenderer renderer, Ff7BattlePrimaryKnightsGateDraw draw, CameraView view)
    {
        int age = draw.Age;
        int yScale = age < 30 ? age * 4096 / 30 * 2 : 4096;
        int angle = age * 32 + draw.Space.Yaw;
        Matrix4x4 matrix = Ff7BattlePrimaryKnightsSkyDraw.Spin(0, angle, 0, 12114, yScale, 12114);
        byte weight = Ff7BattleStageFade.Alpha((short)(Math.Max(0, age - 48) * 4096 / 10));
        int scroll = age < 30 ? 0 : 16000 - age * 500 % 16000;
        bool reversed = scroll >= 8000;
        int y = reversed ? scroll - 8000 : scroll;
        int count = age < 30 ? 1 : 3;
        for (int i = 0; i < count; i++)
        {
            var model = reversed ? knightsReversedTube ??= ReverseKnightsV(KnightsModel(15)) : KnightsModel(15);
            matrix.Translation = new(0, y - i * 8000, draw.Space.TargetZ);
            DrawModel(renderer, model.Mesh, model.Textures, matrix, view, BeginEffectMaterial(cull: false), colorBlend: new(0, 0, 0, weight), effectBlendMode: 1);
            reversed = !reversed;
        }
    }
}
