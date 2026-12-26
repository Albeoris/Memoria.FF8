using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunRamuh()
    {
        int age = 0;
        var random = new Ff7BattleRng(new byte[3988], new(new byte[8]));
        var origin = ImmutableArray.CreateRange(Enumerable.Repeat(new Vector3(-10, -139, 0), 136));
        var increment = ImmutableArray.CreateRange(Enumerable.Repeat(new Vector3(0, -1, 0), 136));
        var terrain = new Ff7BattleSummonTerrain([new(0, 55, origin, increment)]);
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, random.NextCrt, JointPoint: (slot, selector) => new(100 * slot, selector, -500))
        {
            RamuhRock = () => terrain,
            SummonPoint = (joint, local) => joint == 45 && local == new Vector3(0, 0, -500) ? new(age, -2500, 500) : throw new InvalidOperationException("Ramuh missed the staff joint.")
        };
        var effects = Ff7BattlePrimaryEffects.ScheduleRamuh(new(), 8000, 2048, 0x30);
        int[] counts = new int[15];
        int flashes = 0;
        for (; age < 265; age++)
        {
            effects = Ff7BattlePrimaryEffects.Advance(effects, context);
            if (age is 36 or 88 or 172 or 197 or 237 or 248)
            {
                effects = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(effects))!;
            }
            Check(effects.ImpactTargets == 0 && effects.PositionedSounds.Count == 0, "Ramuh duplicated a cast receipt.");
            foreach (var draw in effects.Draws)
            {
                if (draw is Ff7BattlePrimaryMindblowPulseDraw pulse)
                {
                    if (pulse.Brightness != 0)
                    {
                        flashes++;
                    }
                    continue;
                }
                if (draw is not Ff7BattlePrimaryRamuhDraw part)
                {
                    continue;
                }
                counts[part.Resource]++;
                if (part.Resource == 0 && age == 4)
                {
                    Check(part.Position == new Ff7BattleParticlePoint(10, -139, 8000), "Ramuh lost the mirrored rock anchor.");
                }
                if (part.Resource == 0 && age >= 154 || part.Resource is 6 or 7 or 8 or 11 or 12)
                {
                    int frame = part.Resource == 0 ? 154 : part.Resource is 11 or 12 ? 184 : 193;
                    Check(part.Position == new Ff7BattleParticlePoint((short)frame, -2500, 500), $"Ramuh sampled the wrong staff frame at {age}.");
                }
                if (part.Resource == 10)
                {
                    Check(part.Position is { X: 400 or 500, Y: 0, Z: -500 } && part.Frame == (age - 239) % 11, "Ramuh lost its target joint or impact frame.");
                }
            }
            if (age == 94)
            {
                Check(random.Capture().CrtSeed == 0x928B609E, $"Ramuh changed the debris stream. {random.Capture().CrtSeed:X8}");
            }
        }
        int[] expected = [486, 352, 1320, 660, 0, 1320, 192, 360, 168, 0, 40, 5, 15, 0, 175];
        Check(counts.SequenceEqual(expected) && flashes == 10 && random.Capture().CrtSeed == 0x2108E3BC, $"Ramuh changed its callback order. {string.Join(',', counts)}, flashes {flashes}, seed {random.Capture().CrtSeed:X8}");
        Check(!effects.HasCallbacks && effects.StageTransparency == 0, "Ramuh did not release its terrain or stage dimming.");
        int last = -1;
        int target = -1;
        Vector3 home = default;
        bool installed = CheckSummonLayers(0x3B, battle =>
        {
            if (battle.PrimaryEffects?.Slots.OfType<Ff7BattlePrimaryRamuh>().FirstOrDefault() is not { } main || main.Age - 1 == last)
            {
                return;
            }
            last++;
            var summon = battle.Action?.Summon;
            Check(main.Age == last + 1 && summon?.Age == last + 16, $"Ramuh lost synchronization at {last}.");
            if (last is 34 or 35 or 44 or 89 or 103 or 104 or 105)
            {
                var camera = summon!.Camera!;
                var view = summon.CameraView!.Value;
                int shift = last switch
                {
                    34 => -50,
                    35 => 50,
                    44 => -30,
                    89 or 103 => 10,
                    104 => 1,
                    _ => 0
                };
                Check(view.Position.X == camera.Position.Point.X * main.Space.Sign + shift && view.Focus.X == camera.Focus.Point.X * main.Space.Sign + shift, $"Ramuh changed the camera shake at {last}.");
            }
            if (last == 104)
            {
                Check(summon?.Model?.Position.Y == -4609 && main.Anchor.Y == -4609, "Ramuh spawned below the raised rock.");
            }
            if (last == 208)
            {
                target = BitOperations.TrailingZeroCount(main.Targets);
                home = battle.VisualPlacement(target).Position;
            }
            if (last is 209 or 210 or 238 or 239)
            {
                int dx = last == 209 ? -50 : last == 239 ? 1 : 0;
                Check(battle.VisualPlacement(target).Position == home + new Vector3(dx, 0, 0), $"Ramuh lost its target shake at {last}.");
            }
        });
        if (installed)
        {
            Check(last == 258, $"Ramuh stopped before party return. Last age {last}.");
            var installation = Ff7Installation.Discover(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")!);
            var mesh = Ff7PcExecutableData.LoadBattleRamuhSurface(installation);
            Check(mesh.Faces.Count(face => face.AlternatePalette) == 186 && mesh.Faces.Count(face => !face.Textured) == 16, "Ramuh changed the rock palettes.");
            foreach (int resource in new[] { 0, 6, 8, 11 })
            {
                Check(Ff7PcExecutableData.LoadBattleRamuhBolt(installation, resource).Count == (resource == 11 ? 11 : 4), $"Ramuh lost the lightning sheet {resource}.");
            }
        }
    }
}
