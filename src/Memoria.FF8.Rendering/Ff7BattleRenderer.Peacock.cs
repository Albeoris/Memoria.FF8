using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string PeacockDirectory = "ff7/data/battle/special/kona/";
    private Ff7BattleEffectModel? peacockLight;
    private Ff7BattleBillboardRenderer? peacockSpray;
    private Ff7BattleBillboardRenderer? peacockSpark;
    private Ff7BattleBillboardRenderer? peacockPink;

    private void DrawPeacock(ITriangleRenderer renderer, Ff7BattlePrimaryPeacockDraw draw, CameraView view)
    {
        Ff7BattleParticlePoint point = draw.Position;
        Vector3 position = view.Transform(new(point.X, point.Y, point.Z));
        float scale = draw.Scale / 4096f;
        if (draw.Resource == 0)
        {
            peacockLight ??= Ff7BattleEffectModel.Read(MagicArchive(), PeacockDirectory, "hikari.rsd", vertexScale: 25);
            Matrix4x4 rotation = new(scale, 0, 0, 0, 0, 0, -scale, 0, 0, scale, 0, 0, 0, 0, 0, 1);
            DrawCameraEffectModel(renderer, view, peacockLight, rotation, position, draw.Weight, 4, cull: false);
            return;
        }
        Ff7BattleBillboardRenderer sprite = draw.Resource switch
        {
            1 => peacockSpray ??= LoadBillboard(PeacockDirectory + "doku1.s", [PeacockDirectory + "doku00.tex"], 16, _ => 0, TriangleBlend.AlphaAdd),
            2 => peacockSpark ??= LoadPeacockSpark(),
            3 => peacockPink ??= LoadBillboard("pink.s", [PeacockDirectory + "doku02.tex"], 8, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("Unknown FFVII Peacock sprite.")
        };
        sprite.Draw(renderer, draw.Frame, position, view.Width, view.Height, view.Focal, scale, opacity: draw.Resource == 2 ? 1 : 128f / 255);
    }

    private Ff7BattleBillboardRenderer LoadPeacockSpark()
    {
        PcTexture atlas = cureTexture ?? throw new InvalidOperationException("FFVII Peacock requires the shared particle texture.");
        IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> frames = BattleBillboard.Read(Read(MagicArchive(), PeacockDirectory + "jo_a.s"));
        if (frames.Count != 8)
        {
            throw new InvalidDataException("FFVII Peacock requires the eight-frame spark.");
        }
        return new(frames, [atlas], _ => 0, TriangleBlend.Add);
    }
}
