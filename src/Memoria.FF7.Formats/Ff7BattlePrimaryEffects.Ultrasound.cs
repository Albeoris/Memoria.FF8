using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryUltrasoundController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryUltrasoundLayer(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Step, Ff7BattleSearchScopeBasis? Aim = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryUltrasoundDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis UltrasoundTilt = Ff7BattleEffectMatrix.RotateYxz(new(1024, 0, 0));

    public static Ff7BattlePrimaryState ScheduleUltrasound(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Ultrasound, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeUltrasoundTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Ultrasound requires source and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 8));
        Ff7BattleBraverPoint destination = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryUltrasoundController(target, origin, destination) { Owner = group.Owner });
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
                Ff7BattleBraverPoint step = new((short)((end.X - start.X) / 20), (short)((end.Y - start.Y) / 20), (short)((end.Z - start.Z) / 20));
                Ff7BattleSearchScopeBasis aim = Ff7BattleEffectMatrix.Compose(UltrasoundTilt, Ff7BattleSearchScopeEffect.AimFromDirection(step));
                pass.Allocate(new Ff7BattlePrimaryUltrasoundLayer(start, step, aim) { Owner = controller.Owner });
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
            pass.Emit(new Ff7BattlePrimaryUltrasoundDraw(0, layer.Position, age, Ff7BattleEffectMatrix.Scale(basis, scale, scale, scale)));
        }
        else
        {
            pass.Emit(new Ff7BattlePrimaryUltrasoundDraw(1, layer.Position, age));
        }
        int last = layer.Aim is null ? 5 : 19;
        return age == last ? null : layer with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(layer.Position, layer.Step) };
    }
}
