using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string SeedDirectory = "ff7/data/battle/special/tane/";
    private const string WheelDirectory = "ff7/data/battle/special/kiengiri/";
    private const string SpitDirectory = "ff7/data/battle/special/tan/";
    private Ff7BattleEffectModel?[]? shotModels;
    private Ff7BattleBillboardRenderer?[]? shotSprites;

    private void DrawShot(ITriangleRenderer renderer, Ff7BattlePrimaryShotModelDraw draw, CameraView view)
    {
        bool wheel = draw.Kind == Ff7BattleShotKind.Wheel;
        shotModels ??= new Ff7BattleEffectModel?[3];
        Ff7BattleEffectModel model = shotModels[wheel ? 2 : draw.Model] ??= wheel
            ? Ff7BattleEffectModel.Read(MagicArchive(), WheelDirectory, "kien.rsd", vertexScale: 25)
            : Ff7BattleEffectModel.Read(MagicArchive(), SeedDirectory, draw.Model == 0 ? "tane1.rsd" : "tane2.rsd", vertexScale: 25);
        DrawModel(renderer, model.Mesh, model.Textures, draw.Transform(), view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: wheel ? 1 : 4);
    }

    private void DrawShot(ITriangleRenderer renderer, Ff7BattlePrimaryShotSpriteDraw draw, CameraView view)
    {
        int index = draw.Kind == Ff7BattleShotKind.Wheel ? 2 + draw.Resource : draw.Resource;
        shotSprites ??= new Ff7BattleBillboardRenderer?[10];
        Ff7BattleBillboardRenderer sprite = shotSprites[index] ??= LoadShotSprite(draw.Kind, draw.Resource);
        float scale = draw.Scale / 4096f;
        if (draw.Basis is { } basis)
        {
            Ff7BattleBillboardRenderer.Axes axes = new(view.TransformDirection(basis.Right.Position / 4096), view.TransformDirection(basis.Up.Position / 4096));
            sprite.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, scale, brightness: 192f / 255, axes: axes);
            return;
        }
        float brightness = draw.Kind == Ff7BattleShotKind.Spit ? (draw.Resource == 0 ? 96 : 128) / 255f : 1;
        Vector3 anchor = SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, draw.Depth, view);
        sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, scale, brightness: brightness);
    }

    private Ff7BattleBillboardRenderer LoadShotSprite(Ff7BattleShotKind kind, int resource)
    {
        return kind switch
        {
            Ff7BattleShotKind.Spit when resource == 0 => LoadBillboard("tan2.s", ["tan00.tex"], 1, _ => 0, TriangleBlend.Add),
            Ff7BattleShotKind.Spit => LoadBillboard(SpitDirectory + "hit1.s", ["tan00.tex"], 8, _ => 0, TriangleBlend.Replace),
            Ff7BattleShotKind.Seed => LoadBillboard(SeedDirectory + "hit1.s", [SeedDirectory + "hit1.tex"], 8, _ => 0, TriangleBlend.Replace, nativePageOrigin: true),
            Ff7BattleShotKind.Wheel when resource == 7 => LoadBillboard(WheelDirectory + "hassya.s", ["kien01.tex"], 8, _ => 0, TriangleBlend.Replace),
            Ff7BattleShotKind.Wheel => LoadBillboard(resource == 6 ? "hit32.s" : WheelDirectory + $"hit{(resource + 1) / 2}{2 - resource % 2}.s", [resource < 5 ? "kien00.tex" : "kien01.tex"], 6, _ => 0, TriangleBlend.Replace),
            _ => throw new InvalidDataException("Unknown FFVII projectile sprite.")
        };
    }
}
