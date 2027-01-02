using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunTypoon()
    {
        var layout = new Ff7BattleTypoonLayout([0, 0, 0, 0, 0, 0], new(-400, -4400, 400), new(400, -4400, 400), new(0, -3300, 2000), new(0, -20000, 7000));
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            var installation = Ff7Installation.Discover(directory);
            layout = Ff7PcExecutableData.LoadBattleTypoonLayout(installation);
            for (int i = 0; i < 3; i++)
            {
                var mesh = Ff7PcExecutableData.LoadBattleTypoonRock(installation, i);
                Check(mesh.Faces.Length == 20 && mesh.Faces.All(face => face.Textured), $"Invalid Typoon debris {i}.");
            }
        }
        var random = new Ff7BattleRng(new byte[3988], new(new byte[8]));
        int samples = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 510, () =>
        {
            samples++;
            return random.NextCrt();
        })
        {
            ActorRoot = slot => new(slot * 125, 0, 7400),
            TypoonLayout = () => layout
        };
        var effects = Ff7BattlePrimaryEffects.ScheduleTypoon(new(), 400, 0, 0x30, 0x10);
        int[] counts = new int[27];
        int rising = 0;
        int falling = 0;
        int smoke = 0;
        int funnel = 0;
        int holes = 0;
        int reactions = 0;
        for (int tick = 0; tick <= 420; tick++)
        {
            effects = Ff7BattlePrimaryEffects.Advance(effects, context);
            if (tick is 51 or 171 or 191 or 289 or 327 or 352 or 395 or 408)
            {
                effects = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(effects))!;
            }
            Check(effects.ImpactTargets == 0 && effects.PositionedSounds.Count == 0, "Typoon duplicated a cast receipt.");
            foreach (var receipt in effects.TargetReactions)
            {
                Check(receipt.Target == 4 && tick == 358, $"Typoon issued a contact at {tick} on {receipt.Target}.");
                reactions++;
            }
            foreach (var draw in effects.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryTypoonDraw part:
                        counts[part.Resource]++;
                        if (part.Resource == 1)
                        {
                            Check(part.Position == new Ff7BattleParticlePoint(0, -20000, 7400), "Typoon lost the sky origin.");
                        }
                        break;
                    case Ff7BattlePrimaryTypoonDebrisDraw bank:
                        int count = bank.Bank.Count(p => p.Kind is >= 1 and <= 3);
                        if (bank.Falling)
                        {
                            falling += count;
                        }
                        else
                        {
                            rising += count;
                        }
                        smoke += bank.Bank.Count(p => p.Kind >= 4);
                        break;
                    case Ff7BattlePrimaryTypoonFunnelDraw tornado:
                        Check(tornado.Rings.Length == 16 && tornado.Rings[0].Center.Y is >= -8 and <= 8, "Typoon changed the funnel base.");
                        funnel++;
                        break;
                    case Ff7BattlePrimaryTypoonHolesDraw surface:
                        holes++;
                        Check(surface.Vertices.Length == holes * 30, "Typoon lost a hole ring.");
                        break;
                }
            }
            int expected = tick switch
            {
                55 => 345,
                95 => 631,
                170 => 790,
                220 => 3922,
                309 => 8194,
                310 => 8297,
                320 => 9327,
                350 => 12498,
                380 => 13636,
                410 => 13875,
                _ => samples
            };
            Check(expected == samples, $"Typoon changed its random stream at {tick}. Expected {expected}, received {samples}.");
            if (tick is 320 or 330 or 350 or 360)
            {
                int height = tick == 320 ? -50 : tick == 330 ? -3300 : tick == 350 ? -18923 : -19490;
                var target = effects.Slots.OfType<Ff7BattlePrimaryTypoonTarget>().Single();
                Check(target.Target == 4 && target.Height == height, $"Typoon changed the target height at {tick}. Expected {height}, received {target.Height}.");
            }
        }
        Check(counts[0] == 30 && counts[1] == 120 && counts[2] == 1135 && counts[3] == 312 && counts[25] == 20 && counts[26] == 37 && counts.Skip(4).Take(16).All(count => count == 80), $"Typoon lost an effect layer. {string.Join(',', counts)}");
        Check(reactions == 1 && holes == 45 && funnel == 185 && rising == 1500 && falling == 10735 && smoke == 4080 && random.Capture().CrtSeed == 0x77EA8E6A, $"Typoon changed its debris order. Contacts {reactions}, holes {holes}, funnel {funnel}, rising {rising}, falling {falling}, smoke {smoke}, seed {random.Capture().CrtSeed:X8}.");
        Check(!effects.HasCallbacks && effects.StageTransparency == 0 && effects.Draws.Count == 0, "Typoon retained the final debris bank.");
        int last = -1;
        int hits = 0;
        int published = 0;
        int released = 0;
        int rotated = 0;
        bool installed = CheckSummonLayers(0x45, battle =>
        {
            if (battle.PrimaryEffects?.Slots.OfType<Ff7BattlePrimaryTypoon>().FirstOrDefault() is not { } main || main.Age - 1 == last)
            {
                return;
            }
            last++;
            var summon = battle.Action?.Summon;
            Check(main.Age == last + 1 && summon?.Age == last + 16, $"Typoon lost synchronization at {last}.");
            Check(summon!.NativeModel!.VariableDelay == ((main.Targets & ~main.HitMask) != 0 ? 15 : 0), "Typoon selected the wrong camera hold.");
            if (last == 304)
            {
                Check(summon.Model is { Pitch: -2048 } && summon.CameraView?.Position.Y == -summon.Camera!.Position.Point.Y, "Typoon did not invert the camera and model.");
                rotated++;
            }
            if (last == 404)
            {
                Check(!battle.PrimaryEffects.Slots.OfType<Ff7BattlePrimaryTypoonTarget>().Any(), "Typoon retained the airborne target.");
            }
            if (last == 405)
            {
                Check(!battle.DamagePopups().Any(p => p.Hit.AttackId == 0x45 && (main.HitMask & (1 << p.Hit.Target)) != 0), "Typoon replayed a landing on party return.");
                released++;
            }
            foreach (var target in battle.PrimaryEffects.Slots.OfType<Ff7BattlePrimaryTypoonTarget>())
            {
                Check(battle.VisualPlacement(target.Target).Position.Y == target.Height, "Typoon lost the airborne actor.");
            }
            foreach (var receipt in battle.PrimaryEffects.TargetReactions)
            {
                Check((published & (1 << receipt.Target)) == 0 && battle.DamagePopups().Count(p => p.Hit.AttackId == 0x45 && p.Hit.Target == receipt.Target) == 1, "Typoon lost a hit or published it twice.");
                published |= 1 << receipt.Target;
            }
            hits += battle.PrimaryEffects.TargetReactions.Count;
        });
        if (installed)
        {
            Check(last >= 408 && hits != 0 && released == 1 && rotated == 1, $"Typoon stopped at {last} after {hits} contacts.");
        }
    }
}
