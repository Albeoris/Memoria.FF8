using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string DiamondFlashDirectory = "ff7/data/battle/weapon/dia_u/";
    private Ff7BattleEffectModel?[]? diamondFlashModels;
    private Ff7BattleBillboardRenderer?[]? diamondFlashSprites;
    private Ff7BattleBillboardRenderer? diamondFlashAlternateBurst;

    private void DrawDiamondFlashModel(ITriangleRenderer renderer, Ff7BattlePrimaryDiamondFlashModelDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        diamondFlashModels ??= new Ff7BattleEffectModel?[16];
        if (diamondFlashModels[draw.Model] is not { } model)
        {
            string descriptor = draw.Model switch
            {
                0 => "senkou2.rsd",
                1 => "hikari.rsd",
                2 => "hikari1.rsd",
                3 => "line.rsd",
                >= 4 and <= 9 => $"gan{draw.Model - 3}.rsd",
                10 => "tama1.rsd",
                11 => "tama2.rsd",
                12 => "moto.rsd",
                13 => "hado1.rsd",
                14 => "hado.rsd",
                15 => "soto.rsd",
                _ => throw new InvalidDataException("Unknown FFVII Diamond Flash model.")
            };
            diamondFlashModels[draw.Model] = model = Ff7BattleEffectModel.Read(MagicArchive(), DiamondFlashDirectory, descriptor, vertexScale: draw.Model == 12 ? 50 : 25);
        }
        Matrix4x4 transform = draw.Basis.Matrix;
        if (draw.Model < 3)
        {
            Vector3 anchor = OffsetTowardCamera(view.Transform(draw.Position.Position), 1000);
            DrawCameraEffectModel(renderer, view, model, transform, anchor, draw.Weight, 1, cull: false);
            return;
        }
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private void DrawDiamondFlashSprite(ITriangleRenderer renderer, Ff7BattlePrimaryDiamondFlashSpriteDraw draw, CameraView view)
    {
        diamondFlashSprites ??= new Ff7BattleBillboardRenderer?[4];
        if (diamondFlashSprites[draw.Resource - 16] is not { } sprite)
        {
            diamondFlashSprites[draw.Resource - 16] = sprite = draw.Resource switch
            {
                16 => LoadBillboard(DiamondFlashDirectory + "kemu1.s", [DiamondFlashDirectory + "kemu1.tex"], 10, _ => 0, TriangleBlend.Add),
                17 => LoadBillboard(DiamondFlashDirectory + "kemu2.s", ["kemu2.tex"], 16, _ => 0, TriangleBlend.Add),
                19 => LoadBillboard(DiamondFlashDirectory + "kou.s", ["kou.tex"], 2, _ => 0, TriangleBlend.Add, nativePageOrigin: true),
                _ => throw new InvalidDataException("Unknown FFVII Diamond Flash sprite.")
            };
        }
        sprite.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, 4, brightness: draw.Brightness / 255f);
    }

    private void DrawDiamondFlashBurst(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        diamondFlashSprites ??= new Ff7BattleBillboardRenderer?[4];
        if (diamondFlashSprites[2] is not { } sprite)
        {
            LgpArchive archive = MagicArchive();
            PcTexture page = ReadMagicTexture(archive, DiamondFlashDirectory + "baku1.tex");
            var frames = BattleBillboard.Read(Read(archive, DiamondFlashDirectory + "baku1.s"));
            if (frames.Count != 16)
            {
                throw new InvalidDataException("FFVII Diamond Flash requires a sixteen-frame burst.");
            }
            diamondFlashSprites[2] = sprite = new(frames, [page], _ => 0, TriangleBlend.Add);
            diamondFlashAlternateBurst = page.Palettes.Count == 1 ? sprite : new(frames, [page], _ => 0, TriangleBlend.Add, paletteOverride: 1);
        }
        if (draw.Palette == 1)
        {
            sprite = diamondFlashAlternateBurst!;
        }
        sprite.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, 2.5f);
    }
}
