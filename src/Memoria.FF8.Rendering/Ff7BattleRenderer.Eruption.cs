using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleBillboardRenderer? sewer;
    private Ff7BattleBillboardRenderer? hotSprings;
    private Ff7BattleBillboardRenderer? magma;
    private Ff7BattleBillboardRenderer? eruptionMagma;

    private void DrawEruption(ITriangleRenderer renderer, Ff7BattlePrimaryEruptionDraw draw, CameraView view)
    {
        const string water = "ff7/data/battle/special/chikasui/";
        const string lava = "ff7/data/battle/special/magma/";
        const string eruption = "ff7/data/battle/special/magma2/";
        Ff7BattleBillboardRenderer sprite = draw.Selector switch
        {
            0x51 => sewer ??= LoadBillboard(water + "mizu.s", [water + "mizu.tex"], 1, _ => 0, TriangleBlend.AlphaAdd),
            0x52 => hotSprings ??= LoadBillboard("onsen.s", ["onsen.tex"], 1, _ => 0, TriangleBlend.AlphaAdd),
            0x53 => magma ??= LoadBillboard(lava + "magma.s", [lava + "chika00.tex"], 1, _ => 0, TriangleBlend.AlphaAdd),
            0x76 => eruptionMagma ??= LoadBillboard(eruption + "magma.s", [eruption + "chika00.tex"], 1, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("Unknown FFVII eruption particle bank.")
        };
        foreach (Ff7BattleEruptionParticle particle in draw.Particles)
        {
            if (particle.Scale == 0)
            {
                continue;
            }
            Ff7BattleParticlePoint point = particle.Position;
            Vector3 position = new(point.X, point.Y, point.Z);
            float brightness = Math.Min(255, 256 - particle.Fade * 16) / 255f;
            sprite.Draw(renderer, 0, view.Transform(position), view.Width, view.Height, view.Focal, particle.Scale / 4096f, brightness: brightness, opacity: 128f / 255);
        }
    }
}
