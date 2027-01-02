using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryPulseOfLifeController(int Source, ushort Targets, Ff7BattleBraverPoint? SoundPoint, Ff7BattlePulseTarget[] Anchors) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPulseOfLifeLayer(int Resource, Ff7BattleParticlePoint Position, int Radius, short Roll = 0, int Scale = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPulseOfLifeDraw(int Resource, Ff7BattleParticlePoint Position, int Frame, int Scale, int Radius, byte Weight, short Roll = 0, int Copies = 1) : Ff7BattlePrimaryDraw;

public readonly record struct Ff7BattlePulseTarget(int Slot, Ff7BattleParticlePoint Point, int Radius);

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState SchedulePulseOfLife(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryPulseOfLifeController(source, targets, null, []) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecutePulseOfLife(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryPulseOfLifeController controller)
        {
            return AdvancePulseOfLife(controller, pass);
        }

        Ff7BattlePrimaryPulseOfLifeLayer layer = (Ff7BattlePrimaryPulseOfLifeLayer)callback;
        int age = layer.Age;
        switch (layer.Resource)
        {
            case 0:
                if (age == 55)
                {
                    return null;
                }
                int fade = age switch
                {
                    < 15 => 4096 - age * 2048 / 15,
                    < 40 => 2048,
                    _ => 2048 + (age - 40) * 2048 / 15
                };
                pass.Emit(new Ff7BattlePrimaryPulseOfLifeDraw(0, layer.Position, 0, 2048, layer.Radius, Ff7BattleStageFade.Alpha((short)fade)));
                return layer with { Age = age + 1 };
            case 1:
                // The loaded sprite branch advances its frame and skips the velocity update.
                pass.Emit(new Ff7BattlePrimaryPulseOfLifeDraw(1, layer.Position, age / 2, 4096, 256, 255, Copies: 20));
                return age == 19 ? null : layer with { Age = age + 1 };
            case 2:
                if (age == 30)
                {
                    return null;
                }
                int light = age < 5 ? age * 128 / 5 : 128 - Math.Max(0, age - 25) * 128 / 5;
                int scale = layer.Scale - Math.Max(0, age - 25) * layer.Scale / 5;
                pass.Emit(new Ff7BattlePrimaryPulseOfLifeDraw(2, layer.Position, 0, scale, layer.Radius, (byte)Math.Min(255, light * 2), layer.Roll));
                return age < 25
                    ? layer with { Age = age + 1, Roll = (short)(layer.Roll + 128), Position = layer.Position with { Y = (short)(layer.Position.Y + 75) } }
                    : layer with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Pulse of Life layer.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvancePulseOfLife(Ff7BattlePrimaryPulseOfLifeController controller, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        int age = controller.Age;
        int owner = controller.Owner;
        if (age == 0)
        {
            Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Pulse of Life requires actor joints.");
            Ff7BattleBraverPoint sound = Ff7BattleBraverPoint.At(joint(controller.Source, 0));
            Ff7BattlePulseTarget[] anchors = new Ff7BattlePulseTarget[BitOperations.PopCount(controller.Targets)];
            int index = 0;
            for (int target = 0; target < 10; target++)
            {
                if ((controller.Targets & (1 << target)) != 0)
                {
                    Vector3 position = joint(target, 0);
                    anchors[index++] = new(target, new((short)position.X, (short)position.Y, (short)position.Z), context.UnscaledRadius(target));
                }
            }
            return controller with { SoundPoint = sound, Anchors = anchors, Age = 1 };
        }

        if (age is 5 or 56)
        {
            pass.PositionedSounds.Add(new((ushort)(age == 5 ? 21 : 286), -1, 64, Point: controller.SoundPoint));
        }
        if (age == 56)
        {
            pass.FadeTo(2048, 15);
            foreach (Ff7BattlePulseTarget target in controller.Anchors)
            {
                pass.Allocate(new Ff7BattlePrimaryPulseOfLifeLayer(0, target.Point with { Y = 0 }, target.Radius) { Owner = owner });
            }
        }
        if (age is >= 56 and < 66)
        {
            foreach (Ff7BattlePulseTarget target in controller.Anchors)
            {
                int bone = context.NextCrt() % BoneCount(context, target.Slot);
                Vector3 position = context.ActorPoint(target.Slot, bone, Vector3.Zero);
                short x = (short)((int)position.X + context.NextCrt() % 200 - 100);
                short y = (short)((int)position.Y + context.NextCrt() % 200 - 1975);
                short z = (short)((int)position.Z + context.NextCrt() % 200 - 100);
                short roll = (short)(context.NextCrt() & 4095);
                int scale = 1024 + (context.NextCrt() & 1023);
                pass.Allocate(new Ff7BattlePrimaryPulseOfLifeLayer(2, new(x, y, z), target.Radius, roll, scale) { Owner = owner });
            }
        }
        if (age == 96)
        {
            pass.FadeTo(0, 15);
        }
        if (age == 97)
        {
            foreach (Ff7BattlePulseTarget target in controller.Anchors)
            {
                // Initializing each dormant velocity still consumes yaw, elevation and speed.
                for (int i = 0; i < 20; i++)
                {
                    context.NextCrt();
                    context.NextCrt();
                    context.NextCrt();
                }
                pass.Allocate(new Ff7BattlePrimaryPulseOfLifeLayer(1, target.Point, 256) { Owner = owner });
                pass.Contact(target.Slot);
            }
            return null;
        }
        return controller with { Age = age + 1 };
    }
}
