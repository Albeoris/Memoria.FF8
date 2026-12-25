using System.Collections.Immutable;

namespace Memoria.FF7.Formats;

public enum Ff7BattleBetaPart
{
    Flash,
    Lower,
    Upper,
    Sparks
}

public readonly record struct Ff7BattleBetaVector(Ff7BattleBraverPoint Center, Ff7BattleBraverPoint Velocity);
public sealed record Ff7BattleBetaField(ImmutableArray<Ff7BattleBetaVector> Vectors);
public readonly record struct Ff7BattleBetaSpark(short X, short Y, short Z, byte Divisor, byte Life = 0, short PreviousX = 0, short PreviousY = 0, short PreviousZ = 0, bool Drawn = false);
public sealed record Ff7BattlePrimaryBetaController(ushort Targets, ImmutableArray<Ff7BattleBetaSpark> Sparks, Ff7BattleBraverPoint? Center = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBetaLayer(Ff7BattleBetaPart Part, Ff7BattleBraverPoint Center, ImmutableArray<Ff7BattleBetaSpark> Sparks, int LastIndex = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBetaDraw(Ff7BattleBetaPart Part, Ff7BattleBraverPoint Center, ImmutableArray<Ff7BattleBetaSpark> Sparks, byte Weight, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBeta(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryBetaController(targets, []) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteBeta(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryBetaController controller)
        {
            return AdvanceBetaController(controller, pass);
        }

        Ff7BattlePrimaryBetaLayer layer = (Ff7BattlePrimaryBetaLayer)callback;
        int age = layer.Age;
        if (layer.Part == Ff7BattleBetaPart.Sparks)
        {
            return AdvanceBetaSparks(layer, pass);
        }
        if (layer.Part == Ff7BattleBetaPart.Flash)
        {
            int intensity = Math.Min(65535, (age + 1) * (65536 / 10)) - Math.Max(0, age - 13) * (65535 / 36);
            if (intensity <= 0)
            {
                return null;
            }
            pass.Emit(new Ff7BattlePrimaryBetaDraw(layer.Part, layer.Center, [], (byte)(intensity >> 8)));
            return layer with { Age = age + 1 };
        }

        bool upper = layer.Part == Ff7BattleBetaPart.Upper;
        int height = (3840 << 12) / (upper ? 2400 : 2200);
        int width = height + height / 3;
        short yaw = (short)(age * (upper ? -12 : -16));
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(new(0, yaw, 0)), width, height, width);
        byte weight = ExpandEffectBrightness(128 - Math.Max(0, age - 42) * 16);
        pass.Emit(new Ff7BattlePrimaryBetaDraw(layer.Part, layer.Center, [], weight, basis));
        return age == 50 ? null : layer with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceBetaController(Ff7BattlePrimaryBetaController controller, PrimaryPass pass)
    {
        if (controller.Center is null)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(context.TargetMaskCenter?.Invoke(controller.Targets) ?? throw new InvalidOperationException("FFVII Beta requires selected actor bounds."));
            ImmutableArray<Ff7BattleBetaSpark>.Builder sparks = ImmutableArray.CreateBuilder<Ff7BattleBetaSpark>(120);
            for (int i = 0; i < 120; i++)
            {
                int x = Scatter(center.X);
                int z = Scatter(center.Z);
                int y = -(context.NextCrt() % 3000);
                int divisor = 86 + (x & 15) + (z & 15) + ((y & 3) << 4);
                sparks.Add(new((short)x, (short)y, (short)z, (byte)divisor));
            }
            pass.BetaOffset = pass.BetaOffset is null ? center : Ff7BattleEffectMatrix.Add(pass.BetaOffset, center);
            pass.Allocate(controller with { Center = center, Sparks = sparks.MoveToImmutable() });
            return null;

            int Scatter(int origin)
            {
                int value = origin + context.NextCrt() % 8000 - 4000;
                if (Math.Abs(value) < 800)
                {
                    value += value > 0 ? 800 : -800;
                }
                return value;
            }
        }

        int age = controller.Age;
        if (age == 0)
        {
            pass.Allocate(new Ff7BattlePrimaryBetaLayer(Ff7BattleBetaPart.Flash, controller.Center, []) { Owner = controller.Owner });
        }
        if (age == 14)
        {
            pass.Allocate(new Ff7BattlePrimaryBetaLayer(Ff7BattleBetaPart.Lower, controller.Center, []) { Owner = controller.Owner });
            pass.Allocate(new Ff7BattlePrimaryBetaLayer(Ff7BattleBetaPart.Upper, controller.Center with { Y = -2500 }, []) { Owner = controller.Owner });
            pass.Allocate(new Ff7BattlePrimaryBetaLayer(Ff7BattleBetaPart.Sparks, controller.Center, controller.Sparks) { Owner = controller.Owner });
            controller = controller with { Sparks = [] };
            pass.StageRed = 0;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
        }
        if (age == 60)
        {
            pass.ContactMask(controller.Targets);
        }
        pass.StageTransparency = (short)(age < 64 ? Math.Clamp(age - 14, 0, 19) * 204 : 4096 - (age - 64) * 512);
        return age == 72 ? null : controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceBetaSparks(Ff7BattlePrimaryBetaLayer layer, PrimaryPass pass)
    {
        Ff7BattleBetaField field = pass.Context?.BetaField?.Invoke() ?? throw new InvalidOperationException("FFVII Beta requires its directional field.");
        Ff7BattleBraverPoint offset = pass.BetaOffset ?? throw new InvalidDataException("FFVII Beta lost its field offset.");
        ImmutableArray<Ff7BattleBetaSpark>.Builder next = ImmutableArray.CreateBuilder<Ff7BattleBetaSpark>(layer.Sparks.Length);
        int lastIndex = layer.LastIndex;
        int active = 0;
        for (int i = 0; i < layer.Sparks.Length; i++)
        {
            Ff7BattleBetaSpark spark = layer.Sparks[i];
            if (spark.Life > 0)
            {
                int minimum = int.MaxValue;
                int previous = lastIndex;
                // The native scan retains the previous minimum, not the second closest vector.
                for (int index = 0; index < field.Vectors.Length; index++)
                {
                    Ff7BattleBraverPoint point = field.Vectors[index].Center;
                    int distance = Math.Abs(spark.X - (short)(point.X + offset.X)) + Math.Abs(spark.Y - (short)(point.Y + offset.Y)) + Math.Abs(spark.Z - (short)(point.Z + offset.Z));
                    if (distance < minimum)
                    {
                        previous = lastIndex;
                        lastIndex = index;
                        minimum = distance;
                    }
                }
                Ff7BattleBraverPoint velocity = field.Vectors[lastIndex].Velocity;
                Ff7BattleBraverPoint secondary = field.Vectors[previous].Velocity;
                short Move(int position, int speed, int extra) => (short)(position + speed / spark.Divisor + (extra >> 1) / spark.Divisor);
                next.Add(new(Move(spark.X, velocity.X, secondary.X), Move(spark.Y, velocity.Y, secondary.Y), Move(spark.Z, velocity.Z, secondary.Z), spark.Divisor, (byte)(spark.Life - 1), spark.X, spark.Y, spark.Z, true));
                active++;
            }
            else if (i / 10 == layer.Age)
            {
                next.Add(spark with { Life = (byte)(34 + (pass.Context!.NextCrt() & 7)) });
            }
            else
            {
                next.Add(spark with { Drawn = false });
            }
        }
        ImmutableArray<Ff7BattleBetaSpark> sparks = next.MoveToImmutable();
        if (active > 0)
        {
            pass.Emit(new Ff7BattlePrimaryBetaDraw(layer.Part, layer.Center, sparks, 255));
        }
        return layer.Age == 54 ? null : layer with { Age = layer.Age + 1, Sparks = sparks, LastIndex = lastIndex };
    }
}
