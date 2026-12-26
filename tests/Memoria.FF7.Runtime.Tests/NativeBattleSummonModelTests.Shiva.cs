using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunShiva()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, random.NextCrt)
        {
            SummonPoint = (joint, local) => joint is 47 or 48 ? new Vector3(100, -2500, 1000) + local : throw new InvalidOperationException("Shiva used an unexpected joint.")
        };
        var primary = Ff7BattlePrimaryEffects.ScheduleShiva(new(), 0, 0);
        int[] counts = new int[12];
        int stars = 0;
        int shatter = 0;
        for (int age = 0; age < 260; age++)
        {
            primary = Ff7BattlePrimaryEffects.Advance(primary, context);
            Check(primary.ImpactTargets == 0 && primary.PositionedSounds.Count == 0, "Shiva duplicated a sound or contact.");
            if (age is 114 or 182 or 210 or 245)
            {
                primary = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(primary))!;
            }
            foreach (var draw in primary.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryShivaFlakesDraw field:
                        foreach (var flake in field.Flakes)
                        {
                            if (flake.Remaining > 0)
                            {
                                if (flake.Star)
                                {
                                    stars++;
                                }
                                else
                                {
                                    counts[11]++;
                                }
                            }
                        }
                        break;
                    case Ff7BattlePrimaryShivaSparksDraw sparkles:
                        counts[9] += sparkles.Sparks.Count(spark => spark.Life > 0);
                        break;
                    case Ff7BattlePrimaryShivaDraw packet:
                        counts[packet.Resource]++;
                        if (packet.Resource is 7 or 8)
                        {
                            Check(packet.Position == new Ff7BattleBraverPoint(100, -2500, 500), "Shiva lost the focus point on her hand.");
                        }
                        break;
                    case Ff7BattlePrimaryShivaShatterDraw explosion:
                        Check(explosion.Frame == age - 225, "Shiva changed the crystal breakup frame.");
                        shatter++;
                        break;
                }
            }
            if (age == 200)
            {
                Check(random.Capture().CrtSeed == 0xB437B464, $"Shiva changed the debris launch order. {random.Capture().CrtSeed:X8}");
            }
        }
        int[] expected = [25, 25, 25, 25, 1800, 0, 100, 65, 100, 8400, 960, 8990];
        Check(counts.SequenceEqual(expected) && stars == 4335 && shatter == 120 && random.Capture().CrtSeed == 0xACBCFB47, $"Shiva changed particle lifetimes or CRT usage. {string.Join(',', counts)}, stars {stars}, shatter {shatter}, seed {random.Capture().CrtSeed:X8}");
        Check(!primary.HasCallbacks && primary.StageTransparency == 0, "Shiva left active callbacks or stage dimming.");
        int last = -1;
        bool installed = CheckSummonLayers(0x39, battle =>
        {
            if (battle.PrimaryEffects is { } effects && effects.Slots.OfType<Ff7BattlePrimaryShiva>().FirstOrDefault() is { } active)
            {
                int age = active.Age - 1;
                if (age == last)
                {
                    return;
                }
                Check(age == last + 1 && battle.Action?.Summon?.Age == age + 16, $"Shiva lost synchronization with the installed animation at {age}.");
                if (age == 121)
                {
                    Check(effects.Draws.OfType<Ff7BattlePrimaryShivaDraw>().Any(packet => packet.Resource == 7 && packet.Position == active.Anchor), "Shiva missed the installed hand attachment.");
                }
                last = age;
            }
        });
        if (installed)
        {
            Check(last == 254, $"Shiva stopped before party return. Last age {last}.");
            Ff7Installation installation = Ff7Installation.Discover(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")!);
            int faces = 0;
            for (int i = 0; i < 4; i++)
            {
                var geometry = Ff7PcExecutableData.LoadBattleShivaCrystal(installation, i);
                faces += geometry.Length;
                if (i == 0)
                {
                    Check(geometry[0].Position(0) == new Vector3(-2471, -7260, 4112), "Shiva changed the first detached face.");
                }
            }
            Check(faces == 596, "Shiva lost crystal faces.");
        }
    }
}
