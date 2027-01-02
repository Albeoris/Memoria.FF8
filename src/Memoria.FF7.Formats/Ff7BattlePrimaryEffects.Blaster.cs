using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleBlasterState(Ff7BattleSearchScopeBasis Aim, short Charge = 0, short Beam = 8, short Orb = 8);
public sealed record Ff7BattlePrimaryBlasterController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBlasterLayer(int Resource, Ff7BattleBraverPoint Position, int Size = 0, Ff7BattleBraverPoint? Step = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBlasterDraw(int Resource, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis? Basis = null, byte Weight = 255, int Frame = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBlaster(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Blaster, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeBlasterTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Blaster requires model joints.");
        Ff7BattleBraverPoint start = Ff7BattleBraverPoint.At(joint(group.Source, 9));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        Ff7BattleSearchScopeBasis aim = Ff7BattleSearchScopeEffect.AimFromDirection(new((short)(end.X - start.X), (short)(end.Y - start.Y), (short)(end.Z - start.Z)));
        pass.Blaster = pass.Blaster is { } shared ? shared with { Aim = aim } : new(aim);
        pass.Allocate(new Ff7BattlePrimaryBlasterController(target, start, end) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteBlaster(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryBlasterController controller)
        {
            AdvanceBlasterController(controller, pass);
            return controller.Age == 79 ? null : controller with { Age = controller.Age + 1 };
        }

        Ff7BattlePrimaryBlasterLayer layer = (Ff7BattlePrimaryBlasterLayer)callback;
        Ff7BattleBlasterState shared = pass.Blaster ?? throw new InvalidDataException("FFVII Blaster lost the shared orientation.");
        int age = layer.Age;
        Ff7BattleBraverPoint point = layer.Position;
        switch (layer.Resource)
        {
            case 0:
                BlasterMesh(pass, 0, point, WaveIdentity, 16384 - age * 800, ExpandEffectBrightness(age * 6));
                return age == 19 ? null : layer with { Age = age + 1 };
            case 1:
                BlasterMesh(pass, 1, point, Ff7BattleEffectMatrix.Compose(WaveTurn, shared.Aim), age * 1500, Ff7BattleStageFade.Alpha((short)(age << 8)));
                return age == 19 ? null : layer with { Age = age + 1 };
            case 2:
                byte charge = Ff7BattleStageFade.Alpha((short)(4096 - (shared.Charge << 9)));
                BlasterMesh(pass, 2, point, WaveIdentity, layer.Size, charge);
                Ff7BattleSearchScopeBasis spin = Ff7BattleEffectMatrix.RotateYxz(new((short)(age << 8), (short)(age << 9), 0));
                BlasterMesh(pass, 3, point, spin, layer.Size, charge);
                if (age <= 8 || age > 22)
                {
                    pass.Blaster = shared with { Charge = (short)(shared.Charge + (age <= 8 ? 1 : -1)) };
                }
                return age == 29 ? null : layer with { Age = age + 1, Size = (short)(layer.Size + (age > 22 ? -1300 : 500)) };
            case 4:
                int distance = layer.Size * Math.Min(age, 6) / 6;
                Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(0, 0, (short)distance), shared.Aim);
                Ff7BattleBraverPoint orb = Ff7BattleEffectMatrix.Add(point, offset);
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.Compose(WaveTurn, shared.Aim), 12288, 12288, 12288);
                byte weight = Ff7BattleStageFade.Alpha((short)(4096 - (shared.Orb << 9)));
                for (int resource = 4; resource <= 6; resource++)
                {
                    pass.Emit(new Ff7BattlePrimaryBlasterDraw(resource, orb, basis, weight));
                }
                if (age < 5)
                {
                    pass.Allocate(new Ff7BattlePrimaryBlasterLayer(7, orb) { Owner = layer.Owner });
                }
                if (age > 6)
                {
                    pass.Blaster = shared with { Orb = (short)(shared.Orb - 2) };
                }
                return age == 9 ? null : layer with { Age = age + 1 };
            case 7:
                if (age > 1)
                {
                    BlasterMesh(pass, 7, point, Ff7BattleEffectMatrix.Compose(WaveTurn, shared.Aim), 8192 - age * 800, Ff7BattleStageFade.Alpha((short)(age * 400)));
                }
                return age == 9 ? null : layer with { Age = age + 1 };
            case 8:
                int scale = Ff7BattleSearchScopeEffect.Sine(age * 51) * 12288 >> 12;
                Ff7BattleSearchScopeBasis field = Ff7BattleEffectMatrix.Scale(WaveIdentity, scale, scale, scale);
                pass.Emit(new Ff7BattlePrimaryBlasterDraw(8, point, field));
                pass.Emit(new Ff7BattlePrimaryBlasterDraw(10 + (age & 7), point, field));
                return age == 39 ? null : layer with { Age = age + 1 };
            case 9:
                int progress = Math.Min(6, age);
                int length = layer.Size * progress / 6;
                Ff7BattleSearchScopeBasis aim = Ff7BattleEffectMatrix.Compose(WaveTurn, shared.Aim);
                byte beam = Ff7BattleStageFade.Alpha((short)(4096 - (shared.Beam << 7)));
                for (int i = 0; i < 2; i++)
                {
                    int width = (16384 - progress * 1024) >> i;
                    pass.Emit(new Ff7BattlePrimaryBlasterDraw(9, point, Ff7BattleEffectMatrix.Scale(aim, width, length, width), beam));
                }
                if (age > 6)
                {
                    pass.Blaster = shared with { Beam = (short)(shared.Beam - 2) };
                }
                return age == 9 ? null : layer with { Age = age + 1 };
            case 18:
                if (age == 2)
                {
                    pass.Emit(new Ff7BattlePrimaryBlasterDraw(18, point));
                    pass.Emit(new Ff7BattlePrimaryBlasterDraw(19, point));
                }
                if (age == 3)
                {
                    pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw(128, 128, 128));
                    return null;
                }
                return layer with { Age = age + 1 };
            case 21:
            case 22:
                pass.Emit(new Ff7BattlePrimaryBlasterDraw(layer.Resource, point, Frame: age));
                if (age == (layer.Resource == 21 ? 7 : 15))
                {
                    return null;
                }
                return layer with { Age = age + 1, Position = layer.Step is { } step ? Ff7BattleEffectMatrix.Add(point, step) : point };
            default:
                throw new InvalidDataException("FFVII Blaster has an unknown layer.");
        }
    }

    private static void BlasterMesh(PrimaryPass pass, int resource, Ff7BattleBraverPoint point, Ff7BattleSearchScopeBasis basis, int size, byte weight)
    {
        pass.Emit(new Ff7BattlePrimaryBlasterDraw(resource, point, Ff7BattleEffectMatrix.Scale(basis, size, size, size), weight));
    }

    private static void AdvanceBlasterController(Ff7BattlePrimaryBlasterController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int owner = controller.Owner;
        Ff7BattleBraverPoint start = controller.Origin;
        Ff7BattleBraverPoint end = controller.Destination;
        if (age is 0 or 4 or 8)
        {
            pass.Allocate(new Ff7BattlePrimaryBlasterLayer(0, start) { Owner = owner });
        }
        if (age == 0)
        {
            pass.Allocate(new Ff7BattlePrimaryBlasterLayer(2, start) { Owner = owner });
        }
        if (age == 30)
        {
            short length = Length(start, end);
            pass.Allocate(new Ff7BattlePrimaryBlasterLayer(9, start, (short)(length * 4608 / 3000)) { Owner = owner });
            pass.Allocate(new Ff7BattlePrimaryBlasterLayer(4, start, length) { Owner = owner });
            pass.Allocate(new Ff7BattlePrimaryBlasterLayer(1, start) { Owner = owner });
            pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw(128, 128, 128));
        }
        if (age == 36)
        {
            pass.Allocate(new Ff7BattlePrimaryBlasterLayer(8, end) { Owner = owner });
            pass.StageRed = 32;
            pass.StageGreen = 0;
            pass.StageBlue = 0;
            pass.FadeTo(4096, 10);
        }
        if (age is > 50 and < 66)
        {
            int angle = age << 9;
            int x = Ff7BattleSearchScopeEffect.Sine(angle) * 800 >> 12;
            int z = WaveCosine(angle) * 800 >> 12;
            Ff7BattleBraverPoint step = new((short)(x >> 2), -100, (short)(z >> 2));
            for (int i = 0; i < 2; i++)
            {
                Ff7BattleBraverPoint point = new((short)(end.X + x), (short)(end.Y + pass.Context!.NextCrt() % 800), (short)(end.Z + z));
                pass.Allocate(new Ff7BattlePrimaryBlasterLayer(21, point, Step: step) { Owner = owner });
            }
        }
        if (age == 67)
        {
            pass.Allocate(new Ff7BattlePrimaryBlasterLayer(18, end) { Owner = owner });
        }
        if (age == 72)
        {
            pass.Contact(controller.Target);
            for (int i = 0; i < 4; i++)
            {
                pass.Allocate(new Ff7BattlePrimaryBlasterLayer(22, ScatterPoint(end, 600, pass.Context!.NextCrt)) { Owner = owner });
            }
            pass.PositionedSounds.Add(new(250, controller.Target, 64));
        }
        if (age == 79)
        {
            pass.FadeTo(0, 10);
        }
    }
}
