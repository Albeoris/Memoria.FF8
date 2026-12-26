using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryBigWaveController(ushort Targets, int Direction, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Sewer = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBigWaveLayer(int Resource, Ff7BattleBraverPoint? Position = null, int Direction = 1, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Sewer = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBigWaveDraw(int Resource, int Frame, Ff7BattleBraverPoint? Position = null, int Direction = 1, byte Brightness = 255, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Sewer = false) : Ff7BattlePrimaryDraw
{
    private int Travel => Frame * (400 - Frame * 3) - 1000;

    public Vector3 SurfacePoint(int column, int row)
    {
        int relative = row - Travel / 1000;
        int phase = Frame * 160 - relative * 400;
        int crest = phase is >= 0 and <= 2048 ? -Ff7BattleSearchScopeEffect.Sine(phase) * 2500 >> 12 : 0;
        int height = crest * Ff7BattleSearchScopeEffect.Sine(256 + column * 96) >> 12;
        return new((column - 8) * 1000, height - 200, (Travel + (relative - 8) * 1000) * Direction);
    }

    public (int Start, int End) SurfaceU(int column) => Tile(column);
    public (int Start, int End) SurfaceV(int row) => Tile(row - Travel / 1000);

    private static (int Start, int End) Tile(int index)
    {
        int start = (index & 3) * 64;
        int end = Math.Min(255, start + 64);
        if ((index & 4) != 0)
        {
            start = start == 0 ? 255 : 256 - start;
            end = end == 255 ? 0 : 256 - end;
        }
        return (start, end);
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBigWave(Ff7BattlePrimaryState state, ushort targets, Vector3 origin, Vector3 center, int owner = 0, bool sewer = false, bool reverse = false)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        bool negative = reverse ? (short)origin.Z < (short)center.Z : (short)origin.Z > (short)center.Z;
        pass.Allocate(new Ff7BattlePrimaryBigWaveController(targets, negative ? -1 : 1, sewer) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteBigWave(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryBigWaveController controller)
        {
            if (age == 0)
            {
                pass.StageRed = 0;
                pass.StageGreen = 0;
                pass.StageBlue = 0;
                pass.FadeTo(4096, 4);
                pass.Allocate(new Ff7BattlePrimaryBigWaveLayer(2, Direction: controller.Direction, Sewer: controller.Sewer) { Owner = controller.Owner });
            }
            if (age == 20)
            {
                pass.FadeTo(0, 8);
            }
            if (age is >= 37 and <= 43)
            {
                Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Big Wave requires the battle random source.");
                Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Big Wave requires the target joint.");
                for (int target = 0; target < 10; target++)
                {
                    if ((controller.Targets & (1 << target)) == 0)
                    {
                        continue;
                    }
                    for (int sprite = 1; sprite >= 0; sprite--)
                    {
                        int radius = sprite == 1 ? 300 : 700;
                        short Scatter(float value) => (short)((short)value + context.NextCrt() % (radius * 2) - radius);
                        Vector3 center = joint(target, 0);
                        Ff7BattleBraverPoint point = new(Scatter(center.X), Scatter(center.Y), Scatter(center.Z));
                        pass.Allocate(new Ff7BattlePrimaryBigWaveLayer(sprite, point, Sewer: controller.Sewer) { Owner = controller.Owner });
                    }
                }
            }
            if (age == 40)
            {
                pass.ContactMask(controller.Targets);
            }
            return age == 59 ? null : controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryBigWaveLayer layer = (Ff7BattlePrimaryBigWaveLayer)callback;
        if (layer.Resource == 2)
        {
            int intensity = age < 4 ? age * 32 : 128 - Math.Max(0, age - 43) * 16;
            pass.Emit(new Ff7BattlePrimaryBigWaveDraw(intensity == 128 ? 2 : 3, age, Direction: layer.Direction, Brightness: ExpandEffectBrightness(intensity), Sewer: layer.Sewer));
            return age == 49 ? null : layer with { Age = age + 1 };
        }
        pass.Emit(new Ff7BattlePrimaryBigWaveDraw(layer.Resource, age, layer.Position, Sewer: layer.Sewer));
        return age == (layer.Resource == 1 ? 7 : 11) ? null : layer with { Age = age + 1 };
    }
}
