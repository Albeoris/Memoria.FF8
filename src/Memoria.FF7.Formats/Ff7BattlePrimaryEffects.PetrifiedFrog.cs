using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryPetrifiedFrogController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Delta, short Radius) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPetrifiedFrogBeam(Ff7BattleBraverPoint Origin, short Length, int Index) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPetrifiedFrogGlow(Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPetrifiedFrogSprite(Ff7BattleBraverPoint Position, int Resource) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPetrifiedFrogModelDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Alpha) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryPetrifiedFrogSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis PetrifiedFrogDisc = Ff7BattleEffectMatrix.RotateYxz(new(-1024, 0, 0));

    public static Ff7BattlePrimaryState SchedulePetrifiedFrog(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null) { PetrifiedFrogCounter = 0, StageRed = 24, StageGreen = 16, StageBlue = 0 };
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.PetrifiedFrog, targets, 4, Source: source) { Owner = owner });
        pass.FadeTo(4096, 10);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializePetrifiedFrogTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Petrified Frog requires source and target joints.");
        Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(joint(group.Source, 9));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        short radius = (short)(context.UnscaledRadius(target) + 200);
        if (radius <= 0)
        {
            throw new InvalidDataException("FFVII Petrified Frog requires a positive target radius.");
        }
        Ff7BattleBraverPoint delta = new((short)(end.X - source.X), (short)(end.Y - source.Y), (short)(end.Z - source.Z));
        pass.PetrifiedFrogAim = Ff7BattleSearchScopeEffect.AimFromDirection(delta);
        pass.Allocate(new Ff7BattlePrimaryPetrifiedFrogController(target, source, delta, radius) { Owner = group.Owner });
        pass.PositionedSounds.Add(new(98, group.Source, 64));
    }

    private static Ff7BattlePrimaryCallback? ExecutePetrifiedFrog(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryPetrifiedFrogController controller:
                AdvancePetrifiedFrog(pass, controller);
                return age == 79 ? null : controller with { Age = age + 1 };
            case Ff7BattlePrimaryPetrifiedFrogBeam beam:
                AdvancePetrifiedFrogBeam(pass, beam);
                return age == 31 ? null : beam with { Age = age + 1 };
            case Ff7BattlePrimaryPetrifiedFrogGlow glow:
                int scale = 1024 + age * 1000;
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(PetrifiedFrogDisc, scale, scale, scale);
                pass.Emit(new Ff7BattlePrimaryPetrifiedFrogModelDraw(2, glow.Position, basis, Ff7BattleStageFade.Alpha((short)(age << 8))));
                return age == 14 ? null : glow with { Age = age + 1 };
            case Ff7BattlePrimaryPetrifiedFrogSprite sprite:
                pass.Emit(new Ff7BattlePrimaryPetrifiedFrogSpriteDraw(sprite.Resource, sprite.Position, age));
                if (sprite.Resource == 3 && age == 7)
                {
                    return sprite with { Resource = 4, Age = 0 };
                }
                return age == 11 ? null : sprite with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Petrified Frog callback.");
        }
    }

    private static void AdvancePetrifiedFrog(PrimaryPass pass, Ff7BattlePrimaryPetrifiedFrogController controller)
    {
        int age = controller.Age;
        if (age == 0)
        {
            Ff7BattleBraverPoint delta = controller.Delta;
            short length = (short)(int)Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y + delta.Z * delta.Z);
            for (int i = 0; i < 4; i++)
            {
                pass.Allocate(new Ff7BattlePrimaryPetrifiedFrogBeam(controller.Origin, length, i) { Owner = controller.Owner });
            }
        }
        if (age == 35)
        {
            Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(pass.Context!.JointPoint!(controller.Target, 0));
            pass.Allocate(new Ff7BattlePrimaryPetrifiedFrogGlow(point) { Owner = controller.Owner });
        }
        if (age == 45)
        {
            pass.PositionedSounds.Add(new(308, controller.Target, 64));
        }
        if (age is >= 45 and < 65)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            Func<int> random = context.NextCrt;
            for (int i = 0; i < 5; i++)
            {
                Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(context.JointPoint!(controller.Target, 0));
                Ff7BattleBraverPoint local = new(0, (short)(random() % controller.Radius), 0);
                BattleRotationWords rotation = new((short)(random() & 4095), 0, (short)(random() & 4095));
                Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(local, Ff7BattleEffectMatrix.RotateYxz(rotation));
                pass.Allocate(new Ff7BattlePrimaryPetrifiedFrogSprite(Ff7BattleEffectMatrix.Add(point, offset), 5) { Owner = controller.Owner });
            }
        }
        if (age == 50)
        {
            pass.Contact(controller.Target);
        }
        if (age == 79)
        {
            pass.FadeTo(0, 10);
        }
    }

    private static void AdvancePetrifiedFrogBeam(PrimaryPass pass, Ff7BattlePrimaryPetrifiedFrogBeam beam)
    {
        Ff7BattleSearchScopeBasis aim = pass.PetrifiedFrogAim ?? throw new InvalidDataException("FFVII Petrified Frog lost its shared aim.");
        int sign = beam.Index < 2 ? -1 : 1;
        short pitch = (short)(Ff7BattleSearchScopeEffect.Sine(beam.Age << 8) / 40 * sign);
        short yaw = (short)((Ff7BattleSearchScopeEffect.Sine(beam.Age << 7) >> 5) * sign);
        bool inner = (beam.Index & 1) == 0;
        short transparency = (short)(4096 - pass.PetrifiedFrogCounter * (inner ? 96 : 32));
        Ff7BattleSearchScopeBasis local = Ff7BattleEffectMatrix.RotateYxz(new((short)(pitch - 1024), yaw, 0));
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.Compose(local, aim), 12288, (short)(beam.Length * 5376 / 2800), 12288);
        pass.Emit(new Ff7BattlePrimaryPetrifiedFrogModelDraw(inner ? 1 : 0, beam.Origin, basis, Ff7BattleStageFade.Alpha(transparency)));
        if (inner)
        {
            Ff7BattleSearchScopeBasis direction = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateYxz(new(pitch, yaw, 0)), aim);
            Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(0, 0, beam.Length), direction);
            pass.Allocate(new Ff7BattlePrimaryPetrifiedFrogSprite(Ff7BattleEffectMatrix.Add(beam.Origin, offset), 3) { Owner = beam.Owner });
        }
        if (beam.Age < 8)
        {
            pass.PetrifiedFrogCounter++;
        }
        if (beam.Age > 24)
        {
            pass.PetrifiedFrogCounter--;
        }
    }
}
