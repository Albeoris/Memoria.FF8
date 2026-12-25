using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleShieldPart
{
    Fragments,
    Shell,
    Spin,
    Flash
}

public sealed record Ff7BattlePrimaryShieldController(int Target, Ff7BattleBraverPoint? Position = null, int Scale = 0, int SpinScale = 0, ImmutableArray<ushort> Distances = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShieldLayer(Ff7BattleShieldPart Part, Ff7BattleBraverPoint Position, int Scale, ImmutableArray<ushort> Distances, BattleRotationWords Spin = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShieldDraw(Ff7BattleShieldPart Part, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, int Frame, byte Weight, ImmutableArray<ushort> Distances) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public const int ShieldTriangles = 256;

    public static Ff7BattlePrimaryState ScheduleShield(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryShieldController(BitOperations.TrailingZeroCount(targets), Distances: []) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteShield(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryShieldController controller)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            if (controller.Position is null)
            {
                Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Shield requires its original target joint.");
                Ff7BattleBraverPoint position = Ff7BattleBraverPoint.At(joint(controller.Target, 0));
                int radius = Math.Min(1900, context.UnscaledRadius(controller.Target) + 288);
                ImmutableArray<ushort>.Builder distances = ImmutableArray.CreateBuilder<ushort>(ShieldTriangles);
                for (int i = 0; i < ShieldTriangles; i++)
                {
                    distances.Add((ushort)(1000 + context.NextCrt() % 4000));
                }
                pass.Allocate(controller with { Position = position, Scale = radius * 4096 / 1000, SpinScale = (radius + 576) * 4096 / 425, Distances = distances.MoveToImmutable() });
                return null;
            }
            switch (controller.Age)
            {
                case 1:
                    pass.Allocate(new Ff7BattlePrimaryShieldLayer(Ff7BattleShieldPart.Fragments, controller.Position, controller.Scale, controller.Distances) { Owner = controller.Owner });
                    return controller with { Age = 2, Distances = [] };
                case 14:
                    pass.Allocate(new Ff7BattlePrimaryShieldLayer(Ff7BattleShieldPart.Flash, controller.Position, 0, []) { Owner = controller.Owner });
                    break;
                case 15:
                    BattleRotationWords spin = new((short)(42 + context.NextCrt() % 16), (short)(8 + context.NextCrt() % 8), (short)(32 + context.NextCrt() % 24));
                    pass.Allocate(new Ff7BattlePrimaryShieldLayer(Ff7BattleShieldPart.Spin, controller.Position, controller.SpinScale, [], spin) { Owner = controller.Owner });
                    break;
                case 32:
                    pass.Contact(controller.Target);
                    break;
                case 44:
                    return null;
            }
            return controller with { Age = controller.Age + 1 };
        }

        Ff7BattlePrimaryShieldLayer layer = (Ff7BattlePrimaryShieldLayer)callback;
        int age = layer.Age;
        if (layer.Part == Ff7BattleShieldPart.Flash)
        {
            int intensity = 65535 - Math.Max(0, age - 1) * (65535 / 3);
            if (intensity <= 0)
            {
                return null;
            }
            pass.Emit(new Ff7BattlePrimaryDispelDraw(Ff7BattleDispelPart.Flash, layer.Position, null, 0, age, (byte)(intensity >> 8), []));
            return layer with { Age = age + 1 };
        }

        bool spinning = layer.Part == Ff7BattleShieldPart.Spin;
        BattleRotationWords angles = spinning ? new((short)(age * layer.Spin.X), (short)(16 + age * layer.Spin.Y), (short)(4 + age * layer.Spin.Z)) : default;
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(angles), layer.Scale, layer.Scale, layer.Scale);
        Ff7BattleShieldPart part = !spinning && age >= 12 ? Ff7BattleShieldPart.Shell : layer.Part;
        byte weight = part switch
        {
            Ff7BattleShieldPart.Fragments => ExpandEffectBrightness(age < 8 ? age * 15 : 128),
            Ff7BattleShieldPart.Shell => 255,
            Ff7BattleShieldPart.Spin => Ff7BattleStageFade.Alpha((short)(Math.Max(0, age - 12) * 341)),
            _ => throw new InvalidDataException("Unknown FFVII Shield layer.")
        };
        pass.Emit(new Ff7BattlePrimaryShieldDraw(part, layer.Position, basis, age, weight, layer.Distances));
        return age == (spinning ? 24 : 14) ? null : layer with { Age = age + 1, Distances = age == 11 ? [] : layer.Distances };
    }
}
