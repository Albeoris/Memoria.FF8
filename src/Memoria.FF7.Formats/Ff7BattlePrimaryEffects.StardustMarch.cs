using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryStardustMarchController(ushort Targets, Ff7BattleBraverPoint Source, Ff7BattleBraverPoint Center) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryStardustMarchLayer(int Resource, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Vector = null, Ff7BattleSearchScopeBasis? Basis = null, int Scale = 4096, int Frame = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryStardustMarchDraw(int Resource, Ff7BattleBraverPoint Position, byte Weight, Ff7BattleSearchScopeBasis? Basis = null, int Scale = 4096, int Frame = 0) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleStardustMarch(Ff7BattlePrimaryState state, ushort targets, Vector3 source, Vector3 center, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryStardustMarchController(targets, Ff7BattleBraverPoint.At(source), Ff7BattleBraverPoint.At(center)) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteStardustMarch(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryStardustMarchController controller)
        {
            switch (age)
            {
                case 0:
                    pass.Allocate(new Ff7BattlePrimaryStardustMarchLayer(20, controller.Source, controller.Center) { Owner = controller.Owner });
                    pass.StageTransparency = 4096;
                    break;
                case 13:
                    pass.Allocate(new Ff7BattlePrimaryStardustMarchLayer(-1, controller.Source) { Owner = controller.Owner });
                    break;
                case 70:
                    pass.ContactMask(controller.Targets);
                    break;
                case 79:
                    pass.FadeTo(0, 20);
                    return null;
            }
            return controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryStardustMarchLayer layer = (Ff7BattlePrimaryStardustMarchLayer)callback;
        Ff7BattleBraverPoint point = layer.Position;
        switch (layer.Resource)
        {
            case -1:
            {
                int level = age == 0 ? 32768 : 65535 - (age - 1) * (65535 / 15);
                if (level <= 0)
                {
                    return null;
                }
                byte shade = (byte)(level >> 8);
                pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw(shade, shade, shade));
                break;
            }
            case 20:
            {
                int scale = 12288 + (Ff7BattleSearchScopeEffect.Sine(age * 768) >> 1);
                int power = age < 16 ? 16 : 47 - 2 * age;
                pass.Emit(new Ff7BattlePrimaryStardustMarchDraw(20, point, StardustGlow(power), Scale: scale, Frame: Math.Min(6, pass.StardustMarchFrame & 32767)));
                if (age < 15)
                {
                    point = point with { Y = (short)(point.Y - 100) };
                }
                if (age == 15)
                {
                    pass.StardustMarchFrame++;
                    LaunchStardustMarch(pass, layer);
                }
                if (age == 29)
                {
                    return null;
                }
                break;
            }
            case 21:
            {
                int power = 16 - age - Math.Min(age, 14);
                pass.Emit(new Ff7BattlePrimaryStardustMarchDraw(21, point, StardustGlow(power), Scale: (short)((age + 1) * 2048)));
                if (age == 15)
                {
                    return null;
                }
                break;
            }
            case 23:
            case 24:
            {
                int frames = layer.Resource == 23 ? 16 : 8;
                int frame = layer.Frame + age;
                if (frame >= frames)
                {
                    frame = frames - 4 + (frame & 3);
                }
                byte shade = ExpandEffectBrightness(Math.Min(8, 55 - age) * 16);
                pass.Emit(new Ff7BattlePrimaryStardustMarchDraw(layer.Resource, point, shade, layer.Basis, Frame: Math.Min(frame + 1, frames - 1)));
                if (age == 54)
                {
                    return null;
                }
                break;
            }
            case 0:
                EmitStardustMarchCore(pass, layer);
                if (age == 49)
                {
                    return null;
                }
                break;
            case 22:
                pass.Emit(new Ff7BattlePrimaryStardustMarchDraw(22, point, ExpandEffectBrightness(Math.Min(8, 15 - age) * 16), Scale: layer.Scale));
                if (age == 14)
                {
                    return null;
                }
                point = Ff7BattleEffectMatrix.Add(point, layer.Vector!);
                break;
            case >= 12 and <= 17:
            {
                int scale = 2048 + 128 * age;
                Ff7BattleSearchScopeBasis spin = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age * 512), (short)(age * 256)));
                pass.Emit(new Ff7BattlePrimaryStardustMarchDraw(layer.Resource, point, 255, Ff7BattleEffectMatrix.Scale(spin, scale, scale, scale)));
                point = Ff7BattleEffectMatrix.Add(point, layer.Vector!);
                if (point.Y > -100)
                {
                    pass.Allocate(new Ff7BattlePrimaryStardustMarchLayer(18, point with { Y = 0 }) { Owner = layer.Owner });
                    return null;
                }
                if (age == 19)
                {
                    return null;
                }
                break;
            }
            case 18:
            {
                int scale = 4096 + 256 * age;
                Ff7BattleSearchScopeBasis spin = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age * 256), 0));
                pass.Emit(new Ff7BattlePrimaryStardustMarchDraw(18, point, ExpandEffectBrightness(128 - 6 * age), Ff7BattleEffectMatrix.Scale(spin, scale, scale, scale)));
                if (age == 19)
                {
                    return null;
                }
                break;
            }
            default:
                throw new InvalidDataException("Unknown FFVII Stardust March layer.");
        }
        return layer with { Position = point, Age = age + 1 };
    }

    private static byte StardustGlow(int power) => ExpandEffectBrightness(unchecked((byte)(power * 8)));

    private static void LaunchStardustMarch(PrimaryPass pass, Ff7BattlePrimaryStardustMarchLayer layer)
    {
        Ff7BattleBraverPoint start = layer.Position;
        Ff7BattleBraverPoint end = layer.Vector!;
        Ff7BattleBraverPoint direction = new((short)(end.X - start.X), (short)(end.Y - start.Y), (short)(end.Z - start.Z));
        Ff7BattleSearchScopeBasis aim = Ff7BattleSearchScopeEffect.AimFromDirection(direction);
        int distance = (short)Math.Sqrt(direction.Position.LengthSquared());
        pass.Allocate(new Ff7BattlePrimaryStardustMarchLayer(21, start) { Owner = layer.Owner });
        pass.Allocate(new Ff7BattlePrimaryStardustMarchLayer(0, start, Basis: aim, Scale: distance / 15) { Owner = layer.Owner });
        Func<int> random = pass.Context!.NextCrt;
        for (int index = 0; index < 10; index++)
        {
            BattleRotationWords rotation = new((short)((random() & 1023) - 512), (short)((random() & 1023) + 512), 1024);
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(Ff7BattleEffectMatrix.RotateXyz(rotation), aim);
            basis = Ff7BattleEffectMatrix.Scale(basis, 8192, (short)(distance * 4096 / 2000), 8192);
            pass.Allocate(new Ff7BattlePrimaryStardustMarchLayer(23 + (index & 1), start, Basis: basis, Frame: random() & 7) { Owner = layer.Owner });
        }
    }

    private static void EmitStardustMarchCore(PrimaryPass pass, Ff7BattlePrimaryStardustMarchLayer layer)
    {
        int age = layer.Age;
        int power = Math.Min(8, Math.Min(age, 51 - age));
        Func<int> random = pass.Context!.NextCrt;
        Ff7BattleBraverPoint point = layer.Position;
        pass.Emit(new Ff7BattlePrimaryStardustMarchDraw(1 + age % 10, point, ExpandEffectBrightness(power * 16), WaveIdentity));
        Ff7BattleSearchScopeBasis spin = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age * 512), (short)(age * 256)));
        pass.Emit(new Ff7BattlePrimaryStardustMarchDraw(11, point, ExpandEffectBrightness((64 + (random() & 63)) * power / 8), spin));
        Ff7BattleSearchScopeBasis core = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)(age * 64), (short)(age * 64)));
        pass.Emit(new Ff7BattlePrimaryStardustMarchDraw(0, point, Ff7BattleStageFade.Alpha((short)(4096 - power * 512)), core));
        if ((age & 1) == 0)
        {
            int scale = 2048 + (random() & 2047);
            pass.Allocate(new Ff7BattlePrimaryStardustMarchLayer(22, point, Velocity(512), Scale: scale) { Owner = layer.Owner });
        }
        if (age % 3 == 0)
        {
            pass.Allocate(new Ff7BattlePrimaryStardustMarchLayer(12 + random() % 6, point, Velocity(256)) { Owner = layer.Owner });
        }

        Ff7BattleBraverPoint Velocity(int spread)
        {
            BattleRotationWords rotation = new((short)(random() % (2 * spread) - spread), (short)(random() % (2 * spread) - spread), 0);
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Compose(layer.Basis!, Ff7BattleEffectMatrix.RotateXyz(rotation));
            return Ff7BattleEffectMatrix.Transform(new(0, 0, (short)layer.Scale), basis);
        }
    }
}
