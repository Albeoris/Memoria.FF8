namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryAqualungInitializer(ushort Targets) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAqualungController(ushort Targets, Ff7BattleBraverPoint Center) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleAqualungBubble(Ff7BattleBraverPoint Position, int Peak);
public sealed record Ff7BattlePrimaryAqualungPair(Ff7BattleAqualungBubble First, Ff7BattleAqualungBubble Second) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAqualungDraw(Ff7BattleBraverPoint Position, int Scale) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleAqualung(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryAqualungInitializer(targets) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteAqualung(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryAqualungInitializer initializer:
                Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(pass.Context?.TargetMaskCenter?.Invoke(initializer.Targets) ?? throw new InvalidOperationException("FFVII Aqualung requires the selected actor roots."));
                pass.Allocate(new Ff7BattlePrimaryAqualungController(initializer.Targets, center) { Owner = initializer.Owner });
                return null;
            case Ff7BattlePrimaryAqualungController controller:
                int age = controller.Age;
                if (age is >= 2 and <= 32)
                {
                    Func<int> next = pass.Context?.NextCrt ?? throw new InvalidOperationException("FFVII Aqualung requires the battle random stream.");
                    pass.Allocate(new Ff7BattlePrimaryAqualungPair(CreateAqualungBubble(controller.Center, next), CreateAqualungBubble(controller.Center, next)) { Owner = controller.Owner });
                }
                if (age < 8)
                {
                    pass.StageRed = 0;
                    pass.StageGreen = 0;
                    pass.StageBlue = 48;
                }
                if (age == 40)
                {
                    pass.ContactMask(controller.Targets);
                }
                if (age >= 48)
                {
                    pass.StageBlue = 0;
                    pass.StageTransparency = 0;
                    return null;
                }
                pass.StageTransparency = (short)(384 * Math.Min(8, Math.Min(age, 48 - age)));
                return controller with { Age = age + 1 };
            case Ff7BattlePrimaryAqualungPair pair:
                EmitAqualungBubble(pass, pair.First, pair.Age);
                EmitAqualungBubble(pass, pair.Second, pair.Age);
                return pair.Age >= 13 ? null : pair with { Age = pair.Age + 1 };
            default:
                throw new NotSupportedException("FFVII Aqualung callback has no admitted executor.");
        }
    }

    private static Ff7BattleAqualungBubble CreateAqualungBubble(Ff7BattleBraverPoint center, Func<int> next)
    {
        int peak = (2995 * (2048 + (next() & 4095))) >> 12;
        short x = unchecked((short)(center.X + next() % 5120 - 2560));
        short y = (short)-(next() % 2304);
        short z = unchecked((short)(center.Z + next() % 5120 - 2560));
        return new(new(x, y, z), peak);
    }

    private static void EmitAqualungBubble(PrimaryPass pass, Ff7BattleAqualungBubble bubble, int age)
    {
        // The sixth increment is drawn before the exact peak. The last draw retains the division remainder.
        int step = bubble.Peak / 6;
        int scale = age <= 6 ? age * step : bubble.Peak - (age - 7) * step;
        pass.Emit(new Ff7BattlePrimaryAqualungDraw(bubble.Position, scale));
    }
}
