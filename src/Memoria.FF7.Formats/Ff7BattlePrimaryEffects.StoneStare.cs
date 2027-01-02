using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleStoneShard(short X, short Y, short Z);
public sealed record Ff7BattleStoneStareState(ImmutableArray<Ff7BattleStoneShard> Velocities, Ff7BattleSearchScopeBasis? Basis = null, short Intensity = 0, int ShatterAge = 0);
public sealed record Ff7BattlePrimaryStoneStareController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public enum Ff7BattleStoneStareLayer
{
    Beam,
    Flash,
    Shell,
    Dust
}
public sealed record Ff7BattlePrimaryStoneStareLayer(Ff7BattleStoneStareLayer Layer, Ff7BattleBraverPoint Position, int Index = 0, short Length = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryStoneStareSprite(int Resource, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Velocity = null, int Angle = 0, int Radius = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryStoneStareModelDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryStoneStareSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, int Scale) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryStoneStareFractureDraw(Ff7BattleBraverPoint Position, ImmutableArray<Ff7BattleStoneShard> Velocities, int Step, Ff7BattleSearchScopeBasis Rotation, byte Brightness) : Ff7BattlePrimaryDraw
{
    public Vector3 Offset(int index)
    {
        Ff7BattleStoneShard velocity = Velocities[index];
        short y = 0;
        short speed = velocity.Y;
        for (int step = 0; step < Step; step++)
        {
            y = (short)(y + speed);
            speed = (short)(speed + 20);
            if (y > 0)
            {
                y = 0;
                speed = (short)-speed;
            }
        }
        return new((short)(velocity.X * Step), y, (short)(velocity.Z * Step));
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis StoneShellBasis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(default), 10240, 10240, 10240);

    public static Ff7BattlePrimaryState ScheduleStoneStare(Ff7BattlePrimaryState state, int source, ushort targets, Ff7BattlePrimaryContext context, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, context) { StageRed = 0, StageGreen = 0, StageBlue = 0 };
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.StoneStare, targets, 4, Source: source) { Owner = owner });
        pass.FadeTo(4096, 10);
        ImmutableArray<Ff7BattleStoneShard>.Builder velocities = ImmutableArray.CreateBuilder<Ff7BattleStoneShard>(128);
        for (int i = 0; i < velocities.Capacity; i++)
        {
            int radius = context.NextCrt() % 180;
            int angle = context.NextCrt() & 4095;
            velocities.Add(new((short)(WaveCosine(angle) * radius >> 12), (short)(-context.NextCrt() % 100 - 100), (short)(Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12)));
        }
        pass.StoneStare = new(velocities.MoveToImmutable());
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeStoneStareTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Stone Stare requires original actor joints.");
        Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(joint(group.Source, 9));
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        Ff7BattleSearchScopeBasis aim = Ff7BattleSearchScopeEffect.AimFromDirection(new((short)(end.X - source.X), (short)(end.Y - source.Y), (short)(end.Z - source.Z)));
        pass.StoneStare = pass.StoneStare! with { Basis = aim };
        pass.Allocate(new Ff7BattlePrimaryStoneStareController(target, source, end) { Owner = group.Owner });
        pass.PositionedSounds.Add(new(98, group.Source, 0));
    }

    private static Ff7BattlePrimaryCallback? ExecuteStoneStare(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryStoneStareController controller:
                AdvanceStoneStare(controller, pass);
                return controller.Age == 99 ? null : controller with { Age = controller.Age + 1 };
            case Ff7BattlePrimaryStoneStareLayer layer:
                return AdvanceStoneLayer(layer, pass);
            case Ff7BattlePrimaryStoneStareSprite sprite:
                return AdvanceStoneSprite(sprite, pass);
            default:
                throw new InvalidDataException("Unknown FFVII Stone Stare callback.");
        }
    }

    private static void AdvanceStoneStare(Ff7BattlePrimaryStoneStareController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int target = controller.Target;
        int owner = controller.Owner;
        Ff7BattlePrimaryContext context = pass.Context!;
        Ff7BattleBraverPoint Anchor() => Ff7BattleBraverPoint.At(context.JointPoint!(target, 0));
        if (age == 0)
        {
            short length = Length(controller.Origin, controller.Destination);
            for (int i = 0; i < 4; i++)
            {
                pass.Allocate(new Ff7BattlePrimaryStoneStareLayer(Ff7BattleStoneStareLayer.Beam, controller.Origin, i, length) { Owner = owner });
            }
        }
        if (age == 45)
        {
            pass.Allocate(new Ff7BattlePrimaryStoneStareLayer(Ff7BattleStoneStareLayer.Flash, Anchor()) { Owner = owner });
            pass.PositionedSounds.Add(new(392, target, 0));
        }
        if (age is >= 45 and < 57)
        {
            Func<int> random = context.NextCrt;
            Ff7BattleBraverPoint position = ScatterPoint(Anchor(), 600, random);
            int resource = 13 + random() % 3;
            // The initializer rolls a size, but the sprite callback uses a fixed scale.
            random();
            Ff7BattleBraverPoint direction = RandomRingPoint(random, 60);
            Ff7BattleSearchScopeBasis turn = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(random() & 4095), 0));
            pass.Allocate(new Ff7BattlePrimaryStoneStareSprite(resource, position, Ff7BattleEffectMatrix.Transform(direction, turn)) { Owner = owner });
        }
        if (age == 55)
        {
            pass.Allocate(new Ff7BattlePrimaryStoneStareLayer(Ff7BattleStoneStareLayer.Shell, Anchor()) { Owner = owner });
            Ff7BattleBraverPoint point = Anchor();
            pass.Allocate(new Ff7BattlePrimaryStoneStareLayer(Ff7BattleStoneStareLayer.Dust, point with { Y = (short)(point.Y - 1400) }) { Owner = owner });
            pass.PositionedSounds.Add(new(316, target, 0));
        }
        if (age == 85)
        {
            pass.Contact(target);
            pass.PositionedSounds.Add(new(393, target, 0));
        }
        if (age == 99)
        {
            pass.FadeTo(0, 10);
        }
    }

    private static Ff7BattlePrimaryStoneStareLayer? AdvanceStoneLayer(Ff7BattlePrimaryStoneStareLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        Ff7BattleBraverPoint point = layer.Position;
        Ff7BattleStoneStareState shared = pass.StoneStare ?? throw new InvalidDataException("FFVII Stone Stare lost its shared trajectory.");
        switch (layer.Layer)
        {
            case Ff7BattleStoneStareLayer.Beam:
                int sign = (layer.Index >> 1) * 2 - 1;
                short pitch = (short)(Ff7BattleSearchScopeEffect.Sine(age << 8) / 40 * sign);
                short yaw = (short)((Ff7BattleSearchScopeEffect.Sine(age << 7) >> 5) * sign);
                Ff7BattleSearchScopeBasis aim = shared.Basis!;
                Ff7BattleSearchScopeBasis beam = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateYxz(new((short)(pitch - 1024), yaw, 0)), aim);
                int length = (short)(layer.Length * 5376 / 2800);
                bool inner = (layer.Index & 1) == 0;
                byte weight = Ff7BattleStageFade.Alpha((short)(4096 - shared.Intensity * (inner ? 32 : 24)));
                pass.Emit(new Ff7BattlePrimaryStoneStareModelDraw(inner ? 1 : 0, point, Ff7BattleEffectMatrix.Scale(beam, 12288, length, 12288), weight));
                if (inner)
                {
                    Ff7BattleSearchScopeBasis ray = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateYxz(new(pitch, yaw, 0)), aim);
                    Ff7BattleBraverPoint tip = Ff7BattleEffectMatrix.Add(point, Ff7BattleEffectMatrix.Transform(new(0, 0, layer.Length), ray));
                    pass.Allocate(new Ff7BattlePrimaryStoneStareSprite(11, tip) { Owner = layer.Owner });
                }
                if (age < 8 || age > 24)
                {
                    pass.StoneStare = shared with { Intensity = (short)(shared.Intensity + (age < 8 ? 1 : -1)) };
                }
                return age == 31 ? null : layer with { Age = age + 1 };
            case Ff7BattleStoneStareLayer.Flash:
                int scale = 2048 + age * 600;
                pass.Emit(new Ff7BattlePrimaryStoneStareModelDraw(2, point, Ff7BattleEffectMatrix.Scale(JammerLightPlane, scale, scale, scale), Ff7BattleStageFade.Alpha((short)(age << 8))));
                return age == 14 ? null : layer with { Age = age + 1 };
            case Ff7BattleStoneStareLayer.Dust:
                point = point with { Y = (short)(point.Y + 190) };
                int radius = (Ff7BattleSearchScopeEffect.Sine(age << 7) * 800 + 400) >> 12;
                for (int i = 0; i < 3; i++)
                {
                    pass.Allocate(new Ff7BattlePrimaryStoneStareSprite(16, point, Angle: pass.Context!.NextCrt() & 4095, Radius: radius) { Owner = layer.Owner });
                }
                return age == 14 ? null : layer with { Age = age + 1, Position = point };
            case Ff7BattleStoneStareLayer.Shell:
                if (age < 30)
                {
                    pass.Emit(new Ff7BattlePrimaryStoneStareModelDraw(3 + Math.Min(7, age / 2), point, StoneShellBasis, 255));
                }
                else
                {
                    Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateXyz(new((short)((age - 30) << 8), 0, 0));
                    pass.Emit(new Ff7BattlePrimaryStoneStareFractureDraw(point, shared.Velocities, shared.ShatterAge, rotation, ExpandEffectBrightness(128 - (age - 30) * 8)));
                    if (age == 30)
                    {
                        SpawnStoneDust(pass, layer);
                    }
                    pass.StoneStare = age == 44 && !pass.Slots.Any(slot => slot is Ff7BattlePrimaryStoneStareController) ? null : shared with { ShatterAge = shared.ShatterAge + 1 };
                }
                return age == 44 ? null : layer with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Stone Stare layer.");
        }
    }

    private static void SpawnStoneDust(PrimaryPass pass, Ff7BattlePrimaryStoneStareLayer layer)
    {
        Func<int> random = pass.Context!.NextCrt;
        for (int i = 0; i < 24; i++)
        {
            int angle = random() & 4095;
            int radius = random() % 400;
            Ff7BattleBraverPoint velocity = new((short)(WaveCosine(angle) * radius >> 12), (short)(-random() % 400), (short)(Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12));
            pass.Allocate(new Ff7BattlePrimaryStoneStareSprite(16, layer.Position, velocity) { Owner = layer.Owner });
        }
    }

    private static Ff7BattlePrimaryStoneStareSprite? AdvanceStoneSprite(Ff7BattlePrimaryStoneStareSprite sprite, PrimaryPass pass)
    {
        int age = sprite.Age;
        Ff7BattleBraverPoint position = sprite.Position;
        if (sprite.Resource is 11 or 12)
        {
            pass.Emit(new Ff7BattlePrimaryStoneStareSpriteDraw(sprite.Resource, position, age, 9216));
            if (sprite.Resource == 11 && age == 7)
            {
                return sprite with { Resource = 12, Age = 0 };
            }
            return age == 11 ? null : sprite with { Age = age + 1 };
        }
        if (sprite.Velocity is not { } velocity)
        {
            short x = (short)(position.X + (WaveCosine(sprite.Angle) * sprite.Radius >> 12));
            short z = (short)(position.Z + (Ff7BattleSearchScopeEffect.Sine(sprite.Angle) * sprite.Radius >> 12));
            pass.Emit(new Ff7BattlePrimaryStoneStareSpriteDraw(16, new(x, position.Y, z), age, 8192));
            return age == 7 ? null : sprite with { Age = age + 1, Angle = sprite.Angle + 256, Position = position with { Y = (short)(position.Y - 50) } };
        }
        bool dust = sprite.Resource == 16;
        pass.Emit(new Ff7BattlePrimaryStoneStareSpriteDraw(sprite.Resource, position, age, dust ? 12288 : 6144));
        if (age == (dust ? 7 : 5))
        {
            return null;
        }
        position = Ff7BattleEffectMatrix.Add(position, velocity);
        if (dust)
        {
            velocity = velocity with { Y = (short)(velocity.Y + 20) };
        }
        return sprite with { Age = age + 1, Position = position, Velocity = velocity };
    }
}
