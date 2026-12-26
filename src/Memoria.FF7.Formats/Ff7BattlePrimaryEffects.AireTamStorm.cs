using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryAireTamStormInitializer(int Source, ushort Targets) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAireTamStormController(int Source, ushort Targets, Ff7BattleBraverPoint Center, Ff7BattleBraverPoint? Origin = null) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleAireTamStormParticle(short X, short Y, short Z, short Vx, short Vy, short Vz, short Scale, int Frame);
public sealed record Ff7BattlePrimaryAireTamStormParticles(int Controller, int Group, ImmutableArray<Ff7BattleAireTamStormParticle> Pool) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAireTamStormStrip(int Layer, Ff7BattleBraverPoint Position, int Width, int Delay, int Speed, int Drift) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAireTamStormModel(int Model, Ff7BattleBraverPoint Position, int Scale, int Angle, int Spin, int Step, int Delay = 0, int Height = 0, int Roll = 0, int RollStep = 0, int Velocity = 0, int Last = 20) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAireTamStormTarget(int Target, Ff7BattleBraverPoint? Root = null, Ff7BattleBraverPoint? Joint = null, BattleRotationWords Rotation = default, BattleRotationWords? SavedRotation = null, bool SavedShadow = false, int PitchStep = 0, int RollStep = 0, int Y = 0, int Velocity = 0, int Gravity = 0, bool Landed = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAireTamStormParticlesDraw(int Group, ImmutableArray<Ff7BattleAireTamStormParticle> Pool, short SourceZ) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryAireTamStormStripDraw(int Layer, Ff7BattleBraverPoint Position, int HalfWidth) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryAireTamStormModelDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleAireTamStorm(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleWithRelease(state, new Ff7BattlePrimaryAireTamStormInitializer(source, targets) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteAireTamStorm(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryAireTamStormInitializer start:
                Vector3 center = context.TargetMaskCenter?.Invoke(start.Targets) ?? throw new InvalidOperationException("FFVII Aire Tam Storm requires a target center.");
                pass.Allocate(new Ff7BattlePrimaryAireTamStormController(start.Source, start.Targets, Ff7BattleBraverPoint.At(center)) { Owner = start.Owner });
                return null;
            case Ff7BattlePrimaryAireTamStormController controller:
                return AdvanceAireTamStorm(controller, pass, context);
            case Ff7BattlePrimaryAireTamStormParticles particles:
                return AdvanceAireTamParticles(particles, pass, context);
            case Ff7BattlePrimaryAireTamStormStrip strip:
                return AdvanceAireTamStrip(strip, pass);
            case Ff7BattlePrimaryAireTamStormModel model:
                return AdvanceAireTamModel(model, pass);
            case Ff7BattlePrimaryAireTamStormTarget target:
                return AdvanceAireTamTarget(target, pass, context);
            default:
                throw new InvalidDataException("Unknown FFVII Aire Tam Storm callback.");
        }
    }

    private static Ff7BattlePrimaryAireTamStormController? AdvanceAireTamStorm(Ff7BattlePrimaryAireTamStormController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = controller.Age;
        int owner = controller.Owner;
        Func<int> random = context.NextCrt;
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Aire Tam Storm requires joint positions.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(controller.Source, 0));
        if (age == 0)
        {
            for (int group = 0; group < 3; group++)
            {
                pass.Allocate(new Ff7BattlePrimaryAireTamStormParticles(pass.Cursor, group, []) { Owner = owner });
            }
        }
        if (age == 92)
        {
            for (int layer = 0; layer < 3; layer++)
            {
                int width = 6000 - layer * 400;
                int y = origin.Y + (layer == 0 ? 200 : 300);
                int z = origin.Z + (layer == 2 ? 100 : layer == 1 ? 300 : 200);
                int covered = 0;
                while (covered < width)
                {
                    int span = layer switch
                    {
                        0 => random() % 500 + 400,
                        1 => random() % 300 + 200,
                        _ => random() % 220 + 180
                    };
                    span &= ~1;
                    if (span + covered > width)
                    {
                        span = width - covered + 2;
                    }
                    int x = origin.X - width / 2 + covered + span / 2;
                    covered += span;
                    int delay = layer == 0 ? random() % 8 + 20 : random() % 6 + 18;
                    int speed = span / ((layer == 0 ? 30 : 26) - delay);
                    int drift = layer == 2 ? (random() % 160 + 60) * (covered < width / 2 ? 1 : -1) : 0;
                    pass.Allocate(new Ff7BattlePrimaryAireTamStormStrip(layer, new((short)x, (short)y, (short)z), span, delay, speed, drift) { Owner = owner });
                }
            }
        }
        if (age == 124)
        {
            pass.Allocate(new Ff7BattlePrimaryGoblinPunchFlash(4) { Owner = owner });
        }
        if (age == 126)
        {
            int targets = BitOperations.PopCount(controller.Targets);
            // The first columns follow consecutive party slots. The target mask is consumed separately for the throw.
            for (int i = 0; i < Math.Max(6, targets); i++)
            {
                Ff7BattleBraverPoint center = i < targets ? Ff7BattleBraverPoint.At(joint(i, 0)) : origin;
                int radius = i < targets ? context.UnscaledRadius(i) * 3 : 2750;
                short x = (short)(center.X + random() % (radius * 2) - radius);
                if (i >= targets)
                {
                    radius = 1500;
                }
                short z = (short)(center.Z + random() % (radius * 2) - radius);
                int angle = random() & 4095;
                int spin = (random() % 20 + 10) * ((angle & 1) != 0 ? 1 : -1);
                int scale = 10778 * (random() % 1536 + 3072) >> 12;
                pass.Allocate(new Ff7BattlePrimaryAireTamStormModel(2, new(x, 0, z), scale, angle, spin, scale / 2, Delay: random() % 6) { Owner = owner });
            }
        }
        if (age is >= 128 and <= 132)
        {
            for (int i = 0; i < 10; i++)
            {
                int type = random() % 3;
                short x = (short)(origin.X + random() % 6000 - 3000);
                short y = (short)(-450 - random() % 750);
                short z = (short)(origin.Z + random() % 6000 - 3000);
                int velocity = -190 - random() % 350;
                int gravity = (random() & 31) + 18;
                int angle = random() & 4095;
                int spin = random() % 180 + 96;
                int rollStep = random() % 200 + 78;
                int size = type switch
                {
                    0 => 300 * 4096 / 400,
                    1 => 570 * 4096 / 850,
                    _ => 240 * 4096 / 500
                };
                int scale = size * (random() % 3072 + 1280) >> 12;
                pass.Allocate(new Ff7BattlePrimaryAireTamStormModel(type + 3, new(x, y, z), scale, angle, spin, gravity, Roll: angle, RollStep: rollStep, Velocity: velocity, Last: random() % 10 + 12) { Owner = owner });
            }
        }
        if (age == 128)
        {
            for (int target = 0; target < 10; target++)
            {
                if ((controller.Targets & 1 << target) != 0)
                {
                    pass.Allocate(new Ff7BattlePrimaryAireTamStormTarget(target) { Owner = owner });
                }
            }
        }
        if (age is 1 or 92 or 126)
        {
            ushort sound = age == 1 ? (ushort)396 : age == 92 ? (ushort)304 : (ushort)374;
            pass.PositionedSounds.Add(new(sound, -1, 64, Point: age == 126 ? controller.Center : origin));
        }
        if (age == 160)
        {
            pass.ClearCameraActiveAction = true;
            return null;
        }
        return controller with { Age = age + 1, Origin = origin };
    }

    private static Ff7BattlePrimaryAireTamStormParticles? AdvanceAireTamParticles(Ff7BattlePrimaryAireTamStormParticles particles, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        var controller = (Ff7BattlePrimaryAireTamStormController)pass.Slots[particles.Controller]!;
        Ff7BattleBraverPoint source = controller.Origin!;
        int age = particles.Age;
        int group = particles.Group;
        bool smoke = group == 0;
        if (!particles.Pool.IsEmpty)
        {
            pass.Emit(new Ff7BattlePrimaryAireTamStormParticlesDraw(group, particles.Pool, source.Z));
        }
        if (age == (smoke ? 91 : 118))
        {
            return null;
        }
        if (age < (smoke ? 1 : 32))
        {
            return particles with { Age = age + 1 };
        }

        // Maximum rate times frame count bounds first-free allocation in each independent pool.
        int capacity = smoke ? 6 * 16 : 4 * 8;
        var pool = ImmutableArray.CreateBuilder<Ff7BattleAireTamStormParticle>(capacity);
        pool.Count = capacity;
        int drag = smoke ? 4 : 3;
        for (int i = 0; i < particles.Pool.Length; i++)
        {
            Ff7BattleAireTamStormParticle item = particles.Pool[i];
            if (item.Scale == 0 || item.Frame == (smoke ? 15 : 7))
            {
                continue;
            }
            pool[i] = item with
            {
                X = (short)(item.X + item.Vx),
                Y = (short)(item.Y + item.Vy),
                Z = (short)(item.Z + item.Vz),
                Vx = (short)(item.Vx - (item.Vx >> drag)),
                Vy = (short)(item.Vy - (item.Vy >> drag)),
                Vz = (short)(item.Vz - (item.Vz >> drag)),
                Frame = item.Frame + 1
            };
        }
        if (age <= (smoke ? 76 : 111))
        {
            int cursor = 0;
            int rate = smoke ? Math.Clamp(age / 8, 1, 3) : 2;
            Func<int> random = context.NextCrt;
            for (int bank = 0; bank < 2; bank++)
            {
                int sign = (smoke ? bank == 0 : group == 1) ? 1 : -1;
                Vector3 point = smoke ? source.Position : context.ActorPoint(controller.Source, (group == 1 ? 21 : 8) + bank * 2, Vector3.Zero);
                for (int i = 0; i < rate; i++)
                {
                    while (pool[cursor].Scale != 0)
                    {
                        cursor++;
                    }
                    int x;
                    int y;
                    int z;
                    int vx;
                    int vy;
                    int vz;
                    int scale;
                    if (smoke)
                    {
                        x = sign * (random() % 2600 + 400);
                        y = source.Y - 400;
                        z = source.Z + sign * (random() % 300 - 150);
                        vx = sign * (random() % 55 + 30);
                        vy = random() % 80 + 160;
                        vz = -sign * (random() % 60 + 20);
                        scale = (random() & 2047) + 2816;
                    }
                    else
                    {
                        x = (short)point.X + sign * (bank == 0 ? random() % 1100 - 700 : random() % 2100 - 2000);
                        y = (short)point.Y + (bank == 0 ? random() % 1400 - 900 : random() % 1200 - 600);
                        // The sampled depth is replaced with the live source depth on every submission.
                        z = random() % (bank == 0 ? 1000 : 900) + 700;
                        vx = sign * (bank == 0 ? random() % 55 + 30 : random() % 105 + 60);
                        vy = random() % 40 + 28;
                        vz = 0;
                        scale = bank == 0 ? random() % 2816 + 2816 : (random() & 2047) + 2560;
                    }
                    pool[cursor++] = new((short)x, (short)y, (short)z, (short)vx, (short)vy, (short)vz, (short)(6400 * scale >> 12), 0);
                }
            }
        }
        return particles with { Age = age + 1, Pool = pool.MoveToImmutable() };
    }

    private static Ff7BattlePrimaryAireTamStormStrip? AdvanceAireTamStrip(Ff7BattlePrimaryAireTamStormStrip strip, PrimaryPass pass)
    {
        int age = strip.Age;
        pass.Emit(new Ff7BattlePrimaryAireTamStormStripDraw(strip.Layer, strip.Position, strip.Width >> 1));
        if (age == (strip.Layer == 0 ? 30 : 26))
        {
            return null;
        }
        if (age < strip.Delay)
        {
            return strip with { Age = age + 1 };
        }
        return strip with
        {
            Age = age + 1,
            Width = Math.Max(2, strip.Width - strip.Speed),
            Speed = strip.Speed + (strip.Speed >> (strip.Layer == 0 ? 4 : 5)),
            Position = strip.Drift == 0 ? strip.Position : strip.Position with { X = (short)(strip.Position.X + strip.Drift) },
            Drift = strip.Drift + (strip.Drift >> 5)
        };
    }

    private static Ff7BattlePrimaryAireTamStormModel? AdvanceAireTamModel(Ff7BattlePrimaryAireTamStormModel model, PrimaryPass pass)
    {
        if (model.Delay > 0)
        {
            return model with { Delay = model.Delay - 1 };
        }
        int age = model.Age;
        bool column = model.Model == 2;
        BattleRotationWords rotation = column ? new(0, (short)model.Angle, 0) : new((short)model.Angle, 0, (short)model.Roll);
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(rotation), model.Scale, column ? model.Height : model.Scale, model.Scale);
        int fade = age - (column ? 12 : model.Last - 6);
        byte weight = ExpandEffectBrightness(128 - Math.Max(fade, 0) * (column ? 16 : 21));
        pass.Emit(new Ff7BattlePrimaryAireTamStormModelDraw(model.Model + (!column && fade >= 0 ? 3 : 0), model.Position, basis, weight));
        if (age == model.Last)
        {
            return null;
        }
        if (column)
        {
            return model with { Age = age + 1, Angle = model.Angle + model.Spin, Height = model.Height + model.Step, Step = model.Step - model.Step / 2 };
        }
        int velocity = model.Velocity + model.Step;
        return model with
        {
            Age = age + 1,
            Position = model.Position with { Y = (short)(model.Position.Y + model.Velocity) },
            Angle = model.Angle + model.Spin,
            Roll = model.Roll + model.RollStep,
            Velocity = Math.Min(-50, velocity),
            Step = velocity > -50 ? model.Step : model.Step + (model.Step >> 4)
        };
    }

    private static Ff7BattlePrimaryAireTamStormTarget? AdvanceAireTamTarget(Ff7BattlePrimaryAireTamStormTarget target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = target.Age;
        int slot = target.Target;
        if (age == 0)
        {
            Ff7BattleActorModelModifiers actor = pass.ReadActorModel(slot);
            Ff7BattleBraverPoint initial = Ff7BattleBraverPoint.At(context.ActorRoot?.Invoke(slot) ?? throw new InvalidOperationException("FFVII Aire Tam Storm requires actor placement."));
            Ff7BattleBraverPoint anchor = Ff7BattleBraverPoint.At(context.JointPoint!(slot, 0));
            pass.WriteActorModel(new(slot, actor with { ShadowSuppressed = true }));
            return target with
            {
                Age = 1,
                Root = initial,
                Joint = anchor,
                Rotation = actor.WorldRotation ?? context.ActorRotation(slot),
                SavedRotation = actor.WorldRotation,
                SavedShadow = actor.ShadowSuppressed,
                PitchStep = context.NextCrt() % 180 + 168,
                RollStep = context.NextCrt() % 208 + 150,
                Y = initial.Y,
                Velocity = -550 - context.NextCrt() % 200,
                Gravity = context.NextCrt() % 14 + 34
            };
        }
        Ff7BattleBraverPoint root = target.Root!;
        Ff7BattleBraverPoint joint = target.Joint!;
        int y = (short)(target.Y + target.Velocity);
        bool landing = !target.Landed && y >= root.Y;
        if (landing)
        {
            pass.Contact(slot);
        }
        if (age == 30)
        {
            Ff7BattleActorModelModifiers restored = pass.ReadActorModel(slot) with { ShadowSuppressed = target.SavedShadow, WorldRotation = target.SavedRotation };
            pass.WriteActorModel(new(slot, restored, WorldX: root.X, WorldY: root.Y, WorldZ: root.Z));
            return null;
        }
        if (target.Landed)
        {
            return target with { Age = age + 1 };
        }
        if (landing)
        {
            BattleRotationWords reversed = new(2048, (short)((target.PitchStep + target.RollStep) * 4), 0);
            pass.WriteActorModel(new(slot, pass.ReadActorModel(slot) with { WorldRotation = reversed }, WorldX: root.X, WorldY: joint.Y, WorldZ: root.Z));
            return target with { Age = age + 1, Landed = true };
        }
        BattleRotationWords rotation = new((short)(target.Rotation.X + age * target.PitchStep), target.Rotation.Y, (short)(target.Rotation.Z + age * target.RollStep));
        Ff7BattleBraverPoint offset = new((short)(joint.X - root.X), (short)(joint.Y - root.Y), (short)(joint.Z - root.Z));
        Ff7BattleBraverPoint turned = Ff7BattleEffectMatrix.Transform(offset, Ff7BattleEffectMatrix.RotateYxz(rotation));
        pass.WriteActorModel(new(slot, pass.ReadActorModel(slot) with { WorldRotation = rotation }, WorldX: (short)(joint.X - turned.X), WorldY: (short)(y - turned.Y), WorldZ: (short)(joint.Z - turned.Z)));
        return target with { Age = age + 1, Y = y, Velocity = target.Velocity + target.Gravity, Gravity = target.Gravity + (target.Gravity >> 4) };
    }
}
