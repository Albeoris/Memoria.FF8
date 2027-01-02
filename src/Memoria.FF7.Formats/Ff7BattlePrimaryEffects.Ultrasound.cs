using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryUltrasoundController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination, bool WarCry = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryUltrasoundLayer(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Step, Ff7BattleSearchScopeBasis? Aim = null, bool WarCry = false, int Scale = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryUltrasoundDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, Ff7BattleSearchScopeBasis? Basis = null, bool WarCry = false, int Scale = 0, byte Weight = 255) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis UltrasoundTilt = Ff7BattleEffectMatrix.RotateYxz(new(1024, 0, 0));

    public static Ff7BattlePrimaryState ScheduleUltrasound(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0, bool warCry = false)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Ultrasound, targets, 4, Source: source, Variant: (byte)(warCry ? 1 : 0)) { Owner = owner });
    }

    private static void InitializeUltrasoundTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Ultrasound requires source and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 8));
        Ff7BattleBraverPoint destination = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryUltrasoundController(target, origin, destination, group.Variant != 0) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteUltrasound(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryUltrasoundController controller)
        {
            Ff7BattleBraverPoint start = controller.Origin;
            Ff7BattleBraverPoint end = controller.Destination;
            if (age < 10)
            {
                Ff7BattleBraverPoint step = Ff7BattleEffectMatrix.ProjectileStep(start, end, 20);
                Ff7BattleSearchScopeBasis aim = Ff7BattleEffectMatrix.Compose(UltrasoundTilt, Ff7BattleSearchScopeEffect.AimFromDirection(step));
                pass.Allocate(new Ff7BattlePrimaryUltrasoundLayer(start, step, aim, controller.WarCry) { Owner = controller.Owner });
            }
            if (controller.WarCry)
            {
                if (age == 20)
                {
                    pass.Allocate(new Ff7BattlePrimaryUltrasoundLayer(end, new(0, 0, 0), WarCry: true) { Owner = controller.Owner });
                }
                if (age is >= 20 and < 28)
                {
                    Func<int> random = pass.Context!.NextCrt;
                    for (int i = 0; i < 2; i++)
                    {
                        Ff7BattleSearchScopeBasis scatter = Ff7BattleEffectMatrix.RotateYxz(new((short)(random() & 4095), (short)(random() & 4095), 0));
                        Ff7BattleBraverPoint velocity = Ff7BattleEffectMatrix.Transform(new(0, 0, 160), scatter);
                        int size = 4096 + (random() & 3) * 1024;
                        pass.Allocate(new Ff7BattlePrimaryUltrasoundLayer(end, velocity, WarCry: true, Scale: size) { Owner = controller.Owner });
                    }
                }
                if (age == 39)
                {
                    pass.ImpactTargets |= (ushort)(1 << controller.Target);
                    pass.TargetReactions.Add(new(controller.Target, false));
                    return null;
                }
                return controller with { Age = age + 1 };
            }
            if (age >= 16)
            {
                int angle = (age - 16) * 512 - 1024;
                short x = (short)(WaveCosine(angle) * 60 >> 12);
                short y = (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 60 >> 12);
                Ff7BattleBraverPoint position = new((short)(end.X + 10 * x), (short)(end.Y + 10 * y), end.Z);
                pass.Allocate(new Ff7BattlePrimaryUltrasoundLayer(position, new(x, y, 0)) { Owner = controller.Owner });
            }
            if (age == 23)
            {
                pass.Contact(controller.Target);
                return null;
            }
            return controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryUltrasoundLayer layer = (Ff7BattlePrimaryUltrasoundLayer)callback;
        if (layer.Aim is { } basis)
        {
            int scale = 2048 + 400 * age;
            pass.Emit(new Ff7BattlePrimaryUltrasoundDraw(0, layer.Position, age, Ff7BattleEffectMatrix.Scale(basis, scale, scale, scale), layer.WarCry));
        }
        else if (layer.WarCry && layer.Scale == 0)
        {
            int scale = 2048 + 600 * age;
            pass.Emit(new Ff7BattlePrimaryUltrasoundDraw(1, layer.Position, age, Ff7BattleEffectMatrix.Scale(WaveTurn, scale, scale, scale), true, Weight: Ff7BattleStageFade.Alpha((short)(age << 8))));
            return age == 14 ? null : layer with { Age = age + 1 };
        }
        else if (layer.WarCry)
        {
            pass.Emit(new Ff7BattlePrimaryUltrasoundDraw(2, layer.Position, 0, WarCry: true, Scale: layer.Scale, Weight: ExpandEffectBrightness(128 - age * 10)));
        }
        else
        {
            pass.Emit(new Ff7BattlePrimaryUltrasoundDraw(1, layer.Position, age));
        }
        int last = layer.Aim is not null ? 19 : layer.WarCry ? 11 : 5;
        return age == last ? null : layer with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(layer.Position, layer.Step) };
    }
}
