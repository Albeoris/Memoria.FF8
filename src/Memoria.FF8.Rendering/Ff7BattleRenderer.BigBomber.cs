using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private sealed class BomberResources(string directory)
    {
        public string Directory { get; } = directory;
        public Ff7BattleEffectModel?[] Models { get; } = new Ff7BattleEffectModel?[5];
        public Ff7BattleBillboardRenderer?[] Sprites { get; } = new Ff7BattleBillboardRenderer?[3];
    }

    private BomberResources? bigBomber;
    private BomberResources? sMine;

    private BomberResources BomberBank(bool mine)
    {
        return mine ? sMine ??= new("ff7/data/battle/special/hakugek2/") : bigBomber ??= new("ff7/data/battle/special/hakugek1/");
    }

    private void DrawBigBomberMesh(ITriangleRenderer renderer, Ff7BattlePrimaryBigBomberMeshDraw draw, CameraView view)
    {
        BomberResources bank = BomberBank(draw.Mine);
        string descriptor = draw.Model switch
        {
            0 => "bom.rsd",
            1 => "cover.rsd",
            2 => "wakka.rsd",
            3 => "imp.rsd",
            4 => "impact.rsd",
            _ => throw new InvalidDataException("FFVII Big Bomber has an invalid original model descriptor.")
        };
        Ff7BattleEffectModel model = bank.Models[draw.Model] ??= Ff7BattleEffectModel.Read(MagicArchive(), bank.Directory, descriptor, vertexScale: 25);
        Matrix4x4 scale = Matrix4x4.CreateScale(draw.Width / 4096f, draw.Height / 4096f, draw.Width / 4096f);
        Matrix4x4 transform = scale * BattleRigidPose.Rotation(new(0, draw.Yaw, 0)) * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private void DrawBigBomberSprite(ITriangleRenderer renderer, Ff7BattlePrimaryBigBomberSpriteDraw draw, CameraView view)
    {
        BomberResources bank = BomberBank(draw.Mine);
        Ff7BattleBillboardRenderer sprite = draw.Sprite switch
        {
            5 => bank.Sprites[0] ??= LoadBillboard(bank.Directory + "kakera.s", [bank.Directory + "geki01.tex"], 3, _ => 0, TriangleBlend.Add),
            6 => bank.Sprites[1] ??= LoadBillboard(bank.Directory + "ball.s", [bank.Directory + "geki01.tex"], 3, _ => 0, TriangleBlend.Add),
            7 => bank.Sprites[2] ??= LoadBillboard(bank.Directory + "dokkan.s", [bank.Directory + "geki00.tex"], 8, _ => 0, TriangleBlend.Add),
            _ => throw new InvalidDataException("FFVII Big Bomber has an invalid original sprite descriptor.")
        };
        Matrix4x4 rotation = BattleRigidPose.Rotation(draw.Sprite == 7 ? new(0, draw.Angle, -512) : new(0, 0, draw.Angle));
        Vector3 right = Vector3.TransformNormal(Vector3.UnitX, rotation);
        Vector3 down = Vector3.TransformNormal(Vector3.UnitY, rotation);
        Ff7BattleBillboardRenderer.Axes axes = draw.Sprite == 7
            ? new(view.TransformDirection(right), view.TransformDirection(down))
            : new(right with { Y = -right.Y }, down with { Y = -down.Y });
        sprite.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Brightness / 255f, axes: axes);
    }
}
