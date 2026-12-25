using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleEyeFlashPart
{
    Source,
    Pulse,
    Hit
}

public sealed record Ff7BattlePrimaryEyeFlashController(Ff7BattlePrimaryFamily Family, int Target, Ff7BattleBraverPoint Origin) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEyeFlashLayer(Ff7BattlePrimaryFamily Family, Ff7BattleEyeFlashPart Part, Ff7BattleBraverPoint Point) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEyeFlashDraw(Ff7BattlePrimaryFamily Family, Ff7BattleEyeFlashPart Part, Ff7BattleBraverPoint Position, int Frame, int Scale, byte Weight) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleEyeFlash(Ff7BattlePrimaryState state, int source, ushort targets, Ff7BattlePrimaryFamily family, int owner = 0)
    {
        ValidateTargets(targets);
        if (!BitOperations.IsPow2(targets) || family is not (Ff7BattlePrimaryFamily.EyeFlash or Ff7BattlePrimaryFamily.RedEyeFlash or Ff7BattlePrimaryFamily.BlueEyeFlash))
        {
            throw new InvalidDataException("FFVII eye flash requires a single target and a supported light palette.");
        }
        return ScheduleGroup(state, new(family, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeEyeFlashTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Vector3 joint = context.JointPoint?.Invoke(group.Source, 9) ?? throw new InvalidOperationException("FFVII eye flash requires the source joint.");
        pass.Allocate(new Ff7BattlePrimaryEyeFlashController(group.Family, target, Ff7BattleBraverPoint.At(joint)) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteEyeFlash(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryEyeFlashLayer layer)
        {
            return AdvanceEyeFlashLayer(layer, pass);
        }
        Ff7BattlePrimaryEyeFlashController controller = (Ff7BattlePrimaryEyeFlashController)callback;
        Ff7BattlePrimaryFamily family = controller.Family;
        Ff7BattleBraverPoint origin = controller.Origin;
        int age = controller.Age;
        switch (age)
        {
            case 0:
                // The original controller only initializes the source. Its destination words are zero.
                short yaw = Ff7BattleEffectMatrix.ProjectileYaw(origin, new(0, 0, 0));
                Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(0, 0, 100), Ff7BattleEffectMatrix.RotateYxz(new(0, yaw, 0)));
                pass.Allocate(new Ff7BattlePrimaryEyeFlashLayer(family, Ff7BattleEyeFlashPart.Source, Ff7BattleEffectMatrix.Add(origin, offset)) { Owner = controller.Owner });
                break;
            case 2:
                pass.StageRed = 0;
                pass.StageGreen = 0;
                pass.StageBlue = 0;
                pass.StageTransparency = 4096;
                pass.HideScene = true;
                break;
            case 4:
                pass.HideScene = false;
                pass.StageTransparency = 0;
                pass.Allocate(new Ff7BattlePrimaryEyeFlashLayer(family, Ff7BattleEyeFlashPart.Pulse, origin) { Owner = controller.Owner });
                if (family == Ff7BattlePrimaryFamily.BlueEyeFlash)
                {
                    pass.FadeTo(4096, 15);
                }
                break;
            case 20 when family == Ff7BattlePrimaryFamily.BlueEyeFlash:
                pass.FadeTo(0, 15);
                break;
            case 30:
                pass.Contact(controller.Target);
                pass.PositionedSounds.Add(new(149, controller.Target, 64));
                break;
            case >= 31 and <= 34:
                Ff7BattlePrimaryContext context = pass.Context!;
                Func<int> random = context.NextCrt;
                for (int i = 0; i < 2; i++)
                {
                    Vector3 joint = context.JointPoint?.Invoke(controller.Target, 0) ?? throw new InvalidOperationException("FFVII eye flash requires the target joint.");
                    Ff7BattleBraverPoint hit = new((short)(joint.X + random() % 1000 - 500), (short)(joint.Y + random() % 1000 - 500), (short)(joint.Z + random() % 1000 - 500));
                    pass.Allocate(new Ff7BattlePrimaryEyeFlashLayer(family, Ff7BattleEyeFlashPart.Hit, hit) { Owner = controller.Owner });
                }
                break;
        }
        return age == 39 ? null : controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceEyeFlashLayer(Ff7BattlePrimaryEyeFlashLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        bool white = layer.Family == Ff7BattlePrimaryFamily.EyeFlash;
        switch (layer.Part)
        {
            case Ff7BattleEyeFlashPart.Source:
                pass.Emit(new Ff7BattlePrimaryEyeFlashDraw(layer.Family, layer.Part, layer.Point, age, 6144, 255));
                return age == 5 ? null : layer with { Age = age + 1 };
            case Ff7BattleEyeFlashPart.Hit:
                pass.Emit(new Ff7BattlePrimaryEyeFlashDraw(layer.Family, layer.Part, layer.Point, age, white ? 8192 : 6144, white ? (byte)255 : (byte)128));
                return age == 7 ? null : layer with { Age = age + 1 };
            case Ff7BattleEyeFlashPart.Pulse:
                if (white && age == 30)
                {
                    return null;
                }
                // The shared white ramp adds before drawing. Red and blue add after drawing.
                int rising = white ? Math.Min(age + 1, 15) : age;
                int falling = (white ? 30 : 31) - age;
                byte brightness = (byte)(17 * (age < 16 ? rising : falling));
                pass.Emit(new Ff7BattlePrimaryEyeFlashDraw(layer.Family, layer.Part, layer.Point, age, 0, brightness));
                return age == 30 ? null : layer with { Age = age + 1 };
            default:
                throw new InvalidDataException("FFVII eye flash has an unknown layer.");
        }
    }
}
