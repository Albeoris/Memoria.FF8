using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string WavePath = "ff7/data/battle/special/hado/";
    private const string WaterWavePath = "ff7/data/battle/special/energy/";
    private WaveAssets? waveAssets;
    private WaveAssets? waterWaveAssets;

    private sealed class WaveAssets(string path)
    {
        public readonly string Path = path;
        public readonly PcPolygonModel?[] Models = new PcPolygonModel?[8];
        public readonly Ff7BattleBillboardRenderer?[] Sprites = new Ff7BattleBillboardRenderer?[3];
        public Ff7BattleBillboardRenderer? Spark;
        public PcTexture[]? Orb;
        public PcTexture[]? Center;
    }

    private WaveAssets GetWaveAssets(bool water)
    {
        return water ? waterWaveAssets ??= new(WaterWavePath) : waveAssets ??= new(WavePath);
    }

    private void DrawWaveMesh(ITriangleRenderer renderer, Ff7BattlePrimaryWaveMeshDraw draw, CameraView view)
    {
        string name = draw.Model switch
        {
            1 => "hado.p",
            2 => "hado1.p",
            3 => "tama1.p",
            4 => "tama2.p",
            5 => "moto.p",
            6 => "wa.p",
            7 => "sindom1.p",
            8 => "hikari.p",
            _ => throw new InvalidDataException("FFVII Wave has an unsupported model descriptor.")
        };
        WaveAssets assets = GetWaveAssets(draw.Water);
        int multiplier = draw.Water && draw.Model is 5 or 7 ? 50 : 25;
        PcPolygonModel model = assets.Models[draw.Model - 1] ??= PcPolygonModel.Read(Read(MagicArchive(), assets.Path + name), vertexScale: multiplier);
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        IReadOnlyList<PcTexture> textures = draw.Model switch
        {
            >= 3 and <= 5 => assets.Orb ??= [ReadMagicTexture(MagicArchive(), assets.Path + "moto1.tex")],
            7 => assets.Center ??= [ReadMagicTexture(MagicArchive(), assets.Path + "domu1.tex")],
            _ => []
        };
        DrawModel(renderer, model, textures, transform, view, BeginEffectMaterial(cull: draw.Model is not (5 or 6 or 8)), colorBlend: new ModelColorBlend(0, 0, 0, draw.Alpha), effectBlendMode: 1);
    }

    private void DrawWaveSprite(ITriangleRenderer renderer, Ff7BattlePrimaryWaveSpriteDraw draw, CameraView view)
    {
        WaveAssets assets = GetWaveAssets(draw.Water);
        (int index, string name, string page, int count) = (draw.Water, draw.Resource) switch
        {
            (false, 11 or 12) => (draw.Resource - 11, "hahen1.s", "energy00.tex", 7),
            (false, 13) => (2, "baku1.s", "energy02.tex", 16),
            (true, 9) => (0, "kou.s", "energy00.tex", 2),
            (true, 11) => (1, "hahen1.s", "energy00.tex", 7),
            _ => throw new InvalidDataException("FFVII Wave has an unsupported sprite descriptor.")
        };
        bool opaque = !draw.Water && draw.Resource == 11;
        Ff7BattleBillboardRenderer sprite = assets.Sprites[index] ??= LoadBillboard(assets.Path + name, [assets.Path + page], count, _ => 0, opaque ? TriangleBlend.Replace : TriangleBlend.AlphaAdd);
        DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, draw.Scale, draw.Brightness, draw.Roll, opaque ? 1 : 128f / 255);
    }

    private static void DrawBlastSprite(ITriangleRenderer renderer, CameraView view, Ff7BattleBillboardRenderer sprite, Ff7BattleBraverPoint position, int frame, int scale, byte brightness, short roll, float opacity)
    {
        Ff7BattleBillboardRenderer.Axes? axes = null;
        if (roll != 0)
        {
            Matrix4x4 rotation = BattleRigidPose.Rotation(new(0, 0, roll));
            Vector3 right = Vector3.TransformNormal(Vector3.UnitX, rotation);
            Vector3 down = Vector3.TransformNormal(Vector3.UnitY, rotation);
            axes = new(right with { Y = -right.Y }, down with { Y = -down.Y });
        }
        sprite.Draw(renderer, frame, view.Transform(position.Position), view.Width, view.Height, view.Focal, scale / 4096f, brightness: brightness / 255f, opacity: opacity, axes: axes);
    }

    private void DrawWaveSpark(ITriangleRenderer renderer, Ff7BattleWaveSparkDraw draw, CameraView view)
    {
        if (draw.Napalm)
        {
            DrawNapalmSpark(renderer, draw, view);
            return;
        }
        DrawWaveSpark(renderer, draw.Position, draw.Frame, false, view);
    }

    private void DrawWaveSpark(ITriangleRenderer renderer, Ff7BattleBraverPoint position, int frame, bool water, CameraView view)
    {
        WaveAssets assets = GetWaveAssets(water);
        assets.Spark ??= LoadSharedHitmarkBillboard(assets.Path + "jo_a.s", 8);
        assets.Spark.Draw(renderer, frame, view.Transform(position.Position), view.Width, view.Height, view.Focal, 2.5f, brightness: 128 / 255f);
    }
}
