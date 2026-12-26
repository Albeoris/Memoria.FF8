using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string HighwindDirectory = "ff7/data/battle/limit3/hiwind/";
    private Ff7BattleEffectModel? highwindMissile;
    private Ff7BattleEffectModel? highwindBeam;
    private Ff7BattleBillboardRenderer? highwindTrail;
    private Ff7BattleBillboardRenderer? highwindPlume;
    private Ff7BattleBillboardRenderer? highwindExplosion;
    private PcTexture? highwindFlamePage;

    private void DrawHighwind(ITriangleRenderer renderer, Ff7BattlePrimaryHighwindModelDraw draw, CameraView view)
    {
        Ff7BattleEffectModel model = draw.Resource switch
        {
            0 => highwindMissile ??= Ff7BattleEffectModel.Read(MagicArchive(), HighwindDirectory, "misso.rsd", vertexScale: 25),
            1 => highwindBeam ??= Ff7BattleEffectModel.Read(MagicArchive(), HighwindDirectory, "leazer.rsd", vertexScale: 50),
            _ => throw new InvalidDataException("Unknown FFVII Highwind model.")
        };
        DrawModel(renderer, model.Mesh, model.Textures, draw.Transform(), view, BeginEffectMaterial(), effectBlendMode: draw.Resource == 0 ? 4 : 1);
    }

    private void DrawHighwind(ITriangleRenderer renderer, Ff7BattlePrimaryHighwindSpriteDraw draw, CameraView view)
    {
        Ff7BattleParticlePoint p = draw.Position;
        Vector3 position = view.Transform(new(p.X, p.Y, p.Z));
        switch (draw.Resource)
        {
            case 2:
                highwindTrail ??= LoadHighwindFire("fir_1.s");
                highwindTrail.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, 1.75f, brightness: draw.Frame == 0 ? 1 : 64f / 255, opacity: 128f / 255);
                break;
            case 3:
                highwindPlume ??= LoadHighwindFire("fir_2.s");
                Vector3 down = view.TransformDirection((draw.Axis ?? throw new InvalidDataException("FFVII Highwind lost the plume axis.")).Position);
                Vector3 right = new(-down.Y, down.X, 0);
                if (right.LengthSquared() > 0)
                {
                    Ff7BattleBillboardRenderer.Axes axes = new(Vector3.Normalize(right), Vector3.Normalize(down));
                    highwindPlume.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, 4, opacity: 128f / 255, axes: axes);
                }
                break;
            case 4:
                highwindExplosion ??= LoadBillboard("explo_1.s", ["wind02.tex"], 8, _ => 0);
                highwindExplosion.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, 3);
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Highwind sprite.");
        }
    }

    private Ff7BattleBillboardRenderer LoadHighwindFire(string descriptor)
    {
        highwindFlamePage ??= ReadMagicTexture(MagicArchive(), "wind00.tex");
        var sprite = new Ff7BattleBillboardRenderer(BattleBillboard.Read(Read(MagicArchive(), descriptor)), [highwindFlamePage], _ => 0, TriangleBlend.AlphaAdd);
        if (sprite.FrameCount != 8)
        {
            throw new InvalidDataException("FFVII Highwind fire requires eight frames.");
        }
        return sprite;
    }
}
