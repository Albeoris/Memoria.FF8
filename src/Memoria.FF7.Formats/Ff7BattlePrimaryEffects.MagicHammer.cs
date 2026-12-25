namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryMagicHammerController(int Target, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Orientation, int Step) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryMagicHammerEmitter(Ff7BattleBraverPoint Position, int Radius) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryMagicHammerParticle(Ff7BattleBraverPoint Position, short SpeedX, short SpeedZ, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryMagicHammerDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis? Basis, int Scale, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleMagicHammer(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.MagicHammer, targets, 5) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeMagicHammer(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(context.JointPoint?.Invoke(target, 10) ?? throw new InvalidOperationException("FFVII Magic Hammer requires the selected actor joints."));
        int radius = Math.Min(1900, context.UnscaledRadius(target) + 288);
        Ff7BattleSearchScopeBasis orientation = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(context.ActorRotation(target).Y + 1024), 0));
        Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new((short)(radius * 750 / 650), (short)(-radius * 750 / 900), 0), orientation);
        pass.Allocate(new Ff7BattlePrimaryMagicHammerController(target, Ff7BattleEffectMatrix.Add(point, offset), orientation, (radius << 12) / 750 / 8) { Owner = group.Owner });
        pass.Allocate(new Ff7BattlePrimaryMagicHammerEmitter(point, Math.Min(radius, 1266)) { Owner = group.Owner });
        pass.PositionedSounds.Add(new(164, -1, 64, Point: point));
    }

    private static Ff7BattlePrimaryCallback? ExecuteMagicHammer(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryMagicHammerController hammer:
                int scale = Math.Min(age, 8) * hammer.Step;
                short roll = (short)(-256 * Math.Clamp(age - 10, 0, 4));
                Ff7BattleSearchScopeBasis basis = roll == 0 ? hammer.Orientation : Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateYxz(new(0, 0, roll)), hammer.Orientation);
                pass.Emit(new Ff7BattlePrimaryMagicHammerDraw(hammer.Position, Ff7BattleEffectMatrix.Scale(basis, scale, scale, scale), scale, 0));
                if (age == 16)
                {
                    pass.Contact(hammer.Target);
                }
                return age == 26 ? null : hammer with { Age = age + 1 };
            case Ff7BattlePrimaryMagicHammerEmitter emitter:
                if (age is >= 14 and <= 17)
                {
                    EmitHammerSparks(emitter, pass);
                }
                return age == 26 ? null : emitter with { Age = age + 1 };
            case Ff7BattlePrimaryMagicHammerParticle spark:
                pass.Emit(new Ff7BattlePrimaryMagicHammerDraw(spark.Position, null, spark.Scale, age));
                if (age == 7)
                {
                    return null;
                }
                Ff7BattleBraverPoint position = new((short)(spark.Position.X + spark.SpeedX), spark.Position.Y, (short)(spark.Position.Z + spark.SpeedZ));
                return spark with { Age = age + 1, Position = position };
            default:
                throw new InvalidDataException("Unknown FFVII Magic Hammer callback.");
        }
    }

    private static void EmitHammerSparks(Ff7BattlePrimaryMagicHammerEmitter emitter, PrimaryPass pass)
    {
        int half = emitter.Radius / 2;
        int spread = half / 2;
        int scale = (emitter.Radius << 12) / 350;
        Func<int> random = pass.Context!.NextCrt;
        for (int i = 0; i < 9; i++)
        {
            (short x, _, short z) = Ff7BattleSearchScopeEffect.NormalizeComponents(new(random() % 1200 - 600, 0, random() % 1200 - 600), out _);
            int distance = half - spread + random() % (spread * 2);
            Ff7BattleBraverPoint point = new((short)(emitter.Position.X + (distance * x >> 12)), emitter.Position.Y, (short)(emitter.Position.Z + (distance * z >> 12)));
            int speed = emitter.Radius * 50 / 600 + random() % 32;
            pass.Allocate(new Ff7BattlePrimaryMagicHammerParticle(point, (short)(speed * x >> 12), (short)(speed * z >> 12), scale) { Owner = emitter.Owner });
        }
    }
}
