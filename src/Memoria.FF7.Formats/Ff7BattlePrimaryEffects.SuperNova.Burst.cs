using System.Collections.Immutable;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimarySuperNovaBurst(int Resource, ImmutableArray<Ff7BattleParticlePoint> Stars) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySuperNovaBurstDraw(int Resource, int Angle, byte Brightness, ImmutableArray<Ff7BattleParticlePoint> Stars) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private static void StartSuperNovaBurst(PrimaryPass pass, int owner)
    {
        pass.Allocate(new Ff7BattlePrimarySuperNovaBurst(34, []) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimarySuperNovaBurst(35, []) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimarySuperNovaBurst(36, []) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimarySuperNovaBurst(-1, []) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteSuperNovaBurst(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        var burst = (Ff7BattlePrimarySuperNovaBurst)callback;
        int age = burst.Age;
        byte brightness = Level(age);
        switch (burst.Resource)
        {
            case 34:
                pass.Emit(new Ff7BattlePrimarySuperNovaBurstDraw(34, 0, brightness, []));
                break;
            case 35:
                // The first rotation uses the color left by the second rotation of the previous pass.
                pass.Emit(new Ff7BattlePrimarySuperNovaBurstDraw(35, age * 8, Level(age - 1), []));
                pass.Emit(new Ff7BattlePrimarySuperNovaBurstDraw(35, -age * 8, brightness, []));
                break;
            case 36:
                pass.Emit(new Ff7BattlePrimarySuperNovaBurstDraw(36, age * 4, brightness, []));
                break;
            case -1:
                return AdvanceSuperNovaBurstStars(burst, pass, brightness);
            default:
                throw new InvalidDataException("Unknown FFVII Super Nova burst layer.");
        }
        return age == 69 ? null : burst with { Age = age + 1 };

        static byte Level(int age) => age < 60 ? (byte)128 : (byte)(WaveCosine((age - 60) * 102) * 128 >> 12);
    }

    private static Ff7BattlePrimarySuperNovaBurst? AdvanceSuperNovaBurstStars(Ff7BattlePrimarySuperNovaBurst burst, PrimaryPass pass, byte brightness)
    {
        const int groupSize = 8;
        const int lifetime = 20;
        if (burst.Stars.Length != Math.Min(lifetime - 1, burst.Age) * groupSize)
        {
            throw new InvalidDataException("FFVII Super Nova lost the burst star bank.");
        }
        if (!burst.Stars.IsEmpty)
        {
            pass.Emit(new Ff7BattlePrimarySuperNovaBurstDraw(-1, 0, brightness, burst.Stars));
        }
        Func<int> random = pass.Context!.NextCrt;
        // Eight free slots are reused per pass. The original scan always takes the lowest free group.
        int insert = burst.Age % lifetime * groupSize;
        var stars = ImmutableArray.CreateBuilder<Ff7BattleParticlePoint>(Math.Min(lifetime - 1, burst.Age + 1) * groupSize);
        for (int i = 0; i <= burst.Stars.Length; i++)
        {
            if (i == insert)
            {
                for (int k = 0; k < groupSize; k++)
                {
                    random();
                    short x = (short)(random() % 3000 - 1500);
                    short y = (short)(random() % 3000 - 1500);
                    stars.Add(new(x, y, 11400));
                }
            }
            if (i < burst.Stars.Length && burst.Stars[i] is { Z: > 600 } point)
            {
                stars.Add(point with { Z = (short)(point.Z - 600) });
            }
        }
        return burst.Age == 69 ? null : burst with { Age = burst.Age + 1, Stars = stars.MoveToImmutable() };
    }
}
