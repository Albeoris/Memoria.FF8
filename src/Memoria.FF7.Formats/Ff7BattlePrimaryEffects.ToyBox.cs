using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryToyBoxController(int Source, ushort Targets, int Resource, Ff7BattleBraverPoint? Anchor = null, Ff7BattleBraverPoint? Pivot = null, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryToyBoxLayer(bool Hammer, int Scale, Ff7BattleFangSprite[] Sprites) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryToyBoxDraw(int Resource, int Frame, Ff7BattleBraverPoint? Position = null, Ff7BattleSearchScopeBasis? Basis = null, Ff7BattleFangSprite[]? Sprites = null, int Scale = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleToyBox(Ff7BattlePrimaryState state, int source, ushort targets, byte selector, int owner = 0)
    {
        ValidateTargets(targets);
        int resource = selector switch
        {
            0x48 => 2,
            0x49 => 1,
            0x4A => 3,
            0x4B => 4,
            _ => throw new ArgumentOutOfRangeException(nameof(selector))
        };
        return ScheduleWithRelease(state, new Ff7BattlePrimaryToyBoxController(source, targets, resource) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteToyBox(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryToyBoxController controller)
        {
            return AdvanceToyBox(controller, pass, pass.Context!);
        }
        Ff7BattlePrimaryToyBoxLayer layer = (Ff7BattlePrimaryToyBoxLayer)callback;
        int age = layer.Age;
        pass.Emit(new Ff7BattlePrimaryToyBoxDraw(layer.Hammer ? 5 : 0, age, Sprites: layer.Sprites, Scale: layer.Scale));
        if (age == (layer.Hammer ? 7 : 11))
        {
            return null;
        }
        Ff7BattleFangSprite[] next = new Ff7BattleFangSprite[layer.Sprites.Length];
        for (int i = 0; i < next.Length; i++)
        {
            Ff7BattleFangSprite sprite = layer.Sprites[i];
            Ff7BattleParticlePoint p = sprite.Point;
            Ff7BattleParticlePoint v = sprite.Velocity;
            next[i] = sprite with { Point = new((short)(p.X + v.X), 0, (short)(p.Z + v.Z)) };
        }
        return layer with { Age = age + 1, Sprites = next };
    }

    private static Ff7BattlePrimaryToyBoxController? AdvanceToyBox(Ff7BattlePrimaryToyBoxController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = controller.Age;
        int resource = controller.Resource;
        bool hammer = resource == 1;
        Ff7BattleBraverPoint? anchor = controller.Anchor;
        Ff7BattleBraverPoint? pivot = controller.Pivot;
        Ff7BattleSearchScopeBasis? basis = controller.Basis;
        if (age == 0)
        {
            Vector3 center = context.TargetMaskCenter?.Invoke(controller.Targets) ?? throw new InvalidOperationException("FFVII Toy Box requires its target center.");
            anchor = Ff7BattleBraverPoint.At(center with { Y = 0 });
            pass.PositionedSounds.Add(new((ushort)(hammer ? 164 : 133), -1, 64, Point: Ff7BattleBraverPoint.At(center)));
            if (hammer)
            {
                Vector3 point = context.JointPoint?.Invoke(controller.Source, 0) ?? throw new InvalidOperationException("FFVII Toy Box requires a source joint.");
                short yaw = Ff7BattleEffectMatrix.HeadingXZ(point - anchor.Position, out _);
                basis = Ff7BattleEffectMatrix.RotateXyz(new(0, (short)(yaw + 1024), 0));
                pivot = Ff7BattleEffectMatrix.Add(anchor, Ff7BattleEffectMatrix.Transform(new(1728 * 750 / 650, -1728 * 750 / 900, 0), basis));
            }
            else
            {
                int scale = resource switch
                {
                    2 => (1700 << 12) / 1050,
                    3 => (1500 << 12) / 1400,
                    _ => (900 << 12) / 800
                };
                basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(new(0, (short)(context.NextCrt() & 4095), 0)), scale, scale, scale);
            }
        }
        if (hammer)
        {
            int scale = Math.Min(age, 8) * ((1728 << 12) / 750 / 8);
            pass.Emit(new Ff7BattlePrimaryToyBoxDraw(resource, age, pivot, HammerBasis(basis!, age, scale)));
        }
        else
        {
            short height = (short)(-3500 + Math.Min(age, 6) * 583);
            pass.Emit(new Ff7BattlePrimaryToyBoxDraw(resource, age, anchor! with { Y = height }, basis));
            if (age == 6)
            {
                pass.PositionedSounds.Add(new(166, -1, 64, Point: anchor));
            }
        }
        if (age == 16)
        {
            pass.ContactMask(controller.Targets);
        }
        int start = hammer ? 14 : 6;
        if (age >= start && age < start + 4)
        {
            EmitToyBoxSparks(pass, controller, anchor!, context.NextCrt);
        }
        return age == 26 ? null : controller with { Age = age + 1, Anchor = anchor, Pivot = pivot, Basis = basis };
    }

    private static void EmitToyBoxSparks(PrimaryPass pass, Ff7BattlePrimaryToyBoxController controller, Ff7BattleBraverPoint center, Func<int> random)
    {
        bool hammer = controller.Resource == 1;
        int radius = controller.Resource == 4 ? 900 : 1266;
        int scale = (radius << 12) / 350;
        (int minimum, int range) = controller.Resource switch
        {
            1 => (317, 632),
            2 => (1700, 1000),
            3 => (1400, 1000),
            _ => (900, 600)
        };
        Ff7BattleFangSprite[] sprites = new Ff7BattleFangSprite[12];
        for (int i = 0; i < sprites.Length; i++)
        {
            (short dx, _, short dz) = Ff7BattleSearchScopeEffect.NormalizeComponents(new((random() & 4095) - 2048, 0, (random() & 4095) - 2048), out _);
            int distance = minimum + random() % range;
            int speed = radius * (hammer ? 55 : 100) / 600 + (random() & 31);
            Ff7BattleParticlePoint position = new((short)(center.X + (dx * distance >> 12)), 0, (short)(center.Z + (dz * distance >> 12)));
            sprites[i] = new(position, new((short)(dx * speed >> 12), 0, (short)(dz * speed >> 12)), scale);
        }
        pass.Allocate(new Ff7BattlePrimaryToyBoxLayer(hammer, scale, sprites) { Owner = controller.Owner });
    }
}
