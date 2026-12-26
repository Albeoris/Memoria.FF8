using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimarySuperNovaRay(BattleRotationWords Rotation, int Length) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySuperNovaSunDraw(int Resource, Ff7BattleParticlePoint Position, int Scale, int Frame = 0, byte Weight = 255, BattleRotationWords Rotation = default, bool CameraFacing = false, bool Translucent = false) : Ff7BattlePrimaryDraw
{
    public Matrix4x4 Transform()
    {
        if (Resource == 10)
        {
            Matrix4x4 ray = Ff7BattleEffectMatrix.RotateZyx(Rotation).Matrix;
            return Matrix4x4.CreateScale(Scale / 4096f, 32512f / 4096, 32512f / 4096) * ray;
        }
        if (Resource == 11 && Frame == 1)
        {
            return Matrix4x4.CreateScale(Scale / 4096f, Ff7BattlePrimaryEffects.SunRayThickness(Rotation.Z) / 4096f, 0);
        }
        return Ff7BattleEffectMatrix.ScaledYxzMatrix(Rotation, Scale);
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryCallback? ExecuteSuperNovaRay(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimarySuperNovaRay ray = (Ff7BattlePrimarySuperNovaRay)callback;
        int length = Ff7BattleSearchScopeEffect.Sine(ray.Age * 45) * ray.Length >> 12;
        byte weight = Ff7BattleStageFade.Alpha((short)Ff7BattleSearchScopeEffect.Sine(ray.Age * 22));
        pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(10, default, length, Weight: weight, Rotation: ray.Rotation, CameraFacing: true));
        return ray.Age == 44 ? null : ray with { Age = ray.Age + 1 };
    }

    private static void TickSuperNovaSun(PrimaryPass pass, int owner, int time)
    {
        if (time < 840)
        {
            Func<int> random = pass.Context!.NextCrt;
            BattleRotationWords rotation = new((short)(512 - (random() & 1023)), 0, (short)(random() & 4095));
            pass.Allocate(new Ff7BattlePrimarySuperNovaRay(rotation, 24576 + random() % 7936) { Owner = owner });
        }
        if (time is >= 830 and < 850)
        {
            int scale = Ff7BattleSearchScopeEffect.Sine((time - 830) * 51) * 32512 >> 12;
            pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(11, default, scale, CameraFacing: true));
        }
        if (time is >= 870 and < 988)
        {
            pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(15, default, 12288));
            pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(16, new(1500, 600, 2000), 8192));
            pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(13, new(-1800, 0, 8000), 16384, Rotation: new(0, 2048, 0)));
            pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(14, new(1800, -600, 12000), 16384, Rotation: new(0, 2048, 0)));
            Ff7BattleParticlePoint position = time <= 960 ? new(-200, 400, 15000) : new(-200, 900, 16000);
            pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(12, position, 4096, Rotation: new(0, 2048, -128)));
            if (time == 870)
            {
                AddSuperNovaComet(pass, owner, new(400, 800, 20000), new(-5, -10, -344), 60, new(12288, 12288, 24576), new(0, 0, 0));
            }
        }
        if (time is >= 960 and < 990)
        {
            EmitSuperNovaLens(pass, time - 960);
        }
        if (time is >= 990 and < 1010)
        {
            int age = time - 990;
            byte weight = ExpandEffectBrightness(127 + (Ff7BattleSearchScopeEffect.Sine(age * 46) * 128 >> 12));
            pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(18, default, 16384, age, weight, new(0, -1024, 0)));
            pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(19, default, 15360, Rotation: new(0, 2048, 0)));
        }
        if (time is >= 1012 and < 1376)
        {
            EmitSuperNovaCorona(pass, time - 1012);
        }
        if (time is >= 1257 and < 1376)
        {
            pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(30, new(0, 0, 3500), 2048, Rotation: new(0, 3072, 0)));
        }
    }

    private static void EmitSuperNovaLens(PrimaryPass pass, int age)
    {
        ReadOnlySpan<byte> frames = [3, 1, 2, 3, 1, 0];
        int offset = 0;
        int step = 300;
        for (int i = 0; i < age; i++)
        {
            step -= step / 6;
            offset += step;
        }
        byte weight = ExpandEffectBrightness(WaveCosine(age * 34) * 128 >> 12);
        for (int i = 0; i < frames.Length; i++)
        {
            short displacement = (short)(offset * (i + 1) / 6);
            pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(17, new(displacement, (short)-displacement, (short)-displacement), 12288, frames[i], weight, CameraFacing: true));
        }
    }

    internal static int SunRayThickness(int angle) => WaveCosine(angle) * 32 >> 12;

    private static void EmitSuperNovaCorona(PrimaryPass pass, int age)
    {
        int scale = 512 + Math.Max(0, age - 24) * 18;
        pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(38, default, scale, Rotation: new((short)(age * 32), (short)(age * 16), 0)));
        pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(38, default, scale, Rotation: new((short)(age * 32), (short)(-age * 32), 0), Translucent: true));
        int halo = scale * 3968 >> 12;
        pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(21, default, halo, Weight: 128, Rotation: new(0, 0, (short)(age * 16)), CameraFacing: true));
        pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(22, default, halo, Weight: 128, Rotation: new(0, 0, (short)(-age * 16)), CameraFacing: true));
        if (age is >= 8 and < 16)
        {
            short angle = (short)((age - 8) * 128);
            pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(11, default, Ff7BattleSearchScopeEffect.Sine(angle), 1, Rotation: new(0, 0, angle), CameraFacing: true));
        }
        if (age is >= 10 and < 18)
        {
            pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(27, default, Ff7BattleSearchScopeEffect.Sine((age - 10) * 128) * 3, CameraFacing: true));
        }
        if (age is >= 18 and < 24)
        {
            if (age == 19)
            {
                pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw(255, 255, 255));
            }
            else
            {
                int resource = age switch
                {
                    18 => 23,
                    20 => 24,
                    21 or 22 => 25,
                    _ => 26
                };
                pass.Emit(new Ff7BattlePrimarySuperNovaSunDraw(resource, default, 32512, Weight: age < 22 ? (byte)255 : (byte)0, CameraFacing: true));
            }
        }
    }
}
