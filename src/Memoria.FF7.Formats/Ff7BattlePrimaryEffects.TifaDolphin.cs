namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryTifaDolphin(int Source, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, int Gravity, int Scale, short Pitch = 0, short PitchStep = 5) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTifaDolphinDraw(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, int Frame, int Fade) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryTifaController? AdvanceDolphinBlow(Ff7BattlePrimaryTifaController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int source = controller.Source;
        int owner = controller.Owner;
        Ff7BattlePrimaryContext context = pass.Context!;
        Func<int> random = context.NextCrt;
        if (age is >= 10 and <= 13)
        {
            int radius = context.UnscaledRadius(source);
            int size = Math.Clamp(radius + 50, 256, 1600);
            var torso = Ff7BattleBraverPoint.At(context.BonePosition!(source, 1));
            var step = CidParticleStep(context.ActorRotation(source).Y, -(size * 300 / 256));
            Ff7BattleBraverPoint origin = new((short)(torso.X + step.X), 0, (short)(torso.Z + step.Z));
            if (age == 10)
            {
                var start = origin with { Y = (short)(-size * 400 / 256) };
                Ff7BattleBraverPoint velocity = new((short)(-step.X / 20), (short)(-size * 480 / 256), (short)(-step.Z / 20));
                pass.Allocate(new Ff7BattlePrimaryTifaDolphin(source, start, velocity, size * 60 / 256, size * 16) { Owner = owner });
                int vertical = size * 4096 / 750;
                int width = vertical / 3;
                pass.Allocate(new Ff7BattlePrimaryTifaModel(9, origin, width, width, 20, 14, 8, vertical, -vertical / 24) { Owner = owner });
                int scale = size * 4096 / 450 / 3;
                pass.Allocate(new Ff7BattlePrimaryTifaModel(10, origin, scale, scale, 20, 14, 8) { Owner = owner });
                pass.PositionedSounds.Add(new(406, -1, 64, Point: torso));
            }
            int cloud = Math.Clamp(radius, 256, 1266);
            int spread = cloud * 580 / 256;
            int rise = cloud * 470 / 256;
            int gravity = cloud * 58 / 256;
            int elevation = cloud * 300 / 256;
            for (int i = 0; i < 18; i++)
            {
                short x = (short)(origin.X + random() % (spread * 2) - spread);
                short y = (short)(-random() % elevation);
                short z = (short)(origin.Z + random() % (spread * 2) - spread);
                int lift = -(rise + random() % (rise >> 2));
                int fall = gravity + random() % (gravity >> 2);
                int scale = cloud * 8 * (1792 + random() % 1280) >> 12;
                int delay = random() % 4;
                pass.Allocate(new Ff7BattlePrimaryTifaSprite(2, new(x, y, z), scale, 0, lift, fall, delay) { Owner = owner });
            }
        }
        if (age is >= 9 and <= 18)
        {
            ReadOnlySpan<int> starts = [9, 10, 12, 15, 16, 18];
            ReadOnlySpan<short> heights = [-200, -600, -900, -1100, -1500, -2000];
            int i = starts.IndexOf(age);
            if (i >= 0)
            {
                var point = context.JointPoint!(controller.Target, 0);
                Ff7BattleBraverPoint origin = new((short)((short)point.X + random() % 500 - 250), heights[i], (short)((short)point.Z + random() % 500 - 250));
                int scale = (3328 + random() % 1024) * 2457 >> 12;
                pass.Allocate(new Ff7BattlePrimaryTifaModel(5, origin, scale) { Owner = owner });
            }
        }
        if (age is 10 or 16)
        {
            LaunchFootDust(pass, source);
            LaunchTifaDust(pass, source, 23);
        }
        if (age == 11)
        {
            pass.Contact(controller.Target);
        }
        return age == 23 ? null : controller with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryTifaSprite? AdvanceDolphinDrop(Ff7BattlePrimaryTifaSprite sprite)
    {
        // The PC drop packet has no bound sprite or texture. Its timing and slot ownership remain active.
        int age = sprite.Age;
        if (age >= 10)
        {
            return null;
        }
        if (age < sprite.Delay)
        {
            return sprite with { Age = age + 1 };
        }
        var point = sprite.Position with { Y = (short)(sprite.Position.Y + sprite.Velocity) };
        int speed = (short)(sprite.Velocity + sprite.Gravity);
        return sprite with { Age = age + 1, Position = point, Velocity = speed > 0 ? speed >> 1 : speed, Gravity = sprite.Gravity + (sprite.Gravity >> 5) };
    }

    private static Ff7BattlePrimaryTifaDolphin? AdvanceDolphin(Ff7BattlePrimaryTifaDolphin dolphin, PrimaryPass pass)
    {
        int age = dolphin.Age;
        short yaw = (short)(pass.Context!.ActorRotation(dolphin.Source).Y + 2048);
        var basis = Ff7BattleEffectMatrix.RotateYxz(new(dolphin.Pitch, yaw, 0));
        basis = Ff7BattleEffectMatrix.Scale(basis, dolphin.Scale, dolphin.Scale, dolphin.Scale);
        pass.Emit(new Ff7BattlePrimaryTifaDolphinDraw(dolphin.Position, basis, Math.Min(12, age), Math.Max(0, age - 14) * (4096 / 6)));
        if (age == 20)
        {
            return null;
        }
        int speed = (short)(dolphin.Velocity.Y + dolphin.Gravity);
        return dolphin with
        {
            Age = age + 1,
            Position = Ff7BattleEffectMatrix.Add(dolphin.Position, dolphin.Velocity),
            Velocity = dolphin.Velocity with { Y = (short)(speed > 0 ? speed >> 2 : speed) },
            Gravity = dolphin.Gravity + dolphin.Gravity / 14,
            Pitch = age < 8 ? dolphin.Pitch : (short)(dolphin.Pitch + dolphin.PitchStep),
            PitchStep = age < 8 ? dolphin.PitchStep : (short)(dolphin.PitchStep + 5)
        };
    }

    private static Ff7BattlePrimaryTifaModel? AdvanceTifaBlastModel(Ff7BattlePrimaryTifaModel model, PrimaryPass pass)
    {
        int age = model.Age;
        int shade = 128 - Math.Max(0, age - model.Fade) * (128 / (model.Lifetime - model.Fade));
        byte weight = model.Resource == 12 ? Ff7BattleStageFade.Alpha((short)(Math.Max(0, age - model.Fade) * (4096 / (model.Lifetime - model.Fade)))) : ExpandEffectBrightness(shade);
        int height = model.Resource switch { 9 or 12 => model.Height, 4 => model.Scale + (model.Scale >> 2), _ => model.Scale };
        var basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateXyz(new(0, (short)model.Yaw, 0)), model.Scale, height, model.Scale);
        pass.Emit(new Ff7BattlePrimaryTifaModelDraw(model.Resource, model.Position, model.Scale, basis, weight, model.Palette));
        return age == model.Lifetime ? null : model with
        {
            Age = age + 1,
            Scale = (short)(model.Scale + model.Step),
            Step = model.Step - model.Step / model.Decay,
            Height = model.Height + model.VerticalStep,
            Yaw = (short)(model.Yaw + model.Spin),
            Spin = model.Resource == 12 ? model.Spin : model.Spin - model.Spin / model.Decay
        };
    }
}
