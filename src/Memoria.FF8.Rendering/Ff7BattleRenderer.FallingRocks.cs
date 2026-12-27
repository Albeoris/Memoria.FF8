using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string FallingRocksDirectory = "ff7/data/battle/special/raku/";
    private readonly Ff7BattleEffectModel?[] fallingRocks = new Ff7BattleEffectModel?[7];
    private readonly Ff7BattleBillboardRenderer?[] fallingRockSprites = new Ff7BattleBillboardRenderer?[3];
    private PcTexture[]? fallingRockPage;

    private void DrawFallingRocks(ITriangleRenderer renderer, Ff7BattlePrimaryFallingRocksDraw draw, CameraView view)
    {
        if (draw.Resource <= 10)
        {
            int index = draw.Resource >= 7 ? draw.Resource - 4 : draw.Resource;
            Ff7BattleEffectModel model = fallingRocks[index] ??= Ff7BattleEffectModel.Read(MagicArchive(), FallingRocksDirectory, $"isi{(char)('a' + index)}.rsd", vertexScale: 25);
            Matrix4x4 basis = draw.Basis!.Matrix;
            basis.Translation = draw.Position.Position;
            int blend = draw.Resource == 3 || draw.Resource >= 7 ? 1 : 4;
            DrawModel(renderer, model.Mesh, model.Textures, basis, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: blend);
            return;
        }

        Ff7BattleBillboardRenderer sprite = fallingRockSprites[draw.Resource - 11] ??= ReadFallingRockSprite(draw.Resource);
        if (draw.Resource == 11)
        {
            DrawBlastSprite(renderer, view, sprite, draw.Position, draw.Frame, 6144, draw.Weight, 0);
            return;
        }
        Matrix4x4 rotation = BattleRigidPose.Rotation(draw.Resource == 12 ? new(1024, 0, 0) : new(0, 0, draw.Roll));
        Ff7BattleBillboardRenderer.Axes axes = new(view.TransformDirection(Vector3.TransformNormal(Vector3.UnitX, rotation)), view.TransformDirection(Vector3.TransformNormal(Vector3.UnitY, rotation)));
        sprite.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, draw.Resource == 12 ? 2 : 1.5f, brightness: draw.Weight / 255f, axes: axes);
    }

    private Ff7BattleBillboardRenderer ReadFallingRockSprite(int resource)
    {
        if (resource == 11)
        {
            return LoadBillboard(FallingRocksDirectory + "hit1.s", ["rakuse01.tex"], 8, _ => 0, TriangleBlend.Add);
        }

        LgpArchive archive = MagicArchive();
        fallingRockPage ??= [ReadMagicTexture(archive, "rakuse00.tex")];
        string name = resource == 12 ? "kage.s" : "hahen.s";
        Ff7BattleBillboardRenderer sprite = new(BattleBillboard.Read(Read(archive, FallingRocksDirectory + name)), fallingRockPage, _ => 0, TriangleBlend.Add);
        if (sprite.FrameCount != (resource == 12 ? 1 : 20))
        {
            throw new InvalidDataException("FFVII Falling Rocks has an invalid debris sheet.");
        }
        return sprite;
    }
}
