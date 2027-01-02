using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunKjata()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, random.NextCrt, ActorModel: _ => new()) { ModelMask = 16, ActorRoot = _ => new(192, -40, -4700) };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleKjata(new(), 300, 0, 17);
        int[] counts = new int[31];
        Ff7BattleKjataPoint[]? frozen = null;
        Ff7BattlePrimaryState? snapshot = null;
        byte[]? saved = null;
        for (int age = 0; age <= 335; age++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.ImpactTargets == 0 && state.PositionedSounds.Count == 0, "Kjata duplicated a sound or contact.");
            if (age is 11 or 53 or 179 or 284)
            {
                saved = JsonSerializer.SerializeToUtf8Bytes(state);
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(saved)!;
                snapshot = state;
            }
            if (age is 12 or 54 or 180 or 285)
            {
                Check(JsonSerializer.SerializeToUtf8Bytes(snapshot).AsSpan().SequenceEqual(saved), $"Kjata mutated an older snapshot at {age}.");
            }
            if (age is 54 or 79)
            {
                var points = state.Draws.OfType<Ff7BattlePrimaryKjataFieldDraw>().Single().Points;
                frozen ??= points;
                Check(ReferenceEquals(points, frozen), "Kjata rebuilt its frozen lightning every frame.");
            }
            if (age == 80)
            {
                Check(state.Slots.OfType<Ff7BattlePrimaryKjata>().Single().Storm is null && state.Draws.OfType<Ff7BattlePrimaryKjataFieldDraw>().Single().Points.Length == 0, "Kjata retained the completed lightning.");
            }
            foreach (var draw in state.Draws.OfType<Ff7BattlePrimaryKjataDraw>())
            {
                counts[draw.Resource]++;
            }
            if (age == 10)
            {
                var spark = state.Draws.OfType<Ff7BattlePrimaryKjataDraw>().First();
                Check(spark is { Resource: 23, Position: { X: 1608, Y: 0, Z: 2754 }, Scale: 28107 }, $"Kjata first ground arc changed to {spark}.");
            }
            if (age == 50)
            {
                var point = state.Draws.OfType<Ff7BattlePrimaryKjataFieldDraw>().Single().Points[2];
                Check(point is { X: 1185, Y: -8000, Z: 636 }, $"Kjata first fragment changed to {point}.");
            }
            if (age == 93)
            {
                var line = state.Draws.OfType<Ff7BattlePrimaryKjataDraw>().First(packet => packet.Resource == 4);
                Check(line.Basis is { Right: { X: 2891, Y: 0, Z: -2900 }, Up: { X: 2835, Y: -860, Z: 2827 } }, $"Kjata line basis changed to {line.Basis}.");
            }
            if (age == 135)
            {
                var fire = state.Draws.OfType<Ff7BattlePrimaryKjataDraw>().Single(packet => packet.Resource == 2);
                Check(fire.Position == new Ff7BattleParticlePoint(-876, 0, -889), $"Kjata first fire rose at {fire.Position}.");
            }
            if (age is 166 or 174 or 180 or 190 or 214 or 225)
            {
                var trail = state.Draws.OfType<Ff7BattlePrimaryKjataTrailDraw>().Single();
                int expected = age switch
                {
                    166 => 4,
                    174 => 61,
                    180 => 121,
                    190 => 170,
                    214 => 69,
                    _ => 1
                };
                int visible = trail.Embers.Length + state.Draws.OfType<Ff7BattlePrimaryKjataDraw>().Count(packet => packet.Resource == 7);
                Check(visible == expected, $"Kjata emitted {visible} fire sprites instead of {expected} at {age}.");
            }
            if (age == 227)
            {
                Check(state.Slots.OfType<Ff7BattlePrimaryKjata>().Single().Trail is null, "Kjata retained its completed trail.");
            }
            if (age == 273)
            {
                var terrain = state.Draws.OfType<Ff7BattlePrimaryKjataGroundDraw>().Single();
                Check(terrain.RingHeight(0) == -500 && terrain.RingHeight(1) == 0 && state.ActorWrites.Single() is { WorldY: -250, Modifiers.ShadowSuppressed: true }, "Kjata did not interpolate the first ground wave.");
            }
            if (age == 334)
            {
                Check(state.ActorWrites.Single() is { WorldY: -40, Modifiers.ShadowSuppressed: false }, "Kjata did not restore actor height and shadow.");
            }
            uint? seed = age switch
            {
                5 => 0xB90C5187,
                6 => 0xEB36B25E,
                10 => 0xF613C58D,
                16 => 0xDC040FE5,
                49 => 0x66161ABD,
                119 => 0x6EF08150,
                135 => 0x16C7122E,
                164 => 0xAB9112A2,
                165 => 0x5F4B062C,
                190 => 0x015CB8C2,
                214 => 0x301222CA,
                229 => 0xF93A39A3,
                335 => 0xDAC2D2BE,
                _ => null
            };
            Check(seed is null || random.Capture().CrtSeed == seed, $"Kjata changed its CRT stream at {age} to {random.Capture().CrtSeed:X8}.");
        }
        Check(!state.HasCallbacks && state.StageTransparency == 0, "Kjata left callbacks or stage dimming.");
        Check(counts[0] == 60 && counts[1] == 40 && counts[2] == 225 && counts[4] == 90 && counts[5] == 160 && counts[6] == 30 && counts[7] == 360, "Kjata model or fireball lifetime changed.");
        int last = -1;
        bool installed = CheckSummonLayers(0x40, battle =>
        {
            if (battle.PrimaryEffects is { } effects && effects.Slots.OfType<Ff7BattlePrimaryKjata>().FirstOrDefault() is { } active)
            {
                int age = active.Age - 1;
                if (age == last)
                {
                    return;
                }
                Check(age == last + 1 && battle.Action?.Summon?.Age == age + 16, $"Kjata lost synchronization at {age}.");
                if (age == 290)
                {
                    Check(effects.ActorWrites.Count > 0 && active.Actors is { Length: > 0 }, "Kjata did not lift installed enemy models.");
                }
                last = age;
            }
        });
        Check(!installed || last == 334, $"Kjata stopped before party return. Last age {last}.");
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            var faces = Ff7PcExecutableData.LoadBattleKjata(Ff7Installation.Discover(directory));
            Check(faces.Length == 280 && faces[0].Normal == new Ff7BattleParticlePoint(918, -1773, 100), "Kjata crystal normals changed.");
        }
    }
}
