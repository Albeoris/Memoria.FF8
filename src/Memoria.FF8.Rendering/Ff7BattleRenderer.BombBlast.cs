using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string BombBlastDirectory = "ff7/data/battle/special/jibaku2/";
    private readonly Ff7BattleBillboardRenderer?[] bombBlastSprites = new Ff7BattleBillboardRenderer?[12];
    private readonly PcTexture[]?[] bombBlastPages = new PcTexture[]?[4];
    private Ff7BattleEffectModel? bombBlast;

    private void DrawBombBlast(ITriangleRenderer renderer, Ff7BattlePrimaryBombBlastDraw draw, CameraView view)
    {
        if (draw.Resource == 0)
        {
            bombBlast ??= Ff7BattleEffectModel.Read(MagicArchive(), BombBlastDirectory, "baku11.rsd", vertexScale: 25);
            Matrix4x4 basis = draw.Basis!.Matrix;
            basis.Translation = draw.Position.Position;
            DrawModel(renderer, bombBlast.Mesh, bombBlast.Textures, basis, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
            return;
        }

        DrawBlastSprite(renderer, view, BombBlastSprite(draw.Resource), draw.Position, draw.Frame, draw.Scale, draw.Weight, 0, draw.Resource == 10 ? 128f / 255 : 1);
    }

    private void DrawBombBlastDebris(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        if (draw.Resource == 8)
        {
            int fade = Math.Min(8, 15 - draw.Age);
            byte brightness = (byte)Math.Min(255, fade * 32);
            DrawBlastSprite(renderer, view, BombBlastSprite(fade == 8 ? 8 : 11), draw.Position, draw.Frame, draw.Frame < 4 ? 8192 : 10240, brightness, (short)draw.Roll, fade == 8 ? 1 : 128f / 255);
            return;
        }

        Ff7BattleSearchScopeBasis basis = draw.Basis!;
        Vector3 anchor = view.Transform(draw.Position.Position);
        Ff7BattleBillboardRenderer.Axes axes = new(view.TransformDirection(basis.Right.Position / 4096), view.TransformDirection(basis.Up.Position / 4096));
        BombBlastSprite(9).Draw(renderer, 0, anchor, view.Width, view.Height, view.Focal, 6, brightness: Math.Min(255, 256 - draw.Age * 32) / 255f, axes: axes);
    }

    private Ff7BattleBillboardRenderer BombBlastSprite(int resource) => bombBlastSprites[resource] ??= ReadBombBlastSprite(resource);

    private Ff7BattleBillboardRenderer ReadBombBlastSprite(int resource)
    {
        if (resource == 7)
        {
            return LoadSharedHitmarkBillboard(BombBlastDirectory + "jo_c01.s", 8, TriangleBlend.Replace);
        }

        (string file, int frames, int page) = resource switch
        {
            >= 1 and <= 4 => ($"elehit{resource}.s", 12, 1),
            5 => ("elec1.s", 8, 2),
            6 => ("baku1.s", 16, 0),
            8 or 11 => ("hahen1.s", 20, 3),
            9 => ("hibana.s", 8, 2),
            10 => ("kemu11.s", 8, 3),
            _ => throw new InvalidDataException("Unknown FFVII Bomb Blast layer.")
        };
        LgpArchive archive = MagicArchive();
        PcTexture[] pages = bombBlastPages[page] ??= [ReadMagicTexture(archive, $"jibaku0{page}.tex")];
        TriangleBlend blend = resource is 10 or 11 ? TriangleBlend.AlphaAdd : TriangleBlend.Replace;
        Ff7BattleBillboardRenderer sprite = new(BattleBillboard.Read(Read(archive, BombBlastDirectory + file)), pages, _ => 0, blend);
        if (sprite.FrameCount != frames)
        {
            throw new InvalidDataException("FFVII Bomb Blast differs from its native callback duration.");
        }
        return sprite;
    }
}
