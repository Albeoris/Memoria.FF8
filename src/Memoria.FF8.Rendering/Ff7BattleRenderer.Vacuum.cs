using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleEffectModel? vacuumFunnel;
    private Ff7BattleBillboardRenderer? vacuumDot;

    private void DrawVacuum(ITriangleRenderer renderer, Ff7BattlePrimaryVacuumDraw draw, CameraView view)
    {
        const string directory = "ff7/data/battle/special/bakyu/";
        if (draw.Resource == 0)
        {
            vacuumFunnel ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, "bakyuu1.rsd", vertexScale: 25);
            Matrix4x4 basis = draw.Basis!.Matrix;
            basis.Translation = draw.Position.Position;
            ushort offset = (ushort)(draw.Frame % 5 * 192);
            DrawModel(renderer, vacuumFunnel.Mesh, vacuumFunnel.Textures, basis, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), nativeUvOffset: offset, effectBlendMode: 1);
            return;
        }
        if (draw.Resource == 1)
        {
            vacuumDot ??= LoadBillboard(directory + "tama.s", [directory + "tama.tex"], 2, _ => 0, TriangleBlend.AlphaAdd);
            DrawBlastSprite(renderer, view, vacuumDot, draw.Position, draw.Frame, 8192, draw.Weight, 0, 128f / 255);
            return;
        }

        foreach (Ff7BattleRibbonSegment row in draw.Segments)
        {
            if (row.Remaining == 0)
            {
                continue;
            }
            int width = (9 - row.Remaining) * 30;
            int brightness = row.Remaining * 16;
            Vector4 start = new(new Vector3((brightness - 16) / 255f), 1);
            Vector4 end = new(new Vector3(brightness / 255f), 1);
            DrawScytheQuad(renderer, view, Point(row.Start, -width - 30), Point(row.Start, width + 30), Point(row.End, -width), Point(row.End, width), start, end);
        }

        static Vector3 Point(Ff7BattleParticlePoint point, int offset) => new(point.X, (short)(point.Y + offset), point.Z);
    }
}
