using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private static void DrawAero3(ITriangleRenderer renderer, Ff7BattlePrimaryAero3Draw draw, CameraView view)
    {
        foreach (Ff7BattleRibbonSegment row in draw.Segments)
        {
            if (row.Remaining == 0)
            {
                continue;
            }
            int phase = (8 - row.Remaining) * 2 + row.Phase;
            DrawRibbonSegment(renderer, view, row, 50, AeroColor(phase, draw.Strength), AeroColor(phase + 1, draw.Strength));
        }
    }

    private static Vector4 AeroColor(int phase, int strength)
    {
        ReadOnlySpan<byte> colors = [31, 3, 3, 31, 16, 6, 31, 31, 11, 0, 27, 9, 8, 31, 30, 4, 15, 29, 19, 0, 29];
        int offset = phase % 7 * 3;
        return new(Channel(colors[offset]), Channel(colors[offset + 1]), Channel(colors[offset + 2]), 1);

        float Channel(int component) => unchecked((byte)(component * strength >> 1)) / 255f;
    }
}
