using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string CrawlerBreathDirectory = "ff7/data/battle/special/cold1/";
    private Ff7BattleEffectModel? crawlerBreathWind;
    private Ff7BattleEffectModel? crawlerBreathIce;
    private Ff7BattleBillboardRenderer? crawlerBreathBlast;

    private void DrawCrawlerBreath(ITriangleRenderer renderer, Ff7BattlePrimaryCrawlerBreathDraw draw, CameraView view)
    {
        if (draw.Weight == 0 || draw.Scale == 0)
        {
            return;
        }
        switch (draw.Resource)
        {
            case 0:
            case 1:
                Ff7BattleEffectModel model = draw.Resource == 0
                    ? crawlerBreathWind ??= Ff7BattleEffectModel.Read(MagicArchive(), CrawlerBreathDirectory, "hubuki1.rsd", vertexScale: 25)
                    : crawlerBreathIce ??= Ff7BattleEffectModel.Read(MagicArchive(), CrawlerBreathDirectory, "kouri.rsd", vertexScale: 25);
                Matrix4x4 basis = draw.Basis?.Matrix ?? Matrix4x4.CreateScale(draw.Scale / 4096f);
                basis.Translation = draw.Position.Position;
                DrawModel(renderer, model.Mesh, model.Textures, basis, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
                break;
            case 2:
                crawlerBreathBlast ??= LoadBillboard(CrawlerBreathDirectory + "baku1.s", [CrawlerBreathDirectory + "baku1.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
                DrawBlastSprite(renderer, view, crawlerBreathBlast, draw.Position, draw.Frame, 4096, 255, 0, 128f / 255);
                break;
            case 3:
                foreach (Ff7BattleBreathSpiralPoint flake in draw.Flakes)
                {
                    Ff7BattleParticlePoint point = draw.FlakePosition(flake);
                    float value = Math.Min(8, 25 - flake.Age) * 16 / 255f;
                    DrawWorldSpark(renderer, view, new(point.X, point.Y, point.Z), new(value, value, value, 1));
                }
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Crawler Breath layer.");
        }
    }
}
