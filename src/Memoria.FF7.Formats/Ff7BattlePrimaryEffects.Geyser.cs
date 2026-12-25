using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleGeyserLevels(short HotSprings, short Magma, short GoldMountain);
public sealed record Ff7BattlePrimaryGeyserController(byte Selector, int Target, Ff7BattleBraverPoint Origin) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGoldCoin(Ff7BattleBraverPoint Position, Ff7BattleParticlePoint Velocity, int Frame, short Roll) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGoldCoinDraw(Ff7BattleBraverPoint Position, int Frame, short Roll, int Fade) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryGeyserFlashDraw(byte Red, byte Green, byte Blue) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleGeyser(Ff7BattlePrimaryState state, int source, ushort targets, byte selector, int owner = 0)
    {
        ValidateTargets(targets);
        if (selector is < 0x51 or > 0x54)
        {
            throw new ArgumentOutOfRangeException(nameof(selector));
        }
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Geyser, targets, 4, Source: source, Variant: selector) { Owner = owner });
    }

    private static void InitializeGeyserTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII geysers require source and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 9));
        _ = joint(target, 0);
        pass.Allocate(new Ff7BattlePrimaryGeyserController(group.Variant, target, origin) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteGeyser(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryGeyserController controller:
                AdvanceGeyserController(controller, pass);
                return controller.Age == (controller.Selector == 0x53 ? 79 : 69) ? null : controller with { Age = controller.Age + 1 };
            case Ff7BattlePrimaryGoldCoin coin:
                return AdvanceGoldCoin(coin, pass);
            default:
                throw new InvalidOperationException("Unknown FFVII geyser callback.");
        }
    }

    private static void AdvanceGeyserController(Ff7BattlePrimaryGeyserController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        byte selector = controller.Selector;
        if (selector != 0x51)
        {
            Ff7BattleGeyserLevels levels = pass.GeyserLevels;
            int delta = age < 16 ? 4 : age > (selector == 0x53 ? 64 : 54) ? -4 : 0;
            switch (selector)
            {
                case 0x52:
                    byte white = unchecked((byte)levels.HotSprings);
                    pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw(white, white, white));
                    pass.GeyserLevels = levels with { HotSprings = unchecked((short)(levels.HotSprings + delta)) };
                    break;
                case 0x53:
                    pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw(unchecked((byte)levels.Magma), 0, 0));
                    pass.GeyserLevels = levels with { Magma = unchecked((short)(levels.Magma + delta)) };
                    pass.CameraFocusYDelta += (short)((age & 1) == 0 ? 32 : -32);
                    break;
                case 0x54:
                    int gold = levels.GoldMountain * (3 + (age & 1)) >> 2;
                    pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw(unchecked((byte)gold), unchecked((byte)gold), unchecked((byte)(gold >> 1))));
                    pass.GeyserLevels = levels with { GoldMountain = unchecked((short)(levels.GoldMountain + delta)) };
                    break;
                default:
                    throw new InvalidDataException("Unknown FFVII geyser resource.");
            }
        }
        if (selector == 0x54)
        {
            if (age < 38)
            {
                for (int i = 0; i < 3; i++)
                {
                    SpawnGoldCoin(controller, pass);
                }
            }
        }
        else if (age == 0)
        {
            pass.Allocate(new Ff7BattlePrimaryEruptionField(controller.Origin, 0, [], selector) { Owner = controller.Owner });
        }
        if (age == 60)
        {
            pass.Contact(controller.Target);
        }
    }

    private static void SpawnGoldCoin(Ff7BattlePrimaryGeyserController controller, PrimaryPass pass)
    {
        Func<int> random = pass.Context!.NextCrt;
        int angle = random() & 4095;
        int speed = random() % 200;
        Ff7BattleParticlePoint velocity = new((short)(Ff7BattleSearchScopeEffect.Sine(angle) * speed >> 12), (short)(-200 - random() % 200), (short)(WaveCosine(angle) * speed >> 12));
        pass.Allocate(new Ff7BattlePrimaryGoldCoin(controller.Origin, velocity, random() & 3, (short)(random() & 4095)) { Owner = controller.Owner });
    }

    private static Ff7BattlePrimaryGoldCoin? AdvanceGoldCoin(Ff7BattlePrimaryGoldCoin coin, PrimaryPass pass)
    {
        pass.Emit(new Ff7BattlePrimaryGoldCoinDraw(coin.Position, coin.Frame, coin.Roll, Math.Max(0, coin.Age - 22)));
        if (coin.Age == 29)
        {
            return null;
        }
        Ff7BattleBraverPoint p = coin.Position;
        Ff7BattleParticlePoint v = coin.Velocity;
        short y = (short)(p.Y + v.Y);
        Ff7BattleBraverPoint position = new((short)(p.X + v.X), Math.Min(y, (short)0), (short)(p.Z + v.Z));
        short vy = (short)((y > 0 ? -v.Y : v.Y) + 20);
        return coin with { Age = coin.Age + 1, Position = position, Velocity = v with { Y = vy }, Roll = unchecked((short)(coin.Roll + 512)) };
    }
}
