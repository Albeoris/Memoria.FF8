namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryLevel5DeathStage(int FadeAt) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryLevel5DeathLayer(int Target, Ff7BattleBraverPoint Position, bool Model) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryLevel5DeathDraw(Ff7BattleBraverPoint Position, bool Model, int Scale, int Frame, byte Weight) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleLevel5Death(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        // The stage runs before the last 46-frame sprite decrements the active count.
        int lastStart = (System.Numerics.BitOperations.PopCount(targets) - 1) * 2;
        pass.Allocate(new Ff7BattlePrimaryLevel5DeathStage(lastStart + 46) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.Level5Death, targets, 2) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeLevel5Death(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(context.JointPoint?.Invoke(target, 0) ?? throw new InvalidOperationException("FFVII L5 Death requires the selected actor joints."));
        pass.Allocate(new Ff7BattlePrimaryLevel5DeathLayer(target, point, false) { Owner = group.Owner });
        pass.Allocate(new Ff7BattlePrimaryLevel5DeathLayer(target, point, true) { Owner = group.Owner });
        pass.PositionedSounds.Add(new(170, -1, 64, Point: point));
    }

    private static Ff7BattlePrimaryCallback? ExecuteLevel5Death(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryLevel5DeathStage stage:
                pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
                pass.StageTransparency = (short)(age >= 53 ? 0 : (Math.Min(8, age) - Math.Max(0, age - stage.FadeAt)) * 320);
                return age == 53 ? null : stage with { Age = age + 1 };
            case Ff7BattlePrimaryLevel5DeathLayer layer:
                int intensity = Math.Min(8, Math.Min(age, 45 - age));
                if (layer.Model)
                {
                    byte weight = Ff7BattleStageFade.Alpha((short)(4096 - intensity * 256));
                    pass.Emit(new Ff7BattlePrimaryLevel5DeathDraw(layer.Position, true, (900 << 12) / 725, 0, weight));
                }
                else
                {
                    pass.Emit(new Ff7BattlePrimaryLevel5DeathDraw(layer.Position, false, (900 << 12) / 500, age & 7, (byte)(intensity * 16)));
                    if (age == 35)
                    {
                        pass.Contact(layer.Target);
                    }
                }
                return age == 45 ? null : layer with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII L5 Death callback.");
        }
    }
}
