using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string CidDragonDirectory = "ff7/data/battle/limit3/d_m/";
    private Ff7BattleEffectModel?[]? cidDragonModels;
    private Ff7BattleBillboardRenderer?[]? cidDragonSprites;
    private PcTexture? cidDragonFlare;

    private Ff7BattleEffectModel CidDragonModel(int resource)
    {
        cidDragonModels ??= new Ff7BattleEffectModel?[21];
        if (cidDragonModels[resource] is not { } model)
        {
            string descriptor = resource switch
            {
                0 => "head",
                <= 4 => $"chest_{resource}",
                <= 7 => $"hip_{resource - 4}",
                <= 12 => $"tail_{resource - 7}",
                13 => "top",
                14 => "l_fin",
                15 => "r_fin",
                16 => "upper",
                <= 19 => $"tongue{resource - 16}",
                _ => "hikari"
            };
            model = Ff7BattleEffectModel.Read(MagicArchive(), CidDragonDirectory, descriptor + ".rsd", vertexScale: 25);
            cidDragonModels[resource] = model;
        }
        return model;
    }

    private void DrawCidDragon(ITriangleRenderer renderer, Ff7BattlePrimaryCidDragonBodyDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        for (int i = 0; i < 14; i++)
        {
            Matrix4x4 transform = draw.Transform(i);
            DrawPart(i);
            if (i == 0)
            {
                DrawPart(14);
                DrawPart(15);
                DrawPart(16);
                DrawPart(draw.Tongue);
            }

            void DrawPart(int resource)
            {
                Ff7BattleEffectModel model = CidDragonModel(resource);
                DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
            }
        }
    }

    private void DrawCidDragon(ITriangleRenderer renderer, Ff7BattlePrimaryCidDragonLightDraw draw, CameraView view)
    {
        if (draw.Scale == 0)
        {
            return;
        }
        Ff7BattleEffectModel model = CidDragonModel(20);
        Ff7BattleParticlePoint p = draw.Position;
        Matrix4x4 transform = Matrix4x4.CreateScale(draw.Scale / 4096f) * Matrix4x4.CreateTranslation(p.X, p.Y, p.Z);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: 1);
    }

    private void DrawCidDragon(ITriangleRenderer renderer, Ff7BattlePrimaryCidDragonSpriteDraw draw, CameraView view)
    {
        if (draw.Brightness == 0)
        {
            return;
        }
        cidDragonSprites ??= new Ff7BattleBillboardRenderer?[5];
        var sprite = cidDragonSprites[draw.Resource - 21] ??= LoadCidDragonSprite(draw.Resource);
        Ff7BattleParticlePoint p = draw.Position;
        sprite.Draw(renderer, draw.Frame, view.Transform(new(p.X, p.Y, p.Z)), view.Width, view.Height, view.Focal, 3, brightness: Math.Min(255, draw.Brightness * 2) / 255f, opacity: draw.Resource < 23 ? 128f / 255 : 1);
    }

    private Ff7BattleBillboardRenderer LoadCidDragonSprite(int resource)
    {
        if (resource >= 23)
        {
            string descriptor = resource switch
            {
                23 => CidDragonDirectory + "jo_1.s",
                24 => "jo_2.s",
                25 => CidDragonDirectory + "jo_a.s",
                _ => throw new InvalidDataException("Unknown FFVII Dragon spark.")
            };
            return LoadSharedHitmarkBillboard(descriptor, 8);
        }
        cidDragonFlare ??= ReadMagicTexture(MagicArchive(), "mod.tex");
        var sprite = new Ff7BattleBillboardRenderer(BattleBillboard.Read(Read(MagicArchive(), resource == 21 ? "bimu11.s" : "bimu22.s")), [cidDragonFlare], _ => 0, TriangleBlend.AlphaAdd);
        if (sprite.FrameCount != 4)
        {
            throw new InvalidDataException("FFVII Dragon requires four ray frames.");
        }
        return sprite;
    }
}
