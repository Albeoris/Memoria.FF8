using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryLife2Controller(ushort Targets, Ff7BattleBraverPoint Position, short Yaw, bool Descending) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleLife2Tint(int Slot, ushort Transparency, byte Red, byte Green, byte Blue);
public sealed record Ff7BattlePrimaryLife2Fade(ushort Targets, ImmutableArray<Ff7BattleLife2Tint> Saved) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryLife2Angel(Ff7BattleBraverPoint Origin, short Yaw, short Step) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryLife2Mesh(Ff7BattleBraverPoint Position, int Width, int Expansion, int Height, int Contraction, bool Descending) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryLife2Spark(Ff7BattleBraverPoint Position, short Step, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryLife2MeshDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryLife2SparkDraw(Ff7BattleBraverPoint Position, int Scale, byte Brightness) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static void InitializeLife2(Ff7BattlePrimaryReviveInitializer initializer, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Life2 requires the actor geometry.");
        bool group = BitOperations.PopCount(initializer.Targets) > 1;
        int anchor = group ? initializer.Source : BitOperations.TrailingZeroCount(initializer.Targets);
        Vector3 point = group
            ? context.TargetMaskCenter?.Invoke(initializer.Targets) ?? throw new InvalidOperationException("FFVII Life2 requires the selected actor roots.")
            : context.JointPoint?.Invoke(anchor, 0) ?? throw new InvalidOperationException("FFVII Life2 requires the target joint.");
        Vector3 root = context.ActorRoot?.Invoke(anchor) ?? throw new InvalidOperationException("FFVII Life2 requires the actor root height.");
        bool descending = !group && initializer.Heartless;
        Ff7BattleBraverPoint position = new((short)point.X, (short)((int)root.Y - (descending ? 2560 : 0)), (short)point.Z);
        pass.Allocate(new Ff7BattlePrimaryLife2Controller(initializer.Targets, position, context.ActorRotation(anchor).Y, descending) { Owner = initializer.Owner });

        ushort models = context.ModelMask ?? throw new InvalidOperationException("FFVII Life2 requires the actor model slots.");
        ImmutableArray<Ff7BattleLife2Tint>.Builder saved = ImmutableArray.CreateBuilder<Ff7BattleLife2Tint>(BitOperations.PopCount(models));
        while (models != 0)
        {
            int slot = BitOperations.TrailingZeroCount(models);
            Ff7BattleActorModelModifiers actor = pass.ReadActorModel(slot);
            saved.Add(new(slot, actor.Transparency, actor.Red, actor.Green, actor.Blue));
            models &= (ushort)(models - 1);
        }
        pass.Allocate(new Ff7BattlePrimaryLife2Fade(initializer.Targets, saved.MoveToImmutable()) { Owner = initializer.Owner });
    }

    private static Ff7BattlePrimaryLife2Controller? AdvanceLife2Controller(Ff7BattlePrimaryLife2Controller controller, PrimaryPass pass)
    {
        int age = controller.Age;
        bool group = BitOperations.PopCount(controller.Targets) > 1;
        if (age is >= 10 and <= 32 && age % 3 == 0)
        {
            int scale = group ? 8192 : 4096;
            int height = scale / 3 * 2;
            pass.Allocate(new Ff7BattlePrimaryLife2Mesh(controller.Position, scale >> 1, scale >> 3, height, height >> 3, controller.Descending) { Owner = controller.Owner });
        }
        if (age is >= 24 and <= 38)
        {
            Func<int> random = pass.Context!.NextCrt;
            int radius = group ? 1400 : 700;
            int count = group ? 5 : 4;
            Ff7BattleBraverPoint origin = controller.Position;
            for (int i = 0; i < count; i++)
            {
                short x = (short)(origin.X + random() % (2 * radius) - radius);
                int vertical = random() % 233;
                short y = (short)(origin.Y + (controller.Descending ? vertical + 100 : -vertical));
                short z = (short)(origin.Z + random() % (2 * radius) - radius);
                int scale = 1365 * (random() % 3072 + 2048) >> 12;
                short step = (short)(controller.Descending ? random() % 100 + 90 : -(random() % 120 + 100));
                pass.Allocate(new Ff7BattlePrimaryLife2Spark(new(x, y, z), step, scale) { Owner = controller.Owner });
            }
        }
        if (age == 28)
        {
            Ff7BattleBraverPoint origin = controller.Position;
            if (controller.Descending)
            {
                origin = origin with { Y = (short)(origin.Y + 512) };
            }
            pass.Allocate(new Ff7BattlePrimaryLife2Angel(origin, controller.Yaw, controller.Descending ? (short)60 : (short)-80) { Owner = controller.Owner });
        }
        if (age == 60)
        {
            pass.ContactMask(controller.Targets);
        }
        return age == 75 ? null : controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryLife2Fade? AdvanceLife2Fade(Ff7BattlePrimaryLife2Fade fade, PrimaryPass pass)
    {
        int age = fade.Age;
        pass.StageRed = 0;
        pass.StageGreen = 0;
        pass.StageBlue = 0;
        pass.StageTransparency = (short)(age < 10 ? age * 409 : age < 67 ? 4096 : 4096 - ((age - 67) << 9));
        foreach (Ff7BattleLife2Tint saved in fade.Saved)
        {
            bool target = (fade.Targets & 1 << saved.Slot) != 0;
            if (age is >= 10 and < 75 && !(target ? age is >= 38 and <= 56 : age >= 67))
            {
                continue;
            }
            Ff7BattleActorModelModifiers actor = pass.ReadActorModel(saved.Slot);
            Ff7BattleActorModelModifiers updated = age switch
            {
                0 => actor with { Transparency = 0, Red = 0, Green = 0, Blue = 0 },
                < 10 => actor with { Transparency = (ushort)pass.StageTransparency },
                75 => actor with { Transparency = saved.Transparency, Red = saved.Red, Green = saved.Green, Blue = saved.Blue },
                _ => actor with { Transparency = target ? (ushort)(4096 - (age - 38) * 227) : (ushort)pass.StageTransparency }
            };
            pass.WriteActorModel(new(saved.Slot, updated));
        }
        return age == 75 ? null : fade with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryLife2Angel? AdvanceLife2Angel(Ff7BattlePrimaryLife2Angel angel, PrimaryPass pass)
    {
        int age = angel.Age;
        if (age is >= 2 and <= 27)
        {
            int movement = Math.Min(14, age - 2) * (angel.Step >> 1) + Math.Max(0, age - 16) * angel.Step;
            Ff7BattleBraverPoint position = angel.Origin with { Y = (short)(angel.Origin.Y + movement) };
            if (age == 27)
            {
                pass.SecondaryCallbacks.Add(new Ff7BattleReviveFade(position, angel.Yaw, angel.Step));
            }
            else
            {
                pass.Emit(new Ff7BattlePrimaryReviveModelDraw(position, angel.Yaw, age - 2));
            }
        }
        return age == 42 ? null : angel with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryLife2Mesh? AdvanceLife2Mesh(Ff7BattlePrimaryLife2Mesh mesh, PrimaryPass pass)
    {
        short width = (short)mesh.Width;
        short height = (short)mesh.Height;
        short depth = width;
        if (!mesh.Descending)
        {
            height = (short)-height;
            depth = (short)-depth;
        }
        Ff7BattleSearchScopeBasis basis = new(new(width, 0, 0), new(0, height, 0), new(0, 0, depth));
        pass.Emit(new Ff7BattlePrimaryLife2MeshDraw(mesh.Position, basis, ExpandEffectBrightness(128 - Math.Max(0, mesh.Age - 2) * 16)));
        return mesh.Age == 10 ? null : mesh with
        {
            Age = mesh.Age + 1,
            Width = mesh.Width + mesh.Expansion,
            Height = Math.Max(0, mesh.Height - mesh.Contraction),
            Contraction = mesh.Contraction - (mesh.Contraction >> 4)
        };
    }

    private static Ff7BattlePrimaryLife2Spark? AdvanceLife2Spark(Ff7BattlePrimaryLife2Spark spark, PrimaryPass pass)
    {
        pass.Emit(new Ff7BattlePrimaryLife2SparkDraw(spark.Position, spark.Scale, ExpandEffectBrightness(128 - 6 * spark.Age)));
        return spark.Age == 16 ? null : spark with
        {
            Age = spark.Age + 1,
            Position = spark.Position with { Y = (short)(spark.Position.Y + spark.Step) },
            Step = (short)(spark.Step - (spark.Step >> 4))
        };
    }
}
