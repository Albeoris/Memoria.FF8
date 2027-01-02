using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryGrudgeInitializer(int Target) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGrudgeController(int Target, Ff7BattleBraverPoint Position, int Radius, Ff7BattleSearchScopeBasis? Facing = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGrudgeSprite(Ff7BattleBraverPoint Position, int Scale, bool Skull) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGrudgeDraw(Ff7BattleBraverPoint Position, int Scale, bool Skull, int Frame, byte Brightness) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleGrudge(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleWithRelease(state, new Ff7BattlePrimaryGrudgeInitializer(BitOperations.TrailingZeroCount(targets)) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteGrudge(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Grudge requires the target model and camera.");
        switch (callback)
        {
            case Ff7BattlePrimaryGrudgeInitializer initializer:
                Vector3 point = context.JointPoint?.Invoke(initializer.Target, 0) ?? throw new InvalidOperationException("FFVII Grudge requires the target joint.");
                int radius = Math.Min(1266, context.UnscaledRadius(initializer.Target) + 224);
                pass.Allocate(new Ff7BattlePrimaryGrudgeController(initializer.Target, Ff7BattleBraverPoint.At(point), radius) { Owner = initializer.Owner });
                return null;
            case Ff7BattlePrimaryGrudgeController controller:
                return AdvanceGrudge(controller, pass, context);
            case Ff7BattlePrimaryGrudgeSprite sprite:
                int brightness = sprite.Skull ? Math.Min(Math.Min(age * 16, 96), (25 - age) * 12) : 128;
                pass.Emit(new Ff7BattlePrimaryGrudgeDraw(sprite.Position, sprite.Scale, sprite.Skull, sprite.Skull ? 0 : age, ExpandEffectBrightness(brightness)));
                return age == (sprite.Skull ? 25 : 11) ? null : sprite with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Grudge callback.");
        }
    }

    private static Ff7BattlePrimaryGrudgeController? AdvanceGrudge(Ff7BattlePrimaryGrudgeController controller, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Ff7BattleBraverPoint point = controller.Position;
        Ff7BattleSearchScopeBasis? facing = controller.Facing;
        int age = controller.Age;
        if (age is 2 or 6 or 9)
        {
            facing ??= Ff7BattleEffectMatrix.FaceCameraXZ(point, context.ScriptCamera?.Invoke() ?? throw new InvalidOperationException("FFVII Grudge requires the script camera."));
            Vector3 direction = age switch
            {
                2 => new(128, -3078, 0),
                6 => new(-2048, 2048, 0),
                _ => new(1800, 512, 0)
            };
            (short x, short y, _) = Ff7BattleSearchScopeEffect.NormalizeComponents(direction, out _);
            int half = controller.Radius >> 1;
            int distance = half + context.NextCrt() % half;
            Ff7BattleBraverPoint offset = new((short)(x * distance >> 12), (short)(y * distance >> 12), 0);
            Ff7BattleBraverPoint position = Ff7BattleEffectMatrix.Add(point, Ff7BattleEffectMatrix.Transform(offset, facing));
            int scale = ((controller.Radius << 12) / 350) * (2560 + context.NextCrt() % 2048) >> 12;
            pass.Allocate(new Ff7BattlePrimaryGrudgeSprite(position, scale, false) { Owner = controller.Owner });
        }
        if (age == 12)
        {
            pass.Allocate(new Ff7BattlePrimaryGrudgeSprite(point, (controller.Radius << 12) / 800, true) { Owner = controller.Owner });
        }
        if (age == 35)
        {
            pass.Contact(controller.Target);
        }
        if (age is 2 or 12 or 35)
        {
            ushort sound = age switch
            {
                2 => 421,
                12 => 420,
                _ => 424
            };
            pass.PositionedSounds.Add(new(sound, -1, 64, Point: point));
        }
        return age == 40 ? null : controller with { Age = age + 1, Facing = facing };
    }
}
