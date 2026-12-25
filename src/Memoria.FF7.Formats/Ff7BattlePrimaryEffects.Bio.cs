using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryBioController(Ff7BattlePrimaryFamily Family, int Target, Ff7BattleBraverPoint Origin, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBioArea(ushort Targets, Ff7BattleBraverPoint Center) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBioEmitter(Ff7BattlePrimaryFamily Family, Ff7BattleBraverPoint Origin, int Parameter) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBioSprite(Ff7BattlePrimaryFamily Family, int Start, short X, short Y, short Z, int Scale, int Rise) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBioGrid(Ff7BattleBraverPoint Origin, int Index, bool Third, int Scale, int Start) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBioModel(Ff7BattleBraverPoint Origin, int Scale, bool Area, int Start) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBioSpriteDraw(Ff7BattlePrimaryFamily Family, short X, short Y, short Z, int Scale, int Frame, bool Bubble, byte Brightness) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryBioGridDraw(Ff7BattleBraverPoint Origin, int Index, bool Third, int Frame, int ScaleX, int ScaleY) : Ff7BattlePrimaryDraw
{
    public int HorizontalOffset(int vertex) => Ff7BattleSearchScopeEffect.Sine(vertex * 500 + Frame * 300) * 50 >> 12;
}
public sealed record Ff7BattlePrimaryBioModelDraw(Ff7BattleBraverPoint Origin, bool Area, int Frame, int ScaleX, int ScaleY, byte Brightness) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBio(Ff7BattlePrimaryState state, ushort targets, Ff7BattlePrimaryFamily family, Func<ushort, Vector3>? center = null, int owner = 0)
    {
        ValidateTargets(targets);
        if (family == Ff7BattlePrimaryFamily.Bio3Area)
        {
            Vector3 position = center?.Invoke(targets) ?? throw new InvalidOperationException("FFVII area Bio3 requires the original target center.");
            return Schedule(state, new Ff7BattlePrimaryBioArea(targets, Ff7BattleBraverPoint.At(position)) { Owner = owner });
        }
        if (family is not (Ff7BattlePrimaryFamily.Bio or Ff7BattlePrimaryFamily.Bio2 or Ff7BattlePrimaryFamily.Bio3))
        {
            throw new ArgumentOutOfRangeException(nameof(family));
        }
        return ScheduleGroup(state, new(family, targets, family == Ff7BattlePrimaryFamily.Bio2 ? 4 : 0) { Owner = owner });
    }

    private static void InitializeBioTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int scale = 4096;
        if (group.Family == Ff7BattlePrimaryFamily.Bio3)
        {
            int actorScale = context.ActorScale?.Invoke(target) ?? throw new InvalidOperationException("FFVII Bio3 requires the original target scale.");
            scale = (short)(context.UnscaledRadius(target) * 16 * actorScale >> 12);
        }
        if (group.Family == Ff7BattlePrimaryFamily.Bio2)
        {
            pass.PositionedSounds.Add(new(90, -1, 64));
        }
        pass.Allocate(new Ff7BattlePrimaryBioController(group.Family, target, BioJoint(context, target), scale) { Owner = group.Owner });
    }

    private static Ff7BattleBraverPoint BioJoint(Ff7BattlePrimaryContext context, int target)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Bio requires the target joint.");
        return Ff7BattleBraverPoint.At(joint(target, 0));
    }

    private static Ff7BattlePrimaryCallback? ExecuteBio(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryBioController controller:
                return AdvanceBioTarget(controller, pass);
            case Ff7BattlePrimaryBioArea area:
                return AdvanceBioArea(area, pass);
            case Ff7BattlePrimaryBioEmitter emitter:
                return AdvanceBioEmitter(emitter, pass);
            case Ff7BattlePrimaryBioSprite sprite:
            {
                int age = pass.Tick - sprite.Start;
                bool bubble = sprite.Rise == 0;
                int fade = sprite.Family == Ff7BattlePrimaryFamily.Bio3Area ? 15 : 10;
                if (age >= 10 + fade)
                {
                    return null;
                }
                int color = 128 - Math.Max(0, age - 10) * 128 / fade;
                short y = (short)(sprite.Y - sprite.Rise * age);
                pass.Emit(new Ff7BattlePrimaryBioSpriteDraw(sprite.Family, sprite.X, y, sprite.Z, sprite.Scale, age % 7, bubble, ExpandEffectBrightness(color)));
                return bubble && age == 5 ? null : sprite;
            }
            case Ff7BattlePrimaryBioGrid grid:
                return AdvanceBioGrid(grid, pass);
            case Ff7BattlePrimaryBioModel model:
                return AdvanceBioModel(model, pass);
            default:
                throw new InvalidDataException("Invalid FFVII Bio callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceBioTarget(Ff7BattlePrimaryBioController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int contact = controller.Family switch
        {
            Ff7BattlePrimaryFamily.Bio => 15,
            Ff7BattlePrimaryFamily.Bio2 => 20,
            Ff7BattlePrimaryFamily.Bio3 => 30,
            _ => throw new InvalidDataException("Invalid FFVII Bio controller.")
        };
        if (age == contact)
        {
            pass.Contact(controller.Target);
            return null;
        }
        Ff7BattleBraverPoint origin = controller.Origin;
        if (controller.Family == Ff7BattlePrimaryFamily.Bio)
        {
            if (age % 4 == 0)
            {
                EmitBioVapor(pass, controller.Family, origin, 4096);
            }
            if (age % 2 == 0)
            {
                EmitBioBubble(pass, controller.Family, origin, 400);
            }
        }
        else
        {
            bool third = controller.Family == Ff7BattlePrimaryFamily.Bio3;
            if (age == 0 && third)
            {
                pass.Allocate(new Ff7BattlePrimaryBioModel(origin, controller.Scale, false, pass.Tick) { Owner = controller.Owner });
            }
            if (age < 8 && age % 2 == 0)
            {
                Ff7BattleBraverPoint point = ScatterBio(pass.Context!.NextCrt, origin, third ? 1024 : 800);
                pass.Allocate(new Ff7BattlePrimaryBioGrid(point, age / 2, third, controller.Scale, pass.Tick) { Owner = controller.Owner });
            }
            if (!third && age % 2 == 0)
            {
                EmitBioBubble(pass, controller.Family, origin, 600);
            }
            if (age == 0)
            {
                pass.Allocate(new Ff7BattlePrimaryBioEmitter(controller.Family, origin, controller.Scale) { Owner = controller.Owner });
            }
        }
        return controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceBioArea(Ff7BattlePrimaryBioArea area, PrimaryPass pass)
    {
        int age = area.Age - 5;
        if (area.Age == 0)
        {
            pass.FadeTo(2048, 5);
            pass.StageRed = 0;
            pass.StageGreen = 80;
            pass.StageBlue = 0;
        }
        if (age == 0)
        {
            pass.PositionedSounds.Add(new(82, -1, 64, Point: area.Center));
            pass.Allocate(new Ff7BattlePrimaryBioModel(area.Center, 4096, true, pass.Tick) { Owner = area.Owner });
        }
        if (age is >= 0 and < 15 && age % 2 == 0)
        {
            EmitBioVapor(pass, Ff7BattlePrimaryFamily.Bio3Area, area.Center, 4096);
        }
        if (age == 0)
        {
            ushort remaining = area.Targets;
            while (remaining != 0)
            {
                int slot = BitOperations.TrailingZeroCount(remaining);
                pass.Allocate(new Ff7BattlePrimaryBioEmitter(Ff7BattlePrimaryFamily.Bio3Area, area.Center, slot) { Owner = area.Owner });
                remaining &= (ushort)(remaining - 1);
            }
        }
        if (age == 20)
        {
            pass.ContactMask(area.Targets);
        }
        if (age == 30)
        {
            pass.FadeTo(0, 5);
            return null;
        }
        return area with { Age = area.Age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceBioEmitter(Ff7BattlePrimaryBioEmitter emitter, PrimaryPass pass)
    {
        int age = emitter.Age;
        if (emitter.Family == Ff7BattlePrimaryFamily.Bio3Area)
        {
            if (age == 25)
            {
                return null;
            }
            if (age % 2 == 0)
            {
                EmitBioBubble(pass, emitter.Family, BioJoint(pass.Context!, emitter.Parameter), 500);
            }
        }
        else
        {
            bool third = emitter.Family == Ff7BattlePrimaryFamily.Bio3;
            if (third || age % 4 == 0)
            {
                EmitBioVapor(pass, emitter.Family, emitter.Origin, emitter.Parameter);
            }
            if (age == (third ? 29 : 19))
            {
                return null;
            }
        }
        return emitter with { Age = age + 1 };
    }

    private static void EmitBioVapor(PrimaryPass pass, Ff7BattlePrimaryFamily family, Ff7BattleBraverPoint origin, int size)
    {
        Func<int> next = pass.Context!.NextCrt;
        (int spread, int minScale, int scaleRange, int minRise, int riseRange) = family switch
        {
            Ff7BattlePrimaryFamily.Bio => (500, 4096, 1280, 60, 90),
            Ff7BattlePrimaryFamily.Bio2 => (1000, 4096, 1280, 50, 50),
            Ff7BattlePrimaryFamily.Bio3 => (1000, 4096, 2560, 10, 140),
            Ff7BattlePrimaryFamily.Bio3Area => (2000, 5376, 6912, 50, 50),
            _ => throw new InvalidDataException("Invalid FFVII Bio vapor source.")
        };
        short x = (short)(origin.X + ((next() % (spread * 2) - spread) * size >> 12));
        short z = (short)(origin.Z + ((next() % (spread * 2) - spread) * size >> 12));
        int scale = Math.Min(short.MaxValue, (next() % scaleRange + minScale) * size >> 12);
        int rise = next() % riseRange + minRise;
        pass.Allocate(new Ff7BattlePrimaryBioSprite(family, pass.Tick, x, 0, z, scale, rise) { Owner = pass.CurrentOwner });
    }

    private static Ff7BattleBraverPoint ScatterBio(Func<int> next, Ff7BattleBraverPoint center, int range)
    {
        short Offset(short value) => (short)(value + next() % (2 * range) - range);
        return new(Offset(center.X), Offset(center.Y), Offset(center.Z));
    }

    private static void EmitBioBubble(PrimaryPass pass, Ff7BattlePrimaryFamily family, Ff7BattleBraverPoint origin, int range)
    {
        Func<int> next = pass.Context!.NextCrt;
        Ff7BattleBraverPoint point = ScatterBio(next, origin, range);
        int scale = family == Ff7BattlePrimaryFamily.Bio ? 1792 + next() % 2304 : 4096 + (next() & 4095);
        pass.Allocate(new Ff7BattlePrimaryBioSprite(family, pass.Tick, point.X, point.Y, point.Z, scale, 0) { Owner = pass.CurrentOwner });
    }

    private static Ff7BattlePrimaryCallback? AdvanceBioGrid(Ff7BattlePrimaryBioGrid grid, PrimaryPass pass)
    {
        int age = pass.Tick - grid.Start;
        int fade = grid.Third ? 10 : 5;
        if (age >= 25 + fade)
        {
            return null;
        }
        int phase = age + grid.Index * 3;
        int Scale(int angle)
        {
            int value = (grid.Third ? 4608 : 4096) + (Ff7BattleSearchScopeEffect.Sine(phase * angle) * (grid.Third ? 512 : 80) >> 12);
            if (age < 5)
            {
                value = value * age / 5;
            }
            if (age >= 25)
            {
                value = value * (25 + fade - age) / fade;
            }
            return Math.Min(short.MaxValue, value * grid.Scale >> 12);
        }
        pass.Emit(new Ff7BattlePrimaryBioGridDraw(grid.Origin, grid.Index, grid.Third, age, Scale(273), Scale(409)));
        return grid;
    }

    private static Ff7BattlePrimaryCallback? AdvanceBioModel(Ff7BattlePrimaryBioModel model, PrimaryPass pass)
    {
        int age = pass.Tick - model.Start;
        if (age >= (model.Area ? 30 : 40))
        {
            return null;
        }
        if (model.Area)
        {
            int glow = 96 + ((Ff7BattleSearchScopeEffect.Sine(age % 5 * 4096 / 5) + 4096) * 159 >> 13);
            if (age >= 20)
            {
                glow = glow * (30 - age) / 10;
            }
            pass.Emit(new Ff7BattlePrimaryBioModelDraw(model.Origin, true, age % 15, 2816 + age * 9472 / 30, 2816 + age * 6656 / 30, ExpandEffectBrightness(glow)));
        }
        else
        {
            int envelope = age < 10 ? age * 4096 / 10 : 4096 - Math.Max(0, age - 30) * 4096 / 10;
            int baseScale = 3712 + (Ff7BattleSearchScopeEffect.Sine(age * 273) * 256 >> 13);
            int scale = Math.Min(short.MaxValue, (baseScale * envelope >> 12) * model.Scale >> 12);
            pass.Emit(new Ff7BattlePrimaryBioModelDraw(model.Origin, false, age & 15, scale, scale, 255));
        }
        return model;
    }
}
