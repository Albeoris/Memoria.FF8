using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string BubblePath = "ff7/data/battle/special/awa2/";
    private Ff7BattleBillboardRenderer? bubbleBurst;
    private Ff7BattleBillboardRenderer? bubbleStream;
    private PixelImage? bubbleRibbon;
    private PcPolygonModel? bubbleCloud;
    private PcTexture[]? bubbleCloudTextures;

    private void DrawBubbleSprite(ITriangleRenderer renderer, Ff7BattlePrimaryBubbleSpriteDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprites = draw.Burst
            ? bubbleBurst ??= LoadBillboard(BubblePath + "baku1.s", ["awa.tex"], 12, _ => 0, TriangleBlend.Add)
            : bubbleStream ??= LoadBillboard(BubblePath + "maru.s", ["awa.tex"], 1, _ => 0, TriangleBlend.Add);
        sprites.Draw(renderer, draw.Frame, view.Transform(draw.Position.Position), view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: Math.Min(255, draw.Brightness * 2) / 255f);
    }

    private void DrawBubbleCloud(ITriangleRenderer renderer, Ff7BattlePrimaryBubbleCloudDraw draw, CameraView view)
    {
        if (draw.Brightness == 0)
        {
            return;
        }
        bubbleCloud ??= PcPolygonModel.Read(Read(MagicArchive(), BubblePath + "suna2.p"), vertexScale: 25);
        bubbleCloudTextures ??= [ReadMagicTexture(MagicArchive(), BubblePath + "enmaku.tex")];
        Matrix4x4 rotation = BattleRigidPose.Rotation(new(draw.Pitch, draw.Yaw, 1024));
        Matrix4x4 scale = Matrix4x4.CreateScale(draw.Width / 4096f, draw.Length / 4096f, draw.Width / 4096f);
        Matrix4x4 transform = scale * rotation * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, bubbleCloud, bubbleCloudTextures, transform, view, BeginEffectMaterial(), Math.Min(255, draw.Brightness * 2) / 255f, effectBlendMode: 1);
    }

    private void DrawBubbleRibbon(ITriangleRenderer renderer, Ff7BattlePrimaryBubbleRibbonDraw draw, CameraView view)
    {
        if (draw.Brightness == 0)
        {
            return;
        }
        if (bubbleRibbon is null)
        {
            PcTexture texture = ReadMagicTexture(MagicArchive(), "mizu_1.tex");
            byte[] header = texture.Header.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0xD0), (0x7908 >> 6) - BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0xE0)));
            bubbleRibbon = Ff7TextureDecoder.Decode(texture with { Header = header });
        }
        Vector3 anchor = OffsetTowardCamera(view.Transform(draw.Position.Position), -1000);
        float scale = 8 * draw.Scale / 4096f;
        DrawEffectRibbon(renderer, view, bubbleRibbon, anchor, scale, draw.Brightness, draw.Angle, 256, 240, 32);
    }
}
