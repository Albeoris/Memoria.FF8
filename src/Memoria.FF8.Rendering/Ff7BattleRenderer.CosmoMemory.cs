using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string CosmoMemoryDirectory = "ff7/data/battle/limit3/c_m/";
    private Ff7BattleEffectModel?[]? cosmoMemoryModels;
    private Ff7BattleBillboardRenderer?[]? cosmoMemorySprites;

    private void DrawCosmoMemory(ITriangleRenderer renderer, Ff7BattlePrimaryCosmoMemoryDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Weight == 0)
        {
            return;
        }
        if (draw.Resource == 28)
        {
            Ff7BattleBillboardRenderer orbit = CosmoMemorySprite(28);
            for (int i = 0; i < 16; i++)
            {
                Ff7BattleParticlePoint p = draw.OrbitPoint(i);
                orbit.Draw(renderer, 0, view.Transform(new(p.X, p.Y, p.Z)), view.Width, view.Height, view.Focal, opacity: 128f / 255);
            }
            return;
        }
        if (draw.Resource == 30)
        {
            CosmoMemorySprite(30).Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, draw.Scale / 4096f, opacity: 128f / 255);
            return;
        }

        cosmoMemoryModels ??= new Ff7BattleEffectModel?[28];
        Ff7BattleEffectModel model = cosmoMemoryModels[draw.Resource] ??= ReadCosmoMemoryModel(draw.Resource);
        Matrix4x4 transform = draw.Basis?.Matrix ?? Matrix4x4.CreateScale(draw.Scale / 4096f);
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private Ff7BattleEffectModel ReadCosmoMemoryModel(int resource)
    {
        string name = resource switch
        {
            0 => "ster",
            1 or 2 => $"p_n{resource}",
            3 => "kou1",
            4 => "senkou1",
            5 => "hado",
            >= 6 and <= 13 => $"hado{resource - 5}",
            14 => "wa",
            15 or 16 => $"iwa{resource - 14}",
            17 => "isi1",
            18 => "isi4",
            >= 19 and <= 26 => $"baku{resource - 18}",
            27 => "hikari",
            _ => throw new InvalidDataException("FFVII Cosmo Memory has an unknown model.")
        };
        return Ff7BattleEffectModel.Read(MagicArchive(), CosmoMemoryDirectory, name + ".rsd", resource == 14 ? 100 : 25);
    }

    private Ff7BattleBillboardRenderer CosmoMemorySprite(int resource)
    {
        cosmoMemorySprites ??= new Ff7BattleBillboardRenderer?[4];
        return cosmoMemorySprites[resource - 28] ??= resource switch
        {
            28 => LoadBillboard(CosmoMemoryDirectory + "tama.s", ["cosmo02.tex"], 1, _ => 0, TriangleBlend.AlphaAdd),
            29 => LoadSharedHitmarkBillboard(CosmoMemoryDirectory + "jo_a.s", 2, TriangleBlend.AlphaAdd),
            30 => LoadBillboard(CosmoMemoryDirectory + "kou.s", ["cosmo02.tex"], 2, _ => 0, TriangleBlend.AlphaAdd),
            31 => LoadBillboard(CosmoMemoryDirectory + "kemu.s", ["cosmo02.tex"], 8, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("FFVII Cosmo Memory has an unknown sprite.")
        };
    }

    private void DrawCosmoMemorySprite(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        bool hit = draw.Resource == 29;
        float brightness = hit ? (8 - draw.Age) / 8f : 0.5f;
        CosmoMemorySprite(draw.Resource).Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, hit ? 2 : 4, brightness: brightness, opacity: 128f / 255);
    }
}
