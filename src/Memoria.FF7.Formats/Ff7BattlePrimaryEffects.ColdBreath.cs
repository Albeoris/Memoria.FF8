using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleColdBreathFlake(short X, short Y);
public sealed record Ff7BattleColdBreathState(ImmutableArray<Ff7BattleColdBreathFlake> Flakes, int LastTarget, int Drift = 0, int Snow = 0, int Fog = 0, int Yaw = 0, Ff7BattleSearchScopeBasis? Aim = null);
public sealed record Ff7BattlePrimaryColdBreathController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryColdBreathLayer(int Resource, Ff7BattleBraverPoint Position, int Length = 0, Ff7BattleBraverPoint? Step = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryColdBreathDraw(int Resource, Ff7BattleBraverPoint Position, byte Weight, Ff7BattleSearchScopeBasis? Basis = null, int Scale = 4096, int Drift = 0, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<Ff7BattleColdBreathFlake> Flakes = default) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleColdBreath(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null) { ColdBreath = new([], BitOperations.Log2(targets)), StageRed = 0, StageGreen = 0, StageBlue = 0 };
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.ColdBreath, targets, 4, Source: source) { Owner = owner });
        pass.FadeTo(4096, 5);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeColdBreathTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Cold Breath requires the source and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 8));
        Ff7BattleBraverPoint destination = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryColdBreathController(target, origin, destination) { Owner = group.Owner });

        // All active emitters read the latest target's shared particle field.
        ImmutableArray<Ff7BattleColdBreathFlake>.Builder flakes = ImmutableArray.CreateBuilder<Ff7BattleColdBreathFlake>(400);
        for (int i = 0; i < 400; i++)
        {
            flakes.Add(new((short)(context.NextCrt() % 320), (short)(context.NextCrt() % 160)));
        }
        pass.ColdBreath = pass.ColdBreath! with { Flakes = flakes.MoveToImmutable(), Drift = 0 };
    }

    private static Ff7BattlePrimaryCallback? ExecuteColdBreath(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        Ff7BattleColdBreathState shared = pass.ColdBreath ?? throw new InvalidOperationException("FFVII Cold Breath lost its shared particle field.");
        if (callback is Ff7BattlePrimaryColdBreathController controller)
        {
            if (age == 0)
            {
                Ff7BattleBraverPoint from = controller.Origin;
                Ff7BattleBraverPoint to = controller.Destination;
                Ff7BattleBraverPoint delta = new((short)(to.X - from.X), (short)(to.Y - from.Y), (short)(to.Z - from.Z));
                int yaw = (int)((double)(float)Math.Atan2(to.X - from.X, to.Z - from.Z) * (180 / Math.PI) * 11.377778f);
                pass.ColdBreath = shared with { Yaw = yaw, Aim = Ff7BattleSearchScopeEffect.AimFromDirection(delta) };
                int distance = (short)(int)Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y + delta.Z * delta.Z);
                pass.Allocate(new Ff7BattlePrimaryColdBreathLayer(4, from) { Owner = controller.Owner });
                pass.Allocate(new Ff7BattlePrimaryColdBreathLayer(0, from, (short)(distance * 5376 / 2800)) { Owner = controller.Owner });
            }
            if (age == 8)
            {
                pass.Allocate(new Ff7BattlePrimaryColdBreathLayer(2, new(-100, -100, 2000)) { Owner = controller.Owner });
                pass.PositionedSounds.Add(new(176, -1, 64));
                pass.HideScene = true;
            }
            if (age is 15 or 20 or 25)
            {
                int angle = shared.Yaw + 2048;
                short dx = (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 60 >> 12);
                short dz = (short)(Ff7BattleSearchScopeEffect.Sine(angle + 1024) * 60 >> 12);
                Ff7BattleBraverPoint end = controller.Destination;
                Ff7BattleBraverPoint start = new((short)(end.X - dx * 10), (short)(end.Y + 400), (short)(end.Z - dz * 10));
                pass.Allocate(new Ff7BattlePrimaryColdBreathLayer(1, start, Step: new(dx, 40, dz)) { Owner = controller.Owner });
            }
            if (age == 45)
            {
                pass.Contact(controller.Target);
                pass.PositionedSounds.Add(new(149, controller.Target, 64));
            }
            if (age is >= 42 and < 49)
            {
                Ff7BattlePrimaryContext context = pass.Context!;
                Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Cold Breath requires the selected actor joint.");
                short Scatter(float value) => (short)((short)value + context.NextCrt() % 1000 - 500);
                for (int i = 0; i < 2; i++)
                {
                    Vector3 center = joint(controller.Target, 0);
                    Ff7BattleBraverPoint point = new(Scatter(center.X), Scatter(center.Y), Scatter(center.Z));
                    pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.ColdBreath, point, 3));
                }
            }
            if (age == 64)
            {
                pass.HideScene = false;
                pass.FadeTo(0, 10);
                if (controller.Target == shared.LastTarget)
                {
                    pass.ColdBreath = null;
                }
                return null;
            }
            return controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryColdBreathLayer layer = (Ff7BattlePrimaryColdBreathLayer)callback;
        Ff7BattleBraverPoint position = layer.Position;
        switch (layer.Resource)
        {
            case 0:
                Ff7BattleSearchScopeBasis local = Ff7BattleEffectMatrix.RotateXyz(new(-1024, (short)(age * 128), 0));
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(local, shared.Aim!);
                int width = 24000 - age * 800;
                pass.Emit(new Ff7BattlePrimaryColdBreathDraw(0, position, ExpandEffectBrightness(age * 6), Ff7BattleEffectMatrix.Scale(basis, width, layer.Length, width)));
                return age == 29 ? null : layer with { Age = age + 1 };
            case 1:
                byte weight = Ff7BattleStageFade.Alpha((short)(Math.Max(0, age - 12) * 512));
                pass.Emit(new Ff7BattlePrimaryColdBreathDraw(1, position, weight, Scale: age * 480));
                return age == 19 ? null : layer with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(position, layer.Step!) };
            case 2:
                pass.Emit(new Ff7BattlePrimaryColdBreathDraw(2, position, ExpandEffectBrightness((byte)(shared.Fog << 4)), Scale: 3072));
                pass.ColdBreath = shared with { Fog = shared.Fog + (age < 8 ? 1 : age > 37 ? -1 : 0) };
                return age == 44 ? null : layer with { Age = age + 1, Position = new((short)(position.X + 4), (short)(position.Y + 4), position.Z) };
            case 4:
                pass.Emit(new Ff7BattlePrimaryColdBreathDraw(4, position, (byte)(shared.Snow << 4), Drift: shared.Drift, Flakes: shared.Flakes));
                pass.ColdBreath = shared with { Snow = shared.Snow + (age < 8 ? 1 : age > 42 ? -1 : 0), Drift = shared.Drift + 1 };
                return age == 49 ? null : layer with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Cold Breath callback.");
        }
    }
}
