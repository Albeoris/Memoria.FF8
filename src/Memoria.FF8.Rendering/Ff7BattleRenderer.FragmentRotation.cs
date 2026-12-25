using System.Numerics;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private static Matrix4x4 FragmentRotation(int seed, int elapsed, int scale, int speed, ReadOnlySpan<short> quarterSine = default)
    {
        int angleX = (seed & 7) * ((seed & 0x800) == 0 ? -speed : speed) * elapsed;
        int angleZ = (seed >> 3 & 7) * ((seed & 0x204080) == 0 ? -speed : speed) * elapsed;
        static int Sin(int angle, ReadOnlySpan<short> table)
        {
            if (table.IsEmpty)
            {
                return (int)Math.Round(Math.Sin((angle & 4095) * (Math.PI / 2048)) * 4096);
            }
            int phase = angle & 2047;
            int value = table[phase > 1024 ? 2048 - phase : phase];
            return (angle & 2048) == 0 ? value : -value;
        }
        float Weight(int word) => (word * scale >> 12) / 4096f;
        int cx = Sin(angleX + 1024, quarterSine);
        int sx = Sin(angleX, quarterSine);
        int cz = Sin(angleZ + 1024, quarterSine);
        int sz = Sin(angleZ, quarterSine);
        return new(
            Weight(cz), Weight(sz * cx >> 12), Weight(sz * sx >> 12), 0,
            Weight(-sz), Weight(cz * cx >> 12), Weight(cz * sx >> 12), 0,
            0, Weight(-sx), Weight(cx), 0,
            0, 0, 0, 1);
    }
}
