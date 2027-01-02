using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunPhoenix()
    {
        CheckPhoenixCamera(1, new(new(-6214, -1636, 2918), new(0, -1396, 300)));
        CheckPhoenixCamera(-1, new(new(2923, -1474, -6789), new(0, -1396, -300)));
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, random.NextCrt);
        var state = Ff7BattlePrimaryEffects.SchedulePhoenix(new(), 300, 0);
        int[] counts = new int[9];
        for (int age = 0; age <= 215; age++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.ImpactTargets == 0 && state.PositionedSounds.Count == 0, "Phoenix duplicated a sound or contact.");
            if (age is 19 or 94 or 123 or 174)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (var draw in state.Draws.OfType<Ff7BattlePrimaryPhoenixDraw>())
            {
                counts[draw.Resource] += draw.Particles?.Length ?? 1;
            }
            var main = state.Slots.OfType<Ff7BattlePrimaryPhoenix>().SingleOrDefault();
            var ground = state.Draws.OfType<Ff7BattlePrimaryPhoenixGroundDraw>().SingleOrDefault();
            Check((ground is not null) == (age < 54), $"Phoenix retained or missed the terrain at {age}.");
            if (age == 11)
            {
                Check(main!.Particles.Single().Point == new Ff7BattleParticlePoint(-159, -3102, 134), "Phoenix falling spark changed.");
            }
            if (age == 39)
            {
                Check(ground!.RingHeight(18) == -94 && ground.RingHeight(10) == -94 && ground.RingHeight(9) == 0, "Phoenix concentric wave changed.");
            }
            if (age == 75)
            {
                var first = main!.Particles[0];
                Check(first.Point == new Ff7BattleParticlePoint(-432, -500, 474) && first.Step.Y == -753 && first.Scale == 568, $"Phoenix ascent changed to {first}.");
                Check(main.Ribbons.Single() == new Ff7BattlePhoenixRibbon(new(759, -500, 1293), 346, 28, 78, 0), "Phoenix vertical ribbon changed.");
            }
            if (age == 119)
            {
                Check(main is { Particles.Length: 45, Ribbons.Length: 20, Sectors: 0xFFFFF } && main.Ribbons[0].HalfWidth(false) == 16, "Phoenix spiral sector or closing width changed.");
            }
            if (age == 121)
            {
                var first = main!.Particles.First(p => p.Burst);
                Check(first.Point == new Ff7BattleParticlePoint(-434, -1997, 0) && first.Step == new Ff7BattleParticlePoint(-407, 2, 0) && first.Scale == 628, $"Phoenix shower changed to {first}.");
            }
            if (age == 150)
            {
                var flames = state.Draws.OfType<Ff7BattlePrimaryPhoenixDraw>().Where(d => d.Resource == 4).ToArray();
                Check(flames.Length == 4 && flames[0].Position == new Ff7BattleParticlePoint(0, -211, 14615) && flames[1].Position == new Ff7BattleParticlePoint(0, -2008, 5577), $"Phoenix flame positions changed to {flames[0].Position}, {flames[1].Position}.");
                Check(main!.Ribbons.Single() == new Ff7BattlePhoenixRibbon(new(0, -3000, -1000), 2871, -34, 218, 0) && main.Particles[0] == new Ff7BattlePhoenixParticle(new(-725, 1647, 0), new(0, 0, 386), 8908, 0), "Phoenix first ray or flare changed.");
                Check(main.Particles[0].FlamePosition() == new Ff7BattleParticlePoint(-725, -1385, -321), "Phoenix flare axis changed.");
            }
            if (age == 184)
            {
                Check(main is { Particles.Length: 60, Ribbons.Length: 11 } && main.Particles[^1].Age == 0 && state.PhoenixRayAngle == 0x2EB, "Phoenix final flare pair changed.");
            }
            if (age == 214)
            {
                Check(main is { Particles.Length: 0, Ribbons.Length: 0 }, "Phoenix retained expired children.");
            }
            uint? seed = age switch
            {
                11 => 0x18BE873A,
                29 => 0x45099BEC,
                75 => 0xB01C0D7C,
                90 => 0x4E0814EC,
                119 => 0xC8DB7C98,
                120 => 0xC73E8AA8,
                150 => 0xAF7E3C6A,
                184 => 0xA53F3F9E,
                203 => 0xB774500A,
                _ => null
            };
            Check(seed is null || random.Capture().CrtSeed == seed, $"Phoenix CRT state at {age} changed to {random.Capture().CrtSeed:X8}.");
        }
        Check(!state.HasCallbacks && state.PhoenixRayAngle == 0x81A && counts.SequenceEqual(new[] { 65, 65, 60, 15, 260, 65, 5045, 120, 2100 }), $"Phoenix lifetime or particle counts changed to {string.Join(',', counts)}.");
        state = Ff7BattlePrimaryEffects.SchedulePhoenix(state, -300, 2048);
        for (int age = 0; age <= 150; age++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
        }
        Check(state.Draws.OfType<Ff7BattlePrimaryPhoenixDraw>().First().Position.Z == -14615, "Phoenix did not mirror the flames on the opposite side.");
        Check(state.PhoenixRayAngle == 715, "Phoenix lost its previous ray angle on the next cast.");
        int last = -1;
        bool installed = CheckSummonLayers(0x42, battle =>
        {
            if (battle.PrimaryEffects?.Slots.OfType<Ff7BattlePrimaryPhoenix>().SingleOrDefault() is { } active)
            {
                int age = active.Age - 1;
                if (age == last)
                {
                    return;
                }
                Check(age == last + 1 && battle.Action?.Summon?.Age == age + 16, $"Phoenix lost synchronization at {age}.");
                if (age is >= 95 and <= 110)
                {
                    var summon = battle.Action!.Summon!;
                    var view = summon.CameraView!.Value;
                    int sign = summon.Yaw == 0 ? 1 : -1;
                    bool overrideActive = view.Focus.X == view.Position.X && view.Focus.Y == view.Position.Y + 1000 && view.Focus.Z == view.Position.Z - sign * 1500;
                    Check(overrideActive == (age < 110), $"Phoenix camera at {age} was {view}.");
                }
                if (age is 75 or 76 or 119 or 120)
                {
                    var y = battle.Action?.Summon?.Model?.Position.Y;
                    Check(y == (age == 75 ? -1000 : age == 76 ? -1033 : -2466), $"Phoenix installed rise at {age} was {y}.");
                }
                last = age;
            }
        });
        Check(!installed || last == 214, $"Phoenix stopped at {last}.");
    }

    private static void CheckPhoenixCamera(int sign, Ff7BattleCameraView view)
    {
        for (int age = 95; age < 110; age++)
        {
            if (age == 102)
            {
                view = JsonSerializer.Deserialize<Ff7BattleCameraView>(JsonSerializer.SerializeToUtf8Bytes(view));
            }
            view = Ff7BattleSession.PhoenixCamera(view, sign, 512);
            Ff7BattleCameraPoint? expected = (sign, age) switch
            {
                (1, 95) => new(-6212, -2436, 4416),
                (1, 96) => new(-6212, -3236, 5915),
                (1, 101) => new(-6212, -7232, 13408),
                (1, 102) => new(-6212, -8031, 14907),
                (1, 109) => new(-6212, -13625, 25392),
                (-1, 95) => new(2922, -2273, -8287),
                (-1, 96) => new(2922, -3072, -9785),
                (-1, 101) => new(2922, -7069, -17275),
                (-1, 102) => new(2922, -7868, -18773),
                (-1, 109) => new(2922, -13462, -29257),
                _ => null
            };
            Check((expected is null || view.Position == expected) && view.Focus.X == view.Position.X && view.Focus.Y == view.Position.Y + 1000 && view.Focus.Z == view.Position.Z - sign * 1500 && view.FocalLength == 512, $"Phoenix {sign} camera at {age} was {view}.");
        }
    }
}
