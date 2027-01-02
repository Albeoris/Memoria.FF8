using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunHades()
    {
        var field = new Ff7BattleHadesField([new(1, 0, 0)], [new(210, 0, 0)], [], [], 0, 0, 0, 0, 0);
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            var installation = Ff7Installation.Discover(directory);
            field = Ff7PcExecutableData.LoadBattleHadesField(installation);
            Check(field.Points.Length == 20 && field.Velocities.Length == 20 && field.Shades.Length == 16 && field.Ring.Length == 4, "Hades lost its mist field.");
            foreach (var (resource, count) in new[] { (0, 72), (2, 56), (12, 80) })
            {
                var mesh = Ff7PcExecutableData.LoadBattleHadesMesh(installation, resource);
                Check(mesh.Faces.Length == count, $"Hades lost the faces of mesh {resource}.");
            }
        }
        var random = new Ff7BattleRng(new byte[3988], new(new byte[8]));
        int samples = 0;
        int age = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 510, () =>
        {
            samples++;
            return random.NextCrt();
        }, JointPoint: (slot, joint) => new(100 * slot, -300, age))
        {
            HadesField = () => field
        };
        var effects = Ff7BattlePrimaryEffects.ScheduleHades(new(), 1900, 2048, 0x10);
        int[] counts = new int[13];
        int[] smoke = new int[Enum.GetValues<Ff7BattleHadesPart>().Length];
        int[] trails = new int[3];
        for (; age < 453; age++)
        {
            effects = Ff7BattlePrimaryEffects.Advance(effects, context);
            if (age is 78 or 181 or 213 or 363 or 397)
            {
                effects = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(effects))!;
            }
            Check(effects.ImpactTargets == 0 && effects.PositionedSounds.Count == 0, "Hades duplicated a cast receipt.");
            foreach (var draw in effects.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryHadesDraw part:
                        counts[part.Resource]++;
                        if (part.Resource == 12)
                        {
                            Check(part.Position is { X: 400, Z: 377 }, "Hades did not capture the target joint.");
                        }
                        if (age == 177 && part.Resource == 9)
                        {
                            Check(part.Position == new Ff7BattleParticlePoint(-281, -4599, 1332), $"Hades lost its swinging light anchor. {part.Position}");
                        }
                        if (age == 7 && part.Resource == 4)
                        {
                            Check(part.Position == new Ff7BattleParticlePoint(2568, -200, 1503), $"Hades lost the fire origin. {part.Position}");
                        }
                        break;
                    case Ff7BattlePrimaryHadesSmokeDraw cloud:
                        int count = cloud.Particles.Count(p => p.Life != 0);
                        var first = cloud.Particles[0];
                        if (age == 62 && cloud.Part == Ff7BattleHadesPart.Ground)
                        {
                            Check(first is { Scale: 5871, Position: { X: -23, Y: -146, Z: 122 } }, $"Hades changed the first ground cloud. {first}");
                        }
                        if (age == 232 && cloud.Part == Ff7BattleHadesPart.Cauldron)
                        {
                            Check(first is { Scale: 3321, Position: { X: 224, Y: -33, Z: 61 } }, $"Hades changed the first cauldron cloud. {first}");
                        }
                        if (age == 378 && cloud.Part == Ff7BattleHadesPart.Fog && !string.IsNullOrWhiteSpace(directory))
                        {
                            Check(first is { Scale: 6399, Position: { X: -1194, Y: -813, Z: -1531 } }, $"Hades changed the first fog vector. {first}");
                        }
                        counts[6] += count;
                        smoke[(int)cloud.Part] += count;
                        break;
                    case Ff7BattlePrimaryHadesTrailDraw trail:
                        trails[trail.Width < 0 ? 2 : trail.Width == 0 ? 0 : 1] += trail.Segments;
                        break;
                }
            }
            int expected = age switch
            {
                55 => 52,
                61 => 84,
                72 => 700,
                115 => 4812,
                125 => 5078,
                175 => 7152,
                205 => 7223,
                230 => 7566,
                260 => 10161,
                330 => 15813,
                375 => 22197,
                410 => 25794,
                417 => 26240,
                443 => 26243,
                _ => samples
            };
            Check(expected == samples, $"Hades changed the random stream at {age}. Expected {expected}, received {samples}.");
        }
        int[] expectedCounts = [317, 0, 1004, 0, 4512, 0, 58618, 63, 189, 12, 2256, 201, 145];
        Check(counts.SequenceEqual(expectedCounts) && trails.SequenceEqual([2820, 3720, 81]) && random.Capture().CrtSeed == 0x0239B5BA, $"Hades changed the draw order. {string.Join(',', counts)}, smoke {string.Join(',', smoke)}, ribbons {string.Join(',', trails)}, seed {random.Capture().CrtSeed:X8}.");
        Check(!effects.HasCallbacks && effects.StageTransparency == 384 && effects.Draws.Count == 0, "Hades left residual callbacks.");
        int last = -1;
        bool released = false;
        bool finished = false;
        bool installed = CheckSummonLayers(0x44, battle =>
        {
            if (last == 449 && battle.PrimaryEffects?.Slots.OfType<Ff7BattlePrimaryHades>().Any() != true)
            {
                if (!released)
                {
                    Check(battle.StageFade is { Transparency: 384, Red: 0, Green: 0, Blue: 0, Ramp: null }, "Hades changed the last native stage write.");
                    released = true;
                }
                if (battle.Action is null)
                {
                    Check(battle.RenderStageFade is { Transparency: 384, Ramp: null } && battle.PrimaryEffects is not { HasCallbacks: true }, $"Hades lost its final stage packet or retained callbacks. {battle.RenderStageFade}");
                    finished = true;
                }
                return;
            }
            if (battle.PrimaryEffects?.Slots.OfType<Ff7BattlePrimaryHades>().FirstOrDefault() is not { } main || main.Age - 1 == last)
            {
                return;
            }
            last++;
            Check(main.Age == last + 1 && battle.Action?.Summon?.Age == last + 16, $"Hades lost synchronization at {last}.");
        });
        if (installed)
        {
            Check(last == 449 && released && finished, $"Hades stopped early at {last}.");
        }
    }
}
