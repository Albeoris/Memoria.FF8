using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string AtomicRayDirectory = "ff7/data/battle/special/atmic/";
    private Ff7BattleEffectModel?[]? atomicRayModels;
    private Ff7BattleBillboardRenderer?[]? atomicRaySprites;
    private PcTexture[]?[]? atomicRayPages;

    private void DrawAtomicRay(ITriangleRenderer renderer, Ff7BattlePrimaryAtomicRayDraw draw, CameraView view)
    {
        if (draw.Resource >= 14)
        {
            atomicRaySprites ??= new Ff7BattleBillboardRenderer?[12];
            Ff7BattleBillboardRenderer sprite = atomicRaySprites[draw.Resource - 14] ??= LoadAtomicRaySprite(draw.Resource);
            Ff7BattleBillboardRenderer.Axes? axes = draw.Basis is { } basis
                ? new(view.TransformDirection(basis.Right.Position / 4096), view.TransformDirection(basis.Up.Position / 4096))
                : null;
            Ff7BattleBraverPoint point = draw.Position;
            Vector3 position = SpriteAnchor(point.X, point.Y, point.Z, draw.DepthOffset, view);
            sprite.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Weight / 255f, opacity: 128f / 255, axes: axes);
            return;
        }

        atomicRayModels ??= new Ff7BattleEffectModel?[13];
        Ff7BattleEffectModel model = atomicRayModels[draw.Resource] ??= LoadAtomicRayModel(draw.Resource);
        Matrix4x4 transform = draw.Basis!.Matrix;
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private Ff7BattleEffectModel LoadAtomicRayModel(int resource)
    {
        string name = resource switch
        {
            0 => "zimen.rsd",
            1 => "kueisa.rsd",
            >= 2 and <= 6 => $"soto{resource - 1}.rsd",
            7 => "domu.rsd",
            8 => "dosoto.rsd",
            9 => "soko.rsd",
            10 => "uchia.rsd",
            11 => "uchib.rsd",
            12 => "kemu.rsd",
            _ => throw new InvalidDataException("Unknown FFVII Atomic Ray model.")
        };
        return Ff7BattleEffectModel.Read(MagicArchive(), AtomicRayDirectory, name, vertexScale: 25);
    }

    private Ff7BattleBillboardRenderer LoadAtomicRaySprite(int resource)
    {
        (string file, int frames, int page) = resource switch
        {
            14 or 15 => (AtomicRayDirectory + $"elec{resource - 13}.s", 16, 3),
            17 => ("hikari12.s", 1, 3),
            18 => (AtomicRayDirectory + "hikari2.s", 1, 3),
            19 => ("elecbi.s", 6, 0),
            20 => (AtomicRayDirectory + "maru.s", 1, 3),
            >= 21 and <= 24 => (AtomicRayDirectory + $"hit{resource - 20}.s", 12, 1),
            25 => (AtomicRayDirectory + "baku1.s", 16, 2),
            _ => throw new InvalidDataException("Unknown FFVII Atomic Ray sprite.")
        };
        LgpArchive archive = MagicArchive();
        atomicRayPages ??= new PcTexture[4][];
        PcTexture[] pages = atomicRayPages[page] ??= [ReadMagicTexture(archive, $"atomic0{page}.tex")];
        Ff7BattleBillboardRenderer sprite = new(BattleBillboard.Read(Read(archive, file)), pages, _ => 0, TriangleBlend.AlphaAdd);
        if (sprite.FrameCount != frames)
        {
            throw new InvalidDataException("FFVII Atomic Ray has an invalid frame count.");
        }
        return sprite;
    }
}
