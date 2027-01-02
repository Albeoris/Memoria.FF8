using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunIfrit()
    {
        int age = 0;
        var random = new Ff7BattleRng(new byte[3988], new(new byte[8]));
        SceneCameraPlacement visible = new(new(0, -1000, -30000), new(0, -1000, 0));
        SceneCameraPlacement hidden = new(new(0, -1000, 30000), new(0, -1000, 31000));
        Ff7BattleParticlePoint[] vertices = new Ff7BattleParticlePoint[137];
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, random.NextCrt)
        {
            IfritFlight = () => vertices,
            CurrentCamera = () => age == 163 ? visible : hidden,
            SummonPoint = (joint, local) => joint == 5 && local == new Vector3(0, 150, 0) ? new(100, -2350, 1000) : throw new InvalidOperationException("Ifrit missed its attachment.")
        };
        var effects = Ff7BattlePrimaryEffects.ScheduleIfrit(new(), 0, 0);
        int[] counts = new int[15];
        int ground = 0;
        int flame = 0;
        int sparks = 0;
        int heat = 0;
        for (; age < 218; age++)
        {
            effects = Ff7BattlePrimaryEffects.Advance(effects, context);
            if (age is 31 or 142 or 163 or 186 or 202)
            {
                effects = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(effects))!;
            }
            Check(effects.ImpactTargets == 0 && effects.PositionedSounds.Count == 0, "Ifrit duplicated a cast receipt.");
            foreach (var draw in effects.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryIfritDraw part:
                        counts[part.Resource]++;
                        if (part.Resource == 14 && part.Frame == 0)
                        {
                            Check(part.Position == new Ff7BattleParticlePoint(100, -2350, 1000), "Ifrit lost its smoke origin.");
                        }
                        break;
                    case Ff7BattlePrimaryIfritMeshDraw mesh when mesh.Ground:
                        ground++;
                        break;
                    case Ff7BattlePrimaryIfritMeshDraw mesh:
                        flame++;
                        if (age == 161)
                        {
                            Check(mesh.Position == new Ff7BattleParticlePoint(0, 350, 7200) && mesh.Basis.Forward == new Ff7BattleBraverPoint(0, -874, -2111), "Ifrit changed its final charge pose.");
                        }
                        break;
                    case Ff7BattlePrimaryIfritCaptureDraw ripple:
                        Check(ripple.Frame == age - 197 && (age != 202 || ripple.Red == 127) && ripple.Shift(0) is >= -4 and <= 4, "Ifrit changed its heat wave clock.");
                        heat++;
                        break;
                    case Ff7BattlePrimaryIfritEmberDraw:
                        sparks++;
                        break;
                }
            }
        }
        int[] expected = [40, 15, 160, 100, 18, 18, 18, 18, 18, 18, 18, 18, 18, 100, 928];
        Check(counts.SequenceEqual(expected) && ground == 40 && flame == 38 && heat == 10 && sparks == 15 && random.Capture().CrtSeed == 0x50E6AE9B, $"Ifrit changed draws or random consumption. {string.Join(',', counts)}, terrain {ground}, fire {flame}, heat {heat}, sparks {sparks}, seed {random.Capture().CrtSeed:X8}");
        Check(!effects.HasCallbacks && effects.StageTransparency == 0, "Ifrit left active effects.");
        random = new Ff7BattleRng(new byte[3988], new(new byte[8]));
        context = context with { CurrentCamera = () => visible, NextCrt = random.NextCrt };
        effects = Ff7BattlePrimaryEffects.ScheduleIfrit(new(), 0, 0);
        Array.Clear(counts);
        sparks = 0;
        for (age = 0; age < 218; age++)
        {
            effects = Ff7BattlePrimaryEffects.Advance(effects, context);
            if (age == 168)
            {
                Check(effects.Slots.Count(slot => slot != null) == 99, "Ifrit failed to reserve the camera slot during the flight.");
                effects = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(effects))!;
            }
            foreach (var draw in effects.Draws)
            {
                if (draw is Ff7BattlePrimaryIfritEmberDraw)
                {
                    sparks++;
                }
                else if (draw is Ff7BattlePrimaryIfritDraw part)
                {
                    counts[part.Resource]++;
                }
            }
        }
        Check(!effects.HasCallbacks && sparks == 2535 && counts[3] == 60 && counts[4] == 16 && random.Capture().CrtSeed == 0x27CDD253, $"Ifrit changed its saturated callback order. {sparks} sparks, {counts[3]} rings, {counts[4]} eruptions, seed {random.Capture().CrtSeed:X8}");
        int last = -1;
        bool installed = CheckSummonLayers(0x3A, battle =>
        {
            if (battle.PrimaryEffects?.Slots.OfType<Ff7BattlePrimaryIfrit>().FirstOrDefault() is not { } main || main.Age - 1 == last)
            {
                return;
            }
            last++;
            var summon = battle.Action?.Summon;
            Check(main.Age == last + 1 && summon?.Age == last + 16, $"Ifrit lost synchronization at {last}.");
            if (last == 43 || last == 161 || last == 181)
            {
                var point = main.Space.World(0, last == 43 ? -1933 : last == 161 ? 917 : 500, last == 43 ? 0 : last == 161 ? 5700 : 23500);
                Check(summon?.Model?.Position.ToVector() == new Vector3(point.X, point.Y, point.Z), $"Ifrit left its authored path at {last}.");
            }
        });
        if (installed)
        {
            Check(last == 211, $"Ifrit stopped before party return. Last age {last}.");
            Ff7Installation installation = Ff7Installation.Discover(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")!);
            var terrain = Ff7PcExecutableData.LoadBattleIfritGround(installation);
            Check(terrain.Position(0, 1).Y == 144 && terrain.Position(0, 4).Y == 126, "Ifrit lost truncation between terrain keys.");
            var fire = Ff7PcExecutableData.LoadBattleIfritFlame(installation);
            Check(fire.Vertices.Length == 137 && fire.Faces.Length == 272 && fire.Faces.All(face => face.Translucent), "Ifrit lost the flight mesh.");
        }
    }
}
