using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string GrenadeBombDirectory = "ff7/data/battle/limit/glenade/";
    private const string HammerblowDirectory = "ff7/data/battle/limit/hamblow/";
    private const string UngarmaxDirectory = "ff7/data/battle/limit/a_max/";
    private Ff7BattleEffectModel?[]? barretModels;
    private Ff7BattleBillboardRenderer? grenadeFragments;
    private Ff7BattleBillboardRenderer? grenadeSmoke;
    private Ff7BattleBillboardRenderer? hammerblowStars;
    private Ff7BattleBillboardRenderer? ungarmaxBlast;

    private void DrawBarret(ITriangleRenderer renderer, Ff7BattlePrimaryBarretDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Weight == 0)
        {
            return;
        }
        if (draw is { Attack: 0x8C, Resource: 4 })
        {
            DrawWorldSpark(renderer, view, draw.Position.Position, new(draw.Weight / 255f, draw.Green / 255f, 0, 1), logicalSize: 2);
            return;
        }
        Ff7BattleBillboardRenderer? sprite = (draw.Attack, draw.Resource) switch
        {
            (0x88, 3) => grenadeFragments ??= LoadBillboard(GrenadeBombDirectory + "hahen.s", ["grenad01.tex"], 3, _ => 0, TriangleBlend.AlphaAdd),
            (0x88, 4) => grenadeSmoke ??= LoadBillboard("smog.s", ["grenad00.tex"], 8, _ => 0, TriangleBlend.AlphaAdd),
            (0x8A, 2) => hammerblowStars ??= LoadBillboard("ang_m2.s", ["h_blow01.tex"], 10, _ => 0, TriangleBlend.AlphaAdd),
            (0x8C, 3) => ungarmaxBlast ??= LoadBillboard("a_max.s", ["a_max.tex"], 8, _ => 0, TriangleBlend.AlphaAdd),
            _ => null
        };
        if (sprite is not null)
        {
            Ff7BattleSearchScopeBasis? basis = draw.Attack == 0x88 && draw.Resource == 3 ? draw.RotatedAxes() : draw.Basis;
            Ff7BattleBillboardRenderer.Axes? axes = basis is null ? null : new(view.TransformDirection(basis.Right.Position / 4096), view.TransformDirection(basis.Up.Position / 4096));
            Vector3 position = view.Transform(draw.Position.Position);
            if (draw.DepthOffset != 0)
            {
                position = OffsetTowardCamera(position, draw.DepthOffset);
            }
            sprite.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Weight / 255f, opacity: 128f / 255, axes: axes);
            return;
        }

        barretModels ??= new Ff7BattleEffectModel?[12];
        int index = draw.Resource + (draw.Attack switch { 0x88 => 0, 0x8A => 7, 0x8C => 9, _ => throw new InvalidDataException("Unknown Barret Limit.") });
        Ff7BattleEffectModel model = barretModels[index] ??= LoadBarretModel(draw.Attack, draw.Resource);
        if (draw is { Attack: 0x8C, Resource: 0 })
        {
            DrawCameraEffectModel(renderer, view, model, Matrix4x4.CreateScale(draw.Scale / 4096f), OffsetTowardCamera(view.Transform(draw.Position.Position), draw.DepthOffset), draw.Weight, 1);
            return;
        }
        Matrix4x4 transform = draw.Basis?.Matrix ?? Matrix4x4.CreateScale(draw.Scale / 4096f) * BattleRigidPose.Rotation(draw.Rotation);
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private Ff7BattleEffectModel LoadBarretModel(byte attack, int resource)
    {
        string descriptor = (attack, resource) switch
        {
            (0x88, 0) => "glenade.rsd",
            (0x88, 1) => "cbomber.rsd",
            (0x88, 2) => "impulse.rsd",
            (0x88, 5) => "shougeki.rsd",
            (0x88, 6) => "netsu.rsd",
            (0x8A, 0) => "blow.rsd",
            (0x8A, 1) => "habsonic.rsd",
            (0x8C, 0) => "a_max.rsd",
            (0x8C, 1) => "oita.rsd",
            (0x8C, 2) => "jo_fir.rsd",
            _ => throw new InvalidDataException("FFVII Barret Limit has an unknown model.")
        };
        string directory = attack switch
        {
            0x88 => GrenadeBombDirectory,
            0x8A => HammerblowDirectory,
            _ => UngarmaxDirectory
        };
        return Ff7BattleEffectModel.Read(MagicArchive(), directory, descriptor, vertexScale: attack == 0x8C && resource == 2 ? 25 : 200);
    }
}
