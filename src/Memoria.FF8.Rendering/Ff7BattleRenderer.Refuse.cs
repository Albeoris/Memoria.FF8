using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string RefuseDirectory = "ff7/data/battle/special/osen/";
    private Ff7BattleEffectModel? refuseModel;
    private Ff7BattleBillboardRenderer? refuseSmoke;
    private Ff7BattleBillboardRenderer? refuseSpark;
    private Ff7BattleBillboardRenderer? refuseBurst;
    private Ff7BattleBillboardRenderer? refuseCloud;
    private PixelImage? refuseRibbon;

    private void DrawRefuseModel(ITriangleRenderer renderer, Ff7BattlePrimaryRefuseModelDraw draw, CameraView view)
    {
        if (draw.Weight == 0)
        {
            return;
        }
        refuseModel ??= Ff7BattleEffectModel.Read(MagicArchive(), RefuseDirectory, "okuri2.rsd", vertexScale: 25);
        DrawCameraEffectModel(renderer, view, refuseModel, draw.Basis.Matrix, draw.Position.Position with { Y = -draw.Position.Y }, draw.Weight, 1, cull: false);
    }

    private void DrawRefuseSprite(ITriangleRenderer renderer, Ff7BattlePrimaryRefuseSpriteDraw draw, CameraView view)
    {
        if (draw.Gray == 0)
        {
            return;
        }
        byte brightness = (byte)(draw.Gray * 2);
        if (draw.Resource == 5)
        {
            refuseCloud ??= LoadBillboard("osen.s", ["osen_a01.tex"], 1, _ => 0, TriangleBlend.AlphaAdd);
            Ff7BattleSearchScopeBasis basis = draw.Rotation();
            Ff7BattleBillboardRenderer.Axes axes = new(new Vector3(basis.Right.X, -basis.Right.Y, 0) / 4096, new Vector3(basis.Up.X, -basis.Up.Y, 0) / 4096);
            refuseCloud.Draw(renderer, draw.Frame, draw.Position.Position, view.Width, view.Height, view.Focal, brightness: brightness / 255f, opacity: 128f / 255, axes: axes);
            return;
        }
        Vector3 anchor = view.Transform(draw.Position.Position);
        if (anchor.Z <= 0)
        {
            return;
        }
        switch (draw.Resource)
        {
            case 2:
                refuseBurst ??= LoadBillboard(RefuseDirectory + "baku1.s", ["osen_a03.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
                DrawBlastSprite(renderer, view, refuseBurst, draw.Position, draw.Frame, 8192, brightness, 0, 128f / 255);
                break;
            case 4:
                refuseSmoke ??= LoadBillboard("hige.s", ["osen_a02.tex"], 8, _ => 0, TriangleBlend.AlphaAdd);
                DrawBlastSprite(renderer, view, refuseSmoke, draw.Position, draw.Frame, 6144, brightness, 0, 128f / 255);
                break;
            case 6:
                if (refuseRibbon is null)
                {
                    PcTexture page = ReadMagicTexture(MagicArchive(), "osen_a02.tex");
                    int palette = (0x78C8 >> 6) - BinaryPrimitives.ReadInt32LittleEndian(page.Header.Span[0xE0..]);
                    refuseRibbon = Ff7TextureDecoder.Decode(page, paletteOverride: palette);
                }
                DrawEffectRibbon(renderer, view, refuseRibbon, anchor, 12, draw.Gray, draw.Phase, 800, 127, 8, uOffset: 128);
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Refuse sprite.");
        }
    }

    private void DrawRefuseSpark(ITriangleRenderer renderer, Ff7BattleTimedBillboard draw, CameraView view)
    {
        refuseSpark ??= LoadSharedHitmarkBillboard(RefuseDirectory + "jo_c01.s", 8, TriangleBlend.AlphaAdd);
        DrawBlastSprite(renderer, view, refuseSpark, draw.Position, draw.Frame, 4096, 255, 0, 128f / 255);
    }
}
