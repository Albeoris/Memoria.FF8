using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimarySealEvilController(ushort Targets, Ff7BattleParticlePoint[] Anchors, Ff7BattleSealEvilParticle[][] Waves) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySealEvilDraw(int Resource, Ff7BattleSealEvilParticle[] Wave, int Distance, byte Weight) : Ff7BattlePrimaryDraw;

public readonly record struct Ff7BattleSealEvilParticle(Ff7BattleParticlePoint Anchor, Ff7BattleParticlePoint Step, short Scale, byte Frame)
{
    public Ff7BattleParticlePoint Position(int distance) => new((short)(Anchor.X + Step.X * distance), (short)(Anchor.Y + Step.Y * distance), (short)(Anchor.Z + Step.Z * distance));
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleSealEvil(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimarySealEvilController(targets, [], []) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteSealEvil(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimarySealEvilController controller = (Ff7BattlePrimarySealEvilController)callback;
        Ff7BattlePrimaryContext context = pass.Context!;
        int age = controller.Age;
        Ff7BattleParticlePoint[] anchors = controller.Anchors;
        if (age == 0)
        {
            Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Seal Evil requires target joints.");
            anchors = new Ff7BattleParticlePoint[BitOperations.PopCount(controller.Targets)];
            int index = 0;
            for (int target = 0; target < 10; target++)
            {
                if ((controller.Targets & (1 << target)) != 0)
                {
                    Vector3 point = joint(target, 0);
                    anchors[index++] = new((short)point.X, (short)point.Y, (short)point.Z);
                }
            }
        }

        // Each allocation lives for five draws and a final release pass. The six banks
        // reproduce the first-free order without copying every moving sprite each tick.
        Ff7BattleSealEvilParticle[][] waves = controller.Waves;
        if (age is >= 1 and <= 19)
        {
            for (int index = 0; index < waves.Length; index++)
            {
                int frame = (age - 1 - index + 6) % 6;
                if (frame == 5 || age - 1 - frame > 14)
                {
                    continue;
                }
                int light = frame < 2 ? frame * 64 : 128 - (frame - 2) * 64;
                int ray = frame < 2 ? frame * 64 : 128 - (frame - 2) * 128 / 3;
                pass.Emit(new Ff7BattlePrimarySealEvilDraw(1, waves[index], 5 - frame, (byte)Math.Min(255, light * 2)));
                pass.Emit(new Ff7BattlePrimarySealEvilDraw(0, waves[index], 5 - frame, (byte)Math.Min(255, ray * 2)));
            }
        }
        if (age < 15)
        {
            Ff7BattleSealEvilParticle[][] next = new Ff7BattleSealEvilParticle[Math.Min(6, age + 1)][];
            waves.CopyTo(next, 0);
            next[age % 6] = CreateSealEvilWave(context, anchors);
            waves = next;
        }
        else if (age == 15)
        {
            pass.ContactMask(controller.Targets);
        }
        else if (age == 19)
        {
            waves = [];
        }
        else if (age is 25 or 30)
        {
            pass.Allocate(new Ff7BattlePrimaryGoblinPunchFlash(5) { Owner = controller.Owner });
            pass.PositionedSounds.Add(new(393, -1, 64));
        }
        return age == 36 ? null : controller with { Age = age + 1, Anchors = anchors, Waves = waves };
    }

    private static Ff7BattleSealEvilParticle[] CreateSealEvilWave(Ff7BattlePrimaryContext context, Ff7BattleParticlePoint[] anchors)
    {
        int count = 14 / anchors.Length;
        int offset = count * anchors.Length;
        Ff7BattleSealEvilParticle[] wave = new Ff7BattleSealEvilParticle[2 * offset];
        for (int target = 0; target < anchors.Length; target++)
        {
            for (int i = 0; i < count * 2; i++)
            {
                int yaw = context.NextCrt() & 4095;
                int roll = -(context.NextCrt() & 2047);
                var axis = Ff7BattleEffectMatrix.RotateYxzRight(new(0, (short)yaw, (short)roll));
                int radius = 500 + context.NextCrt() % 500;
                Ff7BattleParticlePoint step = new((short)(axis.X * radius / 4096), (short)(axis.Y * radius / 4096), (short)(axis.Z * radius / 4096));
                short scale = (short)(4096 + (context.NextCrt() & 4095));
                byte frame = (byte)(context.NextCrt() % 3);
                int index = target * count + (i < count ? i : offset + i - count);
                wave[index] = new(anchors[target], step, scale, frame);
            }
        }
        return wave;
    }
}
