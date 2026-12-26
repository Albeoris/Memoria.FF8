using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryDiamondFlashController(int Source, ushort Targets, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Center, Ff7BattleSearchScopeBasis Aim) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDiamondFlashLayer(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis? Basis = null, Ff7BattleBraverPoint? Velocity = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDiamondFlashSmoke(int Resource, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, int LaunchAge, Ff7BattleBraverPoint Center, int Brightness = 12) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDiamondFlashSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, byte Brightness) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryDiamondFlashModelDraw(int Model, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, byte Weight) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleDiamondFlash(Ff7BattlePrimaryState state, int source, ushort targets, Ff7BattlePrimaryContext context, int owner = 0)
    {
        ValidateTargets(targets);
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(context.JointPoint?.Invoke(source, 9) ?? throw new InvalidOperationException("FFVII Diamond Flash requires the source joint."));
        Ff7BattleBraverPoint center = Ff7BattleBraverPoint.At(context.TargetMaskCenter?.Invoke(targets) ?? throw new InvalidOperationException("FFVII Diamond Flash requires the target center."));
        Ff7BattleSearchScopeBasis aim = BeamAim(origin, center with { Y = (short)(center.Y - 800) });
        PrimaryPass pass = new(state, context) { StageRed = 0, StageGreen = 0, StageBlue = 0 };
        pass.Allocate(new Ff7BattlePrimaryDiamondFlashController(source, targets, origin, center, aim) { Owner = owner });
        pass.FadeTo(3584, 20);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteDiamondFlash(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        if (callback is Ff7BattlePrimaryDiamondFlashLayer layer)
        {
            return AdvanceDiamondFlashLayer(layer, pass);
        }
        if (callback is Ff7BattlePrimaryDiamondFlashSmoke smoke)
        {
            return AdvanceDiamondFlashSmoke(smoke, pass);
        }
        var controller = (Ff7BattlePrimaryDiamondFlashController)callback;
        int age = controller.Age;
        int owner = controller.Owner;
        Ff7BattleBraverPoint origin = controller.Origin;
        Ff7BattleBraverPoint center = controller.Center;
        Func<int> random = context.NextCrt;
        if (age is 0 or 30 or 70)
        {
            Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(context.ActorRoot?.Invoke(controller.Source) ?? throw new InvalidOperationException("FFVII Diamond Flash requires the source placement."));
            ushort sound = age == 0 ? (ushort)680 : age == 30 ? (ushort)302 : (ushort)374;
            pass.PositionedSounds.Add(new(sound, -1, 64, Channel: age == 30 ? 2 : 1, Point: point));
        }
        if (age == 0)
        {
            pass.Allocate(new Ff7BattlePrimaryDiamondFlashLayer(2, origin) { Owner = owner });
        }
        if (age < 20)
        {
            BattleRotationWords rotation = new((short)(random() % 1600 - 800), (short)(random() % 1600 - 800), 0);
            Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(0, 0, 4000), Ff7BattleEffectMatrix.RotateXyz(rotation));
            Ff7BattleBraverPoint velocity = new((short)(-offset.X / 15), (short)(-offset.Y / 15), (short)(-offset.Z / 15));
            pass.Allocate(new Ff7BattlePrimaryDiamondFlashLayer(1, Ff7BattleEffectMatrix.Add(origin, offset), Velocity: velocity) { Owner = owner });
        }
        if (age is >= 10 and < 25)
        {
            for (int i = 0; i < 4; i++)
            {
                BattleRotationWords rotation = new((short)(random() % 1600 - 800), 0, (short)(random() & 4095));
                pass.Allocate(new Ff7BattlePrimaryDiamondFlashLayer(3, origin, Ff7BattleEffectMatrix.RotateZyx(rotation)) { Owner = owner });
            }
        }
        if (age is 60 or 65 or 70)
        {
            pass.Allocate(new Ff7BattlePrimaryDiamondFlashLayer(0, origin) { Owner = owner });
        }
        if (age is >= 30 and < 60)
        {
            for (int i = 0; i < 4; i++)
            {
                int angle = random() & 4095;
                int cosine = WaveCosine(angle);
                int sine = Ff7BattleSearchScopeEffect.Sine(angle);
                Ff7BattleBraverPoint point = new((short)(origin.X + (cosine * 600 >> 12)), (short)(origin.Y + (sine * 600 >> 12)), origin.Z);
                short x = (short)(center.X + (cosine * 2000 >> 12) - point.X);
                short z = (short)(center.Z - (sine * 2000 >> 12) - point.Z);
                Ff7BattleBraverPoint direction = Ff7BattleSearchScopeEffect.Normalize(new(x, -point.Y, z));
                Ff7BattleBraverPoint velocity = new((short)(direction.X * 1000 >> 12), (short)(direction.Y * 1000 >> 12), (short)(direction.Z * 1000 >> 12));
                int model = 4 + (random() & 1) * 3;
                pass.Allocate(new Ff7BattlePrimaryDiamondFlashLayer(model, point, Ff7BattleSearchScopeEffect.AimFromDirection(velocity), velocity) { Owner = owner });
            }
        }
        if (age is >= 35 and < 50)
        {
            SpawnDiamondFlashSmoke(pass, controller, random, true);
        }
        if (age is >= 40 and < 55)
        {
            SpawnDiamondFlashSmoke(pass, controller, random, false);
        }
        if (age == 60)
        {
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(UltimaBeamTilt, controller.Aim);
            pass.Allocate(new Ff7BattlePrimaryDiamondFlashLayer(13, origin, basis) { Owner = owner });
            pass.Allocate(new Ff7BattlePrimaryDiamondFlashLayer(10, origin, basis, Ff7BattleEffectMatrix.Transform(new(0, 0, 1200), controller.Aim)) { Owner = owner });
        }
        if (age == 70)
        {
            pass.Allocate(new Ff7BattlePrimaryDiamondFlashLayer(-1, origin) { Owner = owner });
        }
        if (age == 80)
        {
            pass.PositionedSounds.Add(new(0, -1, 0, Channel: 2));
            pass.ContactMask(controller.Targets);
        }
        if (age == 89)
        {
            pass.FadeTo(0, 10);
            return null;
        }
        return controller with { Age = age + 1 };
    }

    private static void SpawnDiamondFlashSmoke(PrimaryPass pass, Ff7BattlePrimaryDiamondFlashController controller, Func<int> random, bool secondary)
    {
        for (int i = 0; i < 3; i++)
        {
            random();
            short height = (short)(-random() % (secondary ? 1200 : 1500));
            BattleRotationWords rotation = new((short)((random() & 2047) - 1024), (short)(random() & 4095), 0);
            Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(0, height, 0), Ff7BattleEffectMatrix.RotateYxz(rotation));
            Ff7BattleBraverPoint point = Ff7BattleEffectMatrix.Add(controller.Center, offset);
            Ff7BattleBraverPoint velocity = new((short)(offset.X / 4), (short)(offset.Y / 4), (short)(offset.Z / 4));
            byte variant = (byte)(random() & 1);
            if (secondary)
            {
                pass.SecondaryCallbacks.Add(new Ff7BattleTimedBillboard(Ff7BattleBillboardBank.DiamondFlash, point, 18) { Velocity = velocity, Palette = variant });
            }
            else
            {
                pass.Allocate(new Ff7BattlePrimaryDiamondFlashSmoke(16 + variant, point, velocity, controller.Age, controller.Center) { Owner = controller.Owner });
            }
        }
    }

    private static Ff7BattlePrimaryDiamondFlashSmoke? AdvanceDiamondFlashSmoke(Ff7BattlePrimaryDiamondFlashSmoke smoke, PrimaryPass pass)
    {
        int age = smoke.Age;
        int brightness = smoke.Brightness;
        pass.Emit(new Ff7BattlePrimaryDiamondFlashSpriteDraw(smoke.Resource, smoke.Position, age >> 1, ExpandEffectBrightness(brightness * 10)));
        Ff7BattleBraverPoint velocity = Ff7BattleEffectMatrix.ApplyEighthDrag(smoke.Velocity);
        Ff7BattleBraverPoint point = Ff7BattleEffectMatrix.Add(smoke.Position, velocity);
        if (smoke.LaunchAge + age >= 60)
        {
            brightness--;
            short dx = (short)(point.X - smoke.Center.X);
            short dy = (short)(point.Y + 1000);
            int distance = (int)Math.Sqrt(dx * dx + dy * dy);
            if (distance == 0 || brightness == 0)
            {
                return null;
            }
            if (distance < 2000)
            {
                int radius = (2000 - distance) * 400 / 2000;
                Ff7BattleBraverPoint direction = Ff7BattleSearchScopeEffect.Normalize(new(dx, dy, 0));
                point = new((short)(point.X + (direction.X * radius >> 12)), (short)(point.Y + (direction.Y * radius >> 12)), point.Z);
            }
        }
        return age + 1 == (smoke.Resource == 16 ? 10 : 16) ? null : smoke with { Age = age + 1, Velocity = velocity, Position = point, Brightness = brightness };
    }

    private static Ff7BattlePrimaryDiamondFlashLayer? AdvanceDiamondFlashLayer(Ff7BattlePrimaryDiamondFlashLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        int model = layer.Model;
        int sine = Ff7BattleSearchScopeEffect.Sine(51 * age);
        Ff7BattleBraverPoint point = layer.Position;
        Ff7BattleSearchScopeBasis basis;
        if (model == -1)
        {
            pass.Emit(new Ff7BattlePrimaryMindblowPulseDraw((byte)(Ff7BattleSearchScopeEffect.Sine(68 * age) * 255 >> 12)));
            return age == 29 ? null : layer with { Age = age + 1 };
        }
        if (model < 3)
        {
            int scale = model switch
            {
                0 => sine * 24576 >> 12,
                1 => Ff7BattleSearchScopeEffect.Sine(68 * age) >> 1,
                _ => Ff7BattleSearchScopeEffect.Sine(12 * age) * 24576 >> 12
            };
            int transparency = model switch
            {
                0 => sine,
                1 => 0,
                _ => 4096 - Ff7BattleSearchScopeEffect.Sine(25 * age)
            };
            basis = Ff7BattleEffectMatrix.Scale(model == 2 ? Ff7BattleEffectMatrix.RotateXyz(default) : UltimaBeamTilt, scale, scale, scale);
            pass.Emit(new Ff7BattlePrimaryDiamondFlashModelDraw(model, point, basis, Ff7BattleStageFade.Alpha((short)transparency)));
            int duration = model == 0 ? 20 : model == 1 ? 15 : 80;
            return age + 1 == duration ? null : layer with { Age = age + 1, Position = layer.Velocity is { } delta ? Ff7BattleEffectMatrix.Add(point, delta) : point };
        }
        if (model == 3)
        {
            Ff7BattleBraverPoint offset = Ff7BattleEffectMatrix.Transform(new(0, 0, (short)(8000 - age * 533)), layer.Basis!);
            basis = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateXyz(new(1024, 0, 0)), layer.Basis!);
            basis = Ff7BattleEffectMatrix.Scale(basis, 24576, 12288, 12288);
            pass.Emit(new Ff7BattlePrimaryDiamondFlashModelDraw(3, Ff7BattleEffectMatrix.Add(point, offset), basis, Ff7BattleStageFade.Alpha((short)WaveCosine(68 * age))));
            return age == 14 ? null : layer with { Age = age + 1 };
        }
        if (model is 4 or 7)
        {
            basis = Ff7BattleEffectMatrix.Scale(layer.Basis!, 4096, 4096, 4096 + Ff7BattleSearchScopeEffect.Sine(age * 128));
            for (int i = 0; i < 3; i++)
            {
                pass.Emit(new Ff7BattlePrimaryDiamondFlashModelDraw(model + i, point, basis, 255));
            }
            Ff7BattleBraverPoint moved = Ff7BattleEffectMatrix.Add(point, layer.Velocity!);
            return age == 7 || moved.Y > 0 ? null : layer with { Age = age + 1, Position = moved };
        }
        if (model == 13)
        {
            int radial = 24576 - age * 450;
            basis = Ff7BattleEffectMatrix.Scale(layer.Basis!, radial, Math.Min(6, age) * 1800, radial);
            byte weight = Ff7BattleStageFade.Alpha((short)(sine >> 1));
            pass.Emit(new Ff7BattlePrimaryDiamondFlashModelDraw(13, point, basis, weight));
            pass.Emit(new Ff7BattlePrimaryDiamondFlashModelDraw(14, point, basis, weight));
            return age == 19 ? null : layer with { Age = age + 1 };
        }
        if (model == 10)
        {
            basis = Ff7BattleEffectMatrix.Scale(layer.Basis!, 18432, 18432, 18432);
            byte weight = ExpandEffectBrightness(WaveCosine(51 * age) >> 5);
            for (int i = 0; i < 3; i++)
            {
                pass.Emit(new Ff7BattlePrimaryDiamondFlashModelDraw(10 + i, point, basis, weight));
            }
            pass.Emit(new Ff7BattlePrimaryDiamondFlashSpriteDraw(19, point, age & 1, ExpandEffectBrightness(sine >> 5)));
            Ff7BattleBraverPoint moved = Ff7BattleEffectMatrix.Add(point, layer.Velocity!);
            pass.Allocate(new Ff7BattlePrimaryDiamondFlashLayer(15, moved, layer.Basis) { Owner = layer.Owner });
            return age == 5 ? null : layer with { Age = age + 1, Position = moved };
        }
        if (age >= 3)
        {
            int scale = 24576 - age * 600;
            basis = Ff7BattleEffectMatrix.Scale(layer.Basis!, scale, scale, scale);
            pass.Emit(new Ff7BattlePrimaryDiamondFlashModelDraw(15, point, basis, Ff7BattleStageFade.Alpha((short)sine)));
        }
        return age == 19 ? null : layer with { Age = age + 1 };
    }
}
