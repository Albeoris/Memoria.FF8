using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryHealingWindController(int Source, ushort Targets) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHealingWindLayer(int Resource, int Actor = 0, int Radius = 0, int Yaw = 0, Ff7BattleParticlePoint Position = default, Ff7BattleHealingWindTrail[]? Trails = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryHealingWindDraw(int Resource, Ff7BattleParticlePoint Position, int Frame, int Scale, Ff7BattleHealingWindTrail[]? Trails = null) : Ff7BattlePrimaryDraw;

public readonly record struct Ff7BattleHealingWindTrail(int Age, int Radius, int Height, int Yaw, int Step, Ff7BattleParticlePoint[] Points)
{
    public int Count => Math.Min(8, Math.Min(Age, 20 - Age));

    public Ff7BattleParticlePoint Point(int index) => Points[(Age - Count + index) & 7];
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleHealingWind(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryHealingWindController(source, targets) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteHealingWind(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        int age = callback.Age;
        int owner = callback.Owner;
        if (callback is Ff7BattlePrimaryHealingWindController controller)
        {
            switch (age)
            {
                case 0:
                    EmitDemiSound(pass, 34, controller.Source);
                    break;
                case 11:
                    pass.Allocate(new Ff7BattlePrimaryHealingWindLayer(0, controller.Source) { Owner = owner });
                    pass.Allocate(new Ff7BattlePrimaryHealingWindLayer(3, controller.Source) { Owner = owner });
                    break;
                case 52:
                    for (int slot = 0; slot < 10; slot++)
                    {
                        if ((controller.Targets & (1 << slot)) != 0)
                        {
                            pass.Allocate(new Ff7BattlePrimaryHealingWindLayer(4, slot, context.UnscaledRadius(slot), context.NextCrt() & 4095) { Owner = owner });
                        }
                    }
                    break;
            }
            return age == 91 ? null : controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryHealingWindLayer layer = (Ff7BattlePrimaryHealingWindLayer)callback;
        switch (layer.Resource)
        {
            case 0:
                Vector3 first = context.ActorPoint(layer.Actor, 12, new(0, 0, -150));
                Vector3 last = context.ActorPoint(layer.Actor, 17, new(0, 0, -150));
                if (age == 50)
                {
                    return null;
                }
                Ff7BattleParticlePoint midpoint = new((short)(((int)first.X + (int)last.X) / 2), (short)(((int)first.Y + (int)last.Y) / 2), (short)(((int)first.Z + (int)last.Z) / 2));
                int scale = age switch
                {
                    < 10 => age * 2048 / 10,
                    < 40 => 2048,
                    _ => 2048 - (age - 40) * 2048 / 10
                };
                pass.Emit(new Ff7BattlePrimaryHealingWindDraw(0, midpoint, 0, scale));
                break;
            case 1:
            case 2:
                pass.Emit(new Ff7BattlePrimaryHealingWindDraw(layer.Resource, layer.Position, age, 4096));
                if (age == (layer.Resource == 1 ? 6 : 7))
                {
                    return null;
                }
                break;
            case 3:
                return AdvanceHealingWindTrails(pass, layer, context);
            case 4:
                Ff7BattleParticlePoint point = HealingWindPoint(context.ActorRoot!(layer.Actor), layer.Yaw + age * 512, layer.Radius, -1000 + age * 33);
                pass.Allocate(new Ff7BattlePrimaryHealingWindLayer(2 - (age & 1), Position: point) { Owner = owner });
                if (age == 29)
                {
                    pass.Contact(layer.Actor);
                    return null;
                }
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Healing Wind layer.");
        }
        return layer with { Age = age + 1 };
    }

    private static Ff7BattleParticlePoint HealingWindPoint(Vector3 root, int yaw, int radius, int height)
    {
        var axis = Ff7BattleEffectMatrix.RotateYxzRight(new(0, (short)(yaw & 4095), 0));
        return new((short)((int)root.X + axis.X * radius / 4096), (short)((int)root.Y + height), (short)((int)root.Z + axis.Z * radius / 4096));
    }

    private static Ff7BattlePrimaryHealingWindLayer? AdvanceHealingWindTrails(PrimaryPass pass, Ff7BattlePrimaryHealingWindLayer layer, Ff7BattlePrimaryContext context)
    {
        // Four passes between launches and twenty passes per trail leave five simultaneously live slots.
        int frame = layer.Age;
        if (frame == 96)
        {
            return null;
        }
        Ff7BattleHealingWindTrail[] trails = layer.Trails is null ? new Ff7BattleHealingWindTrail[5] : (Ff7BattleHealingWindTrail[])layer.Trails.Clone();
        if (frame < 80 && (frame & 3) == 0)
        {
            int radius = 1000 + frame * 25;
            int height = 500 + frame * 6;
            trails[frame / 4 % 5] = new(0, radius + context.NextCrt() % radius, -height - context.NextCrt() % height, context.NextCrt() & 4095, 128 + (context.NextCrt() & 63), new Ff7BattleParticlePoint[8]);
        }
        Vector3 root = context.ActorRoot!(layer.Actor);
        bool visible = false;
        for (int i = 0; i < trails.Length; i++)
        {
            Ff7BattleHealingWindTrail trail = trails[i];
            if (trail.Points is null)
            {
                continue;
            }
            if (trail.Age == 19)
            {
                trails[i] = default;
                continue;
            }
            Ff7BattleParticlePoint[] points = trail.Age == 0 ? trail.Points : (Ff7BattleParticlePoint[])trail.Points.Clone();
            points[trail.Age & 7] = HealingWindPoint(root, trail.Yaw, trail.Radius, trail.Height);
            trails[i] = new(trail.Age + 1, trail.Radius - (trail.Radius >> 2), trail.Height - (trail.Height >> 3), (trail.Yaw + trail.Step) & 4095, trail.Step, points);
            visible |= trails[i].Count >= 2;
        }
        if (visible)
        {
            pass.Emit(new Ff7BattlePrimaryHealingWindDraw(3, default, frame, 4096, trails));
        }
        return layer with { Age = frame + 1, Trails = trails };
    }
}
