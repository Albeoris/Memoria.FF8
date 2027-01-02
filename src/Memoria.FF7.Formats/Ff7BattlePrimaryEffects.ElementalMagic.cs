using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryFire2Mesh(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, int Model, int ModelStep) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIce2Controller(int Target, Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryIce2Mesh(Ff7BattleBraverPoint Position, short Angle, int? HoldExtension = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBolt2Controller(int Target, Ff7BattleBraverPoint Position, short Radius) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBolt2Mesh(Ff7BattleBraverPoint Position, short Scale = 4096, short Growth = 2048) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBolt2Sprite(int Resource, Ff7BattleBraverPoint Position, short Radius, int Flip = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryElementalMeshDraw(Ff7BattlePrimaryFamily Family, int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight, bool OverrideTexture = false) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryBolt2SpriteDraw(int Resource, Ff7BattleBraverPoint Position, short Radius, int Frame, int Flip, byte Brightness) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static readonly Ff7BattleSearchScopeBasis Fire2Basis = Ff7BattleEffectMatrix.RotateYxz(new(1024, 1024, 1024));

    public static Ff7BattlePrimaryState ScheduleFire2(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Fire2, targets, 0) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleIce2(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Ice2, targets, 0) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleBolt2(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Bolt2, targets, 2) { Owner = owner });
    }

    private static void InitializeElementalMagicTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII elemental magic requires original target joint selectors.");
        Ff7BattleBraverPoint position = Ff7BattleBraverPoint.At(joint(target, 0));
        switch (group.Family)
        {
            case Ff7BattlePrimaryFamily.Fire2:
                short radius = (short)context.UnscaledRadius(target);
                short actorScale = (short)(context.ActorScale?.Invoke(target) ?? 4096);
                int scale = Math.Min(short.MaxValue, unchecked((radius << 4) * actorScale) >> 12);
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Fire2Basis, scale, scale, scale);
                // Every target draws on the same 24 passes and increments one shared model cursor.
                int ordinal = BitOperations.PopCount((uint)(group.Targets & ((1 << target) - 1)));
                pass.Allocate(new Ff7BattlePrimaryFire2Mesh(position with { Y = 0 }, basis, ordinal & 7, BitOperations.PopCount(group.Targets)) { Owner = group.Owner });
                pass.Contact(target);
                break;
            case Ff7BattlePrimaryFamily.Ice2:
                pass.Allocate(new Ff7BattlePrimaryIce2Controller(target, position) { Owner = group.Owner });
                break;
            case Ff7BattlePrimaryFamily.Bolt2:
                pass.Allocate(new Ff7BattlePrimaryBolt2Controller(target, position, (short)context.UnscaledRadius(target)) { Owner = group.Owner });
                break;
            default:
                throw new InvalidOperationException("FFVII elemental magic has no matching target initializer.");
        }
    }

    private static Ff7BattlePrimaryCallback? ExecuteElementalMagic(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryFire2Mesh fire:
                if (age == 24)
                {
                    return null;
                }
                int weight = age < 8 ? (age + 1) * 14 : age < 16 ? 128 : 128 - (age - 15) * 14;
                pass.Emit(new Ff7BattlePrimaryElementalMeshDraw(Ff7BattlePrimaryFamily.Fire2, fire.Model, fire.Position, fire.Basis, ExpandEffectBrightness(weight), age is >= 8 and < 16));
                return fire with { Age = age + 1, Model = (fire.Model + fire.ModelStep) & 7 };
            case Ff7BattlePrimaryIce2Controller ice:
                if (age == 0)
                {
                    pass.Allocate(new Ff7BattlePrimaryIce2Mesh(ice.Position, 0) { Owner = ice.Owner });
                    pass.Allocate(new Ff7BattlePrimaryIce2Mesh(ice.Position, 512) { Owner = ice.Owner });
                    pass.Allocate(new Ff7BattlePrimaryIce2Mesh(ice.Position, -512) { Owner = ice.Owner });
                }
                if (age is 15 or 17 or 19)
                {
                    short angle = age == 15 ? (short)0 : age == 17 ? (short)512 : (short)-512;
                    pass.Allocate(new Ff7BattlePrimaryIce2Mesh(ice.Position, angle, 19 - age) { Owner = ice.Owner });
                }
                if (age == 25)
                {
                    pass.Contact(ice.Target);
                    return null;
                }
                return ice with { Age = age + 1 };
            case Ff7BattlePrimaryIce2Mesh crystal:
                return AdvanceIce2Crystal(crystal, pass);
            case Ff7BattlePrimaryBolt2Controller bolt:
                return AdvanceBolt2(bolt, pass);
            case Ff7BattlePrimaryBolt2Mesh wave:
                short size = wave.Scale;
                Ff7BattleSearchScopeBasis basis = new(new(size, 0, 0), new(0, 0, size), new(0, (short)-size, 0));
                pass.Emit(new Ff7BattlePrimaryElementalMeshDraw(Ff7BattlePrimaryFamily.Bolt2, 4, wave.Position, basis, ExpandEffectBrightness(128 - (age << 4))));
                return age == 7 ? null : wave with { Age = age + 1, Scale = (short)(size + wave.Growth), Growth = (short)(wave.Growth - (wave.Growth >> 2)) };
            case Ff7BattlePrimaryBolt2Sprite sprite:
                int frame = sprite.Resource switch
                {
                    0 => 0,
                    1 or 2 => age,
                    3 => age >> 1,
                    _ => throw new InvalidDataException("FFVII Bolt2 sprite has an invalid resource.")
                };
                int last = sprite.Resource == 0 ? 3 : sprite.Resource == 3 ? 15 : 7;
                byte brightness = ExpandEffectBrightness(sprite.Resource == 0 ? 255 - (age << 6) : 128);
                pass.Emit(new Ff7BattlePrimaryBolt2SpriteDraw(sprite.Resource, sprite.Position, sprite.Radius, frame, sprite.Flip, brightness));
                return age == last ? null : sprite with { Age = age + 1 };
            default:
                throw new InvalidOperationException("FFVII elemental magic has no matching callback.");
        }
    }

    private static Ff7BattlePrimaryIce2Mesh? AdvanceIce2Crystal(Ff7BattlePrimaryIce2Mesh crystal, PrimaryPass pass)
    {
        int age = crystal.Age;
        int scale;
        int weight;
        int turn;
        if (crystal.HoldExtension is int extension)
        {
            int fade = age - 10 - extension;
            if (fade >= 5)
            {
                return null;
            }
            scale = Math.Min(age, 5) * 2048 / 5;
            weight = 128 - Math.Max(fade, 0) * 128 / 5;
            turn = 0;
        }
        else
        {
            if (age >= 15)
            {
                return null;
            }
            scale = 3072 - age * 3072 / 15;
            weight = Math.Min(age, 5) * 128 / 5;
            turn = age;
        }
        short angle = crystal.Angle;
        BattleRotationWords rotation = new((short)(angle + turn * 256), (short)(angle + turn * 128), (short)(-angle + turn * 64));
        Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateYxz(rotation), scale, scale, scale);
        pass.Emit(new Ff7BattlePrimaryElementalMeshDraw(Ff7BattlePrimaryFamily.Ice2, 0, crystal.Position, basis, ExpandEffectBrightness(weight)));
        return crystal with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryBolt2Controller? AdvanceBolt2(Ff7BattlePrimaryBolt2Controller bolt, PrimaryPass pass)
    {
        Func<int> random = pass.Context?.NextCrt ?? throw new InvalidOperationException("FFVII Bolt2 requires the original random source.");
        int age = bolt.Age;
        Ff7BattleBraverPoint origin = bolt.Position;
        if (age == 1)
        {
            pass.Allocate(new Ff7BattlePrimaryBolt2Sprite(0, origin with { Y = 0 }, bolt.Radius) { Owner = bolt.Owner });
            pass.Contact(bolt.Target);
        }
        if ((age & 1) == 0)
        {
            Ff7BattleBraverPoint point = new((short)(origin.X + random() % 2000 - 1000), 0, (short)(origin.Z + random() % 2000 - 1000));
            pass.Allocate(new Ff7BattlePrimaryBolt2Mesh(point) { Owner = bolt.Owner });
        }
        if (age == 8)
        {
            pass.Allocate(new Ff7BattlePrimaryBolt2Sprite(3, origin, bolt.Radius) { Owner = bolt.Owner });
        }
        if (age <= 15)
        {
            Ff7BattleBraverPoint spark = new((short)(origin.X + random() % 1000 - 500), (short)(origin.Y + random() % 1000 - 500), (short)(origin.Z + random() % 1000 - 500));
            int flags = random() & 7;
            pass.Allocate(new Ff7BattlePrimaryBolt2Sprite((flags & 4) != 0 ? 1 : 2, spark, bolt.Radius, flags & 3) { Owner = bolt.Owner });
        }
        return age == 20 ? null : bolt with { Age = age + 1 };
    }
}
